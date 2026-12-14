using Npgsql;

namespace Pharma.Patient.Donnees;

/// <summary>
/// Carnet des opérations de la base Qarib (script 009, loi n° 25-11 art. 41 bis 3, écart E10). Les lignes sont écrites par les déclencheurs de
/// la base ; le service ne fait que préciser, pour SA transaction, qui agit (origine), pourquoi (motif court) et, s'il le sait, vers qui
/// (destinataire). Rien d'autre ne passe : jamais de téléphone, de prénom, de texte ni de contenu (le patient n'y figure que par son
/// pseudonyme et l'empreinte HMAC déjà en base). Le rôle applicatif ne peut qu'insérer dans le carnet : il ne le lit pas.
/// </summary>
public static class Carnet
{
    /// <summary>Origines reconnues par la base (liste du script 009).</summary>
    public static class Origines
    {
        public const string Patient = "patient";
        public const string Comptoir = "comptoir";
        public const string Relais = "relais";
        public const string Demandeur = "demandeur";
        public const string Entretien = "entretien";
    }

    /// <summary>Motifs courts (minuscules, chiffres et « _ », 40 caractères au plus) ; un motif mal formé est ignoré par la base.</summary>
    public static class Motifs
    {
        public const string Inscription = "inscription";
        public const string ReouvertureApresCloture = "reouverture_apres_cloture";
        public const string DemandePatient = "demande_patient";
        public const string ActivationComptoir = "activation_comptoir";
        public const string Acceptation = "acceptation";
        public const string NouvelleVersion = "nouvelle_version";
        public const string RetraitPatient = "retrait_patient";
        public const string RefusOrdonnance = "refus_ordonnance";
        public const string Signalement = "signalement";
        public const string SignalementConfirme = "signalement_confirme";
        public const string Retablissement = "retablissement";
        public const string DepotOrdonnance = "depot_ordonnance";
        public const string AnnulationPatient = "annulation_patient";
        public const string AccuseCentral = "accuse_central";
        public const string DossierTermine = "dossier_termine";
        public const string OrdreEffacement = "ordre_effacement_central";
        public const string DepotDemande = "depot_demande";
        public const string DepotRepris = "depot_repris";
        public const string LienBloque = "lien_bloque";
        public const string LienAnnule = "lien_annule";
        public const string Inactivite = "inactivite";
        public const string JamaisActive = "jamais_active";
        public const string ClotureTerminee = "cloture_terminee";
        public const string EnvoiIncomplet = "envoi_incomplet";
        public const string ConservationPhotos = "conservation_7_jours";
        public const string ConservationDossier = "conservation_dossier";
        public const string DepotDemandeIncomplet = "depot_demande_incomplet";
        public const string ConservationDemande = "conservation_demande";
        public const string Entretien = "entretien";
    }

    /// <summary>Précise l'origine, le motif et le destinataire des lignes que la base écrira dans cette transaction (set_config local).</summary>
    public static async Task NoterAsync(Tx tx, string origine, string? motif, CancellationToken ct, string? destinataire = null)
    {
        await using var c = new NpgsqlCommand(
            "SELECT set_config('qarib.origine', @o, true), set_config('qarib.motif', @m, true), set_config('qarib.destinataire', @d, true)", tx.Cx, tx.T);
        c.Parameters.AddRange(new NpgsqlParameter[] { new("o", origine), new("m", motif ?? ""), new("d", destinataire ?? "") });
        await c.ExecuteNonQueryAsync(ct);
    }
}
