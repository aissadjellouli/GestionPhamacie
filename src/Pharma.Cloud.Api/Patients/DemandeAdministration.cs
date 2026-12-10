using Npgsql;
using Pharma.Cloud.Api.Depart;

namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Version légère, sous-lot 1f : clé de l'éditeur pour la photo de l'agrément des premières demandes (script central 113).
///   --demande-cle generer  [--dossier-cles &lt;chemin&gt;]  nouvelle paire ; clé privée protégée dans le dossier des clés des écrans, clé publique
///                                                     enregistrée en base (l'ancienne est retirée : ses liens déjà créés gardent leur clé)
///   --demande-cle afficher                             clé active (identifiant et clé publique) ; présence de la clé privée dans le dossier
///   --demande-cle retirer &lt;cle_id&gt;                     plus aucun lien avec cette clé ; la clé privée reste pour lire les pièces reçues
/// </summary>
public static class DemandeAdministration
{
    public static readonly string[] Commandes = ["--demande-cle"];

    public static bool Concerne(string commande) => Commandes.Contains(commande);

    public static async Task<int> ExecuterAsync(NpgsqlDataSource db, string[] args, CleDemandeEditeur? cles, TextWriter sortie)
    {
        var action = args.Length > 1 ? args[1] : "";
        switch (action)
        {
            case "generer":
                {
                    if (cles is null) throw new InvalidOperationException("Dossier des clés absent ou refusé (--dossier-cles, --dossier ou TRACODEX_CENTRAL_DOSSIER ; jamais dans un dépôt de sources).");
                    var (id, publique) = cles.Generer();
                    await using var cmd = db.CreateCommand("SELECT cloud_admin_demande_cle_enregistrer($1, $2)");
                    cmd.Parameters.AddWithValue(id);
                    cmd.Parameters.AddWithValue(publique);
                    var statut = (string)(await cmd.ExecuteScalarAsync())!;
                    if (statut != "ok") throw new InvalidOperationException($"Clé publique non enregistrée ({statut}) ; la clé privée {id} reste dans {cles.Dossier}.");
                    sortie.WriteLine($"Clé de l'éditeur {id} créée : clé privée protégée dans {cles.Dossier}, clé publique enregistrée (active).");
                    sortie.WriteLine("Les écrans du central doivent utiliser ce même dossier de clés (Ecrans:DossierCles ou TRACODEX_CENTRAL_DOSSIER). Sauvegarder ce dossier hors de la machine.");
                    return 0;
                }
            case "afficher":
                {
                    await using var cmd = db.CreateCommand("SELECT cle_id, publique, creee_le FROM cloud_admin_demande_cle_active()");
                    await using var r = await cmd.ExecuteReaderAsync();
                    if (!await r.ReadAsync() || r.IsDBNull(0)) { sortie.WriteLine("Aucune clé active : aucun lien de première demande ne peut être créé."); return 0; }
                    var id = r.GetString(0);
                    sortie.WriteLine($"Clé active {id} (créée le {r.GetFieldValue<DateTimeOffset>(2):yyyy-MM-dd HH:mm} UTC), publique {r.GetString(1)}");
                    using var privee = cles?.Charger(id);
                    sortie.WriteLine(privee is null ? "Clé privée ABSENTE ou illisible dans ce dossier de clés : les pièces ne pourront pas être ouvertes." : "Clé privée présente et lisible.");
                    return 0;
                }
            case "retirer" when args.Length > 2:
                {
                    await using var cmd = db.CreateCommand("SELECT cloud_admin_demande_cle_retirer($1)");
                    cmd.Parameters.AddWithValue(args[2]);
                    sortie.WriteLine((string)(await cmd.ExecuteScalarAsync())! == "ok" ? "Clé retirée." : "Aucune clé active de cet identifiant.");
                    return 0;
                }
            default:
                throw new ArgumentException("Usage : --demande-cle generer | afficher | retirer <cle_id> [--dossier-cles <chemin>]");
        }
    }
}
