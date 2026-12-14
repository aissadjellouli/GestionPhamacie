namespace Pharma.Shared;

/// <summary>
/// Libellés fixes du ticket de caisse, en français (par défaut) ou en arabe (lot « petits correctifs », décision du titulaire du 2026-12-13).
/// La langue est réglée par l'ÉDITEUR seul, au serveur central, et descend dans la base de l'officine (reglage_central, clé
/// « reglage_editeur », champ « langue_ticket ») ; le titulaire ne la change pas. Noms des produits, coordonnées de la pharmacie, lignes de
/// retour, de garde et liste CHIFA ne sont pas traduits. Textes arabes [À VÉRIFIER par un lecteur arabophone].
/// Même texte pour le ticket imprimé (poste) et le ticket PDF (serveur de l'officine).
/// </summary>
#if NOMS_PRODUIT_INTERNE
internal static class LibellesTicket   // copie compilée dans Pharma.Infrastructure (qui ne référence pas Pharma.Shared)
#else
public static class LibellesTicket
#endif
{
    public const string Francais = "fr";
    public const string Arabe = "ar";

    /// <summary>Langue reconnue : « ar » ; toute autre valeur (absente, illisible, inconnue) : « fr ».</summary>
    public static string Normaliser(string? langue) => string.Equals(langue?.Trim(), Arabe, StringComparison.OrdinalIgnoreCase) ? Arabe : Francais;

    public static bool EstArabe(string? langue) => Normaliser(langue) == Arabe;

    private static readonly Dictionary<string, (string Fr, string Ar)> Textes = new()
    {
        ["ticket"] = ("Ticket", "وصل البيع"),
        ["recu"] = ("Reçu d’encaissement de dette", "وصل تسديد دين"),
        ["date"] = ("Date", "التاريخ"),
        ["vendeur"] = ("Vendeur", "البائع"),
        ["etat"] = ("État", "الحالة"),
        ["annulee"] = ("Vente annulée", "بيع ملغى"),
        ["annulee_maj"] = ("VENTE ANNULÉE", "بيع ملغى"),
        ["client"] = ("Client", "الزبون"),
        ["tiers_payant"] = ("Tiers payant", "الطرف الدافع"),
        ["tel"] = ("Tél.", "الهاتف"),
        ["total"] = ("Total", "المجموع"),
        ["montant_initial"] = ("Montant initial", "المبلغ الأولي"),
        ["remises"] = ("Remises", "التخفيضات"),
        ["remise"] = ("Remise", "تخفيض"),
        ["don"] = ("Don", "تبرع"),
        ["don_partiel"] = ("Don partiel", "تبرع جزئي"),
        ["part"] = ("Part", "حصة"),
        ["organisme"] = ("organisme", "الهيئة"),
        ["ecart_chifa"] = ("Écart Chifa payé par le patient", "فارق الشفاء يدفعه المريض"),
        ["majoration_chifa"] = ("Majoration Chifa", "زيادة الشفاء"),
        ["vignettes"] = ("Vignettes à coller", "القسيمات الواجب لصقها"),
        ["a_payer_patient"] = ("À payer par le patient", "المبلغ الذي يدفعه المريض"),
        ["a_payer"] = ("À PAYER", "المبلغ المستحق"),
        ["montant_regle"] = ("Montant réglé", "المبلغ المسدد"),
        ["paye_avoir"] = ("Payé par avoir", "مدفوع من الرصيد"),
        ["reglement"] = ("Règlement", "الدفع"),
        ["rendu"] = ("Rendu", "المبلغ المرجع"),
        ["retour"] = ("Retour", "إرجاع"),
        ["droit_timbre"] = ("Droit de timbre", "رسم الطابع"),
        ["t_medicaments"] = ("T. médicaments", "مجموع الأدوية"),
        ["t_autres"] = ("T. autres produits", "مجموع المنتجات الأخرى"),
        ["dont_shp"] = ("dont SHP", "منها SHP"),
        ["merci"] = ("Merci de votre visite.", "شكرا على زيارتكم."),
        ["da"] = ("DA", "دج"),
        ["especes"] = ("Espèces", "نقدا"),
        ["carte"] = ("Carte", "بطاقة"),
        ["cheque"] = ("Chèque", "صك"),
        ["credit"] = ("Crédit", "بالآجل"),
        ["virement"] = ("Virement", "تحويل"),
        ["avoir"] = ("Avoir du patient", "رصيد المريض"),
    };

    /// <summary>Libellé de la clé dans la langue ; clé inconnue : la clé elle-même (jamais d'exception à l'impression).</summary>
    public static string Texte(string? langue, string cle) =>
        Textes.TryGetValue(cle, out var t) ? (EstArabe(langue) ? t.Ar : t.Fr) : cle;

    /// <summary>Mode de paiement (especes, carte…) dans la langue ; mode inconnu : tel quel.</summary>
    public static string Mode(string? langue, string mode) => mode is "especes" or "carte" or "cheque" or "credit" or "virement" or "avoir"
        ? Texte(langue, mode) : mode;

    /// <summary>Titre du ticket : « Ticket T-000123 » ou reçu d'encaissement de dette (n° RC-…).</summary>
    public static string Titre(string? langue, string numero) =>
        $"{Texte(langue, numero.StartsWith("RC-", StringComparison.Ordinal) ? "recu" : "ticket")} {numero}";

    /// <summary>Montant au format du ticket : « 1 234,56 DA » (arabe : « 1 234,56 دج », chiffres usuels).</summary>
    public static string Montant(string? langue, decimal montant) =>
        montant.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " " + Texte(langue, "da");
}
