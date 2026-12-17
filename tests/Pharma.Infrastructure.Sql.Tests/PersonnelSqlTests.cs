using Pharma.Application.Personnel;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Personnel;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Script 262 sur la vraie base : avance sortie du tiroir (attendu de la caisse diminué, dépense « salaires » sans nom du membre) ou du
/// coffre, plafond et espèces revérifiés sous verrou, salaire versé moins les avances, annulations par écriture inverse.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class PersonnelSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    private static Pharma.Application.Commun.JournalDansTransaction Journal(long id) =>
        new("ouverture_caisse", "session_caisse", id, new Dictionary<string, object?>(), null);

    [FactSql]
    public async Task Avances_salaire_et_annulations_de_bout_en_bout()
    {
        var titulaire = await D.UtilisateurAsync();
        var poste = $"Caisse personnel {Donnees.Suivant()}";
        var session = await new FondsCaisseSql(copie.Source).OuvrirAsync(titulaire, poste, 3000m, null, Journal);
        var sessions = new SessionsCaisseSql(copie.Source);
        var coffre = await D.LireAsync<long>("SELECT id FROM compte_tresorerie WHERE type = 'coffre' ORDER BY id LIMIT 1");
        await D.LireAsync<long>("""
            INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, libelle, utilisateur_id)
            VALUES (@c, current_date, 'entree', 50000, 'encaissement', 'Fonds d''essai', @u) RETURNING id
            """, ("c", coffre), ("u", titulaire));
        var sql = new PersonnelSql(copie.Source);
        var membre = await sql.EnregistrerMembreAsync(new MembreAEcrire(null, $"Membre fictif {Donnees.Suivant()}", "Vendeur", null, 30000m, 1500m, null, true), titulaire);
        var jour = DateOnly.FromDateTime(DateTime.Today);

        // Avance du tiroir : bon « Avance au personnel », dépense « salaires », aucun nom ; l'attendu de la caisse baisse
        var avTiroir = await sql.AvancerAsync(new AvanceAEcrire(membre, jour, 1000m, "tiroir", session, poste, null, "note privée", titulaire, null, 1500m));
        Assert.Equal(-1000m, await sessions.VentesEspecesAsync(session));
        Assert.Equal("avance_personnel|depense|salaires|true", await D.LireAsync<string>("""
            SELECT concat_ws('|', t.motif_code, t.detail, t.categorie, (t.beneficiaire IS NULL AND t.libelle = 'Avance au personnel')::text)
            FROM personnel_avance a JOIN mouvement_tiroir t ON t.id = a.mouvement_tiroir_id WHERE a.id = @a
            """, ("a", avTiroir)));

        // Plafond du mois (1 500 DA) revérifié par la base ; espèces du tiroir aussi
        var plafond = await Assert.ThrowsAsync<RegleMetierException>(() =>
            sql.AvancerAsync(new AvanceAEcrire(membre, jour, 600m, "tresorerie", null, null, coffre, null, titulaire, null, 1500m)));
        Assert.Equal("montant", plafond.Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            sql.AvancerAsync(new AvanceAEcrire(membre, jour, 2500m, "tiroir", session, poste, null, null, titulaire, null, null)));

        // Avance du coffre : dépense « salaires » du compte
        var avCoffre = await sql.AvancerAsync(new AvanceAEcrire(membre, jour, 2000m, "tresorerie", null, null, coffre, null, titulaire, null, null));
        Assert.Equal("depense|salaires|sortie", await D.LireAsync<string>("""
            SELECT concat_ws('|', mt.nature, mt.categorie, mt.sens) FROM personnel_avance a JOIN mouvement_tresorerie mt ON mt.id = a.mouvement_tresorerie_id WHERE a.id = @a
            """, ("a", avCoffre)));
        var fiche = await sql.FicheAsync(membre, new DateOnly(jour.Year, jour.Month, 1));
        Assert.Equal((3000m, 3000m, 1500m), (fiche!.Membre.AvancesDuMois, fiche.Membre.AvancesNonRetenues, fiche.Membre.PlafondDuMois!.Value));

        // Salaire du mois : les 3 000 DA d'avances retenus, 27 000 DA versés du coffre ; un seul versement par mois
        var mois = new DateOnly(jour.Year, jour.Month, 1);
        var (versement, calcul) = await sql.VerserAsync(new VersementAEcrire(membre, mois, jour, 30000m, "tresorerie", null, null, coffre, null, titulaire));
        Assert.Equal((3000m, 27000m, 0m), (calcul.Retenue, calcul.Verse, calcul.Report));
        Assert.Equal(0m, (await sql.FicheAsync(membre, mois))!.Membre.AvancesNonRetenues);
        Assert.Equal("mois", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            sql.VerserAsync(new VersementAEcrire(membre, mois, jour, 30000m, "tresorerie", null, null, coffre, null, titulaire)))).Champ);

        // Avance déjà retenue : ne s'annule pas avant le versement ; versement annulé, l'argent revient au coffre
        await Assert.ThrowsAsync<RegleMetierException>(() => sql.AnnulerAvanceAsync(new AnnulationPersonnel(avTiroir, "Erreur", titulaire, session, poste, jour)));
        await sql.AnnulerVersementAsync(new AnnulationPersonnel(versement, "Erreur de salaire", titulaire, null, null, jour));
        Assert.Equal("encaissement|27000.00", await D.LireAsync<string>("""
            SELECT concat_ws('|', mt.nature, mt.montant) FROM personnel_versement v JOIN mouvement_tresorerie mt ON mt.id = v.annulation_tresorerie_id WHERE v.id = @v
            """, ("v", versement)));

        // Avance du tiroir annulée : écriture inverse du bon, l'attendu remonte ; la correction depuis la caisse reste refusée ailleurs
        await sql.AnnulerAvanceAsync(new AnnulationPersonnel(avTiroir, "Erreur de saisie", titulaire, session, poste, jour));
        Assert.Equal(0m, await sessions.VentesEspecesAsync(session));
        await Assert.ThrowsAsync<RegleMetierException>(() => sql.AnnulerAvanceAsync(new AnnulationPersonnel(avTiroir, "Encore", titulaire, session, poste, jour)));
        var apres = (await sql.FicheAsync(membre, mois))!;
        Assert.Equal((2000m, false), (apres.Membre.AvancesNonRetenues, apres.Membre.MoisVerse));
        Assert.Equal(2, apres.Avances.Count);
        Assert.NotNull(apres.Avances.Single(a => a.Id == avTiroir).AnnuleeLe);

        // État du mois et reçu
        var etat = await sql.EtatMensuelAsync(mois);
        Assert.Contains(etat.Lignes, l => l.Nom == fiche.Membre.Nom && l.AvancesDuMois == 2000m && !l.MoisVerse && l.Report == 2000m);
        var recu = await sql.RecuAvanceAsync(avCoffre);
        Assert.Equal((2000m, 2000m, false), (recu!.Montant, recu.ResteARetenir, recu.Annulee));
    }

    [FactSql]
    public async Task Nom_unique_et_compte_lie_une_seule_fois()
    {
        var titulaire = await D.UtilisateurAsync();
        var compte = await D.UtilisateurAsync();
        var sql = new PersonnelSql(copie.Source);
        var nom = $"Membre unique {Donnees.Suivant()}";
        await sql.EnregistrerMembreAsync(new MembreAEcrire(null, nom, null, compte, 20000m, null, null, true), titulaire);
        Assert.Equal("nom", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            sql.EnregistrerMembreAsync(new MembreAEcrire(null, " " + nom.ToUpperInvariant(), null, null, 20000m, null, null, true), titulaire))).Champ);
        Assert.Equal("compte", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            sql.EnregistrerMembreAsync(new MembreAEcrire(null, nom + " bis", null, compte, 20000m, null, null, true), titulaire))).Champ);
        Assert.DoesNotContain(await sql.ComptesSansFicheAsync(), c => c.UtilisateurId == compte);
        await sql.ModifierPlafondPourcentageAsync(40m, titulaire);
        Assert.Equal(40m, await sql.PlafondPourcentageAsync());
    }
    [FactSql]
    public async Task Service_ponctuel_paye_du_coffre_sans_nom_puis_annule_en_services()
    {
        var titulaire = await D.UtilisateurAsync();
        var coffre = await D.LireAsync<long>("SELECT id FROM compte_tresorerie WHERE type = 'coffre' ORDER BY id LIMIT 1");
        await D.LireAsync<long>("""
            INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, libelle, utilisateur_id)
            VALUES (@c, current_date, 'entree', 20000, 'encaissement', 'Fonds d''essai', @u) RETURNING id
            """, ("c", coffre), ("u", titulaire));
        var sql = new ServicesPonctuelsSql(copie.Source);
        var jour = DateOnly.FromDateTime(DateTime.Today);
        var nom = $"Personne fictive {Donnees.Suivant()}";
        var id = await sql.PayerAsync(new PaiementServiceAEcrire(jour, nom, "serrurerie", "porte", 3500m, "tresorerie", null, null, coffre, "clé", titulaire, null));
        Assert.Equal("depense|services|Paiement d’un service", await D.LireAsync<string>("""
            SELECT concat_ws('|', mt.nature, mt.categorie, mt.libelle) FROM paiement_service p JOIN mouvement_tresorerie mt ON mt.id = p.mouvement_tresorerie_id WHERE p.id = @p
            """, ("p", id)));
        Assert.Contains(nom, await sql.BeneficiairesAsync());
        var page = await sql.ListerAsync(jour, jour, new Pharma.Application.Commun.DemandePage(1, 10));
        Assert.Contains(page.Lignes, l => l.Id == id && l.Origine.Length > 0 && l.AnnuleeLe is null);
        await sql.AnnulerAsync(new AnnulationPersonnel(id, "Erreur de montant", titulaire, null, null, jour));
        Assert.Equal("encaissement|services|3500.00", await D.LireAsync<string>("""
            SELECT concat_ws('|', mt.nature, mt.categorie, mt.montant) FROM paiement_service p JOIN mouvement_tresorerie mt ON mt.id = p.annulation_tresorerie_id WHERE p.id = @p
            """, ("p", id)));
        await Assert.ThrowsAsync<RegleMetierException>(() => sql.AnnulerAsync(new AnnulationPersonnel(id, "Encore", titulaire, null, null, jour)));
        var recu = await sql.RecuAsync(id);
        Assert.Equal(("Serrurerie", true), (recu!.Service, recu.Annule));
    }

    [FactSql]
    public async Task Retour_en_tresorerie_garde_la_categorie_et_etat_d_un_mois_non_verse_sans_avances_suivantes()
    {
        var titulaire = await D.UtilisateurAsync();
        var coffre = await D.LireAsync<long>("SELECT id FROM compte_tresorerie WHERE type = 'coffre' ORDER BY id LIMIT 1");
        await D.LireAsync<long>("""
            INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, libelle, utilisateur_id)
            VALUES (@c, current_date, 'entree', 20000, 'encaissement', 'Fonds d''essai', @u) RETURNING id
            """, ("c", coffre), ("u", titulaire));
        var sql = new PersonnelSql(copie.Source);
        var nom = $"Membre état {Donnees.Suivant()}";
        var membre = await sql.EnregistrerMembreAsync(new MembreAEcrire(null, nom, null, null, 30000m, null, null, true), titulaire);
        var jour = DateOnly.FromDateTime(DateTime.Today);
        var mois = new DateOnly(jour.Year, jour.Month, 1);
        var moisPrecedent = mois.AddMonths(-1);
        // Avance du mois précédent (1 000) et du mois en cours (2 000) : l'état du mois précédent, non versé, ne compte que la première
        await sql.AvancerAsync(new AvanceAEcrire(membre, moisPrecedent.AddDays(4), 1000m, "tresorerie", null, null, coffre, null, titulaire, null, null));
        var avance = await sql.AvancerAsync(new AvanceAEcrire(membre, jour, 2000m, "tresorerie", null, null, coffre, null, titulaire, null, null));
        var etat = await sql.EtatMensuelAsync(moisPrecedent);
        Assert.Equal(1000m, Assert.Single(etat.Lignes, l => l.Nom == nom).Report);
        await sql.AnnulerAvanceAsync(new AnnulationPersonnel(avance, "Erreur de saisie", titulaire, null, null, jour));
        Assert.Equal("encaissement|salaires", await D.LireAsync<string>("""
            SELECT concat_ws('|', mt.nature, mt.categorie) FROM personnel_avance a JOIN mouvement_tresorerie mt ON mt.id = a.annulation_tresorerie_id WHERE a.id = @a
            """, ("a", avance)));
    }

    [FactSql]
    public async Task Avance_retenue_non_annulable_meme_si_une_avance_plus_recente_reste_a_retenir()
    {
        // Revue du 2026-12-17 : A1 (1 000) retenue sur le salaire du mois précédent, puis A2 (1 000) : il reste 1 000 à retenir, mais c'est A2 ;
        // les retenues remboursent les avances les plus anciennes d'abord, A1 ne s'annule pas, A2 si
        var titulaire = await D.UtilisateurAsync();
        var coffre = await D.LireAsync<long>("SELECT id FROM compte_tresorerie WHERE type = 'coffre' ORDER BY id LIMIT 1");
        await D.LireAsync<long>("""
            INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, libelle, utilisateur_id)
            VALUES (@c, current_date, 'entree', 40000, 'encaissement', 'Fonds d''essai', @u) RETURNING id
            """, ("c", coffre), ("u", titulaire));
        var sql = new PersonnelSql(copie.Source);
        var membre = await sql.EnregistrerMembreAsync(new MembreAEcrire(null, $"Membre ordre {Donnees.Suivant()}", null, null, 30000m, null, null, true), titulaire);
        var jour = DateOnly.FromDateTime(DateTime.Today);
        var moisPrecedent = new DateOnly(jour.Year, jour.Month, 1).AddMonths(-1);
        var a1 = await sql.AvancerAsync(new AvanceAEcrire(membre, moisPrecedent.AddDays(4), 1000m, "tresorerie", null, null, coffre, null, titulaire, null, null));
        var (_, calcul) = await sql.VerserAsync(new VersementAEcrire(membre, moisPrecedent, jour, 30000m, "tresorerie", null, null, coffre, null, titulaire));
        Assert.Equal(1000m, calcul.Retenue);
        var a2 = await sql.AvancerAsync(new AvanceAEcrire(membre, jour, 1000m, "tresorerie", null, null, coffre, null, titulaire, null, null));
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => sql.AnnulerAvanceAsync(new AnnulationPersonnel(a1, "Erreur", titulaire, null, null, jour)));
        Assert.Equal("motif", refus.Champ);
        await sql.AnnulerAvanceAsync(new AnnulationPersonnel(a2, "Erreur de saisie", titulaire, null, null, jour));
    }
}
