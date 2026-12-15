using Pharma.Domain.Commun;

namespace Pharma.Domain.Notifications;

/// <summary>Moyen de joindre une personne : SMS (mobile), e-mail (adresse), appel (numéro, fixe accepté).</summary>
public enum CanalContact { Sms, Email, Appel }

/// <summary>
/// Contrôle commun des coordonnées (décision du titulaire du 2026-12-15) : aucun canal n'est choisi sans la coordonnée qui lui
/// correspond, vérifiée AU MOMENT DU CHOIX et pas seulement à l'envoi. SMS : mobile algérien (05, 06, 07 ou +213) ; appel : numéro
/// algérien, fixe accepté ; e-mail : adresse de la forme nom@domaine.ext. Bâti sur <see cref="RegleDestinataire"/> (mêmes formats que
/// les destinataires des alertes du titulaire). Copie des formats côté poste : Pharma.Shared.FormatsCoordonnees (test d'équivalence).
/// </summary>
public static class ControleCoordonnees
{
    public static string Code(this CanalContact c) => c switch
    {
        CanalContact.Sms => "sms",
        CanalContact.Email => "email",
        _ => "appel"
    };

    public static string Libelle(this CanalContact c) => c switch
    {
        CanalContact.Sms => "SMS",
        CanalContact.Email => "e-mail",
        _ => "appel"
    };

    /// <summary>Champ de saisie de la coordonnée qui manque (pour placer le message d'erreur à l'écran).</summary>
    public static string Champ(this CanalContact c) => c == CanalContact.Email ? "email" : "telephone";

    public static bool PeutRecevoirSms(string? telephone) => RegleDestinataire.EstMobile(telephone);
    public static bool PeutEtreAppele(string? telephone) => RegleDestinataire.EstTelephone(telephone);
    public static bool PeutRecevoirEmail(string? email) => RegleDestinataire.EstEmail(email);

    public static bool Possible(CanalContact canal, string? telephone, string? email) => Manque(canal, telephone, email) is null;

    /// <summary>Ce qui empêche le canal (texte court, sans la coordonnée elle-même), ou null s'il est possible.</summary>
    public static string? Manque(CanalContact canal, string? telephone, string? email) => canal switch
    {
        CanalContact.Sms when string.IsNullOrWhiteSpace(telephone) => "numéro de mobile manquant",
        CanalContact.Sms when !PeutRecevoirSms(telephone) => "le numéro ne peut pas recevoir de SMS (mobile 05, 06 ou 07 attendu)",
        CanalContact.Email when string.IsNullOrWhiteSpace(email) => "adresse e-mail manquante",
        CanalContact.Email when !PeutRecevoirEmail(email) => "adresse e-mail invalide",
        CanalContact.Appel when string.IsNullOrWhiteSpace(telephone) => "numéro de téléphone manquant",
        CanalContact.Appel when !PeutEtreAppele(telephone) => "numéro de téléphone invalide",
        _ => null
    };

    /// <summary>Refus clair (avec le champ à corriger) si la coordonnée du canal choisi manque ou n'est pas valable.</summary>
    public static void Exiger(CanalContact canal, string? telephone, string? email)
    {
        if (Manque(canal, telephone, email) is { } manque)
            throw new RegleMetierException($"{Majuscule(canal.Libelle())} impossible : {manque}. Complétez la coordonnée pour choisir ce canal.", canal.Champ());
    }

    private static string Majuscule(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
