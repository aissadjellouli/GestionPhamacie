using Pharma.Application.Synchronisation;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines : refus d'une recherche ailleurs, en un message court (décisions du titulaire du 2026-11-30, docs/regles-metier.md) ----

/// <summary>
/// Nature d'un refus. Indisponible : le service est momentanément hors d'atteinte (central injoignable, en panne ou saturé) : « réessayez plus
/// tard » ; la demande est gardée et le vendeur est prévenu au retour du service (<see cref="DemandesReseauEnAttente"/>). Patienter : réessayer
/// dans un instant de soi-même (rafale, limite de débit), sans signal de retour. Definitif : rien ne changera sans une action (adhésion, charte,
/// certificat, produit, quantité) ou avant demain (limites du jour) : jamais de signal de retour.
/// </summary>
public enum NatureRefusReseau { Indisponible, Patienter, Definitif }

/// <summary>Recherche concernée par un refus : groupe du titulaire, un réseau choisi, ou la cascade (tous les réseaux).</summary>
public enum RechercheReseau { Groupe, Zone, Cascade }

/// <summary>Refus d'une recherche ailleurs : message court (une ligne, aucun détail sur les autres officines), nature et champ concerné.</summary>
public sealed record RefusReseau(string Message, NatureRefusReseau Nature, string? Champ = null)
{
    /// <summary>Éligible au signal « réseaux de nouveau disponibles ».</summary>
    public bool Transitoire => Nature == NatureRefusReseau.Indisponible;
}

/// <summary>
/// Table de correspondance de TOUS les refus d'une recherche ailleurs (statuts des fonctions centrales 046 à 076, erreurs HTTP du central,
/// coupure réseau) vers un message court. Testée sans base (ReseauRefusTests).
/// </summary>
public static class RefusReseaux
{
    public const string Injoignable = "Réseaux indisponibles : serveur central injoignable, réessayez plus tard.";
    public const string Sature = "Réseaux indisponibles : serveur central saturé, réessayez plus tard.";
    public const string SynchronisationNonActivee = "Réseaux indisponibles : synchronisation avec le central non activée.";
    /// <summary>Décision du titulaire du 2026-11-30 : on rejoint un réseau depuis les écrans du titulaire au serveur central (charte, réseaux
    /// par défaut, réseaux d'entraide) ; le poste ne fait que confirmer le groupe du titulaire.</summary>
    public const string NonMembre = "Rejoignez un réseau depuis votre espace titulaire du serveur central.";
    /// <summary>Recherche dans le groupe du titulaire refusée (non_membre) : le groupe n'est actif pour cette officine que si elle l'a confirmé
    /// et qu'une autre officine du même titulaire aussi (script central 060) ; la case est au poste, Administration › Réseau d'officines
    /// (rejoindre un réseau au central n'y change rien). Aligné le 2026-11-30 (« ok recommandations charte »).</summary>
    public const string NonMembreGroupe = "Groupe du titulaire non actif : confirmez-le dans Administration › Réseau d’officines.";
    public const string NonMembreReseau = "Votre officine n’est pas membre de ce réseau : choisissez-en un dans la liste.";
    public const string Desactivee = "Recherche dans les réseaux désactivée par l’éditeur.";
    public const string CertificatRefuse = "Réseaux indisponibles : certificat refusé par le central (Administration › Synchronisation).";
    public const string AccesRefuse = "Réseaux indisponibles : accès refusé par le serveur central.";
    public const string CentralAncien = "Réseaux indisponibles : serveur central à mettre à jour.";
    public const string Patienter = "Serveur central très sollicité : patientez une minute.";
    public const string Inattendu = "Réponse inattendue du serveur central : réessayez dans un instant.";
    public const string SansCle = "Ce produit n’a ni n° d’enregistrement ni code-barres : il ne peut pas être cherché dans le réseau.";

