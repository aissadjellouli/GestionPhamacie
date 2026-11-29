namespace Pharma.Application.SecondServeur;

/// <summary>
/// Garde de la commande console --lever-ecart (décision du titulaire Q12, 2026-11-29) : lever un écart alors que l'autre serveur est
/// encore principal avec une timeline plus grande rouvrirait deux serveurs en écriture. La levée est alors refusée, sauf option
/// explicite --forcer (notée au journal des actions). Autre serveur injoignable ou illisible : pas de refus (la commande le dit).
/// </summary>
public static class RefusLeveeEcart
{
    public const string OptionForcer = "--forcer";

    public enum Constat
    {
        /// <summary>Aucun obstacle constaté : la levée peut suivre son cours.</summary>
        Aucun,
        /// <summary>L'autre serveur n'a pas pu être relevé : état non vérifié, la levée n'est pas refusée.</summary>
        AutreNonVerifie,
        /// <summary>L'autre serveur écrit encore avec une timeline plus grande : levée refusée sans --forcer.</summary>
        AutreEncorePrincipal
    }

    /// <param name="local">Relevé de la base de ce serveur (null ou en recovery : la timeline notée sur la ligne d'écart sert de repère).</param>
    /// <param name="timelineEcart">Timeline locale notée sur la ligne d'écart (0 : inconnue).</param>
    public static Constat Evaluer(ReleveServeur? local, ReleveServeur? autre, long timelineEcart)
    {
        if (autre is null) return Constat.AutreNonVerifie;
        if (autre.EnRecovery || autre.Timeline is not { } ta) return Constat.Aucun;
        long? tl = local is { EnRecovery: false, Timeline: { } t } ? t : timelineEcart > 0 ? timelineEcart : null;
        if (tl is null) return Constat.AutreNonVerifie;
        return ta > tl ? Constat.AutreEncorePrincipal : Constat.Aucun;
    }

    public static bool Refuse(Constat constat, bool forcer) => constat == Constat.AutreEncorePrincipal && !forcer;

    public static string MessageRefus =>
        "Refusé : l'autre serveur est encore principal avec une timeline plus grande. Lever l'écart rouvrirait deux serveurs en écriture. "
        + "Arrêtez PostgreSQL sur l'autre serveur ou remettez-le en 2e serveur, puis relancez ; si vous êtes sûr, ajoutez l'option " + OptionForcer + " (notée au journal).";
}
