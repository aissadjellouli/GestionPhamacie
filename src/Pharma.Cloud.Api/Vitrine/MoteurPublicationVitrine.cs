using System.Text;
using Npgsql;
using Pharma.Shared.Vitrine;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>Ce qu'un passage du moteur a fait (pour le journal, la console et les tests).</summary>
public enum ActionPublication
{
    /// <summary>Pas encore l'heure (cycle ou reprise).</summary>
    Attente,
    /// <summary>Contenu inchangé et battement pas encore dû : rien à envoyer.</summary>
    RienAEnvoyer,
    /// <summary>Clé de signature absente : aucun envoi.</summary>
    SansCle,
    /// <summary>Instantané envoyé et reçu (applique ou deja_recu).</summary>
    Envoye,
    /// <summary>Refus 4xx : pas de nouvel essai de cet instantané (alerte).</summary>
    Refuse,
    /// <summary>Échec réseau, 5xx, 408 ou 429 : reprise planifiée du même instantané.</summary>
    Echec,
    /// <summary>La base n'a pas pu fournir l'instantané (ou le contrat l'a refusé) : nouvel essai au cycle suivant.</summary>
    BaseIndisponible,
}

public sealed record ResultatPassage(ActionPublication Action, long? Numero = null, ReponseVitrine? Reponse = null);

