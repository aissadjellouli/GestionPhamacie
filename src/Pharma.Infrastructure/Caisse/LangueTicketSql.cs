using Npgsql;
using Pharma.Application.Caisse;

namespace Pharma.Infrastructure.Caisse;

/// <summary>
/// Langue du ticket lue dans la base de l'officine : élément descendant du serveur central (reglage_central, clé « reglage_editeur »,
/// champ « langue_ticket »), réglé par l'éditeur seul. Absent, illisible, ou valeur autre que « ar » : « fr ». Une erreur de lecture ne
/// bloque jamais le ticket (« fr »).
/// </summary>
public sealed class LangueTicketSql(NpgsqlDataSource db) : ILangueTicket
{
    public async Task<string> LireAsync(CancellationToken ct = default)
    {
        try
        {
            await using var cmd = db.CreateCommand("""
                SELECT CASE WHEN jsonb_typeof(valeur -> 'langue_ticket') = 'string' THEN valeur ->> 'langue_ticket' END
                FROM reglage_central WHERE cle = 'reglage_editeur'
                """);
            return Pharma.Shared.LibellesTicket.Normaliser(await cmd.ExecuteScalarAsync(ct) as string);
        }
        catch (PostgresException)
        {
            return Pharma.Shared.LibellesTicket.Francais;
        }
    }
}
