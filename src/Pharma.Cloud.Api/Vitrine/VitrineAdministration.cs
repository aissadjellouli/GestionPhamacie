using System.Globalization;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Commandes d'administration de Tracodex Qarib au serveur central (lot C2), connexion du propriétaire de la base :
///   --vitrine-cle generer            crée la paire ECDSA P-256 (clé privée chiffrée dans le dossier des clés, jamais remplacée), enregistre la
///                                    clé publique « principale » en base et l'affiche (à recopier dans Vitrine:ClesPubliques de la vitrine) ;
///   --vitrine-cle enregistrer        enregistre en base la clé publique du fichier existant (reprise après un échec de la base) ;
///   --vitrine-cle secours &lt;spki&gt;     enregistre la clé publique de SECOURS (générée hors ligne, base64 SubjectPublicKeyInfo) ;
///   --vitrine-cle basculer &lt;fichier&gt; --confirmer &lt;id&gt;
///                                    la clé de SECOURS (fichier PEM de sa clé privée, générée hors du serveur) devient la clé de signature à la
///                                    place de la principale perdue ou compromise (fichier rechiffré par le mot de passe du central, ancien
///                                    fichier archivé, jamais sans --confirmer ; voir BasculeCleVitrine) ;
///   --vitrine-cle retirer &lt;id&gt;       retire une clé publique (jamais réutilisable) ;
///   --vitrine-cle afficher           affiche l'identifiant et la clé publique du fichier ;
///   --vitrine-cle certificat [--noms a,b] [--sortie fichier.pfx]
///                                    crée le certificat client du central (auto-signé, 3 ans, usage client seulement) et affiche son
///                                    empreinte SHA-256 à épingler dans Vitrine:Ingestion:EmpreintesClients de la vitrine ;
///   --vitrine-etat                   état de la publication : interrupteur, clés, dernier envoi appliqué, dernier essai, officines par motif ;
///   --vitrine-envoyer                calcule, signe et envoie un instantané neuf maintenant (un essai, noté au journal), puis affiche le résultat.
/// Options communes : --dossier (dossier du serveur central, sinon TRACODEX_CENTRAL_DOSSIER), --dossier-cles (sinon Vitrine:Publication:DossierCles
/// ou « cles-vitrine » sous le dossier du serveur central). Le mot de passe vient de TRACODEX_CENTRAL_MOT_DE_PASSE. La publication
/// automatique lit les mêmes réglages « Vitrine:Publication » (appsettings.json et variables « Vitrine__Publication__… »).
/// </summary>
public static class VitrineAdministration
{
    public static readonly string[] Commandes = ["--vitrine-cle", "--vitrine-etat", "--vitrine-envoyer"];

    public static bool Concerne(string commande) => Commandes.Contains(commande);

    public static IConfiguration LireConfiguration() =>
        new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.json", optional: true).AddEnvironmentVariables().Build();

    public static OptionsPublicationVitrine LireOptions(IConfiguration configuration) =>
        configuration.GetSection(OptionsPublicationVitrine.Section).Get<OptionsPublicationVitrine>() ?? new OptionsPublicationVitrine();

    public static async Task<int> ExecuterAsync(NpgsqlDataSource db, string[] args, string dossierCentral, Func<string> motDePasse, IConfiguration configuration,
        TextWriter sortie, CancellationToken ct = default)
    {
        var options = LireOptions(configuration);
        var dossierCles = CleSignatureVitrine.Dossier(Option(args, "--dossier-cles") ?? options.DossierCles, dossierCentral);
        switch (args[0])
        {
            case "--vitrine-cle":
                return await CleAsync(db, args, dossierCles, dossierCentral, motDePasse, sortie, ct);
            case "--vitrine-etat":
                return await EtatAsync(db, options, dossierCles, motDePasse, sortie, ct);
            case "--vitrine-envoyer":
                return await EnvoyerAsync(db, options, dossierCles, motDePasse, sortie, ct);
            default:
                throw new ArgumentException("Commande inconnue : " + args[0]);
        }
    }

