using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>
/// Écran de reprise : un serveur détecté (« hôte:port ») donne Server et Port séparés pour PostgreSQL, MySQL et MariaDB ;
/// SQL Server garde « hôte,port » ou « hôte\instance » dans Server.
/// </summary>
public sealed class ChaineOdbcServeurTests
{
    [Theory]
    [InlineData("PostgreSQL Unicode(x64)", "localhost:5433", "officine", "Driver={PostgreSQL Unicode(x64)};Server=localhost;Port=5433;Database=officine;")]
    [InlineData("MySQL ODBC 9.5 Unicode Driver", "192.168.1.20:3307", null, "Driver={MySQL ODBC 9.5 Unicode Driver};Server=192.168.1.20;Port=3307;")]
    [InlineData("PostgreSQL Unicode(x64)", "SERVEUR", null, "Driver={PostgreSQL Unicode(x64)};Server=SERVEUR;")]
    [InlineData("ODBC Driver 18 for SQL Server", "localhost\\SQLEXPRESS", "GestPharma", "Driver={ODBC Driver 18 for SQL Server};Server=localhost\\SQLEXPRESS;Database=GestPharma;Trusted_Connection=yes;TrustServerCertificate=yes;")]
    [InlineData("ODBC Driver 18 for SQL Server", "localhost,1450", null, "Driver={ODBC Driver 18 for SQL Server};Server=localhost,1450;Trusted_Connection=yes;TrustServerCertificate=yes;")]
    [InlineData("ODBC Driver 18 for SQL Server", "192.168.1.20\\GESTION", null, "Driver={ODBC Driver 18 for SQL Server};Server=192.168.1.20\\GESTION;Trusted_Connection=yes;")]
    [InlineData("ODBC Driver 17 for SQL Server", ".\\SQLEXPRESS", null, "Driver={ODBC Driver 17 for SQL Server};Server=.\\SQLEXPRESS;Trusted_Connection=yes;")]
    [InlineData("PostgreSQL Unicode(x64)", "fe80::1", null, "Driver={PostgreSQL Unicode(x64)};Server=fe80::1;")]
    public void Le_port_d_un_serveur_detecte_va_dans_le_bon_mot_cle(string pilote, string emplacement, string? baseDeDonnees, string attendu) =>
        Assert.Equal(attendu, ChaineOdbc.Construire(pilote, null, emplacement, baseDeDonnees, null, null));
}
