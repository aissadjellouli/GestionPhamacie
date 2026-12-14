using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Pharma.Cloud.Api.Depart;

namespace Pharma.Cloud.Api.Confreres;

/// <summary>Avis à envoyer (script central 122) : arrivée d'une demande ou rappel avant l'échéance, adresse du titulaire léger.</summary>
public sealed record AvisLegere(Guid Demande, string Nature, string Email, string Officine, DateTimeOffset Echeance);

/// <summary>Avis de remise (script central 123) : remise faite depuis le compte du titulaire léger, à lui annoncer (H-S2).</summary>
public sealed record AvisRemiseLegere(Guid Echange, string Email, string Officine, string? Demande, decimal Valeur, DateTimeOffset Le);

/// <summary>Avis de mouvement (script central 124) : règlement ou échange annoncé par un confrère (à confirmer), ou règlement déclaré depuis
/// le compte du titulaire léger (alerte H-S2). Sens vu de la légère.</summary>
public sealed record AvisMouvementLegere(Guid Mouvement, string Nature, string Email, string Officine, string Sens, decimal Montant, DateTimeOffset Le);

/// <summary>Avis de mise en relation (script central 129) : demande d'une officine équipée à accepter ou refuser sur le portail ; nom et wilaya
/// (code et nom) de l'officine qui demande.</summary>
public sealed record AvisRelationLegere(Guid Relation, string Email, string Officine, string? WilayaCode, string? Wilaya, DateTimeOffset DemandeeLe);

/// <summary>Lecture et suivi des avis (petite interface : remplacée par un faux dépôt dans les tests).</summary>
public interface IDepotAvisLegere
{
    Task<IReadOnlyList<AvisLegere>> AEnvoyerAsync(int limite, CancellationToken ct);
    Task NoterAsync(Guid demande, string nature, bool envoye, CancellationToken ct);
    Task<IReadOnlyList<AvisRemiseLegere>> RemisesAEnvoyerAsync(int limite, CancellationToken ct);
    Task NoterRemiseAsync(Guid echange, bool envoye, CancellationToken ct);
    Task<IReadOnlyList<AvisMouvementLegere>> MouvementsAEnvoyerAsync(int limite, CancellationToken ct);
    Task NoterMouvementAsync(Guid mouvement, bool envoye, CancellationToken ct);
    Task<IReadOnlyList<AvisRelationLegere>> RelationsAEnvoyerAsync(int limite, CancellationToken ct);
    Task NoterRelationAsync(Guid relation, bool envoye, CancellationToken ct);
    /// <summary>Script central 129 : invitations traitées ou écartées depuis plus d'un an effacées ; nombre effacé.</summary>
    Task<int> PurgerInvitationsAsync(CancellationToken ct);
}

