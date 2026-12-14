namespace Pharma.Domain.Catalogue;

/// <summary>
/// Ancienneté de la nomenclature nationale appliquée sur le poste (décision du 2026-12-13) : la date retenue est celle de son import
/// (nomenclature_version.importee_le), la seule date gardée avec le libellé de la version ; plus de 2 mois sans nouvelle import, le titulaire
/// est averti dans la barre d'état (renvoi vers Administration › Nomenclature).
/// </summary>
public static class RegleAncienneteNomenclature
{
    /// <summary>Âge au-delà duquel la nomenclature est signalée comme ancienne, en mois civils.</summary>
    public const int MoisAvantAlerte = 2;

    /// <summary>Vrai si la nomenclature importée à cet instant a plus de 2 mois à <paramref name="maintenant"/>.</summary>
    public static bool EstAncienne(DateTime importeeLeUtc, DateTime maintenantUtc) => importeeLeUtc.AddMonths(MoisAvantAlerte) < maintenantUtc;

    /// <summary>Jours écoulés depuis l'import (au moins 1 quand elle est ancienne : le compteur 0 veut dire « rien à signaler »).</summary>
    public static int Jours(DateTime importeeLeUtc, DateTime maintenantUtc) => Math.Max(0, (int)(maintenantUtc - importeeLeUtc).TotalDays);
}
