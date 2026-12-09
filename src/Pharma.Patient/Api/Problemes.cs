using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace Pharma.Patient.Api;

/// <summary>
/// Erreurs en ProblemDetails : type, title, status, detail, code (stable), traceId ; title et detail dans la langue demandée (fr, ar, en) ;
/// jamais de détail technique ni de valeur reçue ; Cache-Control: no-store. 423 : « finLe » (fin du blocage, +01:00) sans autre précision
/// (message neutre, sans le motif du blocage).
/// </summary>
public static class Problemes
{
    public const string TypeContenu = "application/problem+json; charset=utf-8";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    private static readonly Dictionary<string, (string Fr, string Ar, string En)> Titres = new(StringComparer.Ordinal)
    {
        ["parametres"] = ("Paramètres invalides", "معطيات غير صالحة", "Invalid parameters"),
        ["telephone_invalide"] = ("Numéro de téléphone invalide", "رقم هاتف غير صالح", "Invalid phone number"),
        ["prenom_invalide"] = ("Prénom invalide", "اسم غير صالح", "Invalid first name"),
        ["langue_invalide"] = ("Langue inconnue", "لغة غير معروفة", "Unknown language"),
        ["consentement_requis"] = ("Acceptation requise", "الموافقة مطلوبة", "Consent required"),
        ["version_obsolete"] = ("Texte modifié : à relire", "تم تعديل النص: يرجى إعادة قراءته", "Text updated: please read it again"),
        ["compte_existant"] = ("Un compte existe déjà", "يوجد حساب بالفعل", "An account already exists"),
        ["numero_bloque"] = ("Numéro indisponible", "الرقم غير متاح", "Number unavailable"),
        ["non_connecte"] = ("Session absente ou expirée", "الجلسة غير موجودة أو منتهية", "Session missing or expired"),
        ["compte_non_actif"] = ("Compte non activé", "الحساب غير مفعّل", "Account not active"),
        ["deja_active"] = ("Compte déjà activé", "الحساب مفعّل بالفعل", "Account already active"),
        ["type_inconnu"] = ("Type inconnu", "نوع غير معروف", "Unknown type"),
        ["consentement_obligatoire"] = ("Consentement obligatoire", "الموافقة إلزامية", "Consent mandatory"),
        ["consentement_absent"] = ("Consentement absent", "لا توجد موافقة", "No such consent"),
        ["suppression_impossible"] = ("Suppression impossible pour le moment", "الحذف غير ممكن حاليا", "Deletion not possible for now"),
        ["origine_refusee"] = ("Origine refusée", "مصدر مرفوض", "Origin refused"),
        ["introuvable"] = ("Adresse introuvable", "العنوان غير موجود", "Not found"),
        ["methode"] = ("Méthode non permise", "طريقة غير مسموح بها", "Method not allowed"),
        ["media"] = ("Format non accepté", "صيغة غير مقبولة", "Unsupported media type"),
        ["trop_de_requetes"] = ("Trop de demandes", "طلبات كثيرة جدا", "Too many requests"),
        ["service_ferme"] = ("Tracodex Qarib arrive bientôt", "تراكودكس قريب قريبا", "Tracodex Qarib is coming soon"),
        ["compte_suspendu"] = ("Compte suspendu", "الحساب معلق", "Account suspended"),
        ["compte_clos"] = ("Compte fermé", "الحساب مغلق", "Account closed"),
        ["reservations_suspendues"] = ("Réservations suspendues", "الحجوزات معلقة", "Reservations suspended"),
        ["envois_suspendus"] = ("Envoi d'ordonnance indisponible", "إرسال الوصفات غير متاح", "Prescription sending unavailable"),
        ["enveloppe_trop_grosse"] = ("Photo trop volumineuse", "الصورة كبيرة جدا", "Photo too large"),
        ["officine_inconnue"] = ("Pharmacie indisponible", "الصيدلية غير متاحة", "Pharmacy unavailable"),
        ["limite_ordonnances"] = ("Trop d'ordonnances en cours", "عدد كبير من الوصفات الجارية", "Too many prescriptions in progress"),
        ["limite_actives"] = ("Trop d'ordonnances en cours", "عدد كبير من الوصفات الجارية", "Too many prescriptions in progress"),
        ["limite_jour"] = ("Trop d'envois en 24 heures", "عدد كبير من الإرسالات خلال 24 ساعة", "Too many sends in 24 hours"),
        ["trop_gros"] = ("Contenu trop volumineux", "المحتوى كبير جدا", "Content too large"),
        ["envoi_termine"] = ("Envoi déjà terminé", "اكتمل الإرسال بالفعل", "Upload already complete"),
        ["cle_obsolete"] = ("Clé de la pharmacie à actualiser", "مفتاح الصيدلية يحتاج إلى تحديث", "Pharmacy key needs refreshing"),
        ["enveloppe_invalide"] = ("Photo chiffrée invalide", "الصورة المشفرة غير صالحة", "Invalid encrypted photo"),
        ["taille_incoherente"] = ("Envoi incohérent : recommencez", "إرسال غير متسق: أعد المحاولة", "Inconsistent upload: please retry"),
        ["etat_incompatible"] = ("Action impossible dans cet état", "الإجراء غير ممكن في هذه الحالة", "Action not possible in this state"),
        ["renvois_epuises"] = ("Plus de renvoi possible", "لا يمكن إعادة الإرسال", "No more resends possible"),
        ["deja_renvoyee"] = ("Ordonnance déjà renvoyée", "تمت إعادة إرسال الوصفة", "Prescription already resent"),
        ["proposition_expiree"] = ("Proposition expirée", "انتهت صلاحية الاقتراح", "Proposal expired"),
        ["deja_repondu"] = ("Réponse déjà donnée", "تم الرد بالفعل", "Already answered"),
        ["accord_requis"] = ("Accord requis", "الموافقة مطلوبة", "Agreement required"),
        ["deja_ajoutee"] = ("Pharmacie déjà ajoutée", "تمت إضافة الصيدلية", "Pharmacy already added"),
        ["limite_ajouts"] = ("Trop de pharmacies ajoutées", "عدد كبير من الصيدليات المضافة", "Too many pharmacies added"),
        ["recours_deja_depose"] = ("Recours déjà déposé", "تم تقديم الطعن بالفعل", "Appeal already filed"),
        ["certificat"] = ("Certificat client refusé", "شهادة العميل مرفوضة", "Client certificate refused"),
        ["signature"] = ("Signature refusée", "التوقيع مرفوض", "Signature refused"),
        ["format"] = ("Format refusé", "صيغة مرفوضة", "Format refused"),
        ["date"] = ("Date hors fenêtre", "التاريخ خارج النطاق", "Date outside window"),
        ["numero_ancien"] = ("Numéro ancien", "رقم قديم", "Old number"),
        ["erreur"] = ("Erreur", "خطأ", "Error"),
    };

