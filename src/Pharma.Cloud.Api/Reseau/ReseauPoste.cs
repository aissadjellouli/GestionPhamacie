using Npgsql;
using NpgsqlTypes;
using Pharma.Cloud.Api.Reception;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Reseau;

/// <summary>
/// Réseau d'officines, stock du groupe du titulaire (lot RS2, script central 046) : recherche d'un produit dans les autres officines du
/// groupe et journal des consultations du stock de l'officine. Officine = celle du certificat (posée par l'API puis revérifiée par la
/// base), jamais un champ de la demande. Toutes les règles (groupe, appartenance au réseau seule depuis le script 076, restrictions, limites, journal) sont dans
/// la base.
/// </summary>
public static class ReseauPoste
{
    public static async Task<ReponseReseauGroupeDto> RechercherGroupeAsync(NpgsqlDataSource db, Guid officine, string certificat,
        DemandeReseauGroupeDto d, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var lignes = new List<DisponibiliteReseauDto>();
        var statut = "ok";
        await using (var cmd = new NpgsqlCommand("""
            SELECT statut, officine_id, nom, telephone, wilaya_code, commune, resultat, quantite, peremption_proche, maj_le
            FROM cloud_poste_reseau_groupe($1, $2, $3, $4)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.NumEnregistrement) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.CodeBarre) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(d.Quantite);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                statut = r.GetString(0);
                if (statut != "ok") break;
                lignes.Add(new DisponibiliteReseauDto(r.GetGuid(1), r.IsDBNull(2) ? "Officine" : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6),
                    r.IsDBNull(7) ? null : r.GetInt32(7), r.IsDBNull(8) ? null : r.GetFieldValue<DateOnly>(8),
                    r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9)));
            }
        }
        await tx.CommitAsync(ct);
        return new ReponseReseauGroupeDto(statut, lignes);
    }

    /// <summary>
    /// Lot RS4 (script central 062) : recherche dans UN réseau de l'officine du certificat. Toutes les règles (interrupteur de l'éditeur,
    /// adhésion, charte, limites, plafond, catégorie du produit, journal) sont dans la base ; la réponse est oui/non seulement.
    /// </summary>
    public static async Task<ReponseReseauZoneDto> RechercherZoneAsync(NpgsqlDataSource db, Guid officine, string certificat,
        DemandeReseauZoneDto d, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var lignes = new List<OfficineZoneDto>();
        var statut = "ok";
        await using (var cmd = new NpgsqlCommand("""
            SELECT statut, nom, telephone, adresse, wilaya_code, commune, zone, distance_km, maj_le, resultat
            FROM cloud_poste_reseau_zone($1, $2, $3, $4, $5)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.Reseau) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.NumEnregistrement) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.CodeBarre) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(d.Quantite);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                statut = r.GetString(0);
                if (statut != "ok") break;
                lignes.Add(new OfficineZoneDto(r.IsDBNull(1) ? "Officine" : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6),
                    r.IsDBNull(7) ? null : r.GetDecimal(7), r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8),
                    r.IsDBNull(9) ? "disponible" : r.GetString(9)));
            }
        }
        await tx.CommitAsync(ct);
        return new ReponseReseauZoneDto(statut, lignes);
    }

    /// <summary>« Go stock réseau » (script central 130) : officines du groupe du titulaire qui ont ouvert la liste de leur stock.</summary>
    public static async Task<List<OfficineStockGroupeDto>> OfficinesStockGroupeAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var lignes = new List<OfficineStockGroupeDto>();
        await using (var cmd = new NpgsqlCommand("SELECT officine_id, nom, wilaya_code, commune, maj_le FROM cloud_poste_reseau_groupe_stock_officines($1)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lignes.Add(new OfficineStockGroupeDto(r.GetGuid(0), r.IsDBNull(1) ? "Officine" : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4)));
        }
        await tx.CommitAsync(ct);
        return lignes;
    }

    /// <summary>
    /// Script central 130 : une page de la liste du stock d'une officine du groupe qui l'a ouverte. Toutes les règles (groupe confirmé, réglage,
    /// réserve, exclusions, niveau de détail, journal des pages vues) sont dans la base ; refus identique dans tous les cas (non_autorise).
    /// </summary>
    public static async Task<ReponseStockGroupeDto> StockGroupeAsync(NpgsqlDataSource db, Guid officine, string certificat, DemandeStockGroupeDto d,
        CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var lignes = new List<LigneStockGroupeDto>();
        var statut = "non_autorise";
        long total = 0;
        await using (var cmd = new NpgsqlCommand("""
            SELECT statut, total, nom, dosage, forme, quantite, peremption_proche, maj_le
            FROM cloud_poste_reseau_groupe_stock($1, $2, $3, $4, $5)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.AddWithValue(d.Officine);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.Filtre) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(Math.Clamp(d.Page, 1, 10_000));
            cmd.Parameters.AddWithValue(Math.Clamp(d.Taille, 5, 50));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                statut = r.GetString(0);
                // « vide » au-delà de la dernière page (script central 136) : le vrai total est gardé, le poste revient à la dernière page
                if (statut == "vide" && !r.IsDBNull(1)) total = r.GetInt64(1);
                if (statut != "ok") break;
                total = r.GetInt64(1);
                lignes.Add(new LigneStockGroupeDto(r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetInt32(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateOnly>(6),
                    r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7)));
            }
        }
        await tx.CommitAsync(ct);
        return new ReponseStockGroupeDto(statut, total, statut == "ok" ? lignes : []);
    }

    /// <summary>Script central 130 : pages de la liste du stock de l'officine du certificat vues par les autres officines du groupe.</summary>
    public static async Task<PageVuesStockGroupeDto> VuesStockGroupeAsync(NpgsqlDataSource db, Guid officine, string certificat, int page, int taille,
        CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var lignes = new List<VueStockGroupeDto>();
        long total = 0;
        await using (var cmd = new NpgsqlCommand("SELECT total, le, officine, page, filtre FROM cloud_poste_reseau_groupe_stock_vues($1, $2, $3)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.AddWithValue(page);
            cmd.Parameters.AddWithValue(taille);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                total = r.GetInt64(0);
                lignes.Add(new VueStockGroupeDto(r.GetFieldValue<DateTimeOffset>(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt32(3), r.GetBoolean(4)));
            }
        }
        await tx.CommitAsync(ct);
        return new PageVuesStockGroupeDto(total, lignes);
    }

    /// <summary>
    /// « Go cascade » (script central 067) : recherche en cascade dans tous les réseaux de l'officine du certificat (groupe, réseaux privés,
    /// commune, daïra, wilaya, région, national ; une officine interrogée une seule fois). Toutes les règles sont dans la base ; lignes « ok »
    /// (officines), « saute » (niveaux non interrogés), « vide » (aucune officine), ou un refus global.
    /// </summary>
    public static async Task<ReponseReseauCascadeDto> RechercherCascadeAsync(NpgsqlDataSource db, Guid officine, string certificat,
        DemandeReseauCascadeDto d, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var officines = new List<OfficineCascadeDto>();
        var sautes = new List<NiveauSauteDto>();
        var statut = "ok";
        Guid? recherche = null;
        await using (var cmd = new NpgsqlCommand("""
            SELECT statut, niveau, reseau, libelle, raison, nom, telephone, adresse, wilaya_code, commune, distance_km, resultat, quantite,
                   peremption_proche, maj_le, recherche_id
            FROM cloud_poste_reseau_cascade($1, $2, $3, $4, $5, $6, $7)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.NumEnregistrement) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.CodeBarre) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(d.Quantite);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.LieuType) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.Lieu) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)d.Precedente ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var s = r.GetString(0);
                recherche ??= r.IsDBNull(15) ? null : r.GetGuid(15);
                string? Texte(int i) => r.IsDBNull(i) ? null : r.GetString(i);
                switch (s)
                {
                    case "ok":
                        officines.Add(new OfficineCascadeDto(r.GetString(1), Texte(2), Texte(3), Texte(5) ?? "Officine", Texte(6), Texte(7), Texte(8), Texte(9),
                            r.IsDBNull(10) ? null : r.GetDecimal(10), r.GetString(11), r.IsDBNull(12) ? null : r.GetInt32(12),
                            r.IsDBNull(13) ? null : r.GetFieldValue<DateOnly>(13), r.IsDBNull(14) ? null : r.GetFieldValue<DateTimeOffset>(14)));
                        break;
                    case "saute":
                        sautes.Add(new NiveauSauteDto(r.GetString(1), Texte(2), Texte(3), r.GetString(4)));
                        break;
                    case "vide":
                        break;
                    default:
                        statut = s;
                        break;
                }
            }
        }
        await tx.CommitAsync(ct);
        return statut == "ok" ? new ReponseReseauCascadeDto("ok", recherche, officines, sautes) : new ReponseReseauCascadeDto(statut, null, [], []);
    }

    /// <summary>Lot RS4 : état de l'interrupteur « RS4 activé » et réseaux dans lesquels l'officine peut chercher (aucun s'il est faux).</summary>
    public static async Task<EtatReseauZoneDto> EtatZoneAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var actif = false;
        var reseaux = new List<ReseauRechercheDto>();
        var vu = false;
        await using (var cmd = new NpgsqlCommand("SELECT actif, reseau, libelle, pret FROM cloud_poste_reseau_rs4_etat($1)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                vu = true;
                actif = !r.IsDBNull(0) && r.GetBoolean(0);
                if (!r.IsDBNull(1)) reseaux.Add(new ReseauRechercheDto(r.GetString(1), r.IsDBNull(2) ? r.GetString(1) : r.GetString(2), !r.IsDBNull(3) && r.GetBoolean(3)));
            }
        }
        // Script 076 : appartenance à au moins un réseau, même interrupteur faux (le poste ne propose rien à une officine membre d'aucun réseau)
        // Base sans le script 076 (retour arrière, ordre de mise à jour) : appartenance inconnue (null), jamais une erreur
        bool? membre = null;
        bool existe;
        await using (var test = new NpgsqlCommand("SELECT to_regprocedure('public.cloud_poste_reseau_appartenance(text)') IS NOT NULL", cnx, tx))
            existe = await test.ExecuteScalarAsync(ct) is true;
        if (existe)
        {
            await using var cmd = new NpgsqlCommand("SELECT cloud_poste_reseau_appartenance($1)", cnx, tx);
            cmd.Parameters.AddWithValue(certificat);
            membre = await cmd.ExecuteScalarAsync(ct) as bool?;
        }
        await tx.CommitAsync(ct);
        if (!vu) throw new ReponseCentraleVideException("cloud_poste_reseau_rs4_etat");
        return new EtatReseauZoneDto(actif, actif ? reseaux : [], membre);
    }

    public static async Task<PageConsultationsReseauDto> ConsultationsAsync(NpgsqlDataSource db, Guid officine, string certificat, int page,
        int taille, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var lignes = new List<ConsultationReseauDto>();
        long total = 0;
        await using (var cmd = new NpgsqlCommand(
            "SELECT total, le, officine, cercle, cle, quantite_demandee, resultat FROM cloud_poste_reseau_consultations($1, $2, $3)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.AddWithValue(page);
            cmd.Parameters.AddWithValue(taille);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                total = r.GetInt64(0);
                lignes.Add(new ConsultationReseauDto(r.GetFieldValue<DateTimeOffset>(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3),
                    r.GetString(4), r.GetInt32(5), r.GetString(6)));
            }
        }
        await tx.CommitAsync(ct);
        return new PageConsultationsReseauDto(total, lignes);
    }

    /// <summary>Script central 060 : état de la confirmation du groupe du titulaire pour l'officine du certificat.</summary>
    public static async Task<EtatConfirmationGroupeDto> EtatGroupeAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var etat = await LireEtatAsync(cnx, tx, certificat, ct);
        await tx.CommitAsync(ct);
        return etat;
    }

    /// <summary>Script central 060 : confirme (ou retire la confirmation) ; rend le statut de la base (ok, format) et le nouvel état.</summary>
    public static async Task<ReponseConfirmationGroupeDto> ConfirmerGroupeAsync(NpgsqlDataSource db, Guid officine, string certificat, bool confirme,
        CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        string statut;
        await using (var cmd = new NpgsqlCommand("SELECT statut FROM cloud_poste_reseau_groupe_confirmer($1, $2)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = confirme, NpgsqlDbType = NpgsqlDbType.Boolean });
            statut = (string)(await cmd.ExecuteScalarAsync(ct))!;
        }
        var etat = statut == "ok" ? await LireEtatAsync(cnx, tx, certificat, ct) : null;
        await tx.CommitAsync(ct);
        return new ReponseConfirmationGroupeDto(statut, etat);
    }

    /// <summary>
    /// Script central 061 : réseaux de l'officine du certificat (lecture seule). La base rend une seule liste (résumé, réseaux par défaut,
    /// réseaux d'entraide) ; aucun nom de membre n'est lu ni rendu.
    /// </summary>
    public static async Task<ReponseMesReseauxDto> MesReseauxAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        var defaut = new List<ReseauDefautPosteDto>();
        var entraide = new List<ReseauEntraidePosteDto>();
        ReponseMesReseauxDto? resume = null;
        await using (var cmd = new NpgsqlCommand("""
            SELECT genre, niveau, libelle, visibilite, membres, demandes, votes, charte_version, charte_signee_version,
                   groupe_confirme, autres_officines, autres_confirmees
            FROM cloud_poste_reseau_mes_reseaux($1)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                switch (r.GetString(0))
                {
                    case "resume":
                        resume = new ReponseMesReseauxDto(r.IsDBNull(7) ? null : r.GetInt32(7), r.IsDBNull(8) ? null : r.GetInt32(8),
                            !r.IsDBNull(9) && r.GetBoolean(9), r.IsDBNull(10) ? 0 : r.GetInt32(10), r.IsDBNull(11) ? 0 : r.GetInt32(11),
                            r.IsDBNull(5) ? 0 : r.GetInt32(5), r.IsDBNull(6) ? 0 : r.GetInt32(6), defaut, entraide);
                        break;
                    case "defaut":
                        defaut.Add(new ReseauDefautPosteDto(r.GetString(1), r.GetString(2)));
                        break;
                    case "entraide":
                        entraide.Add(new ReseauEntraidePosteDto(r.GetString(2), r.GetString(3) == "prive", r.IsDBNull(4) ? 0 : r.GetInt32(4),
                            r.IsDBNull(5) ? 0 : r.GetInt32(5), r.IsDBNull(6) ? 0 : r.GetInt32(6)));
                        break;
                }
            }
        }
        if (resume is null) throw new ReponseCentraleVideException("cloud_poste_reseau_mes_reseaux");
        // Script central 066 : TOUS les réseaux de l'officine (par défaut rejoints ou non, entraide), clés de réglage comprises
        var reseaux = new List<ReseauPosteDto>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT reseau, genre, niveau, libelle, visibilite, rejoint, membres, demandes, votes, indisponible
            FROM cloud_poste_reseau_liste($1)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                reseaux.Add(new ReseauPosteDto(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3),
                    !r.IsDBNull(4) && r.GetString(4) == "prive", !r.IsDBNull(5) && r.GetBoolean(5), r.IsDBNull(6) ? 0 : r.GetInt32(6),
                    r.IsDBNull(7) ? 0 : r.GetInt32(7), r.IsDBNull(8) ? 0 : r.GetInt32(8), r.IsDBNull(9) ? null : r.GetString(9)));
        }
        // Script central 078 : la charte est-elle valablement signée (version courante, ou antérieure encore valable) ?
        bool charteValable;
        await using (var cmd = new NpgsqlCommand("SELECT cloud_poste_reseau_charte_valable($1)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            charteValable = await cmd.ExecuteScalarAsync(ct) is true;
        }
        await tx.CommitAsync(ct);
        return resume with { Reseaux = reseaux, CharteValable = charteValable };
    }

    /// <summary>
    /// Script central 066 : l'officine du certificat quitte un réseau depuis le poste. Le poste a vérifié le droit « reseau.regler » et le mot de passe
    /// de l'employé ; toutes les règles (départ, dissolution, votes, demandes, retrait d'adhésion) et le journal sont dans la base. L'auteur (numéro
    /// d'employé) ne sert qu'au journal du central.
    /// </summary>
    public static async Task<ReponseQuitterReseauCentralDto> QuitterAsync(NpgsqlDataSource db, Guid officine, string certificat,
        DemandeQuitterReseauCentralDto d, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await PoserOfficineAsync(cnx, tx, officine, ct);
        ReponseQuitterReseauCentralDto reponse;
        await using (var cmd = new NpgsqlCommand("SELECT statut, dissous, libelle FROM cloud_poste_reseau_quitter($1, $2, $3)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)Borne(d.Reseau) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = d.Auteur, NpgsqlDbType = NpgsqlDbType.Bigint });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new ReponseCentraleVideException("cloud_poste_reseau_quitter");
            reponse = new ReponseQuitterReseauCentralDto(r.GetString(0), !r.IsDBNull(1) && r.GetBoolean(1), r.IsDBNull(2) ? null : r.GetString(2));
        }
        await tx.CommitAsync(ct);
        return reponse;
    }

    private static async Task<EtatConfirmationGroupeDto> LireEtatAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, string certificat, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT confirme, confirmee_le, autres_officines, autres_confirmees FROM cloud_poste_reseau_groupe_etat($1)", cnx, tx);
        cmd.Parameters.AddWithValue(certificat);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new ReponseCentraleVideException("cloud_poste_reseau_groupe_etat");
        return new EtatConfirmationGroupeDto(!r.IsDBNull(0) && r.GetBoolean(0), r.IsDBNull(1) ? null : r.GetFieldValue<DateTimeOffset>(1),
            r.IsDBNull(2) ? 0 : r.GetInt32(2), r.IsDBNull(3) ? 0 : r.GetInt32(3));
    }

    private static string? Borne(string? s) => s is { Length: > 0 and <= 100 } ? s : null;

    private static async Task PoserOfficineAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, Guid officine, CancellationToken ct)
    {
        await using var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx);
        poser.Parameters.AddWithValue(officine.ToString("D"));
        await poser.ExecuteScalarAsync(ct);
    }
}
