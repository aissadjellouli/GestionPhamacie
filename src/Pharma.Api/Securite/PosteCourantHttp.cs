using Pharma.Application.Commun;

namespace Pharma.Api.Securite;

/// <summary>Poste de l'employé pour le carnet des opérations (script 252) : poste prouvé, sinon claim « poste » du jeton, sinon en-tête annoncé.</summary>
public sealed class PosteCourantHttp(IHttpContextAccessor http) : IPosteCourant
{
    public string? Nom => http.HttpContext?.Request is { } r ? r.Poste() : null;
}