    /// <summary>Statut rendu par une fonction centrale de recherche ; null pour « ok ».</summary>
    /// <param name="quantiteMax">Quantité maximale de cette recherche (999 groupe et cascade, 20 réseau choisi).</param>
    public static RefusReseau? DuStatut(string statut, RechercheReseau recherche, int quantiteMax) => statut switch
    {
        "ok" => null,
        "indisponible_rs4" => new(Desactivee, NatureRefusReseau.Definitif),
        "reseau_inconnu" => new("Réseau inconnu : choisissez-en un dans la liste.", NatureRefusReseau.Definitif, "reseau"),
        "non_membre" => recherche switch
        {
            RechercheReseau.Groupe => new(NonMembreGroupe, NatureRefusReseau.Definitif),
            RechercheReseau.Zone => new(NonMembreReseau, NatureRefusReseau.Definitif, "reseau"),
            _ => new(NonMembre, NatureRefusReseau.Definitif)
        },
        // Serveur central antérieur au script 076 : il exige encore le partage du stock de l'officine qui cherche
        "non_adherent" => new("Le serveur central exige encore le partage de votre stock : il doit être mis à jour.", NatureRefusReseau.Definitif),
        "charte" => new("Charte des réseaux à signer par le titulaire (serveur central).", NatureRefusReseau.Definitif),
        "suspendu" => new("Vos recherches sont suspendues dans ce réseau (voir les messages du central).", NatureRefusReseau.Definitif),
        "produit_sans_cle" => new(SansCle, NatureRefusReseau.Definitif, "produit"),
        "quantite_invalide" => new($"Quantité souhaitée : de 1 à {quantiteMax} boîtes.", NatureRefusReseau.Definitif, "quantite"),
        "lieu_invalide" => new("Lieu inconnu : choisissez une commune, une daïra ou une wilaya dans la liste.", NatureRefusReseau.Definitif, "lieu"),
        "precedente_inconnue" => new("Recherche précédente expirée : relancez la recherche.", NatureRefusReseau.Definitif),
        "limite" => new("Limite de recherches du jour atteinte : reprise demain.", NatureRefusReseau.Definitif),
        "rafale" => new("Trop de recherches en peu de temps : patientez une minute.", NatureRefusReseau.Patienter),
        "essais" => new("Trop de quantités différentes pour ce produit aujourd’hui : reprise demain.", NatureRefusReseau.Definitif),
        "produit_exclu" => new("Produit non partagé dans ce réseau (psychotrope ou produit sensible).", NatureRefusReseau.Definitif),
        _ => new(Inattendu, NatureRefusReseau.Patienter)
    };

    /// <summary>Erreur de transport vers le central (coupure, délai, réponse HTTP en erreur) ; null si l'exception n'en est pas une.</summary>
    public static RefusReseau? DeLErreur(Exception e, CancellationToken ct = default) => e switch
    {
        HttpRequestException => new(Injoignable, NatureRefusReseau.Indisponible),
        TaskCanceledException when !ct.IsCancellationRequested => new(Injoignable, NatureRefusReseau.Indisponible),
        ServeurCentralException s => s.CodeHttp switch
        {
            null => new(Injoignable, NatureRefusReseau.Indisponible),
            401 => new(CertificatRefuse, NatureRefusReseau.Definitif),
            403 => new(AccesRefuse, NatureRefusReseau.Definitif),
            404 => new(CentralAncien, NatureRefusReseau.Definitif),
            408 => new(Injoignable, NatureRefusReseau.Indisponible),
            429 => new(Patienter, NatureRefusReseau.Patienter),
            503 => new(Sature, NatureRefusReseau.Indisponible),
            >= 500 => new(Injoignable, NatureRefusReseau.Indisponible),
            _ => new("Demande refusée par le serveur central.", NatureRefusReseau.Definitif)
        },
        _ => null
    };

    /// <summary>L'exception est-elle une erreur de transport vers le central (à traduire par <see cref="DeLErreur"/>) ?</summary>
    public static bool EstTransport(Exception e, CancellationToken ct) =>
        e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested);
}