/// <summary>Fonctions cloud_legere_avis_* du script central 122 (rôle de l'API du central).</summary>
public sealed class DepotAvisLegereSql(NpgsqlDataSource db) : IDepotAvisLegere
{
    public async Task<IReadOnlyList<AvisLegere>> AEnvoyerAsync(int limite, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT demande_id, nature, email, officine, echeance FROM cloud_legere_avis_a_envoyer($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = limite, NpgsqlDbType = NpgsqlDbType.Integer });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<AvisLegere>();
        while (await r.ReadAsync(ct))
            liste.Add(new AvisLegere(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), new DateTimeOffset(r.GetDateTime(4), TimeSpan.Zero)));
        return liste;
    }

    public async Task NoterAsync(Guid demande, string nature, bool envoye, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_legere_avis_noter($1, $2, $3)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = demande, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(new NpgsqlParameter { Value = nature, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = envoye, NpgsqlDbType = NpgsqlDbType.Boolean });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AvisRemiseLegere>> RemisesAEnvoyerAsync(int limite, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT echange_id, email, officine, demande_numero, valeur, echange_le FROM cloud_legere_echanges_avis_a_envoyer($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = limite, NpgsqlDbType = NpgsqlDbType.Integer });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<AvisRemiseLegere>();
        while (await r.ReadAsync(ct))
            liste.Add(new AvisRemiseLegere(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetDecimal(4),
                new DateTimeOffset(r.GetDateTime(5), TimeSpan.Zero)));
        return liste;
    }

    public async Task NoterRemiseAsync(Guid echange, bool envoye, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_legere_echanges_avis_noter($1, $2)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = echange, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(new NpgsqlParameter { Value = envoye, NpgsqlDbType = NpgsqlDbType.Boolean });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AvisMouvementLegere>> MouvementsAEnvoyerAsync(int limite, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT mouvement_id, nature, email, officine, sens, montant, le FROM cloud_legere_mouvements_avis_a_envoyer($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = limite, NpgsqlDbType = NpgsqlDbType.Integer });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<AvisMouvementLegere>();
        while (await r.ReadAsync(ct))
            liste.Add(new AvisMouvementLegere(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetDecimal(5),
                new DateTimeOffset(r.GetDateTime(6), TimeSpan.Zero)));
        return liste;
    }

    public async Task NoterMouvementAsync(Guid mouvement, bool envoye, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_legere_mouvements_avis_noter($1, $2)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = mouvement, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(new NpgsqlParameter { Value = envoye, NpgsqlDbType = NpgsqlDbType.Boolean });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AvisRelationLegere>> RelationsAEnvoyerAsync(int limite, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT relation_id, email, officine, wilaya_code, wilaya, demandee_le FROM cloud_legere_relations_avis_a_envoyer($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = limite, NpgsqlDbType = NpgsqlDbType.Integer });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<AvisRelationLegere>();
        while (await r.ReadAsync(ct))
            liste.Add(new AvisRelationLegere(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), new DateTimeOffset(r.GetDateTime(5), TimeSpan.Zero)));
        return liste;
    }

    public async Task NoterRelationAsync(Guid relation, bool envoye, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_legere_relations_avis_noter($1, $2)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = relation, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(new NpgsqlParameter { Value = envoye, NpgsqlDbType = NpgsqlDbType.Boolean });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> PurgerInvitationsAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_legere_invitations_purger()");
        return await cmd.ExecuteScalarAsync(ct) is int n ? n : 0;
    }
}

