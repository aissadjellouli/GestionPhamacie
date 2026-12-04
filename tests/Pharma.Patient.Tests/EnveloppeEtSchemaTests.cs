using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Pharma.Patient.Ordonnances;

namespace Pharma.Patient.Tests;

/// <summary>Contrôles de forme de l'enveloppe chiffrée v1, avec les vecteurs communs à la PWA et à l'officine (le service ne déchiffre jamais).</summary>
public class EnveloppeV1Tests
{
    private static readonly JsonElement Vec = Vecteurs.Charger();

    private static byte[] Hex(JsonElement e) => Convert.FromHexString(e.GetString()!);

    [Fact]
    public void La_cle_de_l_officine_des_vecteurs_est_valide_et_son_identifiant_est_celui_des_vecteurs()
    {
        var officine = Vec.GetProperty("officine");
        Assert.True(EnveloppeV1.CleOfficineValide(officine.GetProperty("publique_base64url").GetString(), out var cleId));
        Assert.Equal(officine.GetProperty("cle_id").GetString(), cleId);
        Assert.Equal(cleId, EnveloppeV1.CleId(Hex(officine.GetProperty("publique_hex"))));
    }

    [Fact]
    public void Les_cas_valides_passent_le_controle_d_en_tete()
    {
        var cleId = Vec.GetProperty("officine").GetProperty("cle_id").GetString()!;
        foreach (var cas in Vec.GetProperty("cas_valides").EnumerateArray())
        {
            var enveloppe = Hex(cas.GetProperty("enveloppe_hex"));
            Assert.True(enveloppe.Length >= EnveloppeV1.TailleMinimale);
            Assert.Equal(ControleEntete.Ok, EnveloppeV1.Controler(enveloppe, cleId));
            Assert.True(EnveloppeV1.PointValide(Hex(cas.GetProperty("ephemere_publique_hex"))));
        }
    }

    [Fact]
    public void Les_cas_invalides_de_forme_sont_refuses_et_ceux_de_chiffrement_sont_l_affaire_de_l_officine()
    {
        var cleId = Vec.GetProperty("officine").GetProperty("cle_id").GetString()!;
        var attendus = new Dictionary<string, ControleEntete>
        {
            ["version_inconnue"] = ControleEntete.VersionInconnue,
            ["autre_cle"] = ControleEntete.AutreCle,
            ["point_ephemere_invalide"] = ControleEntete.PointInvalide,
            // Étiquette, chiffré et sel altérés : l'en-tête est de forme valide, seul le déchiffrement (officine) les refuse
            ["etiquette_alteree"] = ControleEntete.Ok,
            ["chiffre_altere"] = ControleEntete.Ok,
            ["entete_altere_sel"] = ControleEntete.Ok,
        };
        var vus = 0;
        foreach (var cas in Vec.GetProperty("cas_invalides").EnumerateArray())
        {
            var nom = cas.GetProperty("nom").GetString()!;
            var enveloppe = Hex(cas.GetProperty("enveloppe_hex"));
            if (nom == "tronquee") { Assert.True(enveloppe.Length < EnveloppeV1.TailleMinimale); continue; }
            Assert.Equal(attendus[nom], EnveloppeV1.Controler(enveloppe, cleId));
            vus++;
        }
        Assert.Equal(attendus.Count, vus);
    }

    [Fact]
    public void En_tete_court_refuse()
    {
        Assert.Equal(ControleEntete.Courte, EnveloppeV1.Controler(new byte[89], "4269889431e31319"));
    }

    [Fact]
    public void Cle_d_officine_invalide_refusee()
    {
        var bonne = OfficineEssai.NouvelleClePublique();
        Assert.True(EnveloppeV1.CleOfficineValide(bonne, out _));
        Assert.False(EnveloppeV1.CleOfficineValide(null, out _));
        Assert.False(EnveloppeV1.CleOfficineValide("", out _));
        Assert.False(EnveloppeV1.CleOfficineValide(bonne[..86], out _));
        Assert.False(EnveloppeV1.CleOfficineValide(new string('!', 87), out _));
        var octets = OfficineEssai.DepuisBase64Url(bonne);
        var horsCourbe = (byte[])octets.Clone();
        horsCourbe[64] ^= 0x01;
        Assert.False(EnveloppeV1.CleOfficineValide(OfficineEssai.Base64Url(horsCourbe), out _));
        var compressee = (byte[])octets.Clone();
        compressee[0] = 0x02;
        Assert.False(EnveloppeV1.CleOfficineValide(OfficineEssai.Base64Url(compressee), out _));
    }