    private static readonly Dictionary<string, (string Fr, string Ar, string En)> Details = new(StringComparer.Ordinal)
    {
        ["telephone_invalide"] = ("Saisissez un numéro de mobile algérien (05, 06 ou 07).", "أدخل رقم هاتف جزائري (05 أو 06 أو 07).", "Enter an Algerian mobile number (05, 06 or 07)."),
        ["prenom_invalide"] = ("Saisissez votre prénom (lettres seulement, 40 caractères au plus).", "أدخل اسمك (حروف فقط، 40 حرفا على الأكثر).", "Enter your first name (letters only, 40 characters at most)."),
        ["version_obsolete"] = ("Le texte a changé : relisez-le avant d'accepter.", "تغير النص: أعد قراءته قبل الموافقة.", "The text has changed: read it again before accepting."),
        ["compte_existant"] = ("Un compte existe déjà pour ce numéro. Passez au comptoir de votre pharmacie.", "يوجد حساب لهذا الرقم. توجه إلى صيدليتك.", "An account already exists for this number. Please visit your pharmacy counter."),
        ["numero_bloque"] = ("Ce numéro ne peut pas être utilisé pour le moment.", "لا يمكن استعمال هذا الرقم حاليا.", "This number cannot be used at the moment."),
        ["non_connecte"] = ("Passez au comptoir de votre pharmacie pour réactiver votre compte.", "توجه إلى صيدليتك لإعادة تفعيل حسابك.", "Please visit your pharmacy counter to reactivate your account."),
        ["compte_non_actif"] = ("Faites activer votre compte au comptoir de votre pharmacie.", "اطلب تفعيل حسابك في صيدليتك.", "Have your account activated at your pharmacy counter."),
        ["suppression_impossible"] = ("Un compte suspendu ou fermé ne peut pas être supprimé.", "لا يمكن حذف حساب معلق أو مغلق.", "A suspended or closed account cannot be deleted."),
        ["compte_suspendu"] = ("Votre compte est suspendu : vous ne pouvez pas envoyer d'ordonnance.", "حسابك معلق: لا يمكنك إرسال وصفة.", "Your account is suspended: you cannot send a prescription."),
        ["compte_clos"] = ("Votre compte est fermé : vous ne pouvez pas envoyer d'ordonnance.", "حسابك مغلق: لا يمكنك إرسال وصفة.", "Your account is closed: you cannot send a prescription."),
        ["reservations_suspendues"] = ("Vos réservations sont suspendues : vous ne pouvez pas envoyer d'ordonnance pour réservation pour le moment. Votre compte reste ouvert.", "حجوزاتك معلقة: لا يمكنك إرسال وصفة للحجز حاليا. حسابك يبقى مفتوحا.", "Your reservations are suspended: you cannot send a prescription for reservation for now. Your account stays open."),
        ["limite_ordonnances"] = ("Vous avez déjà des ordonnances en cours. Réessayez plus tard.", "لديك وصفات جارية بالفعل. أعد المحاولة لاحقا.", "You already have prescriptions in progress. Please try later."),
        ["limite_actives"] = ("Vous avez déjà le nombre maximum d'ordonnances en cours. Attendez qu'une soit terminée, ou annulez-en une.", "لديك الحد الأقصى من الوصفات الجارية. انتظر انتهاء إحداها أو ألغِ واحدة.", "You already have the maximum number of prescriptions in progress. Wait until one is finished, or cancel one."),
        ["limite_jour"] = ("Vous avez atteint le nombre maximum d'envois sur 24 heures. Vous pourrez envoyer à nouveau plus tard.", "لقد بلغت الحد الأقصى للإرسال خلال 24 ساعة. يمكنك الإرسال مجدداً لاحقاً.", "You have reached the maximum number of sends in 24 hours. You can send again later."),
        ["officine_inconnue"] = ("Une des pharmacies choisies n'est plus disponible. Choisissez-en une autre.", "إحدى الصيدليات المختارة لم تعد متاحة. اختر أخرى.", "One of the chosen pharmacies is no longer available. Please pick another."),
        ["etat_incompatible"] = ("Cette action n'est plus possible pour cette ordonnance.", "هذا الإجراء لم يعد ممكنا لهذه الوصفة.", "This action is no longer possible for this prescription."),
        ["taille_incoherente"] = ("L'envoi de la photo a échoué : recommencez l'envoi.", "فشل إرسال الصورة: أعد الإرسال.", "The photo upload failed: please send it again."),
        ["trop_de_requetes"] = ("Réessayez dans quelques instants.", "أعد المحاولة بعد قليل.", "Please try again shortly."),
    };