/// <summary>
/// Logique de publication de l'instantané « vitrine-v1 » vers le service vitrine (plan P0 § 6.1, décisions Q3 et C1), sans horloge ni réseau
/// en dur (testable). Un passage (<see cref="PasserAsync"/>) est appelé toutes les 15 secondes :
///   - cycle de 5 minutes : l'instantané est demandé à la base ; son EMPREINTE DE CHANGEMENT (numéro 0 et date de génération fixes) est
///     comparée à celle du dernier instantané traité ; envoi seulement si elle change ;
///   - battement : même sans changement, un envoi toutes les 60 minutes (la vitrine masque les gardes après 6 h, alerte après 2 h) ;
///   - le numéro (cloud_vitrine_numero_suivant) est posé JUSTE AVANT la signature ; une reprise renvoie les MÊMES octets, même numéro, même
///     signature (la vitrine répond « deja_recu » si elle les avait déjà) ;
///   - échec réseau, 5xx, 408, 429 : reprises à 1, 2, 5, 10 minutes puis à chaque cycle ; un instantané en attente depuis plus de
///     <see cref="OptionsPublicationVitrine.AttenteMaxMinutes"/> ou dont le contenu a changé est abandonné pour un neuf ;
///   - autre 4xx : jamais de nouvel essai du même instantané ; le contenu non changé ne repart qu'au battement ;
///   - chaque essai est noté au journal des envois (cloud_vitrine_envoi_noter) ; une panne du journal n'arrête jamais la publication.
/// Après un redémarrage, l'empreinte du dernier envoi n'est pas connue : un premier envoi part au premier passage (sans danger : la
/// vitrine remplace son instantané complet).
/// </summary>
public sealed class MoteurPublicationVitrine(IDepotVitrine depot, IClientVitrine client, Func<CleSignatureVitrine?> cle,
    OptionsPublicationVitrine options, TimeProvider temps, ILogger journal)
{
    private sealed record EnAttente(InstantaneSigne Signe, string EmpreinteChangement, DateTimeOffset PrepareLe, int Essais);

    private EnAttente? attente;
    private DateTimeOffset prochainCycle = DateTimeOffset.MinValue;
    private DateTimeOffset dernierCalcul = DateTimeOffset.MinValue;   // début du dernier calcul de l'instantané (anti-rebond)
    private DateTimeOffset prochaineReprise = DateTimeOffset.MinValue;
    private string? empreinteTraitee;            // dernière empreinte de changement envoyée avec succès ou refusée (4xx)
    private DateTimeOffset? derniereIssue;       // moment de ce dernier succès ou refus
    private bool sansCleSignalee;

    /// <summary>Dernier résultat de passage notable (lecture pour la console et les tests).</summary>
    public ResultatPassage? Dernier { get; private set; }

    /// <summary>
    /// Un lot reçu a changé ce que publie la vitrine : le prochain passage recalcule l'instantané tout de suite, sans attendre le cycle, mais
    /// jamais moins de <see cref="OptionsPublicationVitrine.AntiRebondSecondes"/> secondes après le dernier calcul. L'empreinte de changement décide encore de l'envoi.
    /// À appeler depuis le fil du service (celui qui appelle <see cref="PasserAsync"/>).
    /// </summary>
    public void Reveiller()
    {
        var plusTot = dernierCalcul + TimeSpan.FromSeconds(options.AntiRebondSecondes);
        if (prochainCycle > plusTot) prochainCycle = plusTot;
    }

    public static TimeSpan DelaiReprise(int essaisFaits) =>
        essaisFaits >= 1 && essaisFaits <= OptionsPublicationVitrine.Reprises.Length ? OptionsPublicationVitrine.Reprises[essaisFaits - 1] : TimeSpan.Zero;

    /// <summary>Empreinte de détection de changement : SHA-256 de l'instantané canonique avec numéro 0 et date de génération fixes.</summary>
    public static string EmpreinteChangement(InstantaneVitrineV1 i) =>
        SignatureInstantane.Empreinte(FormatVitrineV1.Serialiser(i with { Numero = 0, GenereLe = DateTimeOffset.UnixEpoch }));

    /// <summary>Pose le numéro, met en forme canonique et signe : ce sont les octets signés qui sont envoyés, rien d'autre.</summary>
    public static InstantaneSigne Signer(InstantaneVitrineV1 brut, long numero, CleSignatureVitrine cle)
    {
        var avecNumero = brut with { Numero = numero };
        var octets = FormatVitrineV1.Serialiser(avecNumero);
        var canonique = FormatVitrineV1.Canonicaliser(avecNumero);
        return new InstantaneSigne(numero, canonique.GenereLe, canonique.Etat, canonique.Officines.Count, canonique.Gardes.Count, octets,
            SignatureInstantane.Empreinte(octets), cle.Id, cle.Signer(octets));
    }

    public async Task<ResultatPassage> PasserAsync(CancellationToken ct)
    {
        var maintenant = temps.GetUtcNow();

        // 1. Reprise du même instantané, à l'heure prévue
        if (attente is { } a)
        {
            if (maintenant - a.PrepareLe >= TimeSpan.FromMinutes(options.AttenteMaxMinutes))
            {
                journal.LogInformation("Vitrine : instantané {Numero} abandonné après {Minutes} min sans réception, un neuf sera préparé", a.Signe.Numero, options.AttenteMaxMinutes);
                attente = null;
                prochainCycle = DateTimeOffset.MinValue;
            }
            else if (maintenant >= prochaineReprise)
            {
                return await EnvoyerAsync(a, maintenant, ct);
            }
        }

        // 2. Cycle de 5 minutes
        if (maintenant < prochainCycle) return Noter(new ResultatPassage(ActionPublication.Attente));
        prochainCycle = maintenant + TimeSpan.FromMinutes(options.CycleMinutes);
        dernierCalcul = maintenant;

        var signature = cle();   // clé gardée en mémoire par l'appelant (chargée une fois), jamais libérée ici
        if (signature is null)
        {
            if (!sansCleSignalee)
                journal.LogWarning("Vitrine : clé de signature absente, aucun envoi (générer : --vitrine-cle generer)");
            sansCleSignalee = true;
            return Noter(new ResultatPassage(ActionPublication.SansCle));
        }
        sansCleSignalee = false;

        InstantaneVitrineV1 brut;
        try
        {
            var json = await depot.InstantaneJsonAsync(ct);
            brut = FormatVitrineV1.Lire(Encoding.UTF8.GetBytes(json));
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or InstantaneIllisibleException or TimeoutException)
        {
            journal.LogWarning("Vitrine : instantané indisponible ({Type} {Code}), nouvel essai au cycle suivant", e.GetType().Name, (e as PostgresException)?.SqlState);
            return Noter(new ResultatPassage(ActionPublication.BaseIndisponible));
        }
        var empreinte = EmpreinteChangement(brut);

        // 3. Un instantané en attente dont le contenu n'a pas changé garde sa reprise ; sinon il est remplacé
        if (attente is { } encore)
        {
            if (encore.EmpreinteChangement == empreinte) return Noter(new ResultatPassage(ActionPublication.Attente, encore.Signe.Numero));
            journal.LogInformation("Vitrine : le contenu a changé, l'instantané {Numero} en attente est remplacé", encore.Signe.Numero);
            attente = null;
        }

        // 4. Décision : changement ou battement
        var change = empreinte != empreinteTraitee;
        var battement = derniereIssue is null || maintenant - derniereIssue.Value >= TimeSpan.FromMinutes(options.BattementMinutes);
        if (!change && !battement) return Noter(new ResultatPassage(ActionPublication.RienAEnvoyer));

        long numero;
        try { numero = await depot.NumeroSuivantAsync(ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Vitrine : numéro d'envoi indisponible ({Type} {Code}), nouvel essai au cycle suivant", e.GetType().Name, (e as PostgresException)?.SqlState);
            return Noter(new ResultatPassage(ActionPublication.BaseIndisponible));
        }
        var nouveau = new EnAttente(Signer(brut, numero, signature), empreinte, maintenant, 0);
        return await EnvoyerAsync(nouveau, maintenant, ct);
    }

    /// <summary>Envoi immédiat d'un instantané neuf (console --vitrine-envoyer) : numéro neuf, un seul essai, sans reprise.</summary>
    public async Task<(InstantaneSigne Signe, ReponseVitrine Reponse)> EnvoyerMaintenantAsync(CancellationToken ct)
    {
        var signature = cle() ?? throw new InvalidOperationException("Clé de signature absente (--vitrine-cle generer).");
        var brut = FormatVitrineV1.Lire(Encoding.UTF8.GetBytes(await depot.InstantaneJsonAsync(ct)));
        var signe = Signer(brut, await depot.NumeroSuivantAsync(ct), signature);
        var reponse = await client.EnvoyerAsync(signe, ct);
        await NoterEssaiAsync(signe, reponse, ct);
        return (signe, reponse);
    }

    private async Task<ResultatPassage> EnvoyerAsync(EnAttente a, DateTimeOffset maintenant, CancellationToken ct)
    {
        var reponse = await client.EnvoyerAsync(a.Signe, ct);
        await NoterEssaiAsync(a.Signe, reponse, ct);
        var essais = a.Essais + 1;
        if (reponse.Succes)
        {
            attente = null;
            empreinteTraitee = a.EmpreinteChangement;
            derniereIssue = maintenant;
            journal.LogInformation("Vitrine : instantané {Numero} {Resultat} ({Officines} officine(s), {Gardes} garde(s), {Octets} octets, {Duree} ms)",
                a.Signe.Numero, reponse.Resultat, a.Signe.NbOfficines, a.Signe.NbGardes, a.Signe.Octets.Length, reponse.DureeMs);
            return Noter(new ResultatPassage(ActionPublication.Envoye, a.Signe.Numero, reponse));
        }
        if (reponse.Definitif)
        {
            // Pas de nouvel essai de ce même instantané : le contenu n'est retenté qu'au battement ou quand il change
            attente = null;
            empreinteTraitee = a.EmpreinteChangement;
            derniereIssue = maintenant;
            journal.LogError("Vitrine : instantané {Numero} REFUSÉ par la vitrine (HTTP {Code}, {Erreur}) ; aucun nouvel essai de cet instantané",
                a.Signe.Numero, reponse.CodeHttp?.ToString() ?? "aucun", reponse.Code);
            return Noter(new ResultatPassage(ActionPublication.Refuse, a.Signe.Numero, reponse));
        }
        attente = a with { Essais = essais };
        var delai = DelaiReprise(essais);
        prochaineReprise = maintenant + delai;
        journal.LogWarning("Vitrine : envoi de l'instantané {Numero} en échec (HTTP {Code}, {Erreur}), essai {Essai}, reprise dans {Minutes} min",
            a.Signe.Numero, reponse.CodeHttp?.ToString() ?? "aucun", reponse.Code, essais, delai == TimeSpan.Zero ? options.CycleMinutes : (int)delai.TotalMinutes);
        // Après les quatre reprises : à chaque cycle (une reprise toutes les CycleMinutes)
        if (delai == TimeSpan.Zero) prochaineReprise = maintenant + TimeSpan.FromMinutes(options.CycleMinutes);
        return Noter(new ResultatPassage(ActionPublication.Echec, a.Signe.Numero, reponse));
    }

    private async Task NoterEssaiAsync(InstantaneSigne s, ReponseVitrine r, CancellationToken ct)
    {
        try
        {
            await depot.NoterAsync(new EssaiEnvoi(s.Numero, s.GenereLe, s.Empreinte, s.Etat, s.NbOfficines, s.NbGardes, s.Octets.Length, r.Resultat, r.CodeHttp, r.DureeMs), ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            // Le journal est un confort de l'éditeur : sa panne n'arrête jamais la publication
            journal.LogWarning("Vitrine : essai de l'instantané {Numero} non noté au journal ({Type} {Code})", s.Numero, e.GetType().Name, (e as PostgresException)?.SqlState);
        }
    }

    private ResultatPassage Noter(ResultatPassage r)
    {
        if (r.Action is not (ActionPublication.Attente or ActionPublication.RienAEnvoyer)) Dernier = r;
        return r;
    }
}