/// <summary>
/// Lot 6 H2-2 (script central 122, plan 2.3, Q6) : courriel au titulaire d'une officine légère à l'arrivée d'une demande d'un confrère,
/// puis un rappel 2 heures avant l'échéance si elle est toujours sans réponse. Chaque minute ; la base choisit les avis (demande envoyée,
/// relation acceptée, service « echanges » ouvert, pas encore envoyé, 3 essais au plus) et note chaque envoi. Le courriel ne contient
/// QUE le nom de l'officine qui demande, l'échéance et le chemin du portail : aucun produit, aucune donnée du patient (S8, H-S10). Compte
/// SMTP du central (variables TRACODEX_CENTRAL_SMTP_*) ; sans lui, rien n'est lu ni envoyé (le bandeau et le son du portail restent).
/// Jamais bloquant : une panne est journalisée (type seulement, jamais l'adresse) et réessayée.
/// H2-3 (script central 123, H-S2) : après chaque remise faite depuis le portail, un courriel au titulaire léger (n° DEM, confrère, valeur,
/// date) pour qu'il voie une remise qu'il n'aurait pas faite ; jamais de produit ni de patient.
/// H2-4 (script central 124) : règlement ou échange annoncé par un confrère (à confirmer sur le portail) et règlement déclaré depuis le
/// compte du titulaire (alerte H-S2) ; nom du confrère, sens, montant, date ; jamais de produit ni de patient.
/// Script central 129 (décision du titulaire du 2026-12-12) : courriel au titulaire léger pour une demande de mise en relation (nom et wilaya
/// de l'officine qui demande, chemin du portail) ; purge des invitations traitées depuis plus d'un an, à chaque passage, même sans SMTP.
/// Sans Confreres:AdressePortail, le courriel donne seulement le chemin dans le portail.
/// </summary>
public sealed class AvisDemandesLegere(IDepotAvisLegere depot, Func<IEnvoiCourriel?> courriel, string? adressePortail, ILogger journal)
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromMinutes(1);
    public const int ParPassage = 50;
    public const string ObjetArrivee = "Tracodex : nouvelle demande d'un confrère";
    public const string ObjetRappel = "Tracodex : demande d'un confrère sans réponse";
    public const string ObjetRemise = "Tracodex : remise enregistrée à votre registre";
    public const string ObjetAConfirmer = "Tracodex : un confrère attend votre confirmation";
    public const string ObjetReglementDeclare = "Tracodex : règlement déclaré depuis votre compte";
    public const string ObjetRelation = "Tracodex : demande de mise en relation d'un confrère";

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly TimeZoneInfo Alger = ChargerAlger();
    private bool sansSmtpSignale;

    private static TimeZoneInfo ChargerAlger()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Africa/Algiers"); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("Africa/Algiers", TimeSpan.FromHours(1), "Algérie", "Algérie");
        }
    }

    /// <summary>Un passage : nombre d'avis envoyés (0 sans compte SMTP ou en cas de panne de la base).</summary>
    public async Task<int> PasserAsync(CancellationToken ct)
    {
        await PurgerAsync(ct);
        var envoi = courriel();
        if (envoi is null)
        {
            if (!sansSmtpSignale)
                journal.LogWarning("Demandes aux officines légères : aucun compte SMTP du central (variables TRACODEX_CENTRAL_SMTP_*) : aucun courriel d'arrivée ni de rappel ; le portail les signale");
            sansSmtpSignale = true;
            return 0;
        }
        IReadOnlyList<AvisLegere> avis;
        try { avis = await depot.AEnvoyerAsync(ParPassage, ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Demandes aux officines légères : lecture des courriels à envoyer impossible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            return 0;
        }
        var envoyes = 0;
        // Une demande et une nature : un seul suivi, même si le titulaire avait plusieurs adresses (un seul compte, Q17)
        foreach (var groupe in avis.GroupBy(a => (a.Demande, a.Nature)))
        {
            var ok = true;
            foreach (var a in groupe)
            {
                try { await envoi.EnvoyerAsync(a.Email, Objet(a.Nature), Texte(a, adressePortail), NatureCourriel.Alerte, ct); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ok = false;
                    journal.LogWarning("Demandes aux officines légères : courriel {Nature} NON envoyé ({Type}), nouvel essai dans 15 minutes", a.Nature, e.GetType().Name);
                }
            }
            try
            {
                await depot.NoterAsync(groupe.Key.Demande, groupe.Key.Nature, ok, ct);
                if (ok) envoyes++;
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                journal.LogWarning("Demandes aux officines légères : envoi non noté ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            }
        }
        envoyes += await RemisesAsync(envoi, ct);
        envoyes += await MouvementsAsync(envoi, ct);
        envoyes += await RelationsAsync(envoi, ct);
        if (envoyes > 0) journal.LogInformation("Demandes aux officines légères : {Nombre} courriel(s) envoyé(s)", envoyes);
        return envoyes;
    }

    /// <summary>H2-3 : courriels de remise (une remise, un suivi) ; nombre envoyé.</summary>
    private async Task<int> RemisesAsync(IEnvoiCourriel envoi, CancellationToken ct)
    {
        IReadOnlyList<AvisRemiseLegere> remises;
        try { remises = await depot.RemisesAEnvoyerAsync(ParPassage, ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Remises des officines légères : lecture des courriels à envoyer impossible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            return 0;
        }
        var envoyes = 0;
        foreach (var groupe in remises.GroupBy(a => a.Echange))
        {
            var ok = true;
            foreach (var a in groupe)
            {
                try { await envoi.EnvoyerAsync(a.Email, ObjetRemise, TexteRemise(a), NatureCourriel.Alerte, ct); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ok = false;
                    journal.LogWarning("Remises des officines légères : courriel NON envoyé ({Type}), nouvel essai dans 15 minutes", e.GetType().Name);
                }
            }
            try
            {
                await depot.NoterRemiseAsync(groupe.Key, ok, ct);
                if (ok) envoyes++;
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                journal.LogWarning("Remises des officines légères : envoi non noté ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            }
        }
        return envoyes;
    }

    /// <summary>H2-4 : courriels des règlements et échanges (un mouvement, un suivi) ; nombre envoyé.</summary>
    private async Task<int> MouvementsAsync(IEnvoiCourriel envoi, CancellationToken ct)
    {
        IReadOnlyList<AvisMouvementLegere> mouvements;
        try { mouvements = await depot.MouvementsAEnvoyerAsync(ParPassage, ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Règlements des officines légères : lecture des courriels à envoyer impossible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            return 0;
        }
        var envoyes = 0;
        foreach (var groupe in mouvements.GroupBy(a => a.Mouvement))
        {
            var ok = true;
            foreach (var a in groupe)
            {
                try { await envoi.EnvoyerAsync(a.Email, ObjetMouvement(a.Nature), TexteMouvement(a, adressePortail), NatureCourriel.Alerte, ct); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ok = false;
                    journal.LogWarning("Règlements des officines légères : courriel {Nature} NON envoyé ({Type}), nouvel essai dans 15 minutes", a.Nature, e.GetType().Name);
                }
            }
            try
            {
                await depot.NoterMouvementAsync(groupe.Key, ok, ct);
                if (ok) envoyes++;
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                journal.LogWarning("Règlements des officines légères : envoi non noté ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            }
        }
        return envoyes;
    }

    /// <summary>Script central 129 : purge des invitations ; jamais bloquante (panne journalisée, type seulement).</summary>
    private async Task PurgerAsync(CancellationToken ct)
    {
        try
        {
            var n = await depot.PurgerInvitationsAsync(ct);
            if (n > 0) journal.LogInformation("Invitations des postes : {Nombre} invitation(s) traitée(s) depuis plus d'un an effacée(s)", n);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Invitations des postes : purge impossible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
        }
    }

    /// <summary>Script central 129 : courriels des demandes de mise en relation (une relation, un suivi) ; nombre envoyé.</summary>
    private async Task<int> RelationsAsync(IEnvoiCourriel envoi, CancellationToken ct)
    {
        IReadOnlyList<AvisRelationLegere> relations;
        try { relations = await depot.RelationsAEnvoyerAsync(ParPassage, ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Mises en relation des officines légères : lecture des courriels à envoyer impossible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            return 0;
        }
        var envoyes = 0;
        foreach (var groupe in relations.GroupBy(a => a.Relation))
        {
            var ok = true;
            foreach (var a in groupe)
            {
                try { await envoi.EnvoyerAsync(a.Email, ObjetRelation, TexteRelation(a, adressePortail), NatureCourriel.Alerte, ct); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ok = false;
                    journal.LogWarning("Mises en relation des officines légères : courriel NON envoyé ({Type}), nouvel essai dans 15 minutes", e.GetType().Name);
                }
            }
            try
            {
                await depot.NoterRelationAsync(groupe.Key, ok, ct);
                if (ok) envoyes++;
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                journal.LogWarning("Mises en relation des officines légères : envoi non noté ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            }
        }
        return envoyes;
    }

    /// <summary>Texte du courriel d'une demande de mise en relation : officine qui demande, sa wilaya (code et nom), date, chemin du portail.
    /// Aucun produit ni patient.</summary>
    public static string TexteRelation(AvisRelationLegere a, string? adressePortail)
    {
        var le = TimeZoneInfo.ConvertTime(a.DemandeeLe, Alger).ToString("dddd d MMMM yyyy 'à' HH:mm", Fr);
        // Jamais le code de wilaya seul (règle du projet) : sans nom connu, la wilaya n'est pas citée (revue du 2026-12-14)
        var wilaya = a.WilayaCode is { } code && a.Wilaya is { Length: > 0 } nom ? $" (wilaya {code} {nom})" : "";
        var ou = string.IsNullOrWhiteSpace(adressePortail)
            ? "Répondez sur le portail Tracodex : Mes officines, fiche de votre officine, lien « Mises en relation »."
            : $"Répondez sur le portail Tracodex : {adressePortail.TrimEnd('/')}/mes-officines (fiche de votre officine, lien « Mises en relation »).";
        return $"L'officine {a.Officine}{wilaya} vous a demandé le {le} (heure d'Algérie) une mise en relation pour les échanges entre confrères.\r\n\r\n"
               + "Acceptez-la (avec votre code) si vous connaissez cette officine, sinon refusez-la.\r\n"
               + ou + "\r\n\r\n"
               + "Pour votre sécurité, ce message ne contient aucune donnée de patient.";
    }

    public static string ObjetMouvement(string nature) => nature == "reglement_declare" ? ObjetReglementDeclare : ObjetAConfirmer;

    /// <summary>Texte du courriel d'un mouvement : confrère, sens, montant, date (heure d'Algérie) ; chemin du portail pour confirmer.
    /// Aucun produit ni patient.</summary>
    public static string TexteMouvement(AvisMouvementLegere a, string? adressePortail)
    {
        var le = TimeZoneInfo.ConvertTime(a.Le, Alger).ToString("dddd d MMMM yyyy 'à' HH:mm", Fr);
        var montant = a.Montant.ToString("N2", Fr) + " DA";
        var ou = string.IsNullOrWhiteSpace(adressePortail)
            ? "Connectez-vous au portail Tracodex, fiche de votre officine, « Règlements »."
            : $"Connectez-vous au portail Tracodex ({adressePortail.TrimEnd('/')}), fiche de votre officine, « Règlements ».";
        return a.Nature switch
        {
            "reglement_declare" =>
                $"Un règlement a été déclaré depuis votre compte le {le} (heure d'Algérie) : {montant} {(a.Sens == "recu" ? "reçus de" : "versés à")} l'officine {a.Officine}.\r\n\r\n"
                + "Si ce n'est pas vous, changez votre mot de passe sur le portail Tracodex et prévenez l'éditeur.\r\n\r\n"
                + "Pour votre sécurité, ce message ne contient aucune donnée de patient.",
            "echange_annonce" =>
                $"L'officine {a.Officine} a enregistré le {le} (heure d'Algérie) un échange de produits avec votre officine, d'une valeur de {montant} "
                + $"({(a.Sens == "recu" ? "reçu par" : "donné par")} votre officine). Il n'entre dans votre solde qu'après votre confirmation.\r\n\r\n{ou}\r\n\r\n"
                + "Pour votre sécurité, ce message ne contient ni le nom des produits ni aucune donnée de patient.",
            _ =>
                $"L'officine {a.Officine} a enregistré le {le} (heure d'Algérie) un règlement de {montant} {(a.Sens == "recu" ? "reçu par" : "versé par")} votre officine. "
                + $"Il n'entre dans votre solde qu'après votre confirmation.\r\n\r\n{ou}\r\n\r\n"
                + "Pour votre sécurité, ce message ne contient aucune donnée de patient.",
        };
    }

    /// <summary>Texte du courriel de remise : n° DEM, confrère, date (heure d'Algérie), valeur. Aucun produit ni patient.</summary>
    public static string TexteRemise(AvisRemiseLegere a)
    {
        var le = TimeZoneInfo.ConvertTime(a.Le, Alger).ToString("dddd d MMMM yyyy 'à' HH:mm", Fr);
        return $"Une remise a été enregistrée depuis votre compte : demande {a.Demande ?? "hors demande"} de l'officine {a.Officine}, le {le} "
               + $"(heure d'Algérie), valeur {a.Valeur.ToString("N2", Fr)} DA.\r\n\r\n"
               + "Si ce n'est pas vous, changez votre mot de passe sur le portail Tracodex et prévenez l'éditeur.\r\n\r\n"
               + "Pour votre sécurité, ce message ne contient ni le nom des produits ni aucune donnée de patient.";
    }

    public static string Objet(string nature) => nature == "rappel" ? ObjetRappel : ObjetArrivee;

    /// <summary>Texte du courriel : officine qui demande, échéance (heure d'Algérie), chemin du portail. Aucun produit ni patient.</summary>
    public static string Texte(AvisLegere a, string? adressePortail)
    {
        var echeance = TimeZoneInfo.ConvertTime(a.Echeance, Alger).ToString("dddd d MMMM yyyy 'à' HH:mm", Fr);
        var tete = a.Nature == "rappel"
            ? $"La demande de produit de l'officine {a.Officine} est toujours sans réponse."
            : $"L'officine {a.Officine} vous demande un produit par Tracodex.";
        var ou = string.IsNullOrWhiteSpace(adressePortail)
            ? "Répondez sur le portail Tracodex : Mes officines, fiche de votre officine, lien « Demandes reçues »."
            : $"Répondez sur le portail Tracodex : {adressePortail.TrimEnd('/')}/mes-officines (fiche de votre officine, lien « Demandes reçues »).";
        return tete + "\r\n\r\n"
               + $"Échéance : {echeance} (heure d'Algérie). Sans réponse, la demande expire.\r\n"
               + ou + "\r\n\r\n"
               + "Pour votre sécurité, ce message ne contient ni le nom des produits ni aucune donnée de patient.";
    }
}

/// <summary>Service hébergé : un passage par minute, jamais bloquant.</summary>
public sealed class ServiceAvisDemandesLegere(AvisDemandesLegere avis) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await avis.PasserAsync(stoppingToken); }
            catch (Exception) when (!stoppingToken.IsCancellationRequested) { /* PasserAsync journalise déjà ; jamais bloquant */ }
            await Task.Delay(AvisDemandesLegere.Intervalle, stoppingToken);
        }
    }
}
