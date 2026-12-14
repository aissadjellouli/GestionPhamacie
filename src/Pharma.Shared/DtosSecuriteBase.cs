namespace Pharma.Shared;

// ---- Sécurité de la base et exports protégés (lot « export », 2026-12-13, script 241) ----

/// <summary>Export protégé : le poste présente le jeton obtenu par POST /api/auth/export/jeton dans cet en-tête.</summary>
public static class EnteteExport
{
    public const string Jeton = "X-Jeton-Export";
    /// <summary>Codes d'erreur (champ « permission » de l'erreur 403) : jeton absent, ou jeton refusé (expiré, déjà utilisé, autre employé, autre export).</summary>
    public const string CodeRequis = "export.jeton_requis", CodeInvalide = "export.jeton_invalide";
}

/// <summary>Familles d'export (le jeton n'est valable que pour la sienne). Mêmes valeurs que Pharma.Application.SecuriteBase.ObjetsExport (test de parité).</summary>
public static class FamillesExport
{
    public const string Contenances = "contenances", PilotageFinancier = "pilotage_financier", Rapport = "rapport", Registre = "registre",
        SuiviClasse = "suivi_classe", JournalFiscal = "journal_fiscal", InventaireEtat = "inventaire_etat", Bordereau = "bordereau",
        RappelLot = "rappel_lot", ClotureCaisse = "cloture_caisse", Carnet = "carnet";
}

/// <summary>Mot de passe de l'employé connecté, ressaisi avant un export ; Objet : famille d'export (contenances, rapport, registre…).</summary>
public sealed record DemandeJetonExportDto(string MotDePasse, string Objet);

/// <summary>Jeton à usage unique, valable jusqu'à ExpireLe (2 minutes), lié à l'employé, à sa session et à la famille d'export.</summary>
public sealed record JetonExportDto(string Jeton, DateTime ExpireLe);

/// <summary>Export fabriqué par le poste (le serveur ne voit pas le fichier) : déclaré avant son écriture ; consomme le jeton et inscrit l'export au journal.</summary>
public sealed record DeclarationExportDto(string Jeton, string Objet, int Lignes, string? Detail = null);

public sealed record JournalNonProtegeDto(string Table, string Proprietaire, bool ProprietaireEstApi, bool DeclencheurDesactive);

public sealed record EtatSecuriteBaseDto(int ConnexionsNonVues, bool SeparationRolesFaite, IReadOnlyList<JournalNonProtegeDto> JournauxNonProteges,
    bool SondeActive, DateTime? DerniereLecture, DateTime? DerniereErreur, int EchecsConsecutifs, int SessionsApi, int SessionsHorsApi,
    int IntervalleSecondes, bool VisibiliteComplete, bool Alerte);

public sealed record ConnexionExterneDto(long Id, DateTime DetecteeLe, int Pid, DateTime DebutSession, string? Compte, string? Application, string? Adresse,
    bool OutilTracodex, long? InterventionId, bool AlerteEnvoyee, DateTime? VueLe, string? VuePar);

public sealed record InterventionTechniqueDto(long Id, DateTime OuverteLe, DateTime FinPrevueLe, DateTime? FermeeLe, string CompteWindows, string Intervenant,
    string? Societe, string Motif, string OuvertePar, string? Rapport, bool ARapport, DateTime? RapportEnvoyeLe);
