using Pharma.Application.Achats;
using Pharma.Application.Caisse;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Application.Integrite;
using Pharma.Application.Securite;
using Pharma.Domain.Securite;

namespace Pharma.Application.Administration;

// ---- Barre d'état du poste : compteurs des pastilles (2026-11-21, maquette « Barre d'état » validée) ----
// Une seule lecture groupée et légère, ouverte à tout employé connecté : chaque compteur n'est rendu qu'à l'employé qui a le droit
// de l'écran correspondant (0 ou faux sinon). Aucune donnée personnelle ni montant : des nombres et un drapeau.

/// <summary>
/// Compteurs de la barre d'état. 0 (ou faux) : rien à signaler, ou pas le droit de le voir.
/// VentesEnAttente : paniers mis de côté sur ce poste (caisse.vendre). ProduitsDisponibles : demandes de patients pas encore prévenus et
/// produits dus des ventes en attente, redevenus disponibles (caisse.vendre). VoletsChifa : ventes Chifa en attente de volet (caisse.vendre).
/// ChifaADeposer : ventes Chifa à déposer en bordereau (chifa.bordereaux). TraitesAPayer : traites échues ou à échéance sous 7 jours
/// (achats.regler). JournauxEnAnomalie : dernière vérification d'une chaîne de journaux rompue ou en erreur (titulaire).
/// DemandesConfrereExpirees (script 223) : demandes à un confrère sans arrivée après 24 heures, patient à rappeler (caisse.vendre).
/// DemandesConfrereServies (2c-4, 2026-12-09) : demandes que le confrère a servies par le central, produit à recevoir (caisse.vendre).
/// InstancesEchues (script 229, V2) : ventes en instance d'ordonnance dont le délai est dépassé, à décider par le titulaire (titulaire seul,
/// chaque jour tant qu'il n'a pas choisi).
/// DroitsPersonnesEnRetard et DroitsPersonnesProches (script 243) : demandes d'accès ou de rectification des patients dont l'échéance (10 jours)
/// est dépassée, ou dans 3 jours au plus (droit patients.droits_personnes). NomenclatureJours : jours depuis l'import de la nomenclature nationale
/// quand elle a plus de 2 mois, sinon 0 (titulaire seul, comme l'écran Administration › Nomenclature).
/// ViolationsEnRetard et ViolationsANotifier (script 253) : violations de données non notifiées à l'ANPDP, échéance de 5 jours dépassée, ou
/// toutes celles à notifier (droit protection.donnees).
/// </summary>
public sealed record CompteursBarre(int VentesEnAttente, int ProduitsDisponibles, int VoletsChifa, int ChifaADeposer, int TraitesAPayer,
    bool JournauxEnAnomalie, int DemandesConfrereExpirees = 0, int DemandesConfrereServies = 0, int InstancesEchues = 0,
    int DroitsPersonnesEnRetard = 0, int DroitsPersonnesProches = 0, int NomenclatureJours = 0, int ViolationsEnRetard = 0, int ViolationsANotifier = 0)
{
    public static readonly CompteursBarre Rien = new(0, 0, 0, 0, 0, false);
}

/// <summary>Droits utiles à la barre : seuls ces droits ouvrent un compteur (règle testée sans base).</summary>
public static class RegleCompteursBarre
{
    /// <summary>Compteurs bruts filtrés selon les droits de l'employé (le reste est remis à 0 / faux).</summary>
    public static CompteursBarre Filtrer(CompteursBarre bruts, IReadOnlyCollection<string> droits, bool titulaire)
    {
        var vendre = droits.Contains(Permissions.CaisseVendre);
        return new CompteursBarre(
            vendre ? bruts.VentesEnAttente : 0,
            vendre ? bruts.ProduitsDisponibles : 0,
            vendre ? bruts.VoletsChifa : 0,
            droits.Contains(Permissions.ChifaBordereaux) ? bruts.ChifaADeposer : 0,
            droits.Contains(Permissions.AchatsRegler) ? bruts.TraitesAPayer : 0,
            titulaire && bruts.JournauxEnAnomalie,
            vendre ? bruts.DemandesConfrereExpirees : 0,
            vendre ? bruts.DemandesConfrereServies : 0,
            titulaire ? bruts.InstancesEchues : 0,
            droits.Contains(Permissions.PatientsDroitsPersonnes) ? bruts.DroitsPersonnesEnRetard : 0,
            droits.Contains(Permissions.PatientsDroitsPersonnes) ? bruts.DroitsPersonnesProches : 0,
            titulaire ? bruts.NomenclatureJours : 0,
            droits.Contains(Permissions.ProtectionDonnees) ? bruts.ViolationsEnRetard : 0,
            droits.Contains(Permissions.ProtectionDonnees) ? bruts.ViolationsANotifier : 0);
    }
}

