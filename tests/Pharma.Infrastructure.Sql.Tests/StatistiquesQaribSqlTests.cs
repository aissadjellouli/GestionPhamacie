using System.Security.Cryptography;
using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;
using Pharma.Infrastructure.Patients.Qarib;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Statistiques Qarib du poste (script 217, lot 3) : le journal des événements est écrit dans la transaction de chaque action, une erreur d'écriture ne bloque jamais
/// l'action, il ne garde aucune donnée du patient, il est purgé après 6 années civiles ; la lecture compare les ventes Qarib aux autres ordonnances.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class StatistiquesQaribSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static readonly DateTime Maintenant = DateTime.UtcNow;
    private static JournalDansTransaction J(string action) => new(action, "patient_ordonnance_locale", null, new Dictionary<string, object?>(), null);

    private sealed class ProtectionFactice : IProtectionDonnees
    {
        public string Description => "factice";
        public byte[] Proteger(byte[] clair, string usage) => clair;
        public byte[] Deproteger(byte[] protege, string usage) => protege;
    }

    private static DemandeRecue Demande(string dossier, string cleId)
    {
        var env = RandomNumberGenerator.GetBytes(300);
        return new DemandeRecue(dossier, 1, cleId, "Patient 4F2A", "Fatima", env, Convert.ToHexStringLower(SHA256.HashData(env)), Maintenant, Maintenant.AddDays(3), Maintenant.AddMinutes(30));
    }

    private async Task<string> CleAsync(QaribSql sql, long titulaire)
    {
        var dossier = Path.Combine(Path.GetTempPath(), "pharma_qarib_" + Guid.NewGuid().ToString("N"));
        try
        {
            var (id, pub) = new CleQaribFichier(dossier, new ProtectionFactice()).Generer();
            await sql.EnregistrerCleAsync(id, pub, titulaire, J("patient_cle"));
            return id;
        }
        finally { if (Directory.Exists(dossier)) Directory.Delete(dossier, true); }
    }

    private Task<int> Compter(string evenement, long? utilisateur = null, string? auteur = null) =>
        copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = @e AND (@u::bigint IS NULL OR utilisateur_id = @u) AND (@a::text IS NULL OR auteur = @a)",
            ("e", evenement), ("u", utilisateur), ("a", auteur));

    [FactSql]
    public async Task Chaque_action_ecrit_son_evenement_sans_donnee_du_patient()
    {
        var sql = new QaribSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync();
        var cle = await CleAsync(sql, u);

        // Réception (une seule fois malgré le rejeu), jugements, signalement
        Assert.True(await sql.RecevoirAsync(Demande("S-A", cle)));
        Assert.False(await sql.RecevoirAsync(Demande("S-A", cle)));
        foreach (var d in new[] { "S-B", "S-C", "S-D" }) Assert.True(await sql.RecevoirAsync(Demande(d, cle)));
        Assert.Equal(4, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'recue'"));
        foreach (var d in new[] { "S-A", "S-B", "S-C" }) await sql.PrendreAsync(d, u, 15, DateTime.UtcNow);
        Assert.True(await sql.MarquerConformeAsync("S-A", u, J("patient_jugement")));
        Assert.True(await sql.RefuserAsync("S-B", u, "illisible", J("patient_jugement")));
        Assert.True(await sql.RefuserAsync("S-C", u, "falsification", J("patient_signalement"), parSignalement: true));
        Assert.Equal(1, await Compter("conforme", u, "employe"));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'non_conforme' AND motif = 'illisible' AND utilisateur_id = @u", ("u", u)));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'signalee' AND motif IS NULL AND utilisateur_id = @u", ("u", u)));
        Assert.Equal(0, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'non_conforme' AND motif = 'falsification'"));

        // Déclin à la réception : motif de liste, jamais le commentaire
        await new RefusReceptionQaribSql(copie.Source).EnregistrerAsync("S-D", u, "poste1", "surcharge", "texte libre secret", J("patient_refus_reception"));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'declinee' AND motif = 'surcharge' AND utilisateur_id = @u", ("u", u)));

        // Aucune donnée du patient : pas de pseudonyme, de prénom, de commentaire ni d'identifiant de dossier en clair
        var contenu = await copie.Donnees.LireAsync<string>("SELECT COALESCE(string_agg(t::text, ' '), '') FROM patient_qarib_evenement t");
        Assert.DoesNotContain("S-A", contenu);
        Assert.DoesNotContain("Fatima", contenu);
        Assert.DoesNotContain("4F2A", contenu);
        Assert.DoesNotContain("secret", contenu);
    }

    [FactSql]
    public async Task Reservation_une_seule_fois_annulation_par_auteur_et_echeance()
    {
        var stock = new StockReserveQaribSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync();
        var produit = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(produit, 50);
        string Id() => Guid.NewGuid().ToString("D");
        ReservationAMiroiter R(string r, string d, DateTime expire) => new(r, d, expire, [new LigneAMettreDeCote(produit, 1)]);
        var (r1, r2, r3, r4, r5) = (Id(), Id(), Id(), Id(), Id());
        var futur = DateTime.UtcNow.AddHours(20);

        // Vue deux fois et en parallèle : un seul événement « reservee », JAMAIS de montant (Qarib ne donne jamais de prix, 2026-12-13)
        var lecture = new[] { R(r1, Id(), futur), R(r2, Id(), futur), R(r3, Id(), futur), R(r4, Id(), DateTime.UtcNow.AddMinutes(-5)), R(r5, Id(), futur) };
        await Task.WhenAll(stock.MiroiterAsync(lecture, false), new StockReserveQaribSql(copie.Source).MiroiterAsync(lecture, false));
        await stock.MiroiterAsync(lecture, false);
        Assert.Equal(5, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'reservee' AND montant_annonce IS NULL AND reservation_cle IN (SELECT patient_qarib_empreinte(x) FROM unnest(@r::text[]) x)", ("r", new[] { r1, r2, r3, r4, r5 })));

        // Annulation par l'employé : confirmée par le central, sans montant
        await stock.AnnulerAsync(r1, utilisateurId: u);
        await stock.AnnulerAsync(r1, utilisateurId: u);   // déjà annulée : rien de plus
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'annulee' AND auteur = 'employe' AND utilisateur_id = @u AND montant_annonce IS NULL AND reservation_cle = patient_qarib_empreinte(@r)", ("u", u), ("r", r1)));

        // Disparues de la liste du central : cause lue au central, sinon échéance dépassée = échue, sinon inconnu
        var fin = DateTime.UtcNow;
        var terminees = new Dictionary<string, ReservationTerminee>
        {
            [r2] = new(r2, Id(), "annulee", "patient", null, fin),
            [r5] = new(r5, Id(), "annulee", "signalement", u, fin)
        };
        var lectures = 0;
        await stock.MiroiterAsync([], listeComplete: true, terminees: _ => { lectures++; return Task.FromResult<IReadOnlyDictionary<string, ReservationTerminee>?>(terminees); });
        await stock.MiroiterAsync([], listeComplete: true, terminees: _ => { lectures++; return Task.FromResult<IReadOnlyDictionary<string, ReservationTerminee>?>(terminees); });   // rejeu : aucun doublon, le central n'est plus lu
        Assert.Equal(1, lectures);
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'annulee' AND auteur = 'patient' AND montant_annonce IS NULL AND reservation_cle = patient_qarib_empreinte(@r)", ("r", r2)));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'annulee' AND auteur = 'signalement' AND utilisateur_id IS NULL AND montant_annonce IS NULL AND reservation_cle = patient_qarib_empreinte(@r)", ("r", r5)));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'annulee' AND auteur = 'inconnu' AND montant_annonce IS NULL AND reservation_cle = patient_qarib_empreinte(@r)", ("r", r3)));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE evenement = 'echue' AND auteur = 'echeance' AND montant_annonce IS NULL AND reservation_cle = patient_qarib_empreinte(@r)", ("r", r4)));
    }

    [FactSql]
    public async Task Une_erreur_du_journal_ne_bloque_jamais_l_action()
    {
        await using var cx = await copie.Source.OpenConnectionAsync();
        await using var tx = await cx.BeginTransactionAsync();
        var nom = "Essai-" + Guid.NewGuid().ToString("N")[..8];
        await using (var cmd = new NpgsqlCommand("INSERT INTO type_prestation (code, libelle, prix) VALUES ($1, $1, 1)", cx, tx))
        {
            cmd.Parameters.AddWithValue(nom);
            await cmd.ExecuteNonQueryAsync();
        }
        // Événement hors liste : refusé par la base, l'action en cours n'est pas annulée
        Assert.False(await JournalQaribSql.NoterAsync(cx, tx, null, "S-ERR", null, "evenement_inconnu", null, null, null, null, null, default));
        Assert.True(await JournalQaribSql.NoterAsync(cx, tx, null, "S-OK", null, "recue", null, null, null, null, null, default));
        await tx.CommitAsync();
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM type_prestation WHERE code = @c", ("c", nom)));
    }

    [FactSql]
    public async Task Tous_les_motifs_de_l_application_sont_acceptes_par_la_base()
    {
        await using var cx = await copie.Source.OpenConnectionAsync();
        await using var tx = await cx.BeginTransactionAsync();
        var u = await copie.Donnees.UtilisateurAsync();
        foreach (var m in RegleQarib.MotifsRefus)
            Assert.True(await JournalQaribSql.NoterAsync(cx, tx, null, "S-M", null, "non_conforme", m, "employe", u, null, null, default), m);
        foreach (var (code, _) in RegleRefusQarib.Motifs)
            Assert.True(await JournalQaribSql.NoterAsync(cx, tx, null, "S-M", null, "declinee", code, "employe", u, null, null, default), code);
        await tx.RollbackAsync();
    }

    [FactSql]
    public async Task Purge_apres_six_annees_civiles_seulement()
    {
        var stats = new StatistiquesQaribSql(copie.Source);
        await using (var cx = await copie.Source.OpenConnectionAsync())
        {
            await using var tx = await cx.BeginTransactionAsync();
            await JournalQaribSql.NoterAsync(cx, tx, null, "S-P1", null, "recue", null, null, null, null, null, default, DateTime.UtcNow.AddYears(-8));
            await JournalQaribSql.NoterAsync(cx, tx, null, "S-P2", null, "recue", null, null, null, null, null, default, DateTime.UtcNow.AddYears(-2));
            await tx.CommitAsync();
        }
        Assert.True(await stats.PurgerEvenementsAsync(5000) >= 1);
        Assert.Equal(0, await stats.PurgerEvenementsAsync(5000));
        Assert.Equal(0, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE survenu_le < now() - interval '7 years'"));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM patient_qarib_evenement WHERE survenu_le BETWEEN now() - interval '2 years 2 days' AND now() - interval '2 years' + interval '2 days'"));
    }

    [FactSql]
    public async Task Lecture_ventes_qarib_contre_autres_ordonnances_annulations_retours_et_perte()
    {
        var d = copie.Donnees;
        var u = await d.UtilisateurAsync("Employe Statistiques");
        var patient = await d.PatientAsync();
        var organisme = await d.InsererAsync("INSERT INTO organisme (code, nom) VALUES (@c, 'Organisme essai') RETURNING id", ("c", "OS" + Donnees.Suivant()));
        var medecin = await d.InsererAsync("INSERT INTO medecin (nom) VALUES ('Medecin essai') RETURNING id");
        var produit = await d.ProduitAsync();
        var lot = await d.LotAsync(produit, 100);
        await d.ExecuterAsync("UPDATE lot SET prix_achat_ht = 30 WHERE id = @l", ("l", lot));
        var ordMed = await d.InsererAsync("INSERT INTO ordonnance (patient_id, medecin_id, date_prescription) VALUES (@p, @m, current_date) RETURNING id", ("p", patient), ("m", medecin));
        var ordSans = await d.InsererAsync("INSERT INTO ordonnance (patient_id, date_prescription) VALUES (@p, current_date) RETURNING id", ("p", patient));

        async Task<long> Vente(string type, decimal total, long? ordonnance, string statut = "validee")
        {
            var id = await d.InsererAsync(
                "INSERT INTO vente (numero, utilisateur_id, patient_id, ordonnance_id, type, organisme_id, montant_total, part_patient, statut) VALUES (@n, @u, @p, @o, @t, @org, @m, @m, @s) RETURNING id",
                ("n", $"V-STAT-{Donnees.Suivant()}"), ("u", u), ("p", patient), ("o", ordonnance), ("t", type), ("org", type == "tiers_payant" ? organisme : null), ("m", total), ("s", statut));
            return id;
        }
        // Qarib : 2 ventes validées (une en tiers payant), 1 annulée ; autres : tiers payant, libre avec ordonnance + médecin ; hors famille : libre sans ordonnance, libre avec ordonnance sans médecin
        var q1 = await Vente("libre", 1000m, null);
        var q2 = await Vente("tiers_payant", 3000m, null);
        var q3 = await Vente("libre", 500m, null, "annulee");
        foreach (var q in new[] { q1, q2, q3 })
            await d.ExecuterAsync("INSERT INTO patient_retrait_local (reservation_id, vente_id, utilisateur_id) VALUES (@r, @v, @u)", ("r", Guid.NewGuid().ToString("D")), ("v", q), ("u", u));
        var a1 = await Vente("tiers_payant", 2000m, null);
        var a2 = await Vente("libre", 600m, ordMed);
        var a3 = await Vente("libre", 400m, ordMed, "annulee");
        await Vente("libre", 9999m, null);
        await Vente("libre", 8888m, ordSans);
        // Retours : un sur une vente Qarib (remboursé 200), un détruit sur une vente « autres » (3 boîtes à 30 = 90)
        var ligneQ = await d.LigneProduitAsync(q1, produit, lot, 2, 1000m);
        var ligneA = await d.LigneProduitAsync(a2, produit, lot, 3, 600m);
        var rq = await d.InsererAsync("INSERT INTO retour_client (vente_id, motif, utilisateur_id, valide_par, mode, montant_rembourse) VALUES (@v, 'motif essai', @u, @u, 'especes', 200) RETURNING id", ("v", q1), ("u", u));
        await d.InsererAsync("INSERT INTO retour_client_ligne (retour_id, ligne_vente_id, quantite, destination, montant) VALUES (@r, @l, 1, 'stock', 200) RETURNING id", ("r", rq), ("l", ligneQ));
        var ra = await d.InsererAsync("INSERT INTO retour_client (vente_id, motif, utilisateur_id, valide_par, mode, montant_rembourse) VALUES (@v, 'motif essai', @u, @u, 'avoir', 600) RETURNING id", ("v", a2), ("u", u));
        await d.InsererAsync("INSERT INTO retour_client_ligne (retour_id, ligne_vente_id, quantite, destination, montant) VALUES (@r, @l, 3, 'destruction', 600) RETURNING id", ("r", ra), ("l", ligneA));

        var stats = new StatistiquesQaribSql(copie.Source);
        var jour = DateOnly.FromDateTime(DateTime.Now);
        var l = await stats.LireAsync(new FiltreStatistiquesQarib(jour.AddDays(-1), jour.AddDays(1), u, "semaine"), avecNoms: true);
        Assert.Equal((2, 4000m, 1, 1, 1, 200m, 0m), (l.Qarib.Nombre, l.Qarib.VentesBrutes, l.Qarib.Annulees, l.Qarib.TiersPayant, l.Qarib.Retours, l.Qarib.MontantRendu, l.Qarib.Perte));
        Assert.Equal((2, 2600m, 1, 1, 1, 600m, 90m), (l.Autres.Nombre, l.Autres.VentesBrutes, l.Autres.Annulees, l.Autres.TiersPayant, l.Autres.Retours, l.Autres.MontantRendu, l.Autres.Perte));
        Assert.Equal(2 + 2 + 2, l.Ensemble.Nombre);   // les deux ventes hors famille comptent dans l'ensemble de la pharmacie
        Assert.Contains(l.Points, p => p.Famille == "qarib" && p.Nombre == 2);

        // Détail : lignes de la famille, perte à la valeur d'achat du lot, retours par famille
        var ventes = await stats.DetailAsync(new FiltreDetailQarib("ventes_qarib", jour.AddDays(-1), jour.AddDays(1), u, null, null, null, true), new DemandePage(1, 5));
        Assert.Equal(2, ventes.Total);
        var pertes = await stats.DetailAsync(new FiltreDetailQarib("pertes", jour.AddDays(-1), jour.AddDays(1), u, null, null, "autres", true), new DemandePage(1, 5));
        Assert.Equal(90m, Assert.Single(pertes.Lignes).Montant);
        var annulees = await stats.DetailAsync(new FiltreDetailQarib("ventes_annulees", jour.AddDays(-1), jour.AddDays(1), u, null, null, null, false), new DemandePage(1, 5));
        Assert.Equal(2, annulees.Total);
        Assert.All(annulees.Lignes, x => Assert.Null(x.Employe));
        _ = a1; _ = a3;
    }
}
