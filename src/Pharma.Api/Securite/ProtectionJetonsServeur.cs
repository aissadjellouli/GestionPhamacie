using Pharma.Application.Offre;
using Pharma.Infrastructure.Securite;

namespace Pharma.Api.Securite;

/// <summary>Jetons de vente ouverte (lecture seule de l'offre) signés par la protection des données du serveur (DPAPI machine ou Data Protection).</summary>
public sealed class ProtectionJetonsServeur(IProtectionDonnees protection) : IProtectionJetons
{
    public const string Usage = "Pharma.JetonVenteOuverte.v1";

    public byte[] Proteger(byte[] clair) => protection.Proteger(clair, Usage);

    public byte[] Deproteger(byte[] protege) => protection.Deproteger(protege, Usage);
}
