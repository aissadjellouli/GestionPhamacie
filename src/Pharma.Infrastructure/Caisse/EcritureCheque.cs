using Npgsql;
using NpgsqlTypes;
using Pharma.Domain.Ventes;

namespace Pharma.Infrastructure.Caisse;

/// <summary>Script 258 : n°, banque, date et tireur d'un chèque reçu, ajoutés (dans cet ordre) aux paramètres d'un INSERT INTO paiement.</summary>
internal static class EcritureCheque
{
    public static void Parametres(NpgsqlCommand cmd, ChequeClient? cheque)
    {
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)cheque?.Numero ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)cheque?.Banque ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = cheque is { } c ? c.Date : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)cheque?.Tireur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
    }
}
