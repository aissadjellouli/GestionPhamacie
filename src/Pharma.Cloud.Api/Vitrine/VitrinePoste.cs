using Npgsql;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Routes de Tracodex Qarib pour le poste d'une officine (certificat et jeton de l'officine, comme GET /api/v1/gardes) : état de publication
/// (GET /api/v1/vitrine/etat) et texte de la charte (GET /api/v1/vitrine/charte?langue=). Lecture seule. L'accord, les horaires et la fiche
/// publique voyagent par la synchronisation montante existante (tables locales vitrine_*, script 207) : aucune route d'écriture.
/// Fonctions du script 080 (poste_vitrine_etat, poste_vitrine_charte) et du script 082 (date de visibilité).
/// </summary>
public static class VitrinePoste
{
    public static readonly string[] Langues = ["fr", "ar", "en"];

    /// <summary>Langue demandée : fr, ar ou en ; toute autre valeur (ou absente) : français, qui fait foi.</summary>
    public static string Langue(string? demandee) => demandee?.Trim().ToLowerInvariant() is { } l && Langues.Contains(l) ? l : "fr";

    private static async Task<(NpgsqlConnection Cnx, NpgsqlTransaction Tx)> OuvrirAsync(NpgsqlDataSource db, Guid officine, CancellationToken ct)
    {
        var cnx = await db.OpenConnectionAsync(ct);
        try
        {
            var tx = await cnx.BeginTransactionAsync(ct);
            await using var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx);
            poser.Parameters.AddWithValue(officine.ToString("D"));
            await poser.ExecuteScalarAsync(ct);
            return (cnx, tx);
        }
        catch
        {
            await cnx.DisposeAsync();
            throw;
        }
    }

    /// <summary>État de publication de l'officine du certificat ; PublieeDepuis seulement si elle est publiée (service ouvert et motif « ok »).</summary>
    public static async Task<EtatVitrineCentralDto> EtatAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        var (cnx, tx) = await OuvrirAsync(db, officine, ct);
        await using (cnx)
        await using (tx)
        {
            bool ouvert, publiee;
            string? motif;
            int? exigee;
            DateTimeOffset? envoi;
            await using (var cmd = new NpgsqlCommand(
                "SELECT service_ouvert, publiee, motif, charte_version_exigee, dernier_envoi_le FROM cloud_poste_vitrine_etat($1)", cnx, tx))
            {
                cmd.Parameters.AddWithValue(certificat);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) throw new InvalidOperationException("réponse vide du serveur central (état Tracodex Qarib)");
                ouvert = r.GetBoolean(0);
                publiee = r.GetBoolean(1);
                motif = r.IsDBNull(2) ? null : r.GetString(2);
                exigee = r.IsDBNull(3) ? null : r.GetInt32(3);
                envoi = r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4);
            }
            DateTimeOffset? depuis = null;
            if (publiee)
            {
                await using var cmd = new NpgsqlCommand("SELECT cloud_poste_vitrine_publiee_depuis($1)", cnx, tx);
                cmd.Parameters.AddWithValue(certificat);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (await r.ReadAsync(ct) && !r.IsDBNull(0)) depuis = r.GetFieldValue<DateTimeOffset>(0);
            }
            // Diffusion (script 084) : adresse officielle, option QR des tickets, textes, identifiant public si l'officine est publiée.
            // Central dont le script 084 n'est pas encore passé : champs absents (aucune erreur, la route reste compatible).
            string? adresse = null, texteFr = null, texteAr = null, idPublic = null;
            var qr = false;
            await using (var existe = new NpgsqlCommand("SELECT to_regprocedure('public.cloud_poste_vitrine_diffusion(text)') IS NOT NULL", cnx, tx))
            {
                if (await existe.ExecuteScalarAsync(ct) is true)
                {
                    await using var cmd = new NpgsqlCommand(
                        "SELECT adresse_officielle, qr_ticket, texte_fr, texte_ar, id_public FROM cloud_poste_vitrine_diffusion($1)", cnx, tx);
                    cmd.Parameters.AddWithValue(certificat);
                    await using var r = await cmd.ExecuteReaderAsync(ct);
                    if (await r.ReadAsync(ct))
                    {
                        adresse = r.IsDBNull(0) ? null : r.GetString(0);
                        qr = r.GetBoolean(1);
                        texteFr = r.GetString(2);
                        texteAr = r.GetString(3);
                        idPublic = r.IsDBNull(4) ? null : r.GetString(4);
                    }
                }
            }
            await tx.CommitAsync(ct);
            return new EtatVitrineCentralDto(ouvert, publiee, motif, exigee, depuis, envoi, adresse, qr, texteFr, texteAr, idPublic);
        }
    }

    /// <summary>Texte de la version courante de la charte dans la langue demandée, avec son empreinte SHA-256 ; null si aucune version n'existe.</summary>
    public static async Task<CharteVitrineCentralDto?> CharteAsync(NpgsqlDataSource db, Guid officine, string certificat, string? langue, CancellationToken ct)
    {
        var (cnx, tx) = await OuvrirAsync(db, officine, ct);
        await using (cnx)
        await using (tx)
        {
            await using var cmd = new NpgsqlCommand("SELECT version, texte, empreinte FROM cloud_poste_vitrine_charte($1, $2)", cnx, tx);
            cmd.Parameters.AddWithValue(certificat);
            cmd.Parameters.AddWithValue(Langue(langue));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? new CharteVitrineCentralDto(r.GetInt32(0), r.GetString(1), r.GetString(2)) : null;
        }
    }
}