    [Fact]
    public void La_taille_maximale_d_une_enveloppe_est_quatre_pages_de_8_mo_plus_les_en_tetes()
    {
        Assert.Equal(1 + 4 * (5 + 8 * 1024 * 1024) + 102 + 16, OptionsOrdonnances.EnveloppeMaxOctets);
        Assert.Equal(119, OptionsOrdonnances.EnveloppeMinOctets);
        Assert.Empty(new OptionsOrdonnances().Controler());
    }

    [Fact]
    public void Le_fichier_appsettings_donne_les_memes_valeurs_que_le_code_pour_les_ordonnances_et_le_relais()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "src", "Pharma.Patient", "appsettings.json");
            if (!File.Exists(f)) continue;
            var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddJsonStream(File.OpenRead(f)).Build();
            var o = config.GetSection(OptionsPatient.Section).Get<OptionsPatient>()!;
            var defaut = new OptionsPatient();
            Assert.Empty(o.Controler());
            Assert.Equal(defaut.Ordonnances.TailleMorceauMaxOctets, o.Ordonnances.TailleMorceauMaxOctets);
            Assert.Equal((defaut.Ordonnances.ActivesMax, defaut.Ordonnances.ParJourMax, defaut.Ordonnances.EnveloppesJoursMax, defaut.Ordonnances.RenvoisMax),
                (o.Ordonnances.ActivesMax, o.Ordonnances.ParJourMax, o.Ordonnances.EnveloppesJoursMax, o.Ordonnances.RenvoisMax));
            Assert.Equal((defaut.Relais.Port, defaut.Relais.FenetreMinutes, defaut.Relais.CorpsMaxOctets), (o.Relais.Port, o.Relais.FenetreMinutes, o.Relais.CorpsMaxOctets));
            // Port de relais fermé par défaut, aucune empreinte ni clé dans le dépôt
            Assert.Equal("", o.Relais.CertificatServeur);
            Assert.Empty(o.Relais.EmpreintesClients);
            Assert.Empty(o.Relais.ClesPubliques);
            Assert.False(o.Relais.SanteSansCertificat);
            return;
        }
        Assert.Fail("appsettings.json introuvable");
    }

    [Fact]
    public void Reglages_d_ordonnances_hors_bornes_refuses()
    {
        Assert.NotEmpty(new OptionsOrdonnances { EnveloppesJoursMax = 8 }.Controler());
        Assert.NotEmpty(new OptionsOrdonnances { ActivesMax = 0 }.Controler());
        Assert.NotEmpty(new OptionsOrdonnances { TailleMorceauMaxOctets = 1000 }.Controler());
        Assert.NotEmpty(new OptionsOrdonnances { TailleMorceauMaxOctets = 64 * 1024 }.Controler());   // plus de 400 morceaux pour la taille maximale
        Assert.NotEmpty(new OptionsOrdonnances { RenvoisMax = 3 }.Controler());
        Assert.NotEmpty(new OptionsRelais { Port = 5098 }.Controler(5098));
        Assert.NotEmpty(new OptionsRelais { FenetreMinutes = 0 }.Controler(5098));
        Assert.Empty(new OptionsRelais().Controler(5098));
        Assert.NotEmpty(new OptionsPatient { Ordonnances = { ParJourMax = 0 } }.Controler());
    }
}

/// <summary>Script 003 de la base « qarib_patient » : tables, contraintes, rejeu, droits du rôle applicatif, retour arrière.</summary>
[Collection("base")]
public class SchemaOrdonnancesTests(FixtureBase fixture)
{
    private static readonly string[] Tables = ["officine_adherente", "ordonnance", "ordonnance_choix", "ordonnance_morceau", "dossier_vue", "relais_sortant", "relais_numero", "relais_evenement", "recours"];

