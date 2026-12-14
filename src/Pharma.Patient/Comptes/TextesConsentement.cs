using System.Security.Cryptography;
using System.Text;

namespace Pharma.Patient.Comptes;

/// <summary>
/// Textes EXACTS des consentements montrés au patient (création du compte, envoi d'une ordonnance, avertissement « psychotrope »), en français, arabe
/// et anglais (décision du titulaire du 2026-12-13). Chaque consentement est lié à l'empreinte SHA-256 du texte accepté (script qarib 008, comme les
/// chartes du script central 135) : le service enregistre ces textes au démarrage pour les versions réglées ; si un texte change, il faut une
/// NOUVELLE version (le service refuse de démarrer sinon). Textes conformes aux décisions : aucun prix, mise de côté sans paiement ni obligation,
/// durée limitée et libération automatique, psychotropes exclus. À FAIRE RELIRE avant l'ouverture : arabe par un arabophone, ensemble par le juriste.
/// </summary>
public static class TextesConsentement
{
    /// <summary>Version des textes ci-dessous (défaut des réglages Patient:Textes:Version*).</summary>
    public const string Version = "2026-12-13-1";

    public static readonly IReadOnlyList<string> Langues = ["fr", "ar", "en"];

    public static bool LangueConnue(string? langue) => langue is "fr" or "ar" or "en";

    public static string Texte(string type, string langue) => (type, langue) switch
    {
        (TypesConsentement.Compte, "ar") => "أوافق على إنشاء حسابي في قريب وعلى معالجة رقم هاتفي واسمي الأول، كما هو موضح في صفحة السرية. يساعدني قريب في إيجاد صيدلية يمكنها تلبية وصفتي الطبية: لا يعرض أي سعر ولا يبيع شيئا.",
        (TypesConsentement.Compte, "en") => "I agree to the creation of my Qarib account and to the processing of my phone number and first name, as described on the Privacy page. Qarib helps me find a pharmacy that can fill my prescription: it shows no price and sells nothing.",
        (TypesConsentement.Compte, _) => "J'accepte la création de mon compte Qarib et le traitement de mon numéro de téléphone et de mon prénom, comme décrit dans la page Confidentialité. Qarib m'aide à trouver une pharmacie qui peut honorer mon ordonnance : il n'affiche aucun prix et ne vend rien.",
        (TypesConsentement.Ordonnance, "ar") => "أوافق على إرسال صورة وصفتي الطبية (معطى صحي)، مشفرة، إلى الصيدليات التي اخترتها وبهذا الترتيب. أي وضع جانبا للأدوية يتم دون سعر ودون دفع ودون أي التزام، لا علي ولا على الصيدلي؛ وهو محدود في الزمن ثم يُلغى تلقائيا. يتم تقرير الصرف والسعر في الصيدلية، عند تقديم الوصفة الأصلية. يمكنني إلغاء طلبي في أي وقت.",
        (TypesConsentement.Ordonnance, "en") => "I consent to sending the photo of my prescription (health data), encrypted, to the pharmacies I chose, in that order. Anything set aside is set aside with no price, no payment and no obligation, for me or for the pharmacist; it is limited in time and then released automatically. Dispensing and price are decided at the counter, on presentation of the original prescription. I can cancel my request at any time.",
        (TypesConsentement.Ordonnance, _) => "Je consens à l'envoi de la photo de mon ordonnance (donnée de santé), chiffrée, aux pharmacies choisies et dans cet ordre. Une mise de côté se fait sans prix, sans paiement et sans obligation, ni pour moi ni pour le pharmacien ; elle est limitée dans le temps puis libérée automatiquement. La délivrance et le prix se décident au comptoir, sur présentation de l'ordonnance originale. Je peux annuler ma demande à tout moment.",
        (TypesConsentement.Avertissement, "ar") => "الوصفات الطبية التي تحتوي على مؤثرات عقلية لا تعالجها قريب: لا بحث ولا وضع جانبا.",
        (TypesConsentement.Avertissement, "en") => "Prescriptions containing psychotropic drugs are not handled by Qarib: no search and nothing set aside.",
        (TypesConsentement.Avertissement, _) => "Les ordonnances avec psychotrope ne sont pas traitées par Qarib : ni recherche, ni mise de côté.",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Type de consentement inconnu."),
    };

    /// <summary>Empreinte SHA-256 (hexadécimal minuscule) du texte en UTF-8, la même que celle calculée par la base (script 008).</summary>
    public static string Empreinte(string texte) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texte)));

    public static string Empreinte(string type, string langue) => Empreinte(Texte(type, langue));

    /// <summary>Version réglée d'un type de consentement.</summary>
    public static string VersionReglee(OptionsTextes o, string type) => type switch
    {
        TypesConsentement.Compte => o.VersionConditions,
        TypesConsentement.Ordonnance => o.VersionOrdonnance,
        _ => o.VersionAvertissement,
    };

    /// <summary>Tous les textes à enregistrer pour les versions réglées : (type, version, langue, texte).</summary>
    public static IEnumerable<(string Type, string Version, string Langue, string Texte)> AEnregistrer(OptionsTextes o) =>
        from type in new[] { TypesConsentement.Compte, TypesConsentement.Ordonnance, TypesConsentement.Avertissement }
        from langue in Langues
        select (type, VersionReglee(o, type), langue, Texte(type, langue));

    /// <summary>
    /// Contrôle de ce que le patient a lu : langue connue (sinon celle du compte) et, si l'application l'envoie, empreinte égale à celle du texte en
    /// vigueur (sinon 422 « texte_modifie » : l'écran montrait un autre texte). Rend la langue retenue.
    /// </summary>
    public static Refus? Controler(string type, string? langueLue, string langueCompte, string? empreinte, out string langue)
    {
        langue = LangueConnue(langueLue) ? langueLue! : LangueConnue(langueCompte) ? langueCompte : "fr";
        if (langueLue is not null && !LangueConnue(langueLue)) return new Refus(400, "langue_invalide");
        if (empreinte is not null && !string.Equals(empreinte, Empreinte(type, langue), StringComparison.Ordinal)) return new Refus(422, "texte_modifie");
        return null;
    }
}

/// <summary>Un texte de consentement déjà enregistré pour la même version a changé : le service refuse de démarrer (il faut une nouvelle version).</summary>
public sealed class TexteConsentementModifieException(string message) : Exception(message);
