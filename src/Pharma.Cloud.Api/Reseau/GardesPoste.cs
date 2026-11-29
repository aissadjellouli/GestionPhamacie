using Npgsql;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Reseau;

/// <summary>
/// Pharmacies de garde pour le poste (lot RSG, script central 063) : gardes du jour de la zone de l'officine (commune et wilaya) et gardes à
/// venir de l'officine. Lecture seule ; officine = celle du certificat (posée par l'API puis revérifiée par la base), jamais un champ de la
/// demande. Informations publiques seulement (nom, adresse, téléphone, horaires). Toutes les règles de zone sont dans la base.
/// </summary>
public static class GardesPoste
{
    public static async Task<ReponseGardesCentralDto> EtatAsync(NpgsqlDataSource db, Guid officine, string certificat, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await using (var poser = new NpgsqlCommand("SELECT set_config('app.officine_id', $1, true)", cnx, tx))
        {
            poser.Parameters.AddWithValue(officine.ToString("D"));
            await poser.ExecuteScalarAsync(ct);
        }
        var jour = new List<GardeJourCentralDto>();
        var mes = new List<GardeMienneCentralDto>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT genre, zone_niveau, nom, adresse, telephone, type, debut, fin, confirmee, moi FROM cloud_poste_garde_etat($1)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(certificat);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var debut = r.GetFieldValue<DateTimeOffset>(6);
                var fin = r.GetFieldValue<DateTimeOffset>(7);
                if (r.GetString(0) == "jour")
                    jour.Add(new GardeJourCentralDto(r.GetString(1), r.IsDBNull(2) ? "Officine" : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                        r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), debut, fin, r.GetBoolean(8), r.GetBoolean(9)));
                else
                    mes.Add(new GardeMienneCentralDto(r.GetString(1), r.GetString(5), debut, fin, r.GetBoolean(8)));
            }
        }
        await tx.CommitAsync(ct);
        return new ReponseGardesCentralDto(jour, mes);
    }
}
