using Pharma.Application.Securite;

namespace Pharma.Api.Securite;

/// <summary>Revue n° 52 : adresse du client de la requête en cours (celle que la connexion utilise pour son blocage).</summary>
public sealed class AdresseClientHttp(IHttpContextAccessor http) : IAdresseClient
{
    public string? Adresse => http.HttpContext?.Connection.RemoteIpAddress?.ToString();
}
