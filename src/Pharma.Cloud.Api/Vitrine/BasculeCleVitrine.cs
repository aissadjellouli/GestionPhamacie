using System.Globalization;
using System.Security.Cryptography;
using Npgsql;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared.Vitrine;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Bascule du central sur la clé de SECOURS (console : <c>--vitrine-cle basculer &lt;fichier de la clé de secours&gt; --confirmer &lt;id de la principale&gt;</c>),
/// quand la clé principale est perdue ou compromise (docs/vitrine-exploitation.md, § 10.7). La clé de secours est générée HORS du serveur ; son
/// fichier (PEM : PKCS#8 clair, PKCS#8 chiffré avec le mot de passe de la variable <see cref="VariableMotDePasseSecours"/>, ou SEC1 d'openssl)
/// est lu une fois, contrôlé contre la clé de secours ENREGISTRÉE en base, puis rechiffré par le mot de passe du serveur central et posé à la
/// place de signature-principale.pem. Jamais en silence :
///   - sans <c>--confirmer</c> (qui reprend l'identifiant de la principale à remplacer, ou « aucune »), rien n'est modifié et la console dit ce qui serait fait ;
///   - l'ancien fichier de la principale n'est jamais supprimé : il est renommé « signature-principale.AAAAMMJJHHMMSS.remplacee.pem » ;
///   - en base : la secours devient principale, l'ancienne principale est retirée (elle ne se réutilise jamais) ; journal de sécurité ;
///   - rejouable : si le fichier a déjà été posé et que la base n'a pas été mise à jour (panne), la commande termine la base.
/// L'API centrale lit la clé au démarrage : la redémarrer ensuite. Aucune clé ni mot de passe n'est affiché.
/// </summary>
public static class BasculeCleVitrine
{
    public const string VariableMotDePasseSecours = "TRACODEX_VITRINE_SECOURS_MDP";

