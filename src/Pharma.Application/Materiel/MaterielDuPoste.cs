using Pharma.Application.Commun;
using Pharma.Application.Reseau;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;

namespace Pharma.Application.Materiel;

// ---- Service matériel, lot 5 : écran « Matériel et service » du poste (« go lot 5 » du titulaire du 2026-12-08, script central 108) ----
// Réservé au titulaire. Le poste ne garde rien : offre, parc, demandes, devis et interventions sont relus au serveur central (certificat de
// l'officine, comme les gardes et le réseau). Prix de vente seulement. Le central porte toutes les règles et rend un statut stable ; ce code
// contrôle la forme avant l'appel (même règle que la base) pour un message clair sur le bon champ, et traduit les statuts.

public sealed record ElementOffreMateriel(string Genre, long Id, string Type, string Libelle, string? Composition, decimal PrixVente, int? GarantieMois);

public sealed record MaterielPose(long Id, string TypeMateriel, string Materiel, string NumeroSerie, string? Emplacement, DateOnly PoseLe, string Etat,
    DateOnly? FinGarantie, string Garant, string? GarantNom, string? Intervention);

public sealed record ElementSuiviMateriel(string Genre, long Id, string Numero, string Etat, string? Objet, decimal? Montant, DateTimeOffset CreeLe,
    DateOnly? DateCle, string? Detail);

public sealed record EtatMateriel(IReadOnlyList<ElementOffreMateriel> Offre, IReadOnlyList<MaterielPose> Parc, IReadOnlyList<ElementSuiviMateriel> Suivi);

/// <summary>Lecture de l'écran : Etat absent quand le central ne répond pas (Indisponible dit pourquoi).</summary>
public sealed record EcranMateriel(EtatMateriel? Etat, string? Indisponible);

public sealed record LigneMateriel(string Libelle, int Quantite, decimal PrixVente, decimal Total, int? GarantieMois, string? Genre);

public sealed record LigneDemandeDevis(string Genre, long Id, int Quantite);

/// <summary>Réponse du central à une écriture : statut stable (ok ou refus), numéro créé.</summary>
public sealed record ResultatMateriel(string Statut, string? Numero);

/// <summary>Accès au serveur central (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientMaterielPoste
{
    Task<EtatMateriel> MaterielEtatAsync(string adresse, CancellationToken ct = default);
    /// <summary>Genre « demande » (de devis) ou « devis » (envoyé) ; liste vide pour un objet d'une autre officine ou un brouillon.</summary>
    Task<IReadOnlyList<LigneMateriel>> MaterielLignesAsync(string adresse, string genre, long id, CancellationToken ct = default);
    Task<ResultatMateriel> MaterielDemanderDevisAsync(string adresse, long auteur, string? message, IReadOnlyList<LigneDemandeDevis> lignes, CancellationToken ct = default);
    Task<ResultatMateriel> MaterielSignalerAsync(string adresse, long auteur, long? parc, string nature, string description, string? contact, CancellationToken ct = default);
}

/// <summary>Règles de forme reprises du script central 108 (testées sans base).</summary>
public static class RegleMateriel
{
    public const int LignesMax = 20;
    public const int QuantiteMax = 20;
    public static readonly string[] Natures = ["panne", "remplacement_poste", "reinstallation"];
    public const string RefusInjoignable = "Serveur central injoignable : réessayez dans un instant.";

    internal static string? Nettoyer(string? texte) =>
        string.IsNullOrWhiteSpace(texte) ? null : System.Text.RegularExpressions.Regex.Replace(texte.Trim(), @"\s+", " ");

    internal static bool TexteValide(string texte, int min, int max) =>
        texte.Length >= min && texte.Length <= max && !texte.Any(c => char.IsControl(c) || c is '<' or '>');