    private static async Task<int> CleAsync(NpgsqlDataSource db, string[] args, string dossierCles, string dossierCentral, Func<string> motDePasse, TextWriter sortie, CancellationToken ct)
    {
        var action = args.Length > 1 ? args[1] : throw new ArgumentException("Attendu : --vitrine-cle generer|enregistrer|secours <clé>|basculer <fichier>|retirer <id>|afficher|certificat.");
        switch (action)
        {
            case "generer":
                {
                    using var cle = CleSignatureVitrine.Generer(dossierCles, motDePasse());
                    sortie.WriteLine($"Clé de signature créée : {CleSignatureVitrine.Chemin(dossierCles)} (chiffrée par le mot de passe du serveur central ; à sauvegarder hors ligne).");
                    await EnregistrerAsync(db, cle, sortie, ct);
                    return 0;
                }
            case "enregistrer":
                {
                    using var cle = CleSignatureVitrine.Charger(dossierCles, motDePasse())
                                    ?? throw new InvalidOperationException($"Aucune clé de signature dans {dossierCles} : --vitrine-cle generer.");
                    await EnregistrerAsync(db, cle, sortie, ct);
                    return 0;
                }
            case "afficher":
                {
                    using var cle = CleSignatureVitrine.Charger(dossierCles, motDePasse())
                                    ?? throw new InvalidOperationException($"Aucune clé de signature dans {dossierCles} : --vitrine-cle generer.");
                    sortie.WriteLine($"Identifiant : {cle.Id}");
                    sortie.WriteLine($"Clé publique (SubjectPublicKeyInfo, base64) : {cle.PubliqueBase64}");
                    return 0;
                }
            case "basculer":
                {
                    var fichier = args.Length > 2 && !args[2].StartsWith("--", StringComparison.Ordinal) ? args[2]
                        : throw new ArgumentException("Attendu : --vitrine-cle basculer <fichier de la clé privée de secours (PEM)> [--confirmer <identifiant de la clé principale à remplacer>].");
                    return await BasculeCleVitrine.ExecuterAsync(db, dossierCles, fichier, Option(args, "--confirmer"), motDePasse(),
                        Environment.GetEnvironmentVariable(BasculeCleVitrine.VariableMotDePasseSecours), sortie, TimeProvider.System, ct);
                }
            case "secours":
                {
                    var spki = args.Length > 2 ? args[2] : throw new ArgumentException("Attendu : --vitrine-cle secours <clé publique SubjectPublicKeyInfo en base64>.");
                    // Même contrôle que la vitrine : ECDSA P-256 seulement
                    var verifiee = Pharma.Shared.Vitrine.ClePubliqueVitrine.Depuis(spki, "secours");
                    await using var cmd = db.CreateCommand("SELECT cloud_vitrine_cle_enregistrer($1, 'secours')");
                    cmd.Parameters.AddWithValue(spki.Trim());
                    var id = (string)(await cmd.ExecuteScalarAsync(ct))!;
                    sortie.WriteLine($"Clé de secours enregistrée : {id} (contrôle : {verifiee.Id}). À recopier dans Vitrine:ClesPubliques de la vitrine avec le rôle « secours ».");
                    return 0;
                }
            case "retirer":
                {
                    var id = args.Length > 2 ? args[2] : throw new ArgumentException("Attendu : --vitrine-cle retirer <identifiant de la clé>.");
                    await using var cmd = db.CreateCommand("SELECT cloud_vitrine_cle_retirer($1)");
                    cmd.Parameters.AddWithValue(id);
                    sortie.WriteLine((bool)(await cmd.ExecuteScalarAsync(ct))! ? $"Clé {id} retirée (elle ne se réutilise pas)." : $"Clé {id} : introuvable ou déjà retirée.");
                    return 0;
                }
            case "certificat":
                {
                    var noms = (Option(args, "--noms") ?? "central-tracodex").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var chemin = Option(args, "--sortie") ?? Path.Combine(dossierCentral, "vitrine-client.pfx");
                    var empreinte = CertificatClientVitrine.Creer(chemin, motDePasse(), noms[0], TimeProvider.System.GetUtcNow());
                    sortie.WriteLine($"Certificat client créé : {chemin} (3 ans, protégé par le mot de passe du serveur central).");
                    sortie.WriteLine($"Empreinte SHA-256 à épingler dans Vitrine:Ingestion:EmpreintesClients de la vitrine : {empreinte}");
                    sortie.WriteLine($"Réglages du central : Vitrine:Publication:CertificatClient = {chemin} ; variable d'environnement {OptionsPublicationVitrine.VariableMotDePasseParDefaut} = mot de passe du PFX.");
                    return 0;
                }
            default:
                throw new ArgumentException("Action inconnue : " + action + ". Attendu : generer, enregistrer, secours, basculer, retirer, afficher ou certificat.");
        }
    }

