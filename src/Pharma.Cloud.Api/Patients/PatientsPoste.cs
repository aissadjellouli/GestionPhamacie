using Npgsql;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Routes de Tracodex Qarib « ordonnance et réservation » pour le poste d'une officine (certificat et jeton de l'officine, comme GET /api/v1/gardes) : accès aux
/// fonctions <c>cloud_poste_patient_*</c> des scripts centraux 091, 092 et 093. L'officine est celle du certificat (posée par l'API puis revérifiée par la base),
/// jamais un champ de la demande. Aucune règle ici : états, délais, cascade, codes et refus sont dans la base. Aucune donnée de santé dans les journaux.
/// </summary>
public static class PatientsPoste
{
    private static async Task<T> DansOfficineAsync<T>(NpgsqlDataSource db, Guid officine, Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> action, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await using (var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx))
        {
            poser.Parameters.AddWithValue(officine.ToString("D"));
            await poser.ExecuteScalarAsync(ct);
        }
        var resultat = await action(cnx, tx);
        await tx.CommitAsync(ct);
        return resultat;
    }

    private static NpgsqlCommand Commande(NpgsqlConnection cnx, NpgsqlTransaction tx, string sql, params object?[] valeurs)
    {
        var cmd = new NpgsqlCommand(sql, cnx, tx);
        foreach (var v in valeurs) cmd.Parameters.Add(new NpgsqlParameter { Value = v ?? DBNull.Value });
        return cmd;
    }

    private static NpgsqlParameter Param<T>(T? valeur, NpgsqlTypes.NpgsqlDbType type) where T : struct => new() { NpgsqlDbType = type, Value = valeur is null ? DBNull.Value : valeur };

    private static T? Lire<T>(NpgsqlDataReader r, int i) where T : struct => r.IsDBNull(i) ? null : r.GetFieldValue<T>(i);

    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    // ---------------------------------------------------------------------------------------------------------------- état, charte, file

    public static Task<EtatQaribCentralDto> EtatAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, """
                SELECT service_ouvert, charte_version_exigee, charte_version_courante, officine_adherente, delai_choix_minutes, delai_proposition_minutes, delai_confirmation_minutes
                FROM cloud_poste_patient_etat($1)
                """, certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("état Qarib");
            return new EtatQaribCentralDto(r.GetBoolean(0), Lire<int>(r, 1), Lire<int>(r, 2), r.GetBoolean(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6));
        }, ct);

    public static Task<CharteQaribCentralDto?> CharteAsync(NpgsqlDataSource db, Guid officine, string certificat, string? langue, CancellationToken ct) =>
        DansOfficineAsync<CharteQaribCentralDto?>(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT version, langue, texte, empreinte FROM cloud_poste_patient_charte($1, $2)", certificat, Vitrine.VitrinePoste.Langue(langue));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? new CharteQaribCentralDto(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3)) : null;
        }, ct);

    public static Task<FileQaribCentralDto> FileAsync(NpgsqlDataSource db, Guid officine, string certificat, DateTimeOffset? depuis, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, """
                SELECT type, dossier_id, complement_id, reservation_id, libelle_patient, prenom, rang_choix, cle_id, enveloppe_empreinte, taille_octets, efface_avant, etat, echeance, modifie_le
                FROM cloud_poste_patient_file($1, $2)
                """, certificat);
            cmd.Parameters.Add(Param(depuis, NpgsqlTypes.NpgsqlDbType.TimestampTz));
            var liste = new List<ElementFileQaribCentralDto>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new ElementFileQaribCentralDto(r.GetString(0), r.GetGuid(1), Lire<long>(r, 2), Lire<Guid>(r, 3), Texte(r, 4), Texte(r, 5), Lire<short>(r, 6), Texte(r, 7), Texte(r, 8),
                    Lire<int>(r, 9), Lire<DateTimeOffset>(r, 10), Texte(r, 11), Lire<DateTimeOffset>(r, 12), r.GetFieldValue<DateTimeOffset>(13)));
            return new FileQaribCentralDto(liste);
        }, ct);

    // ---------------------------------------------------------------------------------------------------------------- enveloppe, accusés

    /// <summary>Enveloppe chiffrée destinée à l'officine : statut ok (octets), inconnu ou efface. Le central ne peut pas la lire.</summary>
    public static Task<(string Statut, byte[]? Contenu, string? Empreinte, string? CleId)> EnveloppeAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut, contenu, empreinte, cle_id FROM cloud_poste_patient_enveloppe($1, $2)", certificat, dossier);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("enveloppe Qarib");
            return (r.GetString(0), r.IsDBNull(1) ? null : r.GetFieldValue<byte[]>(1), Texte(r, 2), Texte(r, 3));
        }, ct);

    public static Task<string> AccuserAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, string empreinte, CancellationToken ct) =>
        StatutAsync(db, officine, "SELECT statut FROM cloud_poste_patient_accuser($1, $2, $3)", [certificat, dossier, empreinte], ct);

    public static Task<string> EffacementAccuserAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, CancellationToken ct) =>
        StatutAsync(db, officine, "SELECT statut FROM cloud_poste_patient_effacement_accuser($1, $2)", [certificat, dossier], ct);

    public static Task<string> PrendreAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, long employe, CancellationToken ct) =>
        StatutAsync(db, officine, "SELECT statut FROM cloud_poste_patient_prendre($1, $2, $3)", [certificat, dossier, employe], ct);

    public static Task<string> RetraitConsommerAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid reservation, string reference, long employe, CancellationToken ct) =>
        StatutAsync(db, officine, "SELECT statut FROM cloud_poste_patient_retrait_consommer($1, $2, $3, $4)", [certificat, reservation, reference, employe], ct);

    /// <summary>Autorise la lecture d'un QR d'activation (service ouvert, forme du jeton, limite par officine) ; le jeton n'est gardé nulle part.</summary>
    public static Task<string> ActivationLireAutoriseAsync(NpgsqlDataSource db, Guid officine, string certificat, string jeton, long employe, CancellationToken ct) =>
        StatutAsync(db, officine, "SELECT statut FROM cloud_poste_patient_activation_lire($1, $2, $3)", [certificat, jeton, employe], ct);

    private static Task<string> StatutAsync(NpgsqlDataSource db, Guid officine, string sql, object?[] valeurs, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, sql, valeurs);
            return (await cmd.ExecuteScalarAsync(ct)) as string ?? throw new Reception.ReponseCentraleVideException("Qarib");
        }, ct);

    // ---------------------------------------------------------------------------------------------------------------- jugement, lignes, signalement

    public static Task<JugerQaribCentralDto> JugerAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, JugerQaribRequete d, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut, etat_dossier, compte FROM cloud_poste_patient_juger($1, $2, $3, $4, $5, $6, $7)",
                certificat, dossier, d.Decision, d.Motif, d.Employe, d.BasculeAuto, d.Commentaire);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("jugement Qarib");
            return new JugerQaribCentralDto(r.GetString(0), Texte(r, 1), Lire<bool>(r, 2));
        }, ct);

    public static Task<DesignerLignesQaribCentralDto> DesignerLignesAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, DesignerLignesQaribRequete d, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            // Forme attendue par la base : [{libelle, quantite, produit_id|null, disponible, prix|null}] ; aucun autre membre
            var json = System.Text.Json.JsonSerializer.Serialize(d.Lignes.Select(l => new Dictionary<string, object?>
            {
                ["libelle"] = l.Libelle, ["quantite"] = l.Quantite, ["produit_id"] = l.ProduitId, ["disponible"] = l.Disponible, ["prix"] = l.Prix
            }));
            await using var cmd = Commande(c, t, "SELECT statut, etat_dossier, nb_disponibles, nb_manquants, nb_a_voir_comptoir FROM cloud_poste_patient_designer_lignes($1, $2, $3::jsonb, $4)",
                certificat, dossier, json, d.Employe);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("lignes Qarib");
            return new DesignerLignesQaribCentralDto(r.GetString(0), Texte(r, 1), Lire<int>(r, 2), Lire<int>(r, 3), Lire<int>(r, 4));
        }, ct);

    public static Task<DeclinerQaribCentralDto> DeclinerAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, DeclinerQaribRequete d, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut FROM cloud_poste_patient_decliner($1, $2, $3, $4)", certificat, dossier, d.Motif, d.Employe);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("refus à la réception Qarib");
            return new DeclinerQaribCentralDto(r.GetString(0));
        }, ct);

    public static Task<SignalerQaribCentralDto> SignalerAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, SignalerQaribRequete d, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut, signalement_id FROM cloud_poste_patient_signaler($1, $2, $3, $4, $5)", certificat, dossier, d.Motif, d.Commentaire, d.Employe);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("signalement Qarib");
            return new SignalerQaribCentralDto(r.GetString(0), Lire<long>(r, 1));
        }, ct);

    // ---------------------------------------------------------------------------------------------------------------- proposition, compléments

    /// <summary>Manquants, échéance et officines proposables d'un dossier en proposition (script 092 et 093) ; hors proposition : statut « etat » ou « inconnu », listes vides.</summary>
    public static Task<PropositionQaribCentralDto> PropositionAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            string statut = "inconnu";
            DateTimeOffset? echeance = null;
            var manquants = new List<LigneManquanteQaribCentralDto>();
            await using (var cmd = Commande(c, t, "SELECT statut, echeance, ligne, libelle, quantite, cle FROM cloud_poste_patient_proposition($1, $2)", certificat, dossier))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct))
                {
                    statut = r.GetString(0);
                    echeance = Lire<DateTimeOffset>(r, 1);
                    if (!r.IsDBNull(2)) manquants.Add(new LigneManquanteQaribCentralDto(r.GetInt16(2), r.GetString(3), r.GetInt32(4), Texte(r, 5)));
                }
            var officines = new List<OfficineProposableQaribCentralDto>();
            if (statut == "ok")
            {
                await using var cmd = Commande(c, t, """
                    SELECT officine_id, nom, adresse, commune, wilaya_code, wilaya_nom, distance_km, est_choix_patient, rang_choix, reseau, nb_lignes, couvre_tout, hors_wilaya, lignes
                    FROM cloud_poste_patient_officines_proposables($1, $2)
                    """, certificat, dossier);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    officines.Add(new OfficineProposableQaribCentralDto(r.GetGuid(0), r.GetString(1), Texte(r, 2), Texte(r, 3), Texte(r, 4), Texte(r, 5), Lire<decimal>(r, 6), r.GetBoolean(7),
                        Lire<short>(r, 8), Texte(r, 9), r.GetInt32(10), r.GetBoolean(11), r.GetBoolean(12), r.GetFieldValue<short[]>(13).Select(x => (int)x).ToList()));
            }
            return new PropositionQaribCentralDto(statut, echeance, manquants, officines);
        }, ct);

    public static Task<ProposerQaribCentralDto> ProposerAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid dossier, ProposerQaribCentralRequete d, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut, etat_complement, accord_requis FROM cloud_poste_patient_proposer($1, $2, $3, $4)", certificat, dossier, d.OfficineId, d.Employe);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("proposition Qarib");
            return new ProposerQaribCentralDto(r.GetString(0), Texte(r, 1), Texte(r, 2));
        }, ct);

    public static Task<ComplementsQaribCentralDto> ComplementsAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            var parId = new Dictionary<long, (ComplementQaribCentralDto Entete, List<LigneManquanteQaribCentralDto> Lignes)>();
            var ordre = new List<long>();
            await using var cmd = Commande(c, t, """
                SELECT complement_id, dossier_id, libelle_patient, prenom, etat, recu_le, echeance, ligne, libelle, quantite, cle FROM cloud_poste_patient_complements($1)
                """, certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var id = r.GetInt64(0);
                if (!parId.TryGetValue(id, out var e))
                {
                    e = (new ComplementQaribCentralDto(id, r.GetGuid(1), Texte(r, 2), r.GetString(3), r.GetString(4), r.GetFieldValue<DateTimeOffset>(5), Lire<DateTimeOffset>(r, 6), []), []);
                    parId[id] = e;
                    ordre.Add(id);
                }
                e.Lignes.Add(new LigneManquanteQaribCentralDto(r.GetInt16(7), r.GetString(8), r.GetInt32(9), Texte(r, 10)));
            }
            return new ComplementsQaribCentralDto(ordre.Select(i => parId[i].Entete with { Lignes = parId[i].Lignes }).ToList());
        }, ct);

    public static Task<RepondreComplementQaribCentralDto> RepondreComplementAsync(NpgsqlDataSource db, Guid officine, string certificat, long complement, RepondreComplementQaribRequete d, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            // Forme attendue par la base : [{ligne, produit_id, prix}] ; absent pour un refus
            var json = d.Lignes is null ? null : System.Text.Json.JsonSerializer.Serialize(d.Lignes.Select(l => new Dictionary<string, object?>
            {
                ["ligne"] = l.Ligne, ["produit_id"] = l.ProduitId, ["prix"] = l.Prix
            }));
            await using var cmd = Commande(c, t, "SELECT statut, etat_dossier FROM cloud_poste_patient_complement_repondre($1, $2, $3, $4, $5::jsonb, $6)",
                certificat, complement, d.Confirme, d.Motif, json, d.Employe);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("réponse au complément Qarib");
            return new RepondreComplementQaribCentralDto(r.GetString(0), Texte(r, 1));
        }, ct);

    // ---------------------------------------------------------------------------------------------------------------- retrait, activation

    public static Task<RetraitOuvrirQaribCentralDto> RetraitOuvrirAsync(NpgsqlDataSource db, Guid officine, string certificat, string code, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            string statut = "inconnu";
            Guid? reservation = null;
            string? role = null, prenom = null;
            DateTimeOffset? expire = null;
            var lignes = new List<LigneRetraitQaribCentralDto>();
            await using var cmd = Commande(c, t, "SELECT statut, reservation_id, role, prenom, expire_le, ligne, produit_id, quantite, prix FROM cloud_poste_patient_retrait_ouvrir($1, $2)", certificat, code);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                statut = r.GetString(0);
                reservation = Lire<Guid>(r, 1);
                role = Texte(r, 2);
                prenom = Texte(r, 3);
                expire = Lire<DateTimeOffset>(r, 4);
                if (!r.IsDBNull(5)) lignes.Add(new LigneRetraitQaribCentralDto(r.GetInt16(5), r.GetInt64(6), r.GetInt32(7), r.GetDecimal(8)));
            }
            return new RetraitOuvrirQaribCentralDto(statut, reservation, role, prenom, expire, lignes);
        }, ct);

    // ---------------------------------------------------------------------------------------------------------------- réservations d'un dossier, annulation sans encaissement (script 096)

    /// <summary>Réservations actives de CETTE officine pour un dossier, ou toutes si aucun dossier (fin du code, limite, lignes avec leur prix annoncé) ; liste vide si rien d'actif. Jamais le code, jamais la photo.</summary>
    public static Task<ReservationsQaribCentralDto> ReservationsAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid? dossier, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            var statut = "aucune";
            var parId = new Dictionary<Guid, ReservationQaribCentralDto>();
            var ordre = new List<Guid>();
            await using var cmd = Commande(c, t, "SELECT statut, reservation_id, dossier_id, role, prenom, code_fin, expire_le, ligne, produit_id, quantite, prix FROM cloud_poste_patient_reservations($1, $2::uuid)", certificat, dossier);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                statut = r.GetString(0);
                if (r.IsDBNull(1)) continue;
                var id = r.GetGuid(1);
                if (!parId.TryGetValue(id, out var e))
                {
                    e = new ReservationQaribCentralDto(id, r.GetGuid(2), r.GetString(3), Texte(r, 4), Texte(r, 5), r.GetFieldValue<DateTimeOffset>(6), []);
                    parId[id] = e;
                    ordre.Add(id);
                }
                if (!r.IsDBNull(7)) e.Lignes.Add(new LigneRetraitQaribCentralDto(r.GetInt16(7), r.GetInt64(8), r.GetInt32(9), r.GetDecimal(10)));
            }
            return new ReservationsQaribCentralDto(statut, ordre.Select(i => parId[i]).ToList());
        }, ct);

    /// <summary>Réservations annulées ou échues de CETTE officine depuis une date (script 101) : auteur de la fin et employé ; jamais de donnée du patient.</summary>
    public static Task<ReservationsTermineesQaribCentralDto> ReservationsTermineesAsync(NpgsqlDataSource db, Guid officine, string certificat, DateTimeOffset? depuis, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            var lignes = new List<ReservationTermineeQaribCentralDto>();
            await using var cmd = Commande(c, t, "SELECT reservation_id, dossier_id, etat, fin_auteur, fin_employe, fin_le FROM cloud_poste_patient_reservations_terminees($1, $2::timestamptz)", certificat, depuis?.UtcDateTime is { } debut ? DateTime.SpecifyKind(debut, DateTimeKind.Utc) : null);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lignes.Add(new ReservationTermineeQaribCentralDto(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), Lire<long>(r, 4), r.GetFieldValue<DateTimeOffset>(5)));
            return new ReservationsTermineesQaribCentralDto(lignes);
        }, ct);

    /// <summary>Annule une réservation non encaissée (le patient n'est pas venu) : statut, état du dossier ensuite, suite du compteur des non retirées (aucune, rappel, suspension).</summary>
    public static Task<AnnulerReservationQaribCentralDto> AnnulerReservationAsync(NpgsqlDataSource db, Guid officine, string certificat, Guid reservation, long employe, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut, etat_dossier, suite FROM cloud_poste_patient_reservation_annuler($1, $2, $3)", certificat, reservation, employe);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("annulation d'une réservation Qarib");
            return new AnnulerReservationQaribCentralDto(r.GetString(0), Texte(r, 1), Texte(r, 2));
        }, ct);

    /// <summary>Enregistre la demande d'activation (le jeton part dans la file du relais, vidé à l'accusé). Statuts : ok (avec le numéro), format, ferme.</summary>
    public static Task<(string Statut, long? Activation)> ActiverAsync(NpgsqlDataSource db, Guid officine, string certificat, string jeton, long employe, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut, activation_id FROM cloud_poste_patient_activer($1, $2, $3)", certificat, jeton, employe);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("activation Qarib");
            return (r.GetString(0), Lire<long>(r, 1));
        }, ct);

    /// <summary>État d'une activation demandée par cette officine : en_attente, actif, refuse, expire (statut « inconnu » sinon).</summary>
    public static Task<(string Statut, string? Etat)> ActivationEtatAsync(NpgsqlDataSource db, Guid officine, string certificat, long activation, CancellationToken ct) =>
        DansOfficineAsync(db, officine, async (c, t) =>
        {
            await using var cmd = Commande(c, t, "SELECT statut, etat FROM cloud_poste_patient_activation_etat($1, $2)", certificat, activation);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new Reception.ReponseCentraleVideException("état d'activation Qarib");
            return (r.GetString(0), Texte(r, 1));
        }, ct);
}