    /// <summary>Demande de devis : 20 lignes au plus, sans doublon, quantité de 1 à 20 ; message de 3 à 500 caractères ; au moins une ligne ou un message.</summary>
    public static (string? Message, IReadOnlyList<LigneDemandeDevis> Lignes) VerifierDemande(string? message, IReadOnlyList<LigneDemandeDevis>? lignes)
    {
        var l = lignes ?? [];
        var m = Nettoyer(message);
        if (l.Count > LignesMax) throw new RegleMetierException($"Une demande compte {LignesMax} lignes au plus.", "lignes");
        if (l.Any(x => x.Genre is not ("formule" or "article") || x.Id < 1)) throw new RegleMetierException("Ligne inconnue : actualisez l’écran.", "lignes");
        if (l.GroupBy(x => (x.Genre, x.Id)).Any(g => g.Count() > 1)) throw new RegleMetierException("Une même formule ou un même matériel est demandé deux fois.", "lignes");
        if (l.Any(x => x.Quantite < 1 || x.Quantite > QuantiteMax)) throw new RegleMetierException($"Quantité de 1 à {QuantiteMax} pour chaque ligne.", "quantite");
        if (m is not null && !TexteValide(m, 3, 500)) throw new RegleMetierException("Message de 3 à 500 caractères, sans « < » ni « > ».", "message");
        if (m is null && l.Count == 0) throw new RegleMetierException("Choisissez au moins une formule ou un matériel, ou écrivez un message.", "lignes");
        return (m, l);
    }

    /// <summary>Panne : nature connue ; matériel obligatoire pour un remplacement d'ordinateur ; description de 3 à 500 caractères ; contact de 2 à 120.</summary>
    public static (string Nature, string Description, string? Contact) VerifierPanne(long? parc, string? nature, string? description, string? contact)
    {
        if (nature is null || !Natures.Contains(nature)) throw new RegleMetierException("Choisissez la nature de la demande.", "nature");
        if (nature == "remplacement_poste" && parc is null) throw new RegleMetierException("Choisissez l’ordinateur à remplacer.", "parc");
        var d = description?.Trim() ?? "";
        if (!TexteValide(d, 3, 500)) throw new RegleMetierException("Décrivez la panne (3 à 500 caractères, sans « < » ni « > »).", "description");
        var c = string.IsNullOrWhiteSpace(contact) ? null : contact.Trim();
        if (c is not null && !TexteValide(c, 2, 120)) throw new RegleMetierException("Contact sur place de 2 à 120 caractères, sans « < » ni « > ».", "contact");
        return (nature, d, c);
    }

    /// <summary>Statut de refus du central traduit en message (le champ en cause quand il est connu).</summary>
    public static RegleMetierException Refus(string statut) => statut switch
    {
        "auteur" => new("Employé non reconnu par le serveur central : reconnectez-vous puis recommencez."),
        "lignes" => new("Ligne refusée par le serveur central : actualisez l’écran puis recommencez.", "lignes"),
        "quantite" => new($"Quantité de 1 à {QuantiteMax} pour chaque ligne.", "quantite"),
        "offre" => new("Une formule ou un matériel choisi n’est plus proposé : actualisez l’écran.", "lignes"),
        "message" => new("Message de 3 à 500 caractères, sans « < » ni « > ».", "message"),
        "vide" => new("Choisissez au moins une formule ou un matériel, ou écrivez un message.", "lignes"),
        "limite" => new("Trois demandes de devis attendent déjà une réponse : attendez qu’elles soient traitées."),
        "limite_pannes" => new("Cinq pannes signalées attendent déjà d’être prises en charge : appelez l’éditeur si c’est urgent."),
        "nature" => new("Choisissez la nature de la demande.", "nature"),
        "parc" => new("Ce matériel ne peut pas être choisi (retiré, ou pas un ordinateur pour un remplacement) : actualisez l’écran.", "parc"),
        "description" => new("Décrivez la panne (3 à 500 caractères, sans « < » ni « > »).", "description"),
        "contact" => new("Contact sur place de 2 à 120 caractères, sans « < » ni « > ».", "contact"),
        _ => new("Réponse du serveur central inattendue : rien n’a été enregistré.")
    };

    internal static bool Injoignable(Exception e, CancellationToken ct) =>
        e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested);
}

