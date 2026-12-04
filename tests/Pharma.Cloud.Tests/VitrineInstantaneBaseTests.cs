using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Ingestion;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Tracodex Qarib, lot C1 (script central 080) : l'instantané « vitrine-v1 » produit par la base est lu par le contrat partagé
/// (<see cref="FormatVitrineV1"/>, lecture stricte : propriété inconnue refusée) et accepté par le contrôle de contenu de la vitrine
/// (<see cref="ControleContenu"/>) ; l'identifiant d'une clé publique calculé par la base est celui de
/// <see cref="SignatureInstantane.IdentifiantCle"/>. Les tests SQL du script (droits, motifs, liste fermée des clés, exclusion, charte…)
/// sont dans database/migration/cloud/tests/080_vitrine_publique_tests.sql.
/// </summary>
public class VitrineInstantaneBaseTests
{
    private const string Officine = "0c1c1c1c-0000-0000-0000-000000000080";
    private const string Garde = "0c1c1c1c-0000-0000-0000-000000000081";

    private static async Task<string> Texte(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task Executer(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }

    [FactBaseCentrale]
    public async Task Instantane_de_la_base_lu_par_le_contrat_partage_et_accepte_par_le_controle_de_la_vitrine()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);

        // Interrupteur coupé (installation) : état fermé, aucune officine, aucune garde, et le contrôle de la vitrine l'accepte
        var ferme = FormatVitrineV1.Lire(Encoding.UTF8.GetBytes(await Texte(db, "SELECT cloud_vitrine_instantane()::text")));
        Assert.Equal(FormatVitrineV1.EtatFermee, ferme.Etat);
        Assert.Empty(ferme.Officines);
        Assert.Empty(ferme.Gardes);
        Assert.Equal(69, ferme.Referentiel.Wilayas.Count);
        // Script 087 : le nom arabe des 69 wilayas voyage dans l'instantané signé (et le contrôle de la vitrine l'accepte, ci-dessous)
        Assert.All(ferme.Referentiel.Wilayas, w => Assert.False(string.IsNullOrWhiteSpace(w.NomAr), $"wilaya {w.Code} {w.Nom} sans nom arabe"));
        Assert.Equal("ميلة", ferme.Referentiel.Wilayas.Single(w => w.Code == "43").NomAr);
        Assert.Equal(1541, ferme.Referentiel.Communes.Count);
        Assert.Equal(0, ferme.Numero);
        Assert.Empty(ControleContenu.Controler(ferme with { Numero = 1 }));
        Assert.Equal(MentionsVitrineV1.Vides, ferme.Mentions);   // script 085 : rien de posé par le script, tout à null, et le contrôle de la vitrine l'accepte

        // Une officine publiée (horaires, exceptions, deux téléphones), une garde sans accord ; interrupteur ouvert par le propriétaire de la base
        await Executer(db, $$"""
            INSERT INTO officine (id, libelle) VALUES ('{{Officine}}', 'Officine C1'), ('{{Garde}}', 'Officine de garde C1');
            INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
            VALUES ('{{Garde}}', 'Pharmacie de garde', '021 00 00 02', '16', 'Bab El Oued', 557, '3 place des Martyrs'),
                   ('{{Officine}}', 'Nom interne', '0299999999', '16', 'Bab El Oued', 557, 'Adresse interne');
            SELECT set_config('app.officine_id', '{{Officine}}', true);
            INSERT INTO vitrine_publication (officine_id, id, sync_epoque, sync_numero, nom_public, adresse_publique, telephone_1, telephone_2, feries, accord,
                                             charte_version, charte_empreinte, accord_le, accord_par, modifie_le)
            SELECT '{{Officine}}', 1, 1, 1, 'Pharmacie مثال – Exemple', '12 rue de l''Exemple', '0210000000', '0550000000', 'normal', true,
                   1, c.empreinte_ar, now(), 1, now() FROM vitrine_charte c WHERE c.version = 1;
            INSERT INTO vitrine_horaire (officine_id, jour, plage, sync_epoque, sync_numero, debut_min, fin_min, modifie_le) VALUES
                ('{{Officine}}', 1, 1, 1, 2, 480, 750, now()), ('{{Officine}}', 1, 2, 1, 3, 840, 1140, now()), ('{{Officine}}', 5, 1, 1, 4, 0, 1440, now());
            INSERT INTO vitrine_exception (officine_id, id, sync_epoque, sync_numero, du, au, nature, plages, cree_le, cree_par) VALUES
                ('{{Officine}}', 1, 1, 5, current_date + 3, current_date + 4, 'fermee', NULL, now(), 1),
                ('{{Officine}}', 2, 1, 6, current_date + 8, current_date + 8, 'horaires', ARRAY[540, 780, 900, 1020]::smallint[], now(), 1);
            INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES ('{{Officine}}', 1, 3, now());
            SELECT set_config('app.officine_id', '', true);
            INSERT INTO garde (officine_id, zone_niveau, zone_code, type, debut, fin, source)
            VALUES ('{{Garde}}', 'commune', '557', 'nuit', now() - interval '1 hour', now() + interval '11 hours', 'saisie'),
                   ('{{Officine}}', 'wilaya', '16', 'week_end', now() + interval '2 days', now() + interval '3 days', 'saisie');
            INSERT INTO vitrine_jour_ferie (jour, libelle_fr, libelle_ar, libelle_en) VALUES (current_date + 20, 'Fête', 'عيد', 'Holiday');
            UPDATE vitrine_reglage SET active = true, conditions_levees = true;
            UPDATE vitrine_mentions SET ed_raison_sociale = 'Éditeur d''essai (fictif)', ed_courriel = 'contact@exemple.dz (fictif)', heb_nom = 'Hébergeur d''essai (fictif)',
                   droits_adresse = '00, rue de l''Exemple, Hydra 16035, Alger (fictif)', journal_proxy_jours = 30;
            """);

