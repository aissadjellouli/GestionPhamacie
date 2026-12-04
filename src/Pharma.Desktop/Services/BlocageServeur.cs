namespace Pharma.Desktop.Services;

/// <summary>
/// Fenêtre bloquante de bascule (2026-12-03, retour du relecteur, décisions du titulaire) : dès qu'aucun serveur n'est joignable
/// (bascule en cours, désaccord des deux serveurs, poste isolé : tout de suite ; serveur injoignable : après 10 à 30 s, réglage du poste,
/// 15 s par défaut, décision du 2026-12-04), tout le poste est bloqué par une fenêtre
/// qu'on ne peut pas fermer, avec un compte à rebours de 5 minutes (délai du renvoi d'un encaissement suspendu). À zéro, la fenêtre
/// reste et demande d'appeler le responsable. Elle se ferme seule quand un serveur répond.
/// </summary>
public static class BlocageServeur
{
    /// <summary>Durée du compte à rebours : celle du renvoi d'un encaissement interrompu par la panne.</summary>
    public static TimeSpan Duree => RenvoiEncaissement.DelaiMaximal;

    /// <summary>Bornes du délai avant la fenêtre quand le serveur ne répond plus (décision du titulaire du 2026-12-04 : 10 à 30 s).</summary>
    public const int DelaiMin = 10, DelaiMax = 30;

    /// <summary>Délai avant la fenêtre : réglage du poste borné à 10-30 s (une ancienne valeur plus longue est ramenée à 30), sinon 15 s.</summary>
    public static TimeSpan DelaiAvantFenetre(int? reglageSecondes) =>
        TimeSpan.FromSeconds(Math.Clamp(reglageSecondes ?? ReglagesPoste.DelaiInjoignableParDefaut, DelaiMin, DelaiMax));

    /// <summary>
    /// Joignabilité retenue pour la fenêtre : false (injoignable) seulement si le serveur ne répond plus depuis au moins le délai, pour
    /// qu'une micro-coupure ne bloque pas la caisse ; null sinon (joignable, état inconnu, ou délai pas encore écoulé).
    /// </summary>
    public static bool? JoignabiliteRetenue(DateTime? injoignableDepuis, DateTime maintenant, int? reglageSecondes) =>
        injoignableDepuis is { } d && maintenant - d >= DelaiAvantFenetre(reglageSecondes) ? false : null;

    /// <summary>Relais, bascule faite ou reconnexion demandée : un serveur répond, rien n'est bloqué.</summary>
    public static bool Bloque(SituationBascule situation, bool? serveurJoignable) =>
        situation is SituationBascule.Attente or SituationBascule.Indecis or SituationBascule.Isole || serveurJoignable == false;

    /// <summary>Temps restant (jamais négatif).</summary>
    public static TimeSpan Restant(DateTime debut, DateTime maintenant)
    {
        var reste = Duree - (maintenant - debut);
        return reste < TimeSpan.Zero ? TimeSpan.Zero : reste;
    }

    /// <summary>Part restante du cercle, de 1 (début) à 0 (délai dépassé).</summary>
    public static double Part(TimeSpan restant) => Math.Clamp(restant.TotalSeconds / Duree.TotalSeconds, 0, 1);

    /// <summary>Compte à rebours affiché, « m:ss ».</summary>
    public static string Texte(TimeSpan restant) => $"{(int)restant.TotalMinutes}:{restant.Seconds:00}";

    public static string Titre(SituationBascule situation) => situation switch
    {
        SituationBascule.Isole => "Poste coupé du réseau de la pharmacie",
        SituationBascule.Indecis => "Bascule bloquée entre les deux serveurs",
        SituationBascule.Attente => "Bascule du serveur en cours",
        _ => "Serveur injoignable : bascule en attente"
    };
}