    public static async Task<int> ExecuterAsync(NpgsqlDataSource db, string dossierCles, string fichierSecours, string? confirmation, string motDePasseCentral,
        string? motDePasseSecours, TextWriter sortie, TimeProvider temps, CancellationToken ct)
    {
        AutoriteCertification.VerifierHorsDepot(dossierCles);
        AutoriteCertification.VerifierMotDePasse(motDePasseCentral);
        using var secours = LireCleSecours(fichierSecours, motDePasseSecours);
        var spkiSecours = secours.ExportSubjectPublicKeyInfo();
        var idSecours = SignatureInstantane.IdentifiantCle(spkiSecours);
        ClePubliqueVitrine.Depuis(Convert.ToBase64String(spkiSecours), "secours");   // ECDSA P-256 seulement, comme la vitrine

        var (idSecoursBase, idPrincipaleBase) = await LireClesBaseAsync(db, ct);
        var fichierActuel = CleSignatureVitrine.Chemin(dossierCles);
        string? idFichierActuel = null;
        if (File.Exists(fichierActuel))
        {
            try
            {
                using var actuelle = CleSignatureVitrine.Charger(dossierCles, motDePasseCentral);
                idFichierActuel = actuelle?.Id;
            }
            catch (Exception e) when (e is CryptographicException or IOException)
            {
                sortie.WriteLine($"Le fichier de la clé principale actuelle est illisible ({e.GetType().Name}) : il sera archivé sans être lu.");
            }
        }

        // Reprise : le fichier porte déjà la clé de secours mais la base n'a pas été mise à jour
        var fichierDejaPose = idFichierActuel == idSecours;
        if (fichierDejaPose && idPrincipaleBase == idSecours)
        {
            sortie.WriteLine($"Rien à faire : la clé {idSecours} est déjà la clé principale (fichier et base).");
            return 0;
        }
        if (idSecoursBase is null || idSecoursBase != idSecours)
        {
            sortie.WriteLine($"Refusé : la clé donnée ({idSecours}) n'est pas la clé de SECOURS enregistrée en base ({idSecoursBase ?? "aucune"}). Rien n'a été modifié.");
            return 1;
        }

        var attendue = idPrincipaleBase ?? "aucune";
        sortie.WriteLine($"Clé de secours reconnue : {idSecours}. Clé principale à remplacer : {attendue}"
            + (idFichierActuel is null ? (File.Exists(fichierActuel) ? " (fichier illisible)." : " (aucun fichier de clé privée sur ce serveur).") : $" (fichier : {idFichierActuel})."));
        if (confirmation is null || !string.Equals(confirmation, attendue, StringComparison.Ordinal))
        {
            sortie.WriteLine(confirmation is null
                ? $"Rien n'a été modifié. Pour basculer : relancer la même commande avec --confirmer {attendue}."
                : $"Refusé : la confirmation donnée ne correspond pas. Pour basculer : --confirmer {attendue}. Rien n'a été modifié.");
            return 1;
        }

        string? archive = null;
        if (!fichierDejaPose)
        {
            Directory.CreateDirectory(dossierCles);
            var temporaire = fichierActuel + ".nouvelle";
            File.WriteAllText(temporaire, secours.ExportEncryptedPkcs8PrivateKeyPem(motDePasseCentral, AutoriteCertification.Pbe()));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporaire, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            try
            {
                // Contrôle avant de toucher à l'ancien fichier : la nouvelle clé se relit avec le mot de passe du central
                using (var essai = ECDsa.Create())
                {
                    essai.ImportFromEncryptedPem(File.ReadAllText(temporaire), motDePasseCentral);
                    if (SignatureInstantane.IdentifiantCle(essai.ExportSubjectPublicKeyInfo()) != idSecours)
                        throw new InvalidOperationException("La clé rechiffrée ne correspond pas à la clé de secours : abandon, rien n'a été modifié.");
                }
                if (File.Exists(fichierActuel))
                {
                    archive = Path.Combine(dossierCles, $"signature-principale.{temps.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}.remplacee.pem");
                    File.Move(fichierActuel, archive);
                }
                File.Move(temporaire, fichierActuel);
            }
            finally
            {
                if (File.Exists(temporaire)) File.Delete(temporaire);
            }
        }

        string retiree;
        await using (var cmd = db.CreateCommand("SELECT cloud_vitrine_cle_promouvoir($1, $2)"))
        {
            cmd.Parameters.AddWithValue(idSecours);
            cmd.Parameters.AddWithValue(attendue);
            retiree = (string)(await cmd.ExecuteScalarAsync(ct))!;
        }

        sortie.WriteLine($"Bascule faite : la clé {idSecours} signe maintenant (fichier {fichierActuel}) et la clé {retiree} est retirée de la base.");
        if (archive is not null) sortie.WriteLine($"Ancien fichier de clé conservé : {archive} (le détruire quand la bascule est contrôlée, surtout si la clé était compromise).");
        sortie.WriteLine("À FAIRE MAINTENANT : (1) redémarrer l'API centrale (elle lit la clé au démarrage) ; (2) --vitrine-envoyer puis --vitrine-etat pour contrôler un envoi reçu ;");
        sortie.WriteLine("(3) dans la vitrine : retirer l'ancienne clé de Vitrine:ClesPubliques, passer la nouvelle principale en Role = principale, redémarrer ;");
        sortie.WriteLine("(4) générer HORS du serveur une nouvelle clé de secours, puis --vitrine-cle secours <clé publique> et l'ajouter à la vitrine (Role = secours).");
        return 0;
    }

    private static async Task<(string? Secours, string? Principale)> LireClesBaseAsync(NpgsqlDataSource db, CancellationToken ct)
    {
        string? secours = null, principale = null;
        await using var cmd = db.CreateCommand("SELECT role, cle_id FROM vitrine_cle_publique WHERE retiree_le IS NULL");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            if (r.GetString(0) == "secours") secours = r.GetString(1);
            else principale = r.GetString(1);
        }
        return (secours, principale);
    }

    /// <summary>Lit une clé privée ECDSA P-256 en PEM (PKCS#8 clair ou chiffré, SEC1) ; message clair sans jamais citer le contenu.</summary>
    public static ECDsa LireCleSecours(string fichier, string? motDePasse)
    {
        if (!File.Exists(fichier)) throw new FileNotFoundException("Fichier de la clé de secours introuvable : " + fichier);
        var pem = File.ReadAllText(fichier);
        var ecdsa = ECDsa.Create();
        try
        {
            if (pem.Contains("ENCRYPTED PRIVATE KEY", StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(motDePasse)) throw new InvalidOperationException($"La clé de secours est chiffrée : poser son mot de passe dans la variable {VariableMotDePasseSecours}.");
                ecdsa.ImportFromEncryptedPem(pem, motDePasse);
            }
            else ecdsa.ImportFromPem(pem);
            if (ecdsa.KeySize != 256) throw new InvalidOperationException("La clé de secours doit être ECDSA P-256.");
            return ecdsa;
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException("Fichier de la clé de secours illisible (PEM ECDSA P-256 attendu, mot de passe éventuel dans " + VariableMotDePasseSecours + ").", e);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }
}