/// <summary>
/// Mémoire de 30 secondes des compteurs : ceux de l'officine (identiques pour tous les postes) et les ventes en attente de chaque poste.
/// Chaque poste relit la barre toutes les minutes et à chaque changement d'écran : la base n'est interrogée qu'une fois par période.
/// </summary>
public sealed class MemoireCompteursBarre(IHorloge horloge)
{
    public static readonly TimeSpan Duree = TimeSpan.FromSeconds(30);
    /// <summary>Postes gardés au plus (au-delà, la mémoire des postes est vidée) : borne la mémoire du serveur.</summary>
    public const int PostesMax = 200;
    private readonly object verrou = new();
    private (DateTime Quand, CompteursBarre Officine)? officine;
    private readonly Dictionary<string, (DateTime Quand, int Nombre)> postes = new(StringComparer.Ordinal);

    private bool Frais(DateTime quand) => horloge.MaintenantUtc >= quand && horloge.MaintenantUtc - quand < Duree;

    public bool LireOfficine(out CompteursBarre c)
    {
        lock (verrou)
            if (officine is { } o && Frais(o.Quand)) { c = o.Officine; return true; }
        c = CompteursBarre.Rien;
        return false;
    }

    public void GarderOfficine(CompteursBarre c) { lock (verrou) officine = (horloge.MaintenantUtc, c); }

    public bool LirePoste(string poste, out int nombre)
    {
        lock (verrou)
            if (postes.TryGetValue(poste, out var p) && Frais(p.Quand)) { nombre = p.Nombre; return true; }
        nombre = 0;
        return false;
    }

    /// <summary>Tout oublier : un signal du flux des postes (vente en attente, réception…) rend les compteurs gardés faux.</summary>
    public void Vider()
    {
        lock (verrou)
        {
            officine = null;
            postes.Clear();
        }
    }

    public void GarderPoste(string poste, int nombre)
    {
        lock (verrou)
        {
            if (postes.Count >= PostesMax && !postes.ContainsKey(poste)) postes.Clear();
            postes[poste] = (horloge.MaintenantUtc, nombre);
        }
    }
}

