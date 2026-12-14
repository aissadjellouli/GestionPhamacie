using Npgsql;
using Pharma.Cloud.Api.Reglages;
using Pharma.Cloud.Api.Schema;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared;

namespace Pharma.Cloud.Api;

/// <summary>
/// Commandes d'administration du serveur central (le serveur ne démarre pas). Secrets jamais en argument ni dans appsettings :
///   TRACODEX_CENTRAL_DOSSIER          dossier HORS dépôt de l'autorité, du certificat HTTPS et de la clé des jetons (ou --dossier) ;
///                                 clés du mot de passe SMTP dans son sous-dossier cles-protection, ou --dossier-cles &lt;chemin&gt;
///                                 (--envoi-codes, --depart-officine, --creer-comptes ; le même dossier que Ecrans:DossierCles)
///   TRACODEX_CENTRAL_MOT_DE_PASSE     mot de passe des clés de ce dossier (16 caractères au moins)
///   TRACODEX_CENTRAL_ADMIN_CONNEXION  connexion PostgreSQL du propriétaire de la base centrale (officines, codes, révocations)
/// </summary>
public static class ConsoleAdministration
{
    public static readonly string[] Commandes =
        ["--initialiser-autorite", "--certificat-serveur", "--creer-officine", "--code-activation", "--revoquer", "--revoquer-serveur", "--lister", "--partitions", "--generer-miroir",
         "--reglages", "--regler-famille", "--effacer-famille", "--conservation", "--purge-lots", "--purger-lots",
         "--reglages-mutualises", "--publier-reglage", "--mode-reglage", "--modele-depuis-officine", "--liberer-reglages", "--retablir-reglages", "--journal-reglages",
         "--verifier-integrite", "--anomalies-integrite", "--restaurations-integrite", "--conservation-depart", "--depart-officine", "--effacer-officine", "--envoi-codes", Reglages.ReglageEditeurAdministration.Commande,
         .. Ordres.OrdresAdministration.Commandes, .. Comptes.ComptesDistantsAdministration.Commandes, .. Conservation.ConservationAdministration.Commandes, .. Vitrine.VitrineAdministration.Commandes, .. Patients.PatientAdministration.Commandes, .. Patients.DemandeAdministration.Commandes];

    public static bool Concerne(string[] args) => args.Length > 0 && Commandes.Contains(args[0]);