/// <summary>Offre, parc et suivi de l'officine (titulaire). Central injoignable ou synchronisation non activée : écran vide avec la raison.</summary>
public sealed class ConsulterMateriel(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientMaterielPoste client, IHorloge horloge)
{
    public async Task<EcranMateriel> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "voir le matériel et le service", ct);
        string adresse;
        try { adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct); }
        catch (RegleMetierException e) { return new EcranMateriel(null, e.Message); }
        try { return new EcranMateriel(await client.MaterielEtatAsync(adresse, ct), null); }
        catch (Exception e) when (RegleMateriel.Injoignable(e, ct)) { return new EcranMateriel(null, RegleMateriel.RefusInjoignable); }
    }
}

/// <summary>Lignes d'une demande de devis ou d'un devis envoyé (titulaire).</summary>
public sealed class LireLignesMateriel(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientMaterielPoste client, IHorloge horloge)
{
    public async Task<IReadOnlyList<LigneMateriel>> ExecuterAsync(string genre, long id, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "voir le matériel et le service", ct);
        if (genre is not ("demande" or "devis") || id < 1) throw new RegleMetierException("Demande ou devis inconnu.");
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        try { return await client.MaterielLignesAsync(adresse, genre, id, ct); }
        catch (Exception e) when (RegleMateriel.Injoignable(e, ct)) { throw new RegleMetierException(RegleMateriel.RefusInjoignable); }
    }
}

/// <summary>
/// Demande de devis envoyée au central (titulaire) : journal des actions du poste « materiel_devis_demande » (numéro rendu, nombre de lignes ;
/// jamais le message). Le central refuse une 4e demande non traitée.
/// </summary>
public sealed class DemanderDevisMateriel(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientMaterielPoste client, IJournal journal,
    IHorloge horloge)
{
    public const string Action = "materiel_devis_demande";

    public async Task<string> ExecuterAsync(string? message, IReadOnlyList<LigneDemandeDevis>? lignes, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "demander un devis de matériel", ct);
        var (m, l) = RegleMateriel.VerifierDemande(message, lignes);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        ResultatMateriel r;
        try { r = await client.MaterielDemanderDevisAsync(adresse, utilisateurId, m, l, ct); }
        catch (Exception e) when (RegleMateriel.Injoignable(e, ct)) { throw new RegleMetierException(RegleMateriel.RefusInjoignable + " La demande n’a pas été envoyée."); }
        if (r.Statut != "ok" || string.IsNullOrEmpty(r.Numero)) throw RegleMateriel.Refus(r.Statut);
        await journal.EcrireAsync(utilisateurId, Action, null, null, new Dictionary<string, object?>
        {
            ["numero"] = r.Numero, ["lignes"] = l.Count, ["message"] = m is not null
        }, null, ct);
        return r.Numero;
    }
}

/// <summary>
/// Panne signalée au central (titulaire) : intervention « ouverte » que l'éditeur affecte. Journal du poste « materiel_panne_signalee »
/// (numéro, nature, matériel ; jamais la description ni le contact). Le central refuse une 6e panne non prise en charge.
/// </summary>
public sealed class SignalerPanneMateriel(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientMaterielPoste client, IJournal journal,
    IHorloge horloge)
{
    public const string Action = "materiel_panne_signalee";

    public async Task<string> ExecuterAsync(long? parc, string? nature, string? description, string? contact, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "signaler une panne de matériel", ct);
        var (n, d, c) = RegleMateriel.VerifierPanne(parc, nature, description, contact);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        ResultatMateriel r;
        try { r = await client.MaterielSignalerAsync(adresse, utilisateurId, parc, n, d, c, ct); }
        catch (Exception e) when (RegleMateriel.Injoignable(e, ct)) { throw new RegleMetierException(RegleMateriel.RefusInjoignable + " La panne n’a pas été signalée."); }
        if (r.Statut != "ok" || string.IsNullOrEmpty(r.Numero)) throw RegleMateriel.Refus(r.Statut == "limite" ? "limite_pannes" : r.Statut);
        await journal.EcrireAsync(utilisateurId, Action, null, null, new Dictionary<string, object?>
        {
            ["numero"] = r.Numero, ["nature"] = n, ["parc"] = parc
        }, null, ct);
        return r.Numero;
    }
}