/// <summary>
/// Lecture des compteurs de la barre d'état pour l'employé connecté. Chaque compteur est lu à part : une erreur de lecture le laisse à 0
/// (rien n'est affiché) sans rien bloquer. Les compteurs de l'officine sont lus pour tous puis filtrés par les droits de l'employé.
/// </summary>
public sealed class ConsulterCompteursBarre(IVentesEnAttente ventesEnAttente, IDemandesPatients demandes, IRapprochementsVolet volets,
    IBordereaux bordereaux, ITraites traites, IIntegriteDepot integrite, IPermissionService droits, MemoireCompteursBarre memoire, IHorloge horloge,
    ITraceErreurs? trace = null, Stock.IDemandesConfrere? demandesConfrere = null, IVentesEnInstance? instances = null,
    Patients.IDemandesDroitsPersonnes? droitsPersonnes = null, Catalogue.INomenclature? nomenclature = null,
    ProtectionDonnees.IViolationsDonnees? violations = null)
{
    public async Task<CompteursBarre> ExecuterAsync(long utilisateurId, string? poste, CancellationToken ct = default)
    {
        var liste = await droits.ListerAsync(utilisateurId, ct);
        var titulaire = await droits.EstTitulaireAsync(utilisateurId, ct);
        if (!titulaire && !liste.Contains(Permissions.CaisseVendre) && !liste.Contains(Permissions.ChifaBordereaux)
            && !liste.Contains(Permissions.AchatsRegler) && !liste.Contains(Permissions.PatientsDroitsPersonnes)
            && !liste.Contains(Permissions.ProtectionDonnees))
            return CompteursBarre.Rien;

        var officine = await LireOfficineAsync(ct);

        var enAttente = 0;
        if (!string.IsNullOrWhiteSpace(poste) && liste.Contains(Permissions.CaisseVendre))
        {
            var p = poste.Trim();
            if (!memoire.LirePoste(p, out enAttente))
            {
                // Tous les postes (2026-11-29) : une vente en attente se reprend depuis n'importe quel poste ; une vente en cours sur un
                // poste (reprise, script 177) ne compte pas (décision du titulaire du 2026-11-29, Q7)
                enAttente = await LireAsync("ventes en attente", async () => (await ventesEnAttente.ListerToutesAsync(ct)).Count(v => !v.EnCours));
                memoire.GarderPoste(p, enAttente);
            }
        }
        return RegleCompteursBarre.Filtrer(officine with { VentesEnAttente = enAttente }, liste, titulaire);
    }

    /// <summary>
    /// Compteurs de l'officine, identiques pour tous les postes, sans filtre de droits (ventes en attente à 0) : gardés 30 s ; lus aussi
    /// par le guetteur des signaux (toutes les 30 s), qui ne prévient les postes que s'ils ont changé.
    /// </summary>
    public async Task<CompteursBarre> LireOfficineAsync(CancellationToken ct = default)
    {
        if (!memoire.LireOfficine(out var officine))
        {
            var droitsP = droitsPersonnes is null ? new Patients.CompteursDroitsPersonnes(0, 0)
                : await LecturePatientsAsync(droitsPersonnes, ct);
            var viol = violations is null ? new ProtectionDonnees.CompteursViolations(0, 0) : await LectureViolationsAsync(violations, ct);
            officine = new CompteursBarre(0,
                await LireAsync("produits redevenus disponibles", async () =>
                    (await demandes.DisponiblesAsync(ct)).Count + (await demandes.ProduitsDusDisponiblesAsync(ct)).Count),
                await LireAsync("ventes Chifa en attente de volet", async () =>
                    (await volets.EnAttenteAsync(null, new DemandePage(1, DemandePage.TailleMin), ct)).Total),
                await LireAsync("ventes Chifa à déposer", async () => (await bordereaux.CompteursAsync(ct)).VentesADeposer),
                await LireAsync("traites à payer", async () =>
                    (await traites.ListerAsync(FiltreTraites.Lire("a_payer", null, horloge.Aujourdhui), new DemandePage(1, DemandePage.TailleMin), ct)).Total),
                await LireAsync("intégrité des journaux", async () =>
                    (await integrite.DernieresVerificationsAsync(ct)).Any(v => v.Statut != VerifierIntegrite.Ok) ? 1 : 0) > 0,
                demandesConfrere is null ? 0 : await LireAsync("demandes à un confrère expirées", () => demandesConfrere.ExpireesAsync(ct)),
                demandesConfrere is null ? 0 : await LireAsync("demandes servies par un confrère", () => demandesConfrere.ServiesAsync(ct)),
                instances is null ? 0 : await LireAsync("instances d'ordonnance échues", () => instances.EchuesAsync(horloge.Aujourdhui, ct)),
                droitsP.EnRetard, droitsP.Proches,
                nomenclature is null ? 0 : await LireAsync("ancienneté de la nomenclature nationale", async () =>
                    await nomenclature.VersionAsync(ct) is { } v && Pharma.Domain.Catalogue.RegleAncienneteNomenclature.EstAncienne(v.ImporteeLe.ToUniversalTime(), horloge.MaintenantUtc)
                        ? Math.Max(1, Pharma.Domain.Catalogue.RegleAncienneteNomenclature.Jours(v.ImporteeLe.ToUniversalTime(), horloge.MaintenantUtc)) : 0),
                viol.EnRetard, viol.ANotifier);
            memoire.GarderOfficine(officine);
        }
        return officine;
    }

    private async Task<Patients.CompteursDroitsPersonnes> LecturePatientsAsync(Patients.IDemandesDroitsPersonnes lecture, CancellationToken ct)
    {
        try { return await lecture.CompterAsync(horloge.Aujourdhui, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            trace?.Erreur("Compteur de la barre d'état illisible : demandes de droits des patients", e);
            return new Patients.CompteursDroitsPersonnes(0, 0);
        }
    }

    private async Task<ProtectionDonnees.CompteursViolations> LectureViolationsAsync(ProtectionDonnees.IViolationsDonnees lecture, CancellationToken ct)
    {
        try { return await lecture.CompterAsync(horloge.Aujourdhui, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            trace?.Erreur("Compteur de la barre d'état illisible : violations de données", e);
            return new ProtectionDonnees.CompteursViolations(0, 0);
        }
    }

    private async Task<int> LireAsync(string quoi, Func<Task<int>> lire)
    {
        try { return Math.Max(0, await lire()); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            trace?.Erreur($"Compteur de la barre d'état illisible : {quoi}", e);
            return 0;
        }
    }
}
