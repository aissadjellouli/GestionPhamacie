using System.Globalization;
using Npgsql;
using Pharma.Cloud.Api.Depart;

namespace Pharma.Cloud.Api.Nomenclature;

/// <summary>À envoyer ? (script central 133) : mois concerné (1er du mois) et adresses des comptes éditeur actifs.</summary>
public sealed record RappelNomenclatureAEnvoyer(bool AEnvoyer, DateOnly Mois, IReadOnlyList<string> Destinataires);

/// <summary>Lecture et suivi du rappel (petite interface : remplacée par un faux dépôt dans les tests).</summary>
public interface IDepotRappelNomenclature
{
    Task<RappelNomenclatureAEnvoyer> AEnvoyerAsync(CancellationToken ct);
    Task NoterAsync(bool envoye, CancellationToken ct);
}

/// <summary>Fonctions cloud_nomenclature_rappel_* du script central 133 (rôle de l'API du central).</summary>
public sealed class DepotRappelNomenclatureSql(NpgsqlDataSource db) : IDepotRappelNomenclature
{
    public async Task<RappelNomenclatureAEnvoyer> AEnvoyerAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT a_envoyer, mois, destinataires FROM cloud_nomenclature_rappel_a_envoyer()");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return new RappelNomenclatureAEnvoyer(false, default, []);
        return new RappelNomenclatureAEnvoyer(r.GetBoolean(0), DateOnly.FromDateTime(r.GetDateTime(1)), r.GetFieldValue<string[]>(2));
    }

    public async Task NoterAsync(bool envoye, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_nomenclature_rappel_noter($1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = envoye, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean });
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>
/// Script central 133 (décision du titulaire du 2026-12-13) : courriel de rappel à l'ÉDITEUR, une fois par mois, tant qu'aucun fichier de
/// nomenclature nationale n'a été déposé au central dans le mois (console --importer-nomenclature ; date de dépôt au fuseau d'Alger). Chaque heure
/// la base dit s'il faut envoyer (à partir de 8 h heure d'Alger, un seul courriel par mois, un nouvel essai par heure après un échec) et à qui
/// (comptes éditeur actifs avec une adresse). Compte SMTP du central (variables TRACODEX_CENTRAL_SMTP_*, comme l'alerte de publication) : sans lui,
/// rien n'est envoyé et le bandeau de l'accueil de l'éditeur reste le seul rappel. Le courriel ne contient que le mois, l'adresse du portail si elle
/// est réglée et la marche à suivre : aucune donnée d'officine. Jamais bloquant : une panne est journalisée (type seulement, jamais l'adresse).
/// </summary>
public sealed class RappelNomenclature(IDepotRappelNomenclature depot, Func<IEnvoiCourriel?> courriel, string? adressePortail, ILogger journal)
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromHours(1);
    public const string Objet = "Tracodex : nomenclature nationale du mois à déposer";

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private bool sansSmtpSignale;

    /// <summary>Un passage : vrai si le courriel est parti vers au moins un éditeur.</summary>
    public async Task<bool> PasserAsync(CancellationToken ct)
    {
        var envoi = courriel();
        if (envoi is null)
        {
            if (!sansSmtpSignale)
                journal.LogWarning("Nomenclature du mois : aucun compte SMTP du central (variables TRACODEX_CENTRAL_SMTP_*) : aucun courriel de rappel ; le bandeau de l'éditeur le signale");
            sansSmtpSignale = true;
            return false;
        }
        RappelNomenclatureAEnvoyer rappel;
        try { rappel = await depot.AEnvoyerAsync(ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Nomenclature du mois : lecture du rappel impossible ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
            return false;
        }
        if (!rappel.AEnvoyer || rappel.Destinataires.Count == 0) return false;
        var texte = Texte(rappel.Mois, adressePortail);
        var parti = false;
        foreach (var adresse in rappel.Destinataires)
        {
            try
            {
                await envoi.EnvoyerAsync(adresse, Objet, texte, NatureCourriel.Alerte, ct);
                parti = true;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                journal.LogWarning("Nomenclature du mois : courriel NON envoyé à un éditeur ({Type}), nouvel essai dans 1 heure", e.GetType().Name);
            }
        }
        try
        {
            await depot.NoterAsync(parti, ct);
            if (parti) journal.LogInformation("Nomenclature du mois : courriel de rappel envoyé à l'éditeur ({Mois})", Mois(rappel.Mois));
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            journal.LogWarning("Nomenclature du mois : envoi non noté ({Type} {Code})", e.GetType().Name, (e as PostgresException)?.SqlState);
        }
        return parti;
    }

    /// <summary>« décembre 2026 ».</summary>
    public static string Mois(DateOnly mois) => mois.ToString("MMMM yyyy", Fr);

    /// <summary>Texte du courriel : mois, marche à suivre (console du central), chemin du portail ; aucune donnée d'officine.</summary>
    public static string Texte(DateOnly mois, string? adressePortail) =>
        $"Bonjour,\n\nLa nomenclature nationale de {Mois(mois)} n'est pas encore déposée au serveur central.\n\n" +
        "Pour la déposer : sur le serveur central, lancez la console avec --importer-nomenclature <fichier.xlsx> --libelle \"Nomenclature " +
        $"{Mois(mois)}\" --auteur <votre nom>, puis publiez-la aux officines avec --publier-nomenclature <n°>.\n\n" +
        "Un seul rappel est envoyé par mois ; le bandeau de l'écran « Officines » reste affiché jusqu'au dépôt." +
        (string.IsNullOrWhiteSpace(adressePortail) ? "" : $"\n\nPortail : {adressePortail.Trim().TrimEnd('/')}/officines") +
        "\n\nTracodex";
}

/// <summary>Service d'arrière-plan : un passage au démarrage (après une minute) puis toutes les heures ; jamais bloquant.</summary>
public sealed class ServiceRappelNomenclature(RappelNomenclature rappel) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await rappel.PasserAsync(stoppingToken); }
            catch (Exception) when (!stoppingToken.IsCancellationRequested) { /* PasserAsync journalise déjà ; jamais bloquant */ }
            await Task.Delay(RappelNomenclature.Intervalle, stoppingToken);
        }
    }
}