    public static async Task<int> ExecuterAsync(string[] args)
    {
        try
        {
            if (Ordres.OrdresAdministration.Concerne(args[0]))
            {
                // Lots S5.1 et S5.5 : ordres envoyés aux officines (script central 013)
                await using var db = Admin();
                return await Ordres.OrdresAdministration.ExecuterAsync(db, args, Console.Out);
            }
            if (Comptes.ComptesDistantsAdministration.Concerne(args[0]))
            {
                // Lot S7.1 : comptes distants des écrans du central (script central 030)
                await using var db = Admin();
                return await Comptes.ComptesDistantsAdministration.ExecuterAsync(db, args, Console.Out);
            }
            if (Conservation.ConservationAdministration.Concerne(args[0]))
            {
                // Conservation au central (scripts centraux 070 et 071 : journaux chaînés, tables miroir) : verrous, simulation, purge à la main
                using var arret = AnnulationConsole();
                await using var db = Admin();
                return await Conservation.ConservationAdministration.ExecuterAsync(db, args, Console.Out, arret.Token);
            }
            if (Vitrine.VitrineAdministration.Concerne(args[0]))
            {
                // Tracodex Qarib (lot C2, script central 080) : clés de signature, état de la publication, envoi immédiat à la vitrine
                using var arret = AnnulationConsole();
                await using var db = Admin();
                return await Vitrine.VitrineAdministration.ExecuterAsync(db, args, Dossier(args), MotDePasse, Vitrine.VitrineAdministration.LireConfiguration(), Console.Out, arret.Token);
            }
            if (Patients.PatientAdministration.Concerne(args[0]))
            {
                // Tracodex Qarib « ordonnance et réservation » (lot C5) : clé de signature et certificat client du relais vers le service patient (aucune base)
                return Patients.PatientAdministration.Executer(args, Dossier(args), MotDePasse, Patients.PatientAdministration.LireConfiguration(), Console.Out);
            }
            if (Patients.DemandeAdministration.Concerne(args[0]))
            {
                // Version légère, sous-lot 1f (script central 113) : clé de l'éditeur pour la photo de l'agrément des premières demandes
                await using var db = Admin();
                var cles = Depart.CleDemandeEditeur.Depuis(Depart.ReglageSmtpBase.DossierCles(Option(args, Depart.ReglageSmtpBase.OptionDossierCles),
                    Option(args, "--dossier") ?? Pharma.Shared.NomsProduit.Variable("TRACODEX_CENTRAL_DOSSIER")));
                return await Patients.DemandeAdministration.ExecuterAsync(db, args, cles, Console.Out);
            }
            if (ArgumentsReglages.Concerne(args[0]))
                // Réglages mutualisés (lot M6) : fonctions d'administration du script central 010, connexion du propriétaire
                return await AdministrationReglages.PourConsole(Admin).ExecuterAsync(args);
            switch (args[0])
            {
                case "--generer-miroir":
                    var racine = args.Length > 1 ? args[1] : Directory.GetCurrentDirectory();
                    File.WriteAllText(GenerateurMiroir.CheminScript(racine), GenerateurMiroir.Generer(racine));
                    Console.WriteLine($"Écrit : {GenerateurMiroir.CheminScript(racine)}");
                    return 0;
                case "--initialiser-autorite":
                    {
                        var ac = AutoriteCertification.Creer(Dossier(args), MotDePasse(), DateTimeOffset.UtcNow);
                        Console.WriteLine($"Autorité créée. Empreinte SHA-256 : {ac.EmpreinteRacine}");
                        return 0;
                    }
                case "--certificat-serveur":
                    {
                        var noms = (Option(args, "--noms") ?? "localhost,127.0.0.1").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        var ac = AutoriteCertification.Charger(Dossier(args), MotDePasse());
                        ac.CreerCertificatServeur(Dossier(args), MotDePasse(), noms, DateTimeOffset.UtcNow);
                        Console.WriteLine($"Certificat HTTPS créé pour {string.Join(", ", noms)} ({AutoriteCertification.FichierServeur}).");
                        return 0;
                    }
                case "--creer-officine":
                    {
                        var libelle = args.Length > 1 ? args[1] : throw new ArgumentException("Libellé de l'officine attendu.");
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("INSERT INTO officine (libelle) VALUES ($1) RETURNING id");
                        cmd.Parameters.AddWithValue(libelle);
                        var id = (Guid)(await cmd.ExecuteScalarAsync())!;
                        Console.WriteLine($"Officine créée : {id} (provisoire : remplacé à la première activation par le code de l'officine installée)");
                        await NouveauCodeAsync(db, id, Option(args, "--serveur") ?? "principal", Dossier(args));
                        return 0;
                    }
                case "--code-activation":
                    {
                        var id = args.Length > 1 && Guid.TryParse(args[1], out var g) ? g : throw new ArgumentException("Code de l'officine attendu.");
                        await using var db = Admin();
                        await NouveauCodeAsync(db, id, Option(args, "--serveur") ?? "principal", Dossier(args));
                        return 0;
                    }
                case "--revoquer":
                    {
                        var empreinte = args.Length > 1 ? args[1].ToLowerInvariant() : throw new ArgumentException("Empreinte du certificat attendue.");
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("""
                        WITH r AS (UPDATE certificat SET revoque_le = now(), motif_revocation = $2 WHERE empreinte = $1 AND revoque_le IS NULL
                                   RETURNING officine_id, empreinte)
                        INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
                        SELECT officine_id, empreinte, 'revocation', $2 FROM r RETURNING 1
                        """);
                        cmd.Parameters.AddWithValue(empreinte);
                        cmd.Parameters.AddWithValue(Option(args, "--motif") ?? "révocation par l'administrateur");
                        Console.WriteLine(await cmd.ExecuteScalarAsync() is null ? "Certificat inconnu ou déjà révoqué." : "Certificat révoqué (effet au prochain appel).");
                        return 0;
                    }
                case "--revoquer-serveur":
                    {
                        var off = args.Length > 2 && Guid.TryParse(args[1], out var o) ? o : throw new ArgumentException("Attendu : --revoquer-serveur <code officine> <serveur>.");
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("SELECT cloud_revoquer_serveur($1, $2, $3)");
                        cmd.Parameters.AddWithValue(off);
                        cmd.Parameters.AddWithValue(args[2]);
                        cmd.Parameters.AddWithValue(Option(args, "--motif") ?? "révocation par l'administrateur");
                        Console.WriteLine($"Certificats révoqués : {await cmd.ExecuteScalarAsync()} (effet au prochain appel).");
                        return 0;
                    }
                case "--lister":
                    {
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("""
                        SELECT o.id, o.libelle, c.serveur, left(c.empreinte, 16), c.echeance, c.revoque_le IS NOT NULL
                        FROM officine o LEFT JOIN certificat c ON c.officine_id = o.id ORDER BY o.cree_le, c.emis_le
                        """);
                        await using var r = await cmd.ExecuteReaderAsync();
                        while (await r.ReadAsync())
                            Console.WriteLine(r.IsDBNull(2) ? $"{r.GetGuid(0)}  {r.GetString(1)}  (aucun certificat)"
                                : $"{r.GetGuid(0)}  {r.GetString(1)}  {r.GetString(2)}  {r.GetString(3)}…  échéance {r.GetDateTime(4):yyyy-MM-dd}{(r.GetBoolean(5) ? "  RÉVOQUÉ" : "")}");
                        return 0;
                    }
                case "--verifier-integrite":
                    {
                        // Lot S4 : tâche planifiée toutes les 15 min ; --complete chaque semaine (depuis le rang 1)
                        await using var db = Admin();
                        return await Integrite.VerificationIntegriteCentrale.VerifierAsync(db, args.Contains("--complete"), OfficineOption(args), Console.Out);
                    }
                case "--anomalies-integrite":
                    {
                        await using var db = Admin();
                        var nombre = Option(args, "--nombre") is { } n
                            ? int.TryParse(n, out var v) ? v : throw new ArgumentException("Nombre entier attendu après --nombre.")
                            : Integrite.VerificationIntegriteCentrale.NombreParDefaut;
                        return await Integrite.VerificationIntegriteCentrale.AnomaliesAsync(db, OfficineOption(args), nombre, Console.Out);
                    }
                case "--restaurations-integrite":
                    {
                        // Lot S6.5.3 (S6.5-D8) : restaurations constatées par la vérification par branches (script 023)
                        await using var db = Admin();
                        return await Integrite.VerificationIntegriteCentrale.RestaurationsAsync(db, OfficineOption(args), Console.Out);
                    }
                case "--partitions":
                    {
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("SELECT cloud_creer_partitions(1, 3)");
                        Console.WriteLine($"Partitions mensuelles créées : {await cmd.ExecuteScalarAsync()}");
                        return 0;
                    }
                case "--reglages":
                    {
                        await using var db = Admin();
                        await AfficherReglagesAsync(db);
                        return 0;
                    }
                case "--regler-famille":
                    {
                        // --regler-famille <famille> oui|non|global [--officine <code>]
                        var famille = args.Length > 2 ? args[1] : throw new ArgumentException("Attendu : --regler-famille <famille> oui|non|global [--officine <code>].");
                        bool? envoyee = args[2] switch
                        {
                            "oui" => true,
                            "non" => false,
                            "global" => null,
                            _ => throw new ArgumentException("Valeur attendue : oui, non ou global (retour à la valeur globale, avec --officine).")
                        };
                        var officine = OfficineOption(args);
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("SELECT cloud_regler_famille($1, $2, $3)");
                        cmd.Parameters.AddWithValue(famille);
                        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)envoyee ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean });
                        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid });
                        await cmd.ExecuteNonQueryAsync();
                        Console.WriteLine($"Famille « {famille} » : {(envoyee is null ? "valeur globale" : envoyee.Value ? "envoyée" : "non envoyée")}"
                            + $"{(officine is null ? " (toutes les officines sans surcharge)" : $" (officine {officine})")} ; pris en compte au prochain passage d'envoi de l'officine.");
                        if (envoyee == false)
                            Console.WriteLine($"Ce qui a déjà été reçu reste gardé : pour l'effacer, --effacer-famille {famille}{(officine is null ? "" : $" --officine {officine}")} (simulation, puis --confirmer {famille}).");
                        return 0;
                    }
                case "--effacer-famille":
                    {
                        // SUPPRESSION de données : simulation sans --confirmer <famille> (le nom de la famille répété)
                        var famille = args.Length > 1 ? args[1] : throw new ArgumentException("Attendu : --effacer-famille <famille> [--officine <code>] [--confirmer <famille>].");
                        var officine = OfficineOption(args);
                        var confirmee = Option(args, "--confirmer") is { } c && c == famille;
                        if (Option(args, "--confirmer") is not null && !confirmee) throw new ArgumentException("Confirmation refusée : --confirmer doit répéter le nom de la famille.");
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("SELECT officine_id, nom_table, colonne, lignes, lots FROM cloud_effacer_famille($1, $2, $3)");
                        cmd.Parameters.AddWithValue(famille);
                        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid });
                        cmd.Parameters.AddWithValue(confirmee);
                        await using var r = await cmd.ExecuteReaderAsync();
                        var vu = false;
                        while (await r.ReadAsync())
                        {
                            vu = true;
                            Console.WriteLine(r.IsDBNull(1)
                                ? $"{r.GetGuid(0)}  lots bruts contenant la famille : {r.GetInt64(4)}"
                                : $"{r.GetGuid(0)}  {r.GetString(1)}.{r.GetString(2)} : {r.GetInt64(3)} valeur(s)");
                        }
                        if (!vu) Console.WriteLine("Aucune officine où cette famille est décochée.");
                        Console.WriteLine(confirmee ? "Effacement fait et journalisé (famille_effacee)."
                            : $"SIMULATION : rien n'a été effacé. Pour effacer (définitif) : ajoutez --confirmer {famille}.");
                        return 0;
                    }
                case "--conservation":
                    {
                        // --conservation <ans>|global [--officine <code>] : 6 ans minimum, pas de maximum (10 ans par défaut depuis le script central 135)
                        var valeur = args.Length > 1 ? args[1] : throw new ArgumentException("Attendu : --conservation <ans>|global [--officine <code>].");
                        int? ans = valeur == "global" ? null : int.TryParse(valeur, out var a) ? a : throw new ArgumentException("Nombre d'années attendu (6 minimum).");
                        var officine = OfficineOption(args);
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("SELECT cloud_regler_conservation($1, $2)");
                        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)ans ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer });
                        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid });
                        await cmd.ExecuteNonQueryAsync();
                        Console.WriteLine($"Conservation des lots bruts : {(ans is null ? "valeur globale" : $"{ans} ans")}{(officine is null ? " (globale)" : $" (officine {officine})")}.");
                        return 0;
                    }
                case Reglages.ReglageEditeurAdministration.Commande:
                    {
                        // Script central 135 : langue du ticket et droit de timbre des officines (réglage de l'éditeur, descendant)
                        await using var db = Admin();
                        return await Reglages.ReglageEditeurAdministration.ExecuterAsync(db, args, OfficineOption(args));
                    }
                case "--conservation-depart":
                    {
                        // Lot S6.3 : --conservation-depart <ans>|global [--officine <code>] : 6 ans minimum, pas de maximum (10 ans par défaut depuis le script central 135)
                        var valeur = args.Length > 1 ? args[1] : throw new ArgumentException("Attendu : --conservation-depart <ans>|global [--officine <code>].");
                        int? ans = valeur == "global" ? null : int.TryParse(valeur, out var a) ? a : throw new ArgumentException("Nombre d'années attendu (6 minimum).");
                        var officine = OfficineOption(args);
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("SELECT cloud_regler_conservation_depart($1, $2)");
                        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)ans ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer });
                        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid });
                        await cmd.ExecuteNonQueryAsync();
                        Console.WriteLine($"Conservation après départ : {(ans is null ? "valeur globale" : $"{ans} ans")}{(officine is null ? " (globale)" : $" (officine {officine})")}.");
                        return 0;
                    }
                case "--depart-officine":
                    {
                        // Lot S6.3 : --depart-officine <code> --sortie <fichier.zip> --operateur <nom> [--email <adresse du titulaire>]
                        var officine = args.Length > 1 && Guid.TryParse(args[1], out var g) ? g
                            : throw new ArgumentException("Attendu : --depart-officine <code officine> --sortie <fichier.zip> --operateur <nom> [--email <adresse>].");
                        var operateur = Option(args, "--operateur") ?? throw new ArgumentException("Opérateur attendu : --operateur <nom>.");
                        var chemin = Depart.DepartOfficine.VerifierChemin(Option(args, "--sortie"));
                        // 2026-11-20 : mot de passe envoyé par e-mail au titulaire si --email ; adresse contrôlée AVANT tout départ ou export
                        var email = args.Contains("--email")
                            ? Depart.AdresseCourriel.Valider(Option(args, "--email") ?? throw new ArgumentException("Adresse attendue après --email."))
                            : null;
                        Depart.IEnvoiCourriel? envoiCourriel = null;
                        string? reglagesManquants = null;
                        if (email is not null)
                        {
                            var (smtp, manque) = Depart.ReglagesSmtpCentral.Lire(Environment.GetEnvironmentVariable);
                            if (smtp is null)
                            {
                                // Lot S7.6 : variables absentes → compte SMTP du réglage « Envoi des codes » (écrans du central), s'il est complet
                                await using var dbReglage = Admin();
                                var (smtpBase, manqueBase) = await Depart.ReglageSmtpBase.LireAsync(dbReglage,
                                    Option(args, "--dossier") ?? Pharma.Shared.NomsProduit.Variable("TRACODEX_CENTRAL_DOSSIER"), CancellationToken.None,
                                    Option(args, Depart.ReglageSmtpBase.OptionDossierCles));
                                if (smtpBase is not null)
                                {
                                    smtp = smtpBase;
                                    Console.WriteLine("Mot de passe de l'archive envoyé par le compte SMTP du réglage « Envoi des codes » (écrans du central).");
                                }
                                else manque = $"{manque} ; {manqueBase}";
                            }
                            if (smtp is not null) envoiCourriel = new Depart.EnvoiCourrielSmtp(smtp);
                            else
                            {
                                reglagesManquants = manque;
                                Console.WriteLine($"Attention : {manque} ; le mot de passe ne sera pas envoyé par e-mail, seulement affiché.");
                            }
                        }
                        using var arret = AnnulationConsole();
                        await using var db = Admin();
                        var depart = await Depart.DepartOfficine.PartirAsync(db, officine, operateur, arret.Token);
                        Console.WriteLine(depart.DejaPartie
                            ? $"Départ déjà enregistré le {depart.ResilieeLe:yyyy-MM-dd} (date gardée) ; certificats révoqués maintenant : {depart.CertificatsRevoques}."
                            : $"Départ enregistré le {depart.ResilieeLe:yyyy-MM-dd} : {depart.CertificatsRevoques} certificat(s) révoqué(s), synchronisation refusée dès le prochain appel.");
                        var libelle = await Depart.DepartOfficine.LibelleAsync(db, officine, arret.Token);
                        var (export, envoi) = await Depart.DepartOfficine.ExporterPuisEnvoyerAsync(
                            t => Depart.DepartOfficine.ExporterAsync(db, officine, chemin, t), email, envoiCourriel, reglagesManquants, libelle, arret.Token);
                        await Depart.DepartOfficine.NoterExportAsync(db, officine, operateur, export, envoi, arret.Token);
                        Depart.DepartOfficine.EcrireCompteRendu(Console.Out, export, envoi);   // mot de passe de l'archive affiché ici une seule fois
                        Console.WriteLine("Effacement : jamais automatique ; --effacer-officine après la durée de conservation après départ (--reglages).");
                        return 0;
                    }
                case "--envoi-codes":
                    {
                        // 2026-11-21 : compte e-mail des codes de second facteur réglé sur le serveur (amorçage sans variable ni fichier)
                        // --envoi-codes --serveur <smtp> --port <587|465> --tls <starttls|ssl> --identifiant <adresse> [--expediteur <adresse>]
                        //   --operateur <nom> [--essai <adresse>] [--dossier-cles <chemin>] ; mot de passe d'application demandé au clavier (masqué)
                        var tls = Option(args, "--tls") ?? "starttls";
                        var port = int.TryParse(Option(args, "--port") ?? "587", out var p) ? p : throw new ArgumentException("Port attendu : --port 587 (ou 465).");
                        var identifiant = Option(args, "--identifiant") ?? throw new ArgumentException("Identifiant attendu : --identifiant <adresse du compte d'envoi>.");
                        var serveur = Option(args, "--serveur") ?? throw new ArgumentException("Serveur attendu : --serveur smtp.gmail.com.");
                        var operateur = Option(args, "--operateur") ?? throw new ArgumentException("Opérateur attendu : --operateur <nom>.");
                        if (!Depart.ReglageSmtpBase.ServeurValide(serveur))
                            throw new ArgumentException("Serveur d'e-mail invalide : le nom seul, ex. smtp.gmail.com (sans « https:// », sans port, sans espace).");
                        var motDePasse = LireSecret("Mot de passe d'application du compte d'envoi (non affiché) : ");
                        var (smtp, manque) = Depart.ReglagesSmtpCentral.Creer(serveur, port, tls, identifiant, motDePasse, Option(args, "--expediteur") ?? identifiant);
                        if (smtp is null) throw new ArgumentException($"Rien n'est enregistré : {manque}.");
                        // 2026-11-22 : --dossier-cles <chemin> = le dossier des clés des écrans (Ecrans:DossierCles) s'il n'est pas sous le dossier du central
                        var protection = Depart.ProtectionSmtpCentral.Depuis(Depart.ReglageSmtpBase.DossierCles(Option(args, Depart.ReglageSmtpBase.OptionDossierCles),
                            Option(args, "--dossier") ?? Pharma.Shared.NomsProduit.Variable("TRACODEX_CENTRAL_DOSSIER")))
                            ?? throw new InvalidOperationException("Dossier des clés absent ou refusé (--dossier-cles, --dossier ou TRACODEX_CENTRAL_DOSSIER ; jamais dans un dépôt de sources) : le mot de passe ne peut pas être chiffré.");
                        if (!protection.ClesPresentes())
                            Console.WriteLine($"Attention : aucune clé dans {protection.DossierCles} : de nouvelles clés y seront créées ; les écrans du central doivent utiliser ce même dossier (Ecrans:DossierCles ou TRACODEX_CENTRAL_DOSSIER).");
                        using var arret = AnnulationConsole();
                        if (Option(args, "--essai") is { } essai)
                        {
                            // E-mail d'essai AVANT d'enregistrer : un réglage refusé par le serveur n'est jamais enregistré
                            if (!Depart.AdresseCourriel.EstValide(essai)) throw new ArgumentException("Adresse de l'e-mail d'essai invalide (--essai).");
                            try
                            {
                                await new Depart.EnvoiCourrielSmtp(smtp).EnvoyerAsync(essai, "Essai d'envoi des codes · serveur central",
                                    "Cet e-mail d'essai a été envoyé par la console du serveur central (--envoi-codes). Aucun code n'est contenu dans ce message.", arret.Token);
                            }
                            catch (Exception e) when (e is not OperationCanceledException)
                            {
                                Console.Error.WriteLine(Depart.ErreursSmtp.RefusIdentifiants(e)
                                    ? "Rien n'est enregistré : le serveur d'e-mail a refusé l'identifiant ou le mot de passe (Gmail : mot de passe d'application de CE compte, 16 lettres sans espaces)."
                                    : $"Rien n'est enregistré : l'e-mail d'essai n'est pas parti ({e.GetType().Name}). Vérifiez le serveur, le port et la sécurité.");
                                return 1;
                            }
                            Console.WriteLine($"E-mail d'essai envoyé à {Depart.AdresseCourriel.Masquer(essai)}.");
                        }
                        await using var db = Admin();
                        await Depart.ReglageSmtpBase.EnregistrerAsync(db, protection, smtp, tls, operateur, arret.Token);
                        Console.WriteLine($"Envoi des codes enregistré : canal e-mail, SMTP {smtp.Hote}:{smtp.Port} {tls} (mot de passe chiffré, jamais affiché).");
                        Console.WriteLine("Les écrans du central l'utilisent au plus tard 10 secondes après ; donnez une adresse e-mail à chaque compte (« Comptes »).");
                        return 0;
                    }
                case "--effacer-officine":
                    {
                        // Lot S6.3 : SUPPRESSION de données. Simulation sans --confirmer <code> (le code de l'officine répété) ; --operateur exigé pour confirmer
                        var officine = args.Length > 1 && Guid.TryParse(args[1], out var g) ? g
                            : throw new ArgumentException("Attendu : --effacer-officine <code officine> [--confirmer <code officine> --operateur <nom>].");
                        var confirmation = Option(args, "--confirmer");
                        var confirmee = confirmation is not null && Guid.TryParse(confirmation, out var c) && c == officine;
                        if (confirmation is not null && !confirmee) throw new ArgumentException("Confirmation refusée : --confirmer doit répéter le code de l'officine.");
                        var operateur = Option(args, "--operateur");
                        if (confirmee && string.IsNullOrWhiteSpace(operateur)) throw new ArgumentException("Opérateur attendu pour l'effacement : --operateur <nom>.");
                        using var arret = AnnulationConsole();
                        await using var db = Admin();
                        var lignes = await Depart.DepartOfficine.EffacerAsync(db, officine, confirmee, operateur, arret.Token);
                        foreach (var (table, n) in lignes) Console.WriteLine($"  {table} : {n} ligne(s)");
                        var total = lignes.Sum(l => l.Lignes);
                        Console.WriteLine("Éléments techniques compris (anomalies et états d'intégrité, ordres, éléments descendants, chargements, volumes, époques) ; sous-total au procès-verbal.");
                        Console.WriteLine("Gardés : fiche de l'officine, certificats, code d'activation, réglages des familles, journaux (sécurité, départs, réglages, ordres).");
                        Console.WriteLine(confirmee
                            ? $"{total} ligne(s) effacée(s) ; procès-verbal écrit (journal_depart_officine, officine_effacee au journal de sécurité)."
                            : $"SIMULATION : {total} ligne(s) seraient effacées, rien n'a été effacé. Pour effacer (définitif) : ajoutez --confirmer {officine} --operateur <nom>.");
                        return 0;
                    }
                case "--purge-lots":
                    {
                        var active = args.Length > 1 && args[1] == "activer" ? true
                            : args.Length > 1 && args[1] == "desactiver" ? false
                            : throw new ArgumentException("Attendu : --purge-lots activer|desactiver.");
                        await using var db = Admin();
                        await using var cmd = db.CreateCommand("SELECT cloud_regler_purge($1)");
                        cmd.Parameters.AddWithValue(active);
                        await cmd.ExecuteNonQueryAsync();
                        Console.WriteLine(active
                            ? "Effacement des lots bruts trop anciens ACTIVÉ : le service de l'API centrale les efface chaque jour (script 070) ; --purger-lots le fait maintenant."
                            : "Effacement des lots bruts trop anciens désactivé.");
                        return 0;
                    }
                case "--purger-lots":
                    {
                        // À la main (le service de l'API centrale le fait chaque jour depuis le script 070) : sans effet tant que l'effacement
                        // n'est pas activé ; même verrou consultatif que le service (script 071) ; --simulation : compte seulement
                        var simulation = args.Contains("--simulation");
                        await using var db = Admin();
                        var (statut, officines) = await Conservation.ConservationAdministration.PurgerLotsAsync(db, simulation);
                        if (statut == "ferme")
                        {
                            Console.WriteLine("Effacement des lots bruts désactivé (défaut) : rien n'est effacé. Activation : --purge-lots activer.");
                            return 0;
                        }
                        if (statut == "deja_en_cours")
                        {
                            Console.WriteLine("Un effacement des lots bruts est déjà en cours (service de l'API centrale ou autre console) : rien de plus ici.");
                            return 0;
                        }
                        foreach (var o in officines)
                            Console.WriteLine($"{o.Officine}  {o.Lots} lot(s) reçus du {o.RecusDu:yyyy-MM-dd} au {o.RecusAu:yyyy-MM-dd} (conservation {o.ConservationAns} ans)");
                        var total = officines.Sum(o => o.Lots);
                        Console.WriteLine(simulation ? $"SIMULATION : {total} lot(s) seraient effacés." : $"{total} lot(s) effacé(s), journalisé(s) (lots_purges).");
                        return 0;
                    }
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NpgsqlException or IOException or OperationCanceledException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        return 1;
    }

    /// <summary>Nouveau code d'activation à usage unique, valable 24 h ; seule son empreinte est gardée.</summary>
    private static async Task NouveauCodeAsync(NpgsqlDataSource db, Guid officine, string serveur, string dossier)
    {
        using var racine = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(
            File.ReadAllText(Path.Combine(dossier, AutoriteCertification.FichierCertificat)));
        var code = CodeActivationSync.Generer(AutoriteCertification.Empreinte(racine));
        var lu = CodeActivationSync.Lire(code)!.Value;
        await using var cmd = db.CreateCommand("INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES ($1, $2, $3, now() + interval '24 hours')");
        cmd.Parameters.AddWithValue(CodeActivationSync.EmpreinteSecret(lu.Secret));
        cmd.Parameters.AddWithValue(officine);
        cmd.Parameters.AddWithValue(serveur);
        await cmd.ExecuteNonQueryAsync();
        Console.WriteLine($"Code d'activation du serveur « {serveur} » (usage unique, 24 h) :");
        Console.WriteLine(code);
    }

    /// <summary>Familles nominatives (globales et surcharges), conservation des lots bruts, effacement automatique.</summary>
    private static async Task AfficherReglagesAsync(NpgsqlDataSource db)
    {
        await using (var cmd = db.CreateCommand("""
            SELECT f.famille, f.envoyee, f.libelle, (SELECT string_agg(c.nom_table || '.' || c.colonne, ', ' ORDER BY 1) FROM cloud_famille_colonne c WHERE c.famille = f.famille)
            FROM cloud_famille f ORDER BY 1
            """))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            Console.WriteLine("Familles nominatives (valeur globale) :");
            while (await r.ReadAsync())
                Console.WriteLine($"  [{(r.GetBoolean(1) ? "x" : " ")}] {r.GetString(0),-20} {r.GetString(2)} : {(r.IsDBNull(3) ? "-" : r.GetString(3))}");
        }
        await using (var cmd = db.CreateCommand("""
            SELECT o.officine_id, x.libelle, o.famille, o.envoyee FROM officine_famille o JOIN officine x ON x.id = o.officine_id ORDER BY 1, 3
            """))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            Console.WriteLine("Surcharges par officine :");
            var aucune = true;
            while (await r.ReadAsync())
            {
                aucune = false;
                Console.WriteLine($"  {r.GetGuid(0)}  {r.GetString(1)}  {r.GetString(2)} : {(r.GetBoolean(3) ? "envoyée" : "non envoyée")}");
            }
            if (aucune) Console.WriteLine("  (aucune)");
        }
        await using (var cmd = db.CreateCommand("""
            SELECT p.conservation_lots_ans, p.purge_lots_active,
                   (SELECT string_agg(o.id || ' : ' || o.conservation_lots_ans || ' ans', ', ') FROM officine o WHERE o.conservation_lots_ans IS NOT NULL),
                   p.conservation_depart_ans,
                   (SELECT string_agg(o.id || ' : ' || o.conservation_depart_ans || ' ans', ', ') FROM officine o WHERE o.conservation_depart_ans IS NOT NULL),
                   (SELECT string_agg(o.id || ' partie le ' || to_char(o.resiliee_le, 'YYYY-MM-DD') || ', effacement possible à partir du '
                                      || to_char(o.resiliee_le + make_interval(years => cloud_conservation_depart_ans(o.id)), 'YYYY-MM-DD'), ' ; ' ORDER BY o.resiliee_le)
                    FROM officine o WHERE o.resiliee_le IS NOT NULL)
            FROM cloud_parametre p WHERE p.id = 1
            """))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (await r.ReadAsync())
            {
                Console.WriteLine($"Conservation des lots bruts : {r.GetInt32(0)} ans (6 minimum){(r.IsDBNull(2) ? "" : " ; officines : " + r.GetString(2))}");
                Console.WriteLine($"Effacement automatique des lots trop anciens : {(r.GetBoolean(1) ? "ACTIVÉ" : "désactivé")}");
                Console.WriteLine($"Conservation après départ d'une officine : {r.GetInt32(3)} ans (6 minimum){(r.IsDBNull(4) ? "" : " ; officines : " + r.GetString(4))}");
                Console.WriteLine($"Officines parties : {(r.IsDBNull(5) ? "aucune" : r.GetString(5))}");
            }
        }
    }

    /// <summary>Annulation par Ctrl+C (export ou effacement long) : la transaction en cours est abandonnée, rien n'est à moitié fait.</summary>
    private static CancellationTokenSource AnnulationConsole()
    {
        var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            try { cts.Cancel(); } catch (ObjectDisposedException) { /* commande déjà terminée */ }
        };
        return cts;
    }

    private static Guid? OfficineOption(string[] args) => Option(args, "--officine") is { } o
        ? Guid.TryParse(o, out var g) ? g : throw new ArgumentException("Code officine (uuid) attendu après --officine.")
        : null;

    private static NpgsqlDataSource Admin() =>
        NpgsqlDataSource.Create(Pharma.Shared.NomsProduit.Variable("TRACODEX_CENTRAL_ADMIN_CONNEXION") is { Length: > 0 } c ? c
            : throw new InvalidOperationException("Variable TRACODEX_CENTRAL_ADMIN_CONNEXION absente."));

    public static string Dossier(string[] args) => Option(args, "--dossier")
        ?? (Pharma.Shared.NomsProduit.Variable("TRACODEX_CENTRAL_DOSSIER") is { Length: > 0 } d ? d
            : throw new InvalidOperationException("Dossier du serveur central absent (--dossier ou TRACODEX_CENTRAL_DOSSIER)."));

    public static string MotDePasse()
    {
        var m = Pharma.Shared.NomsProduit.Variable("TRACODEX_CENTRAL_MOT_DE_PASSE");
        AutoriteCertification.VerifierMotDePasse(m);
        return m!;
    }

    /// <summary>Secret saisi au clavier sans écho (entrée redirigée : première ligne lue) ; jamais affiché, jamais journalisé.</summary>
    private static string LireSecret(string invite)
    {
        Console.Write(invite);
        if (Console.IsInputRedirected) return Console.In.ReadLine() ?? "";
        var texte = new System.Text.StringBuilder();
        for (ConsoleKeyInfo touche; (touche = Console.ReadKey(intercept: true)).Key != ConsoleKey.Enter;)
        {
            if (touche.Key == ConsoleKey.Backspace) { if (texte.Length > 0) texte.Length--; }
            else if (!char.IsControl(touche.KeyChar)) texte.Append(touche.KeyChar);
        }
        Console.WriteLine();
        return texte.ToString();
    }

    private static string? Option(string[] args, string nom)
    {
        var i = Array.IndexOf(args, nom);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