        var json = await Texte(db, "SELECT cloud_vitrine_instantane()::text");
        var octets = Encoding.UTF8.GetBytes(json);
        var ouvert = FormatVitrineV1.Lire(octets);   // lecture stricte : aucune propriété inconnue, aucune manquante, dates AAAA-MM-JJTHH:MM:SSZ
        Assert.Equal(FormatVitrineV1.EtatOuverte, ouvert.Etat);
        Assert.Equal(new MentionsVitrineV1(new MentionsEditeurV1("Éditeur d'essai (fictif)", null, null, null, null, null, null, "contact@exemple.dz (fictif)"),
            new MentionsHebergeurV1("Hébergeur d'essai (fictif)", null, null), new MentionsDroitsV1("00, rue de l'Exemple, Hydra 16035, Alger (fictif)", null), 30), ouvert.Mentions);
        Assert.Equal(FormatVitrineV1.Format, ouvert.Format);
        var o = Assert.Single(ouvert.Officines);
        Assert.Matches("^[a-z2-7]{12}$", o.Id);
        Assert.Equal("Pharmacie مثال – Exemple", o.Nom);
        Assert.Equal(["0210000000", "0550000000"], o.Telephones);
        Assert.Equal(557, o.Commune);
        Assert.Equal([1, 5], o.Semaine.Select(j => j.Jour));
        Assert.Equal([[480, 750], [840, 1140]], o.Semaine[0].Plages.Select(p => p.ToArray()));
        Assert.Equal(2, o.Exceptions.Count);
        Assert.Equal(FormatVitrineV1.NatureFermee, o.Exceptions[0].Nature);
        Assert.Equal([[540, 780], [900, 1020]], o.Exceptions[1].Plages.Select(p => p.ToArray()));
        Assert.DoesNotContain("Nom interne", json, StringComparison.Ordinal);
        Assert.DoesNotContain("0299999999", json, StringComparison.Ordinal);
        Assert.Single(ouvert.Feries);
        Assert.Equal(2, ouvert.Gardes.Count);
        var gardeSansAccord = ouvert.Gardes.Single(g => g.Officine is null);
        Assert.Equal("Pharmacie de garde", gardeSansAccord.Nom);
        Assert.Equal("021000002", gardeSansAccord.Telephone);
        Assert.Equal(o.Id, ouvert.Gardes.Single(g => g.Officine is not null).Officine);

        // Le contrôle de contenu de la vitrine accepte l'instantané (numéro posé comme le fera C2) ; sérialisation canonique stable
        var numero = ouvert with { Numero = 1234 };
        Assert.Empty(ControleContenu.Controler(numero));
        var canoniques = FormatVitrineV1.Serialiser(numero);
        Assert.True(FormatVitrineV1.EstCanonique(canoniques, FormatVitrineV1.Lire(canoniques)));
        Assert.Equal(FormatVitrineV1.Serialiser(numero), FormatVitrineV1.Serialiser(FormatVitrineV1.Lire(canoniques)));

        // Identifiant public stable d'un appel à l'autre, hors du contrat de la vitrine : même valeur après relecture
        var json2 = await Texte(db, "SELECT cloud_vitrine_instantane()::text");
        Assert.Equal(o.Id, FormatVitrineV1.Lire(Encoding.UTF8.GetBytes(json2)).Officines.Single().Id);
    }

    [FactBaseCentrale]
    public async Task Identifiant_de_cle_publique_calcule_par_la_base_egal_a_celui_du_code_partage()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = cle.ExportSubjectPublicKeyInfo();
        var attendu = SignatureInstantane.IdentifiantCle(spki);
        var id = await Texte(db, $"SELECT cloud_vitrine_cle_enregistrer('{Convert.ToBase64String(spki)}', 'principale')");
        Assert.Equal(attendu, id);
        // Le code partagé de la vitrine relit la clé telle que la base l'a gardée
        var gardee = await Texte(db, $"SELECT cle_publique FROM vitrine_cle_publique WHERE cle_id = '{id}'");
        var relue = ClePubliqueVitrine.Depuis(gardee, "principale");
        Assert.Equal(attendu, relue.Id);
        Assert.Equal(spki, relue.Spki);
    }
}