    private BaseJetable Base => fixture.Base ?? throw new InvalidOperationException();

    private static string Script003 => Path.Combine(Chemins.DossierPatient(), "003_ordonnances_relais.sql");

    private static byte[] Octets(int n)
    {
        var b = new byte[n];
        Random.Shared.NextBytes(b);
        return b;
    }

    private Guid NouveauCompte()
    {
        var id = Guid.NewGuid();
        Base.Executer("INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom) VALUES (@id, @p, @c, @h, 'Fatima')",
            ("id", id), ("p", Convert.ToHexStringLower(Octets(16))), ("c", Octets(60)), ("h", Octets(32)));
        return id;
    }

    private Guid NouvelleOrdonnance(Guid compte, Guid? renvoiDe = null, int rang = 0)
    {
        var id = Guid.NewGuid();
        Base.Executer("INSERT INTO ordonnance (id, compte_id, version_ordonnance, version_avertissement, renvoi_de, renvoi_rang, cree_le, efface_avant) "
                      + "VALUES (@id, @c, 'v1', 'v1', @r, @g, now(), now() + interval '7 days')", ("id", id), ("c", compte), ("r", (object?)renvoiDe ?? DBNull.Value), ("g", (short)rang));
        return id;
    }

    [FactBase]
    public void Les_neuf_tables_existent_et_aucune_n_est_publique()
    {
        foreach (var t in Tables)
        {
            Assert.Equal(1L, Base.Scalaire<long>("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @t", ("t", t)));
            Assert.False(Base.Scalaire<bool>("SELECT has_table_privilege('public', @t, 'SELECT')", ("t", t)));
        }
    }

    [FactBase]
    public void Le_script_003_est_idempotent_et_ne_touche_pas_aux_donnees()
    {
        var compte = NouveauCompte();
        var o = NouvelleOrdonnance(compte);
        Base.Passer(Script003);
        Base.Passer(Script003);
        Assert.Equal(1L, Base.Scalaire<long>("SELECT count(*) FROM ordonnance WHERE id = @id", ("id", o)));
        Base.Executer("DELETE FROM compte WHERE id = @id", ("id", compte));
    }

    [FactBase]
    public void Aucune_image_ni_telephone_en_clair_dans_les_tables_d_ordonnances()
    {
        // Les seuls octets sont les enveloppes chiffrées (ordonnance_morceau.contenu) et des empreintes
        Assert.Equal(0L, Base.Scalaire<long>("SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND table_name = ANY(@t) AND data_type = 'bytea' "
                                              + "AND NOT (table_name = 'ordonnance_morceau' AND column_name = 'contenu') AND NOT (table_name = 'ordonnance_choix' AND column_name = 'empreinte')", ("t", Tables)));
        Assert.Equal(0L, Base.Scalaire<long>("SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND table_name = ANY(@t) AND column_name IN ('telephone', 'numero_telephone', 'image', 'photo')", ("t", Tables)));
    }

    [FactBase]
    public void Contraintes_de_l_annuaire_des_officines()
    {
        var cle = OfficineEssai.NouvelleClePublique();
        void Inserer(string id, string wilaya = "16", string? cleP = null, string cleId = "0123456789abcdef") =>
            Base.Executer("INSERT INTO officine_adherente (id, nom, adresse, commune_id, commune_nom, wilaya_code, wilaya_nom, cle_publique, cle_id) VALUES (@id, 'N', 'A', 1, 'C', @w, 'W', @c, @k)",
                ("id", id), ("w", wilaya), ("c", cleP ?? cle), ("k", cleId));
        var ok = "ok" + Guid.NewGuid().ToString("N")[..8];
        Inserer(ok);
        Assert.Throws<PostgresException>(() => Inserer(ok));
        Assert.Throws<PostgresException>(() => Inserer("mauvais id"));
        Assert.Throws<PostgresException>(() => Inserer("x" + Guid.NewGuid().ToString("N")[..8], wilaya: "1"));
        Assert.Throws<PostgresException>(() => Inserer("y" + Guid.NewGuid().ToString("N")[..8], cleP: cle[..80]));
        Assert.Throws<PostgresException>(() => Inserer("z" + Guid.NewGuid().ToString("N")[..8], cleId: "ZZ"));
        Base.Executer("DELETE FROM officine_adherente WHERE id = @id", ("id", ok));
    }

