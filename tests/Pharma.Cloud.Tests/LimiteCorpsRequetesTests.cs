namespace Pharma.Cloud.Tests;

/// <summary>
/// Limite de taille des corps de requête de l'API centrale (2026-11-29) : 16 Kio partout ; une taille élevée seulement pour un
/// APPELANT CONNU (certificat d'officine valable) sur le dépôt des lots et sur les empreintes des référentiels (lot RS3d).
/// Défaut constaté : l'envoi des empreintes (environ 110 Ko pour les 1 541 communes) était refusé par Kestrel (« Request body too
/// large … 16384 bytes ») avant d'atteindre la route ; demande du titulaire : vérifier que l'appelant est connu avant d'accepter.
/// </summary>
public class LimiteCorpsRequetesTests
{
    private static string Regle()
    {
        var programme = File.ReadAllText(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Api", "Program.cs"));
        var debut = programme.IndexOf("IHttpMaxRequestBodySizeFeature", StringComparison.Ordinal);
        Assert.True(debut > 0, "limite du corps introuvable dans Program.cs");
        return programme.Substring(debut, 600);
    }

    [Fact]
    public void Taille_elevee_seulement_pour_un_appelant_connu()
    {
        var programme = File.ReadAllText(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Api", "Program.cs"));
        // Le certificat est vérifié AVANT que la limite soit posée, et un appelant inconnu reçoit toujours 16 Kio
        Assert.True(programme.IndexOf("autorite.ValiderClient", StringComparison.Ordinal)
                    < programme.IndexOf("IHttpMaxRequestBodySizeFeature", StringComparison.Ordinal), "certificat vérifié avant la limite");
        var regle = Regle();
        Assert.Contains("if (!connu) taille.MaxRequestBodySize = 16 * 1024;", regle);
        Assert.Contains("\"/api/v1/referentiels/empreintes\"", regle);
        Assert.Contains("ReferentielsPoste.OctetsMax", regle);
    }

    [Fact]
    public void Borne_des_empreintes_suffisante_pour_un_envoi_reel()
    {
        // Marge : au moins deux fois la taille mesurée d'un envoi réel (110 395 octets le 2026-11-29)
        Assert.True(Pharma.Cloud.Api.Referentiels.ReferentielsPoste.OctetsMax >= 2 * 110_395);
    }
}
