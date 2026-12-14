namespace Pharma.Shared;

/// <summary>
/// Avertissement sur l'hébergement du serveur d'e-mail (loi 18-07 modifiée par la loi 25-11 ; étude, point C5) : les rapports et alertes
/// envoyés au titulaire peuvent contenir des données personnelles ; un serveur hors d'Algérie peut constituer un transfert à l'étranger.
/// Le logiciel ne peut pas savoir où un serveur est hébergé : il signale seulement, sans rien bloquer. Un nom en « .dz » ne prouve pas un
/// hébergement en Algérie (formulation prudente, « à confirmer »).
/// </summary>
public static class HebergementCourriel
{
    public const string Aucun = "aucun", ADomaineDz = "domaine_dz", HorsDz = "hors_dz";

    /// <summary>« aucun » sans serveur, « domaine_dz » pour un nom qui finit par .dz, « hors_dz » sinon (adresse IP comprise).</summary>
    public static string Evaluer(string? serveur)
    {
        var s = serveur?.Trim().TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(s)) return Aucun;
        return s.EndsWith(".dz", StringComparison.Ordinal) ? ADomaineDz : HorsDz;
    }

    public const string MessageHorsDz =
        "Ce serveur d’e-mail n’est pas connu pour être hébergé en Algérie. Les rapports et alertes envoyés au titulaire peuvent contenir des données " +
        "personnelles : un hébergement à l’étranger peut constituer un transfert hors d’Algérie, soumis à la loi 18-07. Vérifiez auprès de votre " +
        "fournisseur où sont gardés les messages, ou choisissez un fournisseur hébergé en Algérie. L’envoi n’est pas bloqué.";

    public const string MessageDomaineDz =
        "Nom de serveur en « .dz » : l’hébergement en Algérie reste à confirmer auprès de votre fournisseur (un nom en .dz ne le garantit pas).";
}
