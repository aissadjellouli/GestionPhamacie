using Pharma.Patient.Donnees;

namespace Pharma.Patient.Comptes;

/// <summary>
/// Textes montrés au patient, en français, arabe et anglais. À FAIRE RELIRE avant l'ouverture : texte arabe par un arabophone, texte de
/// l'avertissement et des refus par le juriste (loi 18-07). Aucun nom de produit, aucune donnée de santé.
/// </summary>
public static class Textes
{
    /// <summary>Algérie : UTC+1 toute l'année (pas d'heure d'été).</summary>
    public static readonly TimeSpan DecalageAlgerie = TimeSpan.FromHours(1);

    public static DateTimeOffset HeureAlgerie(DateTimeOffset t) => t.ToOffset(DecalageAlgerie);

    private static string Date(DateTimeOffset? t) => t is { } d ? HeureAlgerie(d).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "";

    private static string Choisir(string langue, string fr, string ar, string en) => langue switch { "ar" => ar, "en" => en, _ => fr };

    /// <summary>Avertissement avant l'envoi d'une ordonnance (plan T3).</summary>
    public static string Avertissement(string langue) => Choisir(langue,
        "Les ordonnances avec psychotrope ne sont pas traitées par Qarib.",
        "الوصفات الطبية التي تحتوي على مؤثرات عقلية لا تعالجها قريب.",
        "Prescriptions containing psychotropic drugs are not handled by Qarib.");

    public static string CaseJAiCompris(string langue) => Choisir(langue, "J'ai compris", "لقد فهمت", "I understand");

    /// <summary>Texte d'un message du patient, dans sa langue.</summary>
    public static string Message(LigneMessage m, string langue) => m.Type switch
    {
        "refus" => TexteRefus(m.Motif, langue),
        "rappel" => Choisir(langue,
            $"Rappel : encore {m.Restant} refus et votre compte sera fermé.",
            $"تذكير: بعد {m.Restant} رفض آخر سيتم إغلاق حسابك.",
            $"Reminder: {m.Restant} more refusals and your account will be closed."),
        "dernier_avertissement" => Choisir(langue,
            $"Dernier avertissement : encore {m.Restant} refus et votre compte sera fermé.",
            $"تحذير أخير: بعد {m.Restant} رفض آخر سيتم إغلاق حسابك.",
            $"Final warning: {m.Restant} more refusal and your account will be closed."),
        "cloture" => m.Motif == "signalement"
            ? Choisir(langue,
                $"Votre compte est fermé suite à un signalement confirmé. Votre numéro est bloqué jusqu'au {Date(m.FinLe)}. Vous pouvez demander une révision.",
                $"تم إغلاق حسابك بعد تبليغ مؤكد. رقمك محظور حتى {Date(m.FinLe)}. يمكنك طلب مراجعة.",
                $"Your account is closed following a confirmed report. Your number is blocked until {Date(m.FinLe)}. You can ask for a review.")
            : Choisir(langue,
                $"Votre compte est fermé. Votre numéro est bloqué jusqu'au {Date(m.FinLe)}. Vous pourrez rouvrir un compte au comptoir ensuite.",
                $"تم إغلاق حسابك. رقمك محظور حتى {Date(m.FinLe)}. يمكنك فتح حساب جديد في الصيدلية بعد ذلك.",
                $"Your account is closed. Your number is blocked until {Date(m.FinLe)}. You can open a new account at the pharmacy counter afterwards."),
        "suspension" => Choisir(langue,
            "Votre compte est suspendu pendant l'examen d'un signalement.",
            "تم تعليق حسابك أثناء دراسة تبليغ.",
            "Your account is suspended while a report is reviewed."),
        "non_retiree" => Choisir(langue,
            "Réservation annulée : vous n'êtes pas venu la retirer.",
            "تم إلغاء الحجز: لم تحضر لاستلامه.",
            "Reservation cancelled: you did not come to collect it."),
        "rappel_non_retiree" => Choisir(langue,
            $"Rappel à l'ordre : encore {m.Restant} réservation non retirée et vos réservations seront suspendues. Merci de retirer ce que vous réservez ou de l'annuler.",
            $"تذكير: بعد {m.Restant} حجز آخر غير مستلم سيتم تعليق حجوزاتك. يرجى استلام ما تحجزه أو إلغاؤه.",
            $"Reminder: {m.Restant} more uncollected reservation and your reservations will be suspended. Please collect what you reserve, or cancel it."),
        "reservations_suspendues" => Choisir(langue,
            $"Vos réservations sont suspendues jusqu'au {Date(m.FinLe)} : trop de réservations non retirées. Votre compte reste ouvert et vous pouvez toujours vous rendre à la pharmacie.",
            $"تم تعليق حجوزاتك حتى {Date(m.FinLe)}: حجوزات كثيرة غير مستلمة. حسابك يبقى مفتوحا ويمكنك دائما التوجه إلى الصيدلية.",
            $"Your reservations are suspended until {Date(m.FinLe)}: too many uncollected reservations. Your account stays open and you can still go to the pharmacy."),
        "retablissement" => Choisir(langue, "Votre compte est rétabli.", "تمت إعادة حسابك.", "Your account has been restored."),
        "inactivite" => Choisir(langue,
            $"Sans connexion de votre part, votre compte sera fermé le {Date(m.FinLe)}.",
            $"إذا لم تتصل، سيتم إغلاق حسابك بتاريخ {Date(m.FinLe)}.",
            $"If you do not sign in, your account will be closed on {Date(m.FinLe)}."),
        _ => "",
    };

    private static string TexteRefus(string? motif, string langue) => motif switch
    {
        "illisible" => Choisir(langue,
            "Votre ordonnance n'a pas pu être lue. Vous pouvez renvoyer une photo plus nette.",
            "تعذرت قراءة وصفتك الطبية. يمكنك إعادة إرسال صورة أوضح.",
            "Your prescription could not be read. You can send a clearer photo."),
        "psychotrope_sensible" => Choisir(langue,
            "Cette ordonnance n'est pas traitée par Qarib (psychotrope ou produit sensible). Elle est refusée et la photo est effacée.",
            "هذه الوصفة لا تعالجها قريب (مؤثر عقلي أو منتج حساس). تم رفضها ومسح الصورة.",
            "This prescription is not handled by Qarib (psychotropic or sensitive product). It is refused and the photo is erased."),
        "expiree" => Choisir(langue, "Votre ordonnance est expirée. Elle est refusée.", "انتهت صلاحية وصفتك الطبية. تم رفضها.", "Your prescription has expired. It is refused."),
        "incomplete" => Choisir(langue, "Votre ordonnance est incomplète. Elle est refusée.", "وصفتك الطبية غير مكتملة. تم رفضها.", "Your prescription is incomplete. It is refused."),
        "falsification" => Choisir(langue,
            "Votre ordonnance a été refusée : document non conforme.",
            "تم رفض وصفتك الطبية: وثيقة غير مطابقة.",
            "Your prescription was refused: non-compliant document."),
        _ => "",
    };
}