    private static async Task EnregistrerAsync(NpgsqlDataSource db, CleSignatureVitrine cle, TextWriter sortie, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_vitrine_cle_enregistrer($1, 'principale')");
        cmd.Parameters.AddWithValue(cle.PubliqueBase64);
        var id = (string)(await cmd.ExecuteScalarAsync(ct))!;
        if (id != cle.Id) throw new InvalidOperationException($"Identifiant de clé incohérent (base : {id}, fichier : {cle.Id}).");
        sortie.WriteLine($"Clé publique enregistrée en base (principale) : {id}");
        sortie.WriteLine($"À recopier dans Vitrine:ClesPubliques de la vitrine : {{ \"Cle\": \"{cle.PubliqueBase64}\", \"Role\": \"principale\" }}");
    }

    private static async Task<int> EtatAsync(NpgsqlDataSource db, OptionsPublicationVitrine options, string dossierCles, Func<string> motDePasse, TextWriter sortie, CancellationToken ct)
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        sortie.WriteLine("Tracodex Qarib : état de la publication");
        await using (var cmd = db.CreateCommand("SELECT active, conditions_levees, charte_version_exigee, gardes_validite_heures, officine_silence_jours FROM vitrine_reglage WHERE id = 1"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (await r.ReadAsync(ct))
                sortie.WriteLine($"  Interrupteur de l'éditeur : {(r.GetBoolean(0) ? "OUVERT" : "COUPÉ")} ; conditions levées : {(r.GetBoolean(1) ? "oui" : "non")} ; charte exigée : version {r.GetInt32(2)} ; gardes valables {r.GetInt32(3)} h ; silence {r.GetInt32(4)} j");
            else sortie.WriteLine("  Réglage absent : script 080 non passé ?");
        }
        await using (var cmd = db.CreateCommand("SELECT cle_id, role, ajoutee_le, retiree_le FROM vitrine_cle_publique ORDER BY ajoutee_le"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            var n = 0;
            while (await r.ReadAsync(ct))
            {
                n++;
                sortie.WriteLine($"  Clé publique {r.GetString(1)} : {r.GetString(0)} depuis le {r.GetFieldValue<DateTimeOffset>(2).ToString("dd/MM/yyyy HH:mm", fr)}{(r.IsDBNull(3) ? "" : " (RETIRÉE)")}");
            }
            if (n == 0) sortie.WriteLine("  Aucune clé publique enregistrée : --vitrine-cle generer.");
        }
        try
        {
            using var cle = CleSignatureVitrine.Charger(dossierCles, motDePasse());
            sortie.WriteLine(cle is null ? $"  Clé privée : absente de {dossierCles}" : $"  Clé privée : présente, identifiant {cle.Id}");
        }
        catch (Exception e) when (e is InvalidOperationException or System.Security.Cryptography.CryptographicException or IOException)
        {
            sortie.WriteLine($"  Clé privée : illisible ({e.GetType().Name})");
        }
        sortie.WriteLine(options.Active
            ? $"  Publication automatique : ACTIVE vers {new Uri(options.Adresse!).Authority} (cycle {options.CycleMinutes} min, battement {options.BattementMinutes} min)"
            : $"  Publication automatique : INACTIVE ({OptionsPublicationVitrine.Section}:Adresse non renseignée dans ce contexte)");
        var depot = new DepotVitrineSql(db);
        var dernier = await depot.DernierAppliqueAsync(ct);
        sortie.WriteLine(dernier is null
            ? "  Dernier envoi reçu par la vitrine : aucun"
            : $"  Dernier envoi reçu par la vitrine : n° {dernier.Numero}, état {dernier.Etat}, le {dernier.AppliqueLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm", fr)}");
        await using (var cmd = db.CreateCommand("""
            SELECT e.numero, s.resultat, s.code_http, s.le, e.nb_officines, e.nb_gardes
            FROM vitrine_envoi_essai s JOIN vitrine_envoi e ON e.numero = s.numero ORDER BY s.id DESC LIMIT 1
            """))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            sortie.WriteLine(await r.ReadAsync(ct)
                ? $"  Dernier essai : n° {r.GetInt64(0)}, {r.GetString(1)}{(r.IsDBNull(2) ? "" : $" (HTTP {r.GetInt32(2)})")}, le {r.GetFieldValue<DateTimeOffset>(3).ToLocalTime().ToString("dd/MM/yyyy HH:mm", fr)}, {r.GetInt32(4)} officine(s), {r.GetInt32(5)} garde(s)"
                : "  Dernier essai : aucun");
        }
        await using (var cmd = db.CreateCommand("SELECT motif, count(*) FROM cloud_vitrine_evaluer_toutes() GROUP BY motif ORDER BY 2 DESC, 1"))
        {
            cmd.CommandTimeout = 300;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var lignes = new List<string>();
            while (await r.ReadAsync(ct)) lignes.Add($"{r.GetString(0)} : {r.GetInt64(1)}");
            sortie.WriteLine("  Officines par motif : " + (lignes.Count == 0 ? "aucune" : string.Join(" ; ", lignes)));
        }
        return 0;
    }

    private static async Task<int> EnvoyerAsync(NpgsqlDataSource db, OptionsPublicationVitrine options, string dossierCles, Func<string> motDePasse, TextWriter sortie, CancellationToken ct)
    {
        options.Verifier();
        if (!options.Active) throw new InvalidOperationException($"{OptionsPublicationVitrine.Section}:Adresse non renseignée : rien à envoyer.");
        using var cle = CleSignatureVitrine.Charger(dossierCles, motDePasse())
                        ?? throw new InvalidOperationException($"Aucune clé de signature dans {dossierCles} : --vitrine-cle generer.");
        var mdpCertificat = Pharma.Shared.NomsProduit.Variable(options.VariableMotDePasseCertificat);
        using var client = ClientVitrine.Creer(options, mdpCertificat);
        var moteur = new MoteurPublicationVitrine(new DepotVitrineSql(db), client, () => cle, options, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var (signe, reponse) = await moteur.EnvoyerMaintenantAsync(ct);
        sortie.WriteLine($"Instantané n° {signe.Numero} ({signe.Etat}, {signe.NbOfficines} officine(s), {signe.NbGardes} garde(s), {signe.Octets.Length} octets, clé {signe.CleId}) : " +
                         $"{reponse.Resultat}{(reponse.CodeHttp is { } c ? $" (HTTP {c}{(reponse.Code is { } k ? $", {k}" : "")})" : reponse.Code is { } k2 ? $" ({k2})" : "")} en {reponse.DureeMs} ms.");
        return reponse.Succes ? 0 : 1;
    }

    private static string? Option(string[] args, string nom)
    {
        var i = Array.IndexOf(args, nom);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