    public static string Titre(string code, string langue) => Choisir(Titres.GetValueOrDefault(code, Titres["erreur"]), langue);

    public static string? Detail(string code, string langue) => Details.TryGetValue(code, out var d) ? Choisir(d, langue) : null;

    private static string Choisir((string Fr, string Ar, string En) t, string langue) => langue switch { "ar" => t.Ar, "en" => t.En, _ => t.Fr };

    /// <summary>Langue de la réponse : paramètre « lang », sinon premier choix connu de Accept-Language, sinon le français.</summary>
    public static string Langue(HttpContext ctx)
    {
        var l = ctx.Request.Query["lang"].ToString();
        if (l is "fr" or "ar" or "en") return l;
        foreach (var segment in ctx.Request.Headers.AcceptLanguage.ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var court = segment.Split(';')[0].Split('-')[0].ToLowerInvariant();
            if (court is "fr" or "ar" or "en") return court;
        }
        return "fr";
    }

    public static Task EcrireAsync(HttpContext ctx, int statut, string code, string urlPublique, DateTimeOffset? finLe = null)
    {
        var r = ctx.Response;
        if (r.HasStarted) return Task.CompletedTask;
        var langue = Langue(ctx);
        r.StatusCode = statut;
        r.ContentType = TypeContenu;
        r.Headers.CacheControl = "no-store";
        if (statut == 503) r.Headers.RetryAfter = "300";
        var corps = new Dictionary<string, object?>
        {
            ["type"] = (string.IsNullOrWhiteSpace(urlPublique) ? "" : urlPublique.TrimEnd('/')) + "/erreurs/" + code,
            ["title"] = Titre(code, langue),
            ["status"] = statut,
        };
        if (Detail(code, langue) is { } detail) corps["detail"] = detail;
        corps["code"] = code;
        if (finLe is { } fin) corps["finLe"] = fin;
        corps["traceId"] = System.Diagnostics.Activity.Current?.Id ?? ctx.TraceIdentifier;
        if (HttpMethods.IsHead(ctx.Request.Method)) return Task.CompletedTask;
        return r.WriteAsync(JsonSerializer.Serialize(corps, Json), ctx.RequestAborted);
    }
}
