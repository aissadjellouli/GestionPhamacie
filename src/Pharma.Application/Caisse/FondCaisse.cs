using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Caisse;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Caisse;

/// <summary>Fond de caisse réglé pour un poste (script 260) ; Fond null : le poste garde le fond général.</summary>
public sealed record FondPoste(string Poste, decimal? Fond, DateTime? ModifieLe = null);

/// <summary>Ouverture faite : fond retenu, fond proposé au vendeur (celui du poste, sinon le général), comptage par coupure ou non.</summary>
public sealed record OuvertureCaisse(long SessionId, decimal Fond, decimal FondPropose, bool CompteParCoupure)
{
    /// <summary>Le vendeur a corrigé le fond proposé : écart signalé au titulaire.</summary>
    public bool Corrige => Fond != FondPropose;
    public decimal Ecart => Fond - FondPropose;
}

/// <summary>Fonds de caisse par poste et comptage du fond à l'ouverture (script 260, décisions du titulaire du 2026-12-16).</summary>
public interface IFondsCaisse
{
    /// <summary>Fond réglé pour ce poste, null s'il n'en a pas (fond général).</summary>
    Task<decimal?> FondPosteAsync(string poste, CancellationToken ct = default);
    /// <summary>Postes connus (postes autorisés, postes qui ont déjà ouvert une caisse, postes réglés) et leur fond réglé.</summary>
    Task<IReadOnlyList<FondPoste>> ListerAsync(CancellationToken ct = default);
    /// <summary>Règle le fond du poste ; null le retire (le poste reprend le fond général).</summary>
    Task ReglerAsync(string poste, decimal? fond, long utilisateurId, CancellationToken ct = default);
    /// <summary>
    /// Ouvre la session avec ce fond, garde le détail par coupure s'il y en a un, et écrit l'entrée du journal (fonction de l'id de la
    /// session), dans une seule transaction : pas de caisse ouverte sans sa trace (revue du 2026-12-16).
    /// </summary>
    Task<long> OuvrirAsync(long utilisateurId, string poste, decimal fond, Comptage? comptage, Func<long, JournalDansTransaction> journal,
        CancellationToken ct = default);
    /// <summary>Détail par coupure du fond compté à l'ouverture ; vide s'il a été saisi en un seul montant.</summary>
    Task<IReadOnlyList<LigneComptage>> ComptageOuvertureAsync(long sessionId, CancellationToken ct = default);
}

public static class FondCaisse
{
    /// <summary>
    /// Correction visible dans le logiciel (journal) ; e-mail en plus quand l'écart dépasse le même seuil toléré qu'au comptage de la
    /// clôture (Administration › Caisse, seuil d'écart ; décision du titulaire du 2026-12-16).
    /// </summary>
    public static bool EmailRequis(OuvertureCaisse o, decimal seuilEcart) => Math.Abs(o.Ecart) > seuilEcart;

    /// <summary>Fond proposé à l'ouverture : celui du poste s'il est réglé, sinon le fond général.</summary>
    public static decimal Propose(decimal? fondPoste, decimal fondGeneral) => fondPoste ?? fondGeneral;

    /// <summary>Message de l'alerte au titulaire (aucune donnée de patient).</summary>
    public static string MessageCorrection(string employe, string poste, OuvertureCaisse o) =>
        $"Fond de caisse corrigé à l'ouverture : {employe}, poste {poste}, fond proposé {o.FondPropose:N2} DA, fond retenu {o.Fond:N2} DA "
        + $"(écart {o.Ecart:+#,##0.00;-#,##0.00} DA){(o.CompteParCoupure ? ", compté par coupure" : "")}.";
}

/// <summary>Fonds de caisse par poste : lecture et réglage par le titulaire (droit des paramètres), inscrits au journal.</summary>
public sealed class ReglerFondsCaisse(IFondsCaisse fonds, ISessionsCaisse sessions, IJournal journal)
{
    public async Task<(decimal FondGeneral, IReadOnlyList<FondPoste> Postes)> ListerAsync(CancellationToken ct = default) =>
        ((await sessions.ParametresAsync(ct)).FondCaisseDefaut, await fonds.ListerAsync(ct));

    public async Task ExecuterAsync(string? poste, decimal? fond, long utilisateurId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(poste) || poste.Trim().Length > 100)
            throw new RegleMetierException("Indiquez le poste de caisse (100 caractères au plus).", "poste");
        if (fond is { } f) SessionCaisse.VerifierFond(f);
        var nom = poste.Trim();
        var avant = await fonds.FondPosteAsync(nom, ct);
        if (avant == fond) return;
        await fonds.ReglerAsync(nom, fond, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, "fond_caisse_poste", "fond_caisse_poste", null,
            new Dictionary<string, object?> { ["poste"] = nom, ["avant"] = avant, ["apres"] = fond }, Permissions.AdminParametres, ct);
    }
}
