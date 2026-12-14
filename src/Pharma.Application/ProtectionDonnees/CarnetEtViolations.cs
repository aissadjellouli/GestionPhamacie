using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Pharma.Application.Administration;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.ProtectionDonnees;

// ---- Carnet des opérations : lecture et extrait pour l'ANPDP (loi 18-07 art. 41 bis 3 ; scripts 252 et 253) ----

/// <summary>
/// Ligne du carnet : une action du journal (Source « journal ») ou un lot transmis au central (Source « transmission », sync_lot : présenté
/// comme une transmission au sous-traitant, jamais recopié dans journal_audit). Motif et destinataire : codes et libellés.
/// </summary>
public sealed record LigneCarnet(string Source, long Id, DateTime Le, long? EmployeId, string? Employe, string Action, string? TableCible,
    long? EnregistrementId, string MotifCode, string Motif, string? MotifTexte, string? Poste, string DestinataireCode, string Destinataire,
    string? DetailsJson);

/// <summary>Filtres du carnet : période (dates incluses), motif, destinataire, employé, source (journal ou transmission).</summary>
public sealed record FiltreCarnet(DateOnly? Du, DateOnly? Au, string? Motif, string? Destinataire, long? EmployeId, string? Source);

public sealed record ElementCarnet(string Code, string Libelle);
public sealed record EmployeCarnet(long Id, string Nom);
public sealed record ReferentielCarnet(IReadOnlyList<ElementCarnet> Motifs, IReadOnlyList<ElementCarnet> Destinataires, IReadOnlyList<EmployeCarnet> Employes);

public interface ICarnetLecture
{
    Task<Page<LigneCarnet>> PageAsync(FiltreCarnet filtre, DemandePage page, CancellationToken ct = default);
    Task<int> CompterAsync(FiltreCarnet filtre, CancellationToken ct = default);
    /// <summary>Lignes du filtre, de la plus ancienne à la plus récente (extrait), au plus <paramref name="max"/>.</summary>
    Task<IReadOnlyList<LigneCarnet>> ToutesAsync(FiltreCarnet filtre, int max, CancellationToken ct = default);
    Task<ReferentielCarnet> ReferentielAsync(CancellationToken ct = default);
}

public sealed record ContenuExtraitCarnet(IdentitePharmacie? Pharmacie, DateOnly Du, DateOnly Au, string Filtres, DateTime EditeLeUtc, string EditePar,
    IReadOnlyList<LigneCarnet> Lignes);

public interface IDocumentsCarnet
{
    byte[] ExtraitCarnet(ContenuExtraitCarnet contenu);
}

/// <summary>Extrait remis : fichier, nom, type, empreinte SHA-256 (hexadécimal, inscrite au carnet), nombre de lignes.</summary>
public sealed record ExtraitCarnet(byte[] Contenu, string NomFichier, string TypeContenu, string Empreinte, int Lignes);