    [FactBase]
    public void Contraintes_des_envois_et_cascade_a_la_suppression_du_compte()
    {
        var compte = NouveauCompte();
        var o = NouvelleOrdonnance(compte);
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO ordonnance (id, compte_id, statut, version_ordonnance, version_avertissement, cree_le, efface_avant) VALUES (@i, @c, 'autre', 'v', 'v', now(), now())", ("i", Guid.NewGuid()), ("c", compte)));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO ordonnance_choix (ordonnance_id, ordre, officine_id, taille, morceaux) VALUES (@o, 4, 'of1', 1000, 2)", ("o", o)));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO ordonnance_choix (ordonnance_id, ordre, officine_id, taille, morceaux) VALUES (@o, 1, 'of1', 50, 1)", ("o", o)));
        Base.Executer("INSERT INTO ordonnance_choix (ordonnance_id, ordre, officine_id, taille, morceaux) VALUES (@o, 1, 'of1', 1000, 2)", ("o", o));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO ordonnance_choix (ordonnance_id, ordre, officine_id, taille, morceaux) VALUES (@o, 2, 'of1', 1000, 2)", ("o", o)));   // même officine deux fois
        Base.Executer("INSERT INTO ordonnance_morceau (ordonnance_id, ordre, n, contenu) VALUES (@o, 1, 0, @c)", ("o", o), ("c", Octets(100)));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO ordonnance_morceau (ordonnance_id, ordre, n, contenu) VALUES (@o, 1, 1, @c)", ("o", o), ("c", new byte[4 * 1024 * 1024 + 1])));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO ordonnance_morceau (ordonnance_id, ordre, n, contenu) VALUES (@o, 2, 0, @c)", ("o", o), ("c", Octets(10))));   // choix inexistant
        Base.Executer("INSERT INTO dossier_vue (ordonnance_id, etat) VALUES (@o, 'recu')", ("o", o));
        Assert.Throws<PostgresException>(() => Base.Executer("UPDATE dossier_vue SET motif = 'inconnu' WHERE ordonnance_id = @o", ("o", o)));
        Base.Executer("INSERT INTO relais_sortant (type, ordonnance_id, contenu) VALUES ('annulation', @o, '{}'::jsonb)", ("o", o));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO relais_sortant (type, contenu) VALUES ('autre', '{}'::jsonb)"));

        Base.Executer("DELETE FROM compte WHERE id = @id", ("id", compte));
        foreach (var t in new[] { "ordonnance", "ordonnance_choix", "ordonnance_morceau", "dossier_vue", "relais_sortant" })
            Assert.Equal(0L, Base.Scalaire<long>($"SELECT count(*) FROM {t} WHERE " + (t == "ordonnance" ? "id" : "ordonnance_id") + " = @o", ("o", o)));
    }

    [FactBase]
    public void Un_seul_renvoi_par_ordonnance_et_deux_renvois_au_plus()
    {
        var compte = NouveauCompte();
        var o = NouvelleOrdonnance(compte);
        var r1 = NouvelleOrdonnance(compte, o, 1);
        Assert.Throws<PostgresException>(() => NouvelleOrdonnance(compte, o, 1));
        Assert.Throws<PostgresException>(() => NouvelleOrdonnance(compte, r1, 3));
        Base.Executer("DELETE FROM compte WHERE id = @id", ("id", compte));
    }

    [FactBase]
    public void Numeros_du_relais_et_evenements()
    {
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO relais_numero (canal, dernier, empreinte) VALUES ('autre', 1, 'x')"));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO relais_evenement (id, statut) VALUES (@i, 'bof')", ("i", Guid.NewGuid())));
        var id = Guid.NewGuid();
        Base.Executer("INSERT INTO relais_evenement (id, statut) VALUES (@i, 'ok')", ("i", id));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO relais_evenement (id, statut) VALUES (@i, 'ok')", ("i", id)));
        Base.Executer("DELETE FROM relais_evenement WHERE id = @i", ("i", id));
    }

    [FactBase]
    public void Un_seul_recours_par_decision_et_texte_borne()
    {
        var compte = NouveauCompte();
        var date = DateTimeOffset.UtcNow;
        void Recours(string decision, DateTimeOffset d, string? texte = null) =>
            Base.Executer("INSERT INTO recours (id, compte_id, decision, decision_le, texte, cree_le) VALUES (@i, @c, @d, @dl, @t, now())",
                ("i", Guid.NewGuid()), ("c", compte), ("d", decision), ("dl", d), ("t", (object?)texte ?? DBNull.Value));
        Recours("suspension", date);
        Assert.Throws<PostgresException>(() => Recours("suspension", date));
        Recours("suspension", date.AddDays(10));
        Recours("cloture", date);
        Assert.Throws<PostgresException>(() => Recours("autre", date));
        Assert.Throws<PostgresException>(() => Recours("cloture", date.AddDays(1), new string('a', 501)));
        Base.Executer("DELETE FROM compte WHERE id = @id", ("id", compte));
    }

    [FactBase]
    public void Le_role_applicatif_lit_et_ecrit_les_nouvelles_tables_mais_ne_definit_rien()
    {
        using var cx = new NpgsqlConnection(Base.ConnexionApplicative);
        cx.Open();
        var id = "app" + Guid.NewGuid().ToString("N")[..8];
        using (var ecrire = new NpgsqlCommand("INSERT INTO relais_evenement (id, statut) VALUES (gen_random_uuid(), 'ok')", cx)) Assert.Equal(1, ecrire.ExecuteNonQuery());
        using (var lire = new NpgsqlCommand("SELECT count(*) FROM officine_adherente", cx)) Assert.NotNull(lire.ExecuteScalar());
        using (var supprimer = new NpgsqlCommand("DELETE FROM relais_evenement WHERE statut = 'ok' AND traite_le > now() - interval '1 minute'", cx)) supprimer.ExecuteNonQuery();
        foreach (var ddl in new[] { "DROP TABLE ordonnance", "ALTER TABLE recours ADD COLUMN x int", "TRUNCATE ordonnance_morceau", "CREATE TABLE intrus2 (x int)" })
        {
            using var c = new NpgsqlCommand(ddl, cx);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.Throws<PostgresException>(() => c.ExecuteNonQuery()).SqlState);
        }
        Assert.NotEmpty(id);
    }

    [Fact]
    public void Le_script_003_ne_contient_ni_mot_de_passe_ni_connexion_ni_nom_prive()
    {
        var texte = File.ReadAllText(Script003);
        var code = string.Join('\n', texte.ReplaceLineEndings("\n").Split('\n').Where(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal)));
        Assert.DoesNotContain("PASSWORD", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("LOGIN", code, StringComparison.Ordinal);
        Assert.DoesNotContain("pharmacie_dev", texte);
        Assert.DoesNotContain("pharmacie_test", texte);
        Assert.DoesNotContain("pharmacie_cloud", texte);
    }

    [FactBase]
    public void Le_retour_003_supprime_ses_tables_se_rejoue_et_laisse_le_001()
    {
        using var b = BaseJetable.Creer(Path.Combine(Chemins.DossierPatient(), "001_schema_patient.sql"), Script003);
        var retour003 = Path.Combine(Chemins.DossierPatient(), "retour", "003_ordonnances_relais_retour.sql");
        b.Passer(retour003);
        foreach (var t in Tables)
            Assert.Equal(0L, b.Scalaire<long>("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @t", ("t", t)));
        Assert.Equal(1L, b.Scalaire<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'compte'"));
        b.Passer(retour003);   // rejouable
        b.Passer(Script003);   // le script repasse après le retour
        b.Passer(retour003);
        // Le retour du 001 passe ensuite (ordre inverse des scripts)
        b.Passer(Path.Combine(Chemins.DossierPatient(), "retour", "001_schema_patient_retour.sql"));
        Assert.Equal(0L, b.Scalaire<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'compte'"));
    }
}
