using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Patients;
using Pharma.Domain.Securite;

namespace Pharma.Infrastructure.Patients;

/// <summary>
/// Demandes d'accès et de rectification des patients (script 243) et inventaire des données personnelles d'un patient détenues par l'officine.
/// Inventaire (lu en lecture seule, une section par famille de tables) : fiche patient, accords SMS, proches rattachés, ventes (patient, « remis à »,
/// « pour »), ordonnances, restes d'ordonnance, ventes en instance, demandes « prévenir quand disponible », anciennes ordonnances délivrées, crédit,
/// avoirs, paiements, factures, mouvements du registre des psychotropes, autres traces (boîtes, forçages d'alerte, mouvements du tiroir).
/// Hors inventaire, faute de lien avec une fiche patient : dossiers Qarib (pseudonyme), journal des actions des employés.
/// </summary>
public sealed class DemandesDroitsPersonnesSql(NpgsqlDataSource db) : IDemandesDroitsPersonnes
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private const string Colonnes = """
        d.id, d.patient_id, trim(p.nom || ' ' || COALESCE(p.prenom, '')), d.nature, d.recue_le, d.echeance_le, d.identite_verifiee, d.objet, d.statut,
        d.acces_edite_le, d.traitee_le, ut.nom_complet, d.rectification, d.refus_motif, d.cree_le, uc.nom_complet
        """;

    private const string Jointures = """
        FROM demande_droit_personne d
        JOIN patient p ON p.id = d.patient_id
        LEFT JOIN utilisateur ut ON ut.id = d.traitee_par
        LEFT JOIN utilisateur uc ON uc.id = d.cree_par
        """;

    public async Task<long> CreerAsync(long patientId, string nature, DateOnly recueLe, DateOnly echeanceLe, string identiteVerifiee, string? objet,
        long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO demande_droit_personne (patient_id, nature, recue_le, echeance_le, identite_verifiee, objet, cree_par)
            VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING id
            """);
        cmd.Parameters.AddWithValue(patientId);
        cmd.Parameters.AddWithValue(nature);
        cmd.Parameters.Add(new NpgsqlParameter { Value = recueLe, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = echeanceLe, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.AddWithValue(identiteVerifiee);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)objet ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(utilisateurId);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<DemandeDroitPersonne?> LireAsync(long id, DateOnly aujourdhui, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} {Jointures} WHERE d.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r, aujourdhui) : null;
    }

    public async Task<Page<DemandeDroitPersonne>> PageAsync(FiltreDemandesDroits f, DemandePage page, CancellationToken ct = default)
    {
        const string conditions = """
            WHERE ($1::text IS NULL OR d.statut = $1)
              AND ($2::text IS NULL OR d.nature = $2)
              AND ($3::date IS NULL OR d.recue_le >= $3)
              AND ($4::date IS NULL OR d.recue_le <= $4)
              AND (NOT $5 OR (d.statut = 'recue' AND d.echeance_le < $6))
              AND ($7::bigint IS NULL OR d.patient_id = $7)
              AND ($8::text IS NULL OR p.nom ILIKE '%' || $8 || '%' OR COALESCE(p.prenom, '') ILIKE '%' || $8 || '%')
            """;
        void Parametres(NpgsqlCommand c)
        {
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Statut ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Nature ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.Add(new NpgsqlParameter { Value = f.Du is { } du ? du : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
            c.Parameters.Add(new NpgsqlParameter { Value = f.Au is { } au ? au : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
            c.Parameters.AddWithValue(f.EnRetard);
            c.Parameters.Add(new NpgsqlParameter { Value = f.Aujourdhui, NpgsqlDbType = NpgsqlDbType.Date });
            c.Parameters.Add(new NpgsqlParameter { Value = f.PatientId is { } pid ? pid : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Recherche ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        }

        await using var compte = db.CreateCommand($"SELECT count(*) {Jointures} {conditions}");
        Parametres(compte);
        var total = Convert.ToInt32(await compte.ExecuteScalarAsync(ct));

        var lignes = new List<DemandeDroitPersonne>();
        // Les demandes à traiter d'abord (échéance la plus proche en tête), puis les closes, la plus récente d'abord
        await using var cmd = db.CreateCommand($"""
            SELECT {Colonnes} {Jointures} {conditions}
            ORDER BY (d.statut = 'recue') DESC, CASE WHEN d.statut = 'recue' THEN d.echeance_le END ASC, d.recue_le DESC, d.id DESC
            OFFSET $9 LIMIT $10
            """);
        Parametres(cmd);
        cmd.Parameters.AddWithValue(page.Decalage);
        cmd.Parameters.AddWithValue(page.Taille);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) lignes.Add(Lire(r, f.Aujourdhui));
        return new Page<DemandeDroitPersonne>(lignes, total, page.Page, page.Taille);
    }

    private static DemandeDroitPersonne Lire(NpgsqlDataReader r, DateOnly aujourdhui)
    {
        string? T(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        DateTime? D(int i) => r.IsDBNull(i) ? null : r.GetDateTime(i);
        var echeance = r.GetFieldValue<DateOnly>(5);
        var statut = r.GetString(8);
        return new DemandeDroitPersonne(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateOnly>(4), echeance,
            r.GetString(6), T(7), statut, D(9), D(10), T(11), T(12), T(13), r.GetDateTime(14), T(15) ?? "",
            RegleDroitsPersonnes.JoursRestants(echeance, aujourdhui), RegleDroitsPersonnes.Delai(statut, echeance, aujourdhui));
    }

    public async Task MarquerEditionAsync(long id, DateTime quandUtc, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE demande_droit_personne SET acces_edite_le = $2 WHERE id = $1 AND statut = 'recue'");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.Add(new NpgsqlParameter { Value = quandUtc, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> CloturerAsync(long id, string statut, DateTime quandUtc, long utilisateurId, string? rectification, string? refusMotif,
        CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE demande_droit_personne SET statut = $2, traitee_le = $3, traitee_par = $4, rectification = $5, refus_motif = $6
            WHERE id = $1 AND statut = 'recue'
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(statut);
        cmd.Parameters.Add(new NpgsqlParameter { Value = quandUtc, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)rectification ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)refusMotif ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<CompteursDroitsPersonnes> CompterAsync(DateOnly aujourdhui, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT count(*) FILTER (WHERE echeance_le < $1),
                   count(*) FILTER (WHERE echeance_le >= $1 AND echeance_le <= $1 + $2::int)
            FROM demande_droit_personne WHERE statut = 'recue'
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = aujourdhui, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.AddWithValue(RegleDroitsPersonnes.JoursProche);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new CompteursDroitsPersonnes(Convert.ToInt32(r.GetInt64(0)), Convert.ToInt32(r.GetInt64(1)));
    }

    // ---- Inventaire des données personnelles ----

    public async Task<DonneesPatientEdition?> DonneesAsync(long patientId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        var sections = new List<SectionDonnees>();

        string nom;
        // 1. Identité, coordonnées, droits Chifa
        await using (var cmd = new NpgsqlCommand("""
            SELECT p.nom, p.prenom, p.date_naissance, p.telephone, p.email, p.num_assure, o.nom, cp.nom, p.est_chronique, p.date_fin_droit, p.lien,
                   trim(pr.nom || ' ' || COALESCE(pr.prenom, '')), p.plafond_credit, p.solde_credit, p.cree_le
            FROM patient p
            LEFT JOIN organisme o ON o.id = p.organisme_id
            LEFT JOIN centre_payeur cp ON cp.id = p.centre_payeur_id
            LEFT JOIN patient pr ON pr.id = p.assure_principal_id
            WHERE p.id = $1
            """, cnx))
        {
            cmd.Parameters.AddWithValue(patientId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            string? T(int i) => r.IsDBNull(i) ? null : r.GetString(i);
            nom = $"{r.GetString(0)} {T(1)}".Trim();
            sections.Add(new SectionDonnees("Identité, coordonnées et droits Chifa", ["Donnée", "Valeur"],
            [
                ["Nom", r.GetString(0)], ["Prénom", T(1) ?? ""], ["Date de naissance", Date(r, 2)], ["Téléphone", T(3) ?? ""], ["Adresse e-mail", T(4) ?? ""],
                ["N° d’assuré", T(5) ?? ""], ["Organisme", T(6) ?? ""], ["Centre payeur", T(7) ?? ""], ["Maladie chronique", r.GetBoolean(8) ? "oui" : "non"],
                ["Fin de droits Chifa", Date(r, 9)], ["Lien avec l’assuré principal", T(10) ?? ""], ["Assuré principal", T(11) ?? ""],
                ["Plafond de crédit", Da(r.GetDecimal(12))], ["Dette actuelle (crédit)", Da(r.GetDecimal(13))], ["Fiche créée le", Quand(r.GetDateTime(14))]
            ]));
        }

        // 2. Accords
        // Accord unique « par message » (SMS ou e-mail) et canaux choisis (script 254)
        sections.Add(await TableauAsync(cnx, "Accords (prévenir le patient)", ["Donnée", "Valeur"], """
            SELECT 'Accord pour être prévenu par message (SMS ou e-mail)', CASE WHEN consentement_sms THEN 'oui' ELSE 'non' END
            FROM patient WHERE id = $1
            UNION ALL SELECT 'Prévenir par SMS', CASE WHEN prevenir_sms THEN 'oui' ELSE 'non' END FROM patient WHERE id = $1
            UNION ALL SELECT 'Prévenir par e-mail', CASE WHEN prevenir_email THEN 'oui' ELSE 'non' END FROM patient WHERE id = $1
            UNION ALL SELECT 'Prévenir par appel', CASE WHEN prevenir_appel THEN 'oui' ELSE 'non' END FROM patient WHERE id = $1
            UNION ALL SELECT 'Accord donné le', COALESCE(to_char(consentement_sms_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), '') FROM patient WHERE id = $1
            UNION ALL SELECT 'Formulaire papier signé reçu', CASE WHEN formulaire_sms_recu THEN 'oui' ELSE 'non' END FROM patient WHERE id = $1
            UNION ALL SELECT 'Formulaire reçu le', COALESCE(to_char(formulaire_sms_recu_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), '') FROM patient WHERE id = $1
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Proches rattachés à cet assuré", ["Nom", "Lien"], """
            SELECT trim(nom || ' ' || COALESCE(prenom, '')), COALESCE(lien, '') FROM patient WHERE assure_principal_id = $1 ORDER BY nom, prenom
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Ventes (patient, personne qui récupère ou bénéficiaire)",
            ["Date", "Ticket", "Rôle", "Type", "Statut", "Total", "Part patient", "Part organisme", "Produits"], """
            SELECT to_char(v.date_vente AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), v.numero,
                   concat_ws(' + ', CASE WHEN v.patient_id = $1 THEN 'patient' END, CASE WHEN v.remis_a_patient_id = $1 THEN 'remis à' END,
                             CASE WHEN v.pour_patient_id = $1 THEN 'pour' END),
                   v.type, v.statut, to_char(v.montant_total, 'FM999G999G990D00'), to_char(v.part_patient, 'FM999G999G990D00'),
                   to_char(v.part_organisme, 'FM999G999G990D00'),
                   -- Produits seulement pour les soins de la personne elle-même (bénéficiaire, ou patient sans autre bénéficiaire) :
                   -- jamais les médicaments d'un autre patient qu'elle a seulement récupérés ou payés (revue du 2026-12-14)
                   CASE WHEN v.pour_patient_id = $1 OR (v.patient_id = $1 AND v.pour_patient_id IS NULL) THEN
                   COALESCE((SELECT string_agg(l.quantite || ' × ' || COALESCE(pr.nom_commercial, l.libelle, 'Prestation'), ' ; ' ORDER BY l.id)
                             FROM ligne_vente l LEFT JOIN produit pr ON pr.id = l.produit_id WHERE l.vente_id = v.id), '')
                   ELSE 'non communiqués (soins d''une autre personne)' END
            FROM vente v
            WHERE v.patient_id = $1 OR v.remis_a_patient_id = $1 OR v.pour_patient_id = $1
            ORDER BY v.date_vente, v.id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Ordonnances", ["Date de prescription", "N°", "Médecin", "Image de l’ordonnance gardée", "Texte lu gardé"], """
            SELECT COALESCE(to_char(o.date_prescription, 'DD/MM/YYYY'), ''), COALESCE(o.numero, ''), COALESCE(m.nom, ''),
                   CASE WHEN o.chemin_scan IS NOT NULL THEN 'oui' ELSE 'non' END, CASE WHEN o.texte_reconnu IS NOT NULL THEN 'oui' ELSE 'non' END
            FROM ordonnance o LEFT JOIN medecin m ON m.id = o.medecin_id WHERE o.patient_id = $1 ORDER BY o.date_prescription NULLS LAST, o.id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Restes d’ordonnance", ["Créé le", "Produit", "Prescrit", "Délivré", "Statut"], """
            SELECT to_char(r.cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY'), COALESCE(pr.nom_commercial, ''), r.quantite_prescrite::text,
                   r.quantite_delivree::text, r.statut
            FROM reste_ordonnance r LEFT JOIN produit pr ON pr.id = r.produit_id WHERE r.patient_id = $1 ORDER BY r.cree_le, r.id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Ventes en instance d’ordonnance", ["N°", "Statut", "Date limite", "Créée le"], """
            SELECT numero, statut, to_char(date_limite, 'DD/MM/YYYY'), to_char(cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY')
            FROM vente_instance WHERE patient_id = $1 ORDER BY cree_le, id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Demandes « prévenir quand disponible »", ["Demandée le", "Produit", "Quantité", "Statut", "Prévenu le", "Canal"], """
            SELECT to_char(d.cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY'), COALESCE(pr.nom_commercial, ''), d.quantite::text, d.statut,
                   COALESCE(to_char(d.prevenu_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY'), ''), COALESCE(d.prevenu_canal, '')
            FROM demande_patient d LEFT JOIN produit pr ON pr.id = d.produit_id WHERE d.patient_id = $1 ORDER BY d.cree_le, d.id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Anciennes ordonnances délivrées", ["Délivrée le", "N° de l’ordonnance"], """
            SELECT to_char(a.le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY'), COALESCE(o.numero, '')
            FROM delivrance_ancienne_ordonnance a LEFT JOIN ordonnance o ON o.id = a.ordonnance_id WHERE a.patient_id = $1 ORDER BY a.le, a.id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Crédit : mouvements de la dette", ["Date", "Mouvement", "Montant", "Dette après"], """
            SELECT to_char(cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), type, to_char(montant, 'FM999G999G990D00'),
                   to_char(solde_apres, 'FM999G999G990D00')
            FROM credit_mouvement WHERE patient_id = $1 ORDER BY id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Crédit : dette reprise à la mise en place", ["Montant"], """
            SELECT to_char(montant, 'FM999G999G990D00') FROM credit_ouverture WHERE patient_id = $1
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Avoir du patient", ["Date", "Sens", "Origine", "Montant"], """
            SELECT to_char(cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), sens, origine, to_char(montant, 'FM999G999G990D00')
            FROM avoir_mouvement WHERE patient_id = $1 ORDER BY id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Paiements enregistrés au nom du patient", ["Date", "Mode", "Montant", "N° de reçu"], """
            SELECT to_char(cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), mode, to_char(montant, 'FM999G999G990D00'),
                   COALESCE(numero_recu::text, '')
            FROM paiement WHERE patient_id = $1 ORDER BY id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Factures établies au nom du patient", ["N°", "Date", "Type", "Montant TTC", "Statut"], """
            SELECT numero, to_char(date_facture, 'DD/MM/YYYY'), type, to_char(montant_ttc, 'FM999G999G990D00'), statut
            FROM facture_client WHERE patient_id = $1 ORDER BY date_facture, id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Registre des psychotropes (mouvements liés au patient)", ["Date", "Mouvement", "Produit", "Quantité", "N° d’ordre"], """
            SELECT to_char(r.cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), r.type_mouvement, COALESCE(pr.nom_commercial, ''),
                   r.quantite::text, COALESCE(r.numero_ordre::text, '')
            FROM registre_psychotrope r LEFT JOIN lot l ON l.id = r.lot_id LEFT JOIN produit pr ON pr.id = l.produit_id
            WHERE r.patient_id = $1 ORDER BY r.id
            """, patientId, ct));

        sections.Add(await TableauAsync(cnx, "Autres traces liées au patient", ["Date", "Trace", "Détail"], """
            SELECT to_char(cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), 'Événement de boîte', type FROM boite_evenement WHERE patient_id = $1
            UNION ALL
            SELECT to_char(cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), 'Alerte psychotrope forcée', COALESCE(numero_ordonnance, '')
            FROM forcage_alerte_psychotrope WHERE patient_id = $1
            UNION ALL
            SELECT to_char(cree_le AT TIME ZONE current_setting('TimeZone'), 'DD/MM/YYYY HH24:MI'), 'Mouvement du tiroir-caisse', COALESCE(libelle, motif_libelle)
            FROM mouvement_tiroir WHERE patient_id = $1
            ORDER BY 1
            """, patientId, ct));

        return new DonneesPatientEdition(nom, sections);
    }

    private static async Task<SectionDonnees> TableauAsync(NpgsqlConnection cnx, string titre, string[] colonnes, string sql, long patientId, CancellationToken ct)
    {
        var lignes = new List<IReadOnlyList<string>>();
        await using var cmd = new NpgsqlCommand(sql, cnx);
        cmd.Parameters.AddWithValue(patientId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var ligne = new string[colonnes.Length];
            for (var i = 0; i < ligne.Length; i++) ligne[i] = r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i), Fr) ?? "";
            lignes.Add(ligne);
        }
        return new SectionDonnees(titre, colonnes, lignes);
    }

    private static string Date(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetFieldValue<DateOnly>(i).ToString("dd/MM/yyyy", Fr);
    private static string Quand(DateTime d) => d.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr);
    private static string Da(decimal m) => m.ToString("N2", Fr) + " DA";
}