/// <summary>
/// Carnet des opérations (écran du poste, droit « protection.donnees », titulaire par défaut). Lecture paginée et filtrée, tracée une fois par
/// page et par filtre (« carnet_consulte », une fois par minute au plus). Extrait PDF ou CSV pour l'ANPDP : période obligatoire (366 jours au
/// plus), 5 000 lignes au plus en PDF et 100 000 en CSV ; sans les détails libres des actions (minimisation : ils peuvent contenir des données
/// personnelles) ; empreinte SHA-256 du fichier remis inscrite au carnet (« carnet_extrait », destinataire ANPDP).
/// </summary>
public sealed class CarnetDesOperations(ICarnetLecture lecture, IDocumentsCarnet documents, IPharmacie pharmacie, IPermissionService droits,
    IJournal journal, TraceConsultation trace, IHorloge horloge)
{
    public const string SourceJournal = "journal", SourceTransmission = "transmission";
    public const int PeriodeMaxJours = 366, LignesMaxPdf = 5_000, LignesMaxCsv = 100_000;

    public async Task<Page<LigneCarnet>> PageAsync(FiltreCarnet filtre, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ProtectionDonnees, "lire le carnet des opérations", ct);
        var f = Valider(filtre);
        var p = await lecture.PageAsync(f, page, ct);
        await trace.NoterAsync(utilisateurId, ActionsCarnet.CarnetConsulte, null, null, Details(f, p.Numero), Permissions.ProtectionDonnees,
            MotifsCarnet.ProtectionDonnees, ct);
        return p;
    }

    public async Task<ReferentielCarnet> ReferentielAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ProtectionDonnees, "lire le carnet des opérations", ct);
        return await lecture.ReferentielAsync(ct);
    }

    public async Task<ExtraitCarnet> ExtraireAsync(FiltreCarnet filtre, string? format, long utilisateurId, string? employe, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ProtectionDonnees, "remettre un extrait du carnet des opérations", ct);
        var f = Valider(filtre);
        var fmt = format?.Trim().ToLowerInvariant();
        if (fmt is not ("csv" or "pdf")) throw new RegleMetierException("Format de l’extrait : PDF ou CSV.");
        if (f.Du is not { } du || f.Au is not { } au) throw new RegleMetierException("Choisissez la période de l’extrait (du… au…).", "du");
        if (au.DayNumber - du.DayNumber + 1 > PeriodeMaxJours)
            throw new RegleMetierException($"Un extrait couvre {PeriodeMaxJours} jours au plus : resserrez la période.", "au");
        var max = fmt == "pdf" ? LignesMaxPdf : LignesMaxCsv;
        var total = await lecture.CompterAsync(f, ct);
        if (total == 0) throw new RegleMetierException("Aucune opération pour ces filtres : rien à extraire.");
        if (total > max)
            throw new RegleMetierException($"{total:N0} opérations pour ces filtres : un extrait {fmt.ToUpperInvariant()} en contient {max:N0} au plus. Resserrez la période ou les filtres"
                + (fmt == "pdf" ? ", ou choisissez le CSV." : "."), "du");
        var lignes = await lecture.ToutesAsync(f, max, ct);
        var filtres = TexteFiltres(f);
        var contenu = fmt == "csv"
            ? Csv(lignes)
            : documents.ExtraitCarnet(new ContenuExtraitCarnet(await pharmacie.LireAsync(ct), du, au, filtres, horloge.MaintenantUtc, employe ?? "", lignes));
        var empreinte = Convert.ToHexString(SHA256.HashData(contenu)).ToLowerInvariant();
        var details = Details(f, null);
        details["format"] = fmt;
        details["lignes"] = lignes.Count;
        details["taille_octets"] = contenu.Length;
        details["empreinte_sha256"] = empreinte;
        details["destinataire"] = "anpdp";
        await journal.EcrireAvecMotifAsync(utilisateurId, ActionsCarnet.CarnetExtrait, null, null, details, Permissions.ProtectionDonnees,
            MotifsCarnet.ProtectionDonnees, ct);
        var nom = $"carnet_operations_{du:yyyyMMdd}_{au:yyyyMMdd}.{fmt}";
        return new ExtraitCarnet(contenu, nom, fmt == "csv" ? "text/csv; charset=utf-8" : "application/pdf", empreinte, lignes.Count);
    }

    private static FiltreCarnet Valider(FiltreCarnet f)
    {
        if (f.Du is { } d && f.Au is { } a && a < d) throw new RegleMetierException("La date de fin précède la date de début.", "au");
        static string? Code(string? c) => string.IsNullOrWhiteSpace(c) ? null : c.Trim().ToLowerInvariant();
        var motif = Code(f.Motif);
        var destinataire = Code(f.Destinataire);
        var source = Code(f.Source);
        if (motif is not null && (motif.Length > 40 || !motif.All(ch => ch is (>= 'a' and <= 'z') or '_'))) throw new RegleMetierException("Motif inconnu.", "motif");
        if (destinataire is not null && (destinataire.Length > 20 || !destinataire.All(ch => ch is (>= 'a' and <= 'z') or '_')))
            throw new RegleMetierException("Destinataire inconnu.", "destinataire");
        if (source is not null and not (SourceJournal or SourceTransmission)) throw new RegleMetierException("Source inconnue.", "source");
        return new FiltreCarnet(f.Du, f.Au, motif, destinataire, f.EmployeId, source);
    }

    // Filtres fermés seulement ; « filtre_destinataire » (jamais « destinataire » : ce nom déclare le destinataire de l'action elle-même)
    private static Dictionary<string, object?> Details(FiltreCarnet f, int? page)
    {
        var d = new Dictionary<string, object?> { ["du"] = f.Du, ["au"] = f.Au, ["filtre_motif"] = f.Motif, ["filtre_destinataire"] = f.Destinataire,
            ["filtre_employe"] = f.EmployeId, ["source"] = f.Source };
        if (page is { } p) d["page"] = p;
        return d;
    }

    private static string TexteFiltres(FiltreCarnet f)
    {
        var morceaux = new List<string>();
        if (f.Motif is { } m) morceaux.Add($"motif {m}");
        if (f.Destinataire is { } d) morceaux.Add($"destinataire {d}");
        if (f.EmployeId is { } e) morceaux.Add($"employé n° {e}");
        if (f.Source is { } s) morceaux.Add(s == SourceTransmission ? "transmissions au central seulement" : "journal des actions seulement");
        return morceaux.Count == 0 ? "toutes les opérations" : string.Join(", ", morceaux);
    }

    /// <summary>CSV (UTF-8 avec BOM, « ; », fin de ligne CRLF) ; une valeur qui commence par = + - @ est précédée d'une apostrophe (tableur).</summary>
    public static byte[] Csv(IReadOnlyList<LigneCarnet> lignes)
    {
        var sb = new StringBuilder();
        sb.Append("Date et heure;Source;Employé;Poste;Opération;Objet;Motif;Motif saisi;Destinataire\r\n");
        foreach (var l in lignes)
        {
            sb.Append(string.Join(';', new[]
            {
                l.Le.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                l.Source == SourceTransmission ? "Transmission au sous-traitant" : "Journal des actions",
                l.Employe ?? (l.Source == SourceTransmission ? "automatique" : "—"), l.Poste ?? "", l.Action, Objet(l), l.Motif, l.MotifTexte ?? "",
                l.Destinataire
            }.Select(Champ)));
            sb.Append("\r\n");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    /// <summary>Objet visé : « table n° id » ; pour une transmission : lot et nombre de lignes.</summary>
    public static string Objet(LigneCarnet l) => l.Source == SourceTransmission
        ? $"lot n° {l.EnregistrementId}" + (NombreLignes(l.DetailsJson) is { } n ? $" ({n} lignes)" : "")
        : l.TableCible is { } t ? (l.EnregistrementId is { } id ? $"{t} n° {id}" : t) : "";

    private static long? NombreLignes(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("lignes", out var v) && v.TryGetInt64(out var n) ? n : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static string Champ(string v)
    {
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@') v = "'" + v;
        return v.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}

// ---- Inventaire des violations de données (script 253) ----

/// <summary>
/// Violation inscrite. EcheanceNotification : jour de la découverte + 5 jours ; NotifieeLe : première notification à l'ANPDP ; Etat : « notifiee »,
/// « en_retard », « proche » ou « a_notifier » (RegleViolationsDonnees.EtatNotification).
/// </summary>
public sealed record ViolationDonnees(long Id, DateTime DecouverteLe, DateOnly? SurvenueLe, string Origine, string Nature, string Description,
    string DonneesTouchees, string PersonnesTouchees, int? NombrePersonnes, string? Consequences, string Mesures, DateTime CreeLe, string CreePar,
    DateOnly EcheanceNotification, DateOnly? NotifieeLe, string? ReferenceAnpdp, DateOnly? InformationPersonnesLe, DateOnly? ClotureeLe, int Suivis,
    string Etat, int JoursRestants);

public sealed record SuiviViolation(long Id, string Type, DateOnly Le, string? Texte, string? Reference, DateTime CreeLe, string CreePar);

/// <summary>Saisie d'une violation (DecouverteLe en heure UTC ; textes non vérifiés).</summary>
public sealed record SaisieViolation(DateTime? DecouverteLe, DateOnly? SurvenueLe, string? Origine, string? Nature, string? Description,
    string? DonneesTouchees, string? PersonnesTouchees, int? NombrePersonnes, string? Consequences, string? Mesures);

/// <summary>Filtre : etat (a_notifier, en_retard, notifiee, ouverte, cloturee), période sur le jour de la découverte.</summary>
public sealed record FiltreViolations(string? Etat, DateOnly? Du, DateOnly? Au, DateOnly Aujourdhui);

public sealed record CompteursViolations(int EnRetard, int ANotifier);

public interface IViolationsDonnees
{
    Task<long> InscrireAsync(SaisieViolation saisie, long utilisateurId, CancellationToken ct = default);
    Task<long> AjouterSuiviAsync(long violationId, string type, DateOnly le, string? texte, string? reference, long utilisateurId, CancellationToken ct = default);
    Task<ViolationDonnees?> LireAsync(long id, DateOnly aujourdhui, CancellationToken ct = default);
    Task<Page<ViolationDonnees>> PageAsync(FiltreViolations filtre, DemandePage page, CancellationToken ct = default);
    Task<IReadOnlyList<SuiviViolation>> SuivisAsync(long violationId, CancellationToken ct = default);
    Task<CompteursViolations> CompterAsync(DateOnly aujourdhui, CancellationToken ct = default);
}

/// <summary>
/// Inventaire des violations de données (droit « protection.donnees »). Inscrire : découverte (pas dans le futur, un an au plus en arrière),
/// survenue (facultative, pas après la découverte), origine, nature, description, données et personnes touchées, mesures obligatoires. Suivre :
/// notification à l'ANPDP (sous 5 jours), information des personnes, mesure (décrite), clôture (après la notification). Rien ne se modifie ni
/// ne s'efface. Journal : identifiants, nature, origine, dates, jamais les descriptions (elles peuvent contenir des données personnelles).
/// </summary>
public sealed class InventaireViolations(IViolationsDonnees violations, IPermissionService droits, IJournal journal, TraceConsultation trace, IHorloge horloge)
{
    public const string ActionInscrite = "violation_inscrite";
    public const string ActionSuivi = "violation_suivi";
    public const string ActionConsultee = "violations_consultees";

    public async Task<long> InscrireAsync(SaisieViolation s, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ProtectionDonnees, "inscrire une violation de données", ct);
        var maintenant = horloge.MaintenantUtc;
        if (s.DecouverteLe is not { } decouverte) throw new RegleMetierException("Indiquez la date et l’heure de la découverte.", "decouverte_le");
        decouverte = DateTime.SpecifyKind(decouverte, DateTimeKind.Utc);
        if (decouverte > maintenant.AddMinutes(5)) throw new RegleMetierException("La découverte ne peut pas être dans le futur.", "decouverte_le");
        if ((maintenant - decouverte).TotalDays > RegleViolationsDonnees.AncienneteMaxJours)
            throw new RegleMetierException($"La découverte remonte à plus de {RegleViolationsDonnees.AncienneteMaxJours} jours : vérifiez la date.", "decouverte_le");
        var jourDecouverte = DateOnly.FromDateTime(decouverte.ToLocalTime());
        if (s.SurvenueLe is { } survenue && survenue > jourDecouverte)
            throw new RegleMetierException("La violation ne peut pas être survenue après sa découverte.", "survenue_le");
        if (s.Origine is not { } origine || !RegleViolationsDonnees.Origines.ContainsKey(origine))
            throw new RegleMetierException("Choisissez qui a découvert la violation.", "origine");
        if (s.Nature is not { } nature || !RegleViolationsDonnees.Natures.ContainsKey(nature))
            throw new RegleMetierException("Choisissez la nature de la violation.", "nature");
        var description = Texte(s.Description, RegleViolationsDonnees.DescriptionMax, "Décrivez ce qui s’est passé.", "Description", "description");
        var donnees = Texte(s.DonneesTouchees, RegleViolationsDonnees.DonneesMax, "Indiquez les données touchées.", "Données touchées", "donnees_touchees");
        var personnes = Texte(s.PersonnesTouchees, RegleViolationsDonnees.PersonnesMax, "Indiquez les personnes touchées (patients, employés…).",
            "Personnes touchées", "personnes_touchees");
        var mesures = Texte(s.Mesures, RegleViolationsDonnees.MesuresMax, "Indiquez les mesures prises.", "Mesures", "mesures");
        var consequences = string.IsNullOrWhiteSpace(s.Consequences) ? null
            : Texte(s.Consequences, RegleViolationsDonnees.DescriptionMax, "", "Conséquences", "consequences");
        if (s.NombrePersonnes is < 0 or > 10_000_000) throw new RegleMetierException("Nombre de personnes : entre 0 et 10 000 000.", "nombre_personnes");

        var id = await violations.InscrireAsync(new SaisieViolation(decouverte, s.SurvenueLe, origine, nature, description, donnees, personnes,
            s.NombrePersonnes, consequences, mesures), utilisateurId, ct);
        await journal.EcrireAvecMotifAsync(utilisateurId, ActionInscrite, "violation_donnees", id, new Dictionary<string, object?>
            { ["nature"] = nature, ["origine"] = origine, ["decouverte_le"] = jourDecouverte, ["nombre_personnes"] = s.NombrePersonnes,
              ["echeance_anpdp"] = RegleViolationsDonnees.EcheanceNotification(jourDecouverte) },
            Permissions.ProtectionDonnees, MotifsCarnet.ProtectionDonnees, ct);
        return id;
    }

    public async Task<long> AjouterSuiviAsync(long violationId, string? type, DateOnly? le, string? texte, string? reference, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ProtectionDonnees, "suivre une violation de données", ct);
        var aujourdhui = horloge.Aujourdhui;
        var v = await violations.LireAsync(violationId, aujourdhui, ct) ?? throw new RegleMetierException("Violation introuvable.");
        if (type is null || !RegleViolationsDonnees.Suivis.ContainsKey(type)) throw new RegleMetierException("Choisissez la suite à inscrire.", "type");
        if (v.ClotureeLe is not null) throw new RegleMetierException("Cette violation est close : aucune suite ne s’ajoute plus.");
        var jour = le ?? aujourdhui;
        if (jour > aujourdhui) throw new RegleMetierException("La date ne peut pas être dans le futur.", "le");
        if (jour < DateOnly.FromDateTime(v.DecouverteLe.ToLocalTime())) throw new RegleMetierException("La date précède la découverte de la violation.", "le");
        var note = string.IsNullOrWhiteSpace(texte) ? null : texte.Trim();
        if (note is { Length: > RegleViolationsDonnees.TexteSuiviMax })
            throw new RegleMetierException($"Texte : {RegleViolationsDonnees.TexteSuiviMax} caractères au plus.", "texte");
        if (type == RegleViolationsDonnees.SuiviMesure && note is null) throw new RegleMetierException("Décrivez la mesure prise.", "texte");
        var refe = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        if (refe is { Length: > RegleViolationsDonnees.ReferenceMax })
            throw new RegleMetierException($"Référence : {RegleViolationsDonnees.ReferenceMax} caractères au plus.", "reference");
        // Clôture seulement après la notification à l'ANPDP (choix prudent, à confirmer par le juriste : toute violation est notifiée)
        if (type == RegleViolationsDonnees.SuiviCloture && v.NotifieeLe is null)
            throw new RegleMetierException("Notifiez d’abord la violation à l’ANPDP, puis clôturez-la.", "type");

        var id = await violations.AjouterSuiviAsync(violationId, type, jour, note, refe, utilisateurId, ct);
        await journal.EcrireAvecMotifAsync(utilisateurId, ActionSuivi, "violation_donnees", violationId, new Dictionary<string, object?>
            { ["type"] = type, ["le"] = jour, ["hors_delai"] = type == RegleViolationsDonnees.SuiviNotificationAnpdp && jour > v.EcheanceNotification },
            Permissions.ProtectionDonnees, MotifsCarnet.ProtectionDonnees, ct);
        return id;
    }

    public async Task<Page<ViolationDonnees>> ListerAsync(string? etat, DateOnly? du, DateOnly? au, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ProtectionDonnees, "consulter l’inventaire des violations de données", ct);
        if (du is { } d && au is { } a && a < d) throw new RegleMetierException("La date de fin précède la date de début.", "au");
        var e = string.IsNullOrWhiteSpace(etat) ? null : etat.Trim();
        if (e is not null and not ("a_notifier" or "en_retard" or "notifiee" or "ouverte" or "cloturee")) throw new RegleMetierException("État inconnu.", "etat");
        var p = await violations.PageAsync(new FiltreViolations(e, du, au, horloge.Aujourdhui), page, ct);
        await trace.NoterAsync(utilisateurId, ActionConsultee, "violation_donnees", null, new Dictionary<string, object?>
            { ["etat"] = e, ["du"] = du, ["au"] = au, ["page"] = p.Numero }, Permissions.ProtectionDonnees, MotifsCarnet.ProtectionDonnees, ct);
        return p;
    }

    public async Task<(ViolationDonnees Violation, IReadOnlyList<SuiviViolation> Suivis)> LireAsync(long id, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ProtectionDonnees, "consulter une violation de données", ct);
        var v = await violations.LireAsync(id, horloge.Aujourdhui, ct) ?? throw new RegleMetierException("Violation introuvable.");
        await trace.NoterAsync(utilisateurId, ActionConsultee, "violation_donnees", id, new Dictionary<string, object?>(), Permissions.ProtectionDonnees,
            MotifsCarnet.ProtectionDonnees, ct);
        return (v, await violations.SuivisAsync(id, ct));
    }

    private static string Texte(string? valeur, int max, string manquant, string nom, string champ)
    {
        var t = valeur?.Trim();
        if (string.IsNullOrEmpty(t)) throw new RegleMetierException(manquant, champ);
        if (t.Length > max) throw new RegleMetierException($"{nom} : {max} caractères au plus.", champ);
        return t;
    }
}
