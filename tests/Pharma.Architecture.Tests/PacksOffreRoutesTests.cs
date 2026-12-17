namespace Pharma.Architecture.Tests;

/// <summary>
/// Lot O6 (offre de base et options, docs/offre-et-options.md) : les routes des packs portent le filtre ExigerPack (le serveur refuse lui-même
/// un pack non inclus). Retirer un filtre par erreur ouvrirait une option sans activation : le nombre de filtres par fichier est figé ici ;
/// le changer est une décision à reporter dans offre-et-options.md.
/// </summary>
public class PacksOffreRoutesTests
{
    private static readonly Dictionary<string, (string Pack, int Routes)> Attendus = new()
    {
        ["SurveillanceEndpoints.cs"] = ("ControleFraude", 7),       // contrôle interne ; tiroir, intégrité et journal fiscal restent dans la base
        ["TracabiliteEndpoints.cs"] = ("Inventaire", 3),            // le blocage d'un lot rappelé reste dans la base
        ["SerialisationEndpoints.cs"] = ("Inventaire", 4),
        ["MobileEndpoints.cs"] = ("Inventaire", 1),                 // groupe /mobile
        ["InventaireEndpoints.cs"] = ("Inventaire", 8),             // démarrage d'un inventaire tournant ; le comptage sert à l'inventaire complet ; 8 (2026-12-11, « go recommandations ») = + réglages du comptage à plusieurs, ouvrir, libérer et repartir de zéro un produit (lot 5)
        ["MultiGrossistesEndpoints.cs"] = ("Achats", 7),            // l'envoi d'un bon par e-mail reste dans la base
        ["RupturesEndpoints.cs"] = ("Achats", 2),
        ["SaisonsEndpoints.cs"] = ("Achats", 1),                    // commandes saisonnières (revue)
        ["TresorerieEndpoints.cs"] = ("Finances", 1),
        ["SuiviDettesEndpoints.cs"] = ("Finances", 3),
        ["FinancementsEndpoints.cs"] = ("Finances", 1),
        ["PersonnelEndpoints.cs"] = ("Finances", 1),
        ["PilotageFinancierEndpoints.cs"] = ("Finances", 1),
        ["PilotageEndpoints.cs"] = ("Pilotage", 1),
        ["PilotageQaribEndpoints.cs"] = ("Pilotage", 2),            // statistiques Qarib du poste (GET /pilotage/qarib et /detail, 2026-12-06)
        ["NotificationsEndpoints.cs"] = ("Pilotage", 1),            // rapport quotidien envoyé tout de suite
        ["SecondServeurEndpoints.cs"] = ("Continuite", 1),
        ["SynchronisationEndpoints.cs"] = ("MultiOfficines", 7),    // pack G recentré (2026-12-11) : réglages, activation et envoi ouverts sans G (périmètre réseau, script 228) ; époque, accès distant, rechargement, supervision : G
        ["OrdonnancesEndpoints.cs"] = ("Comptoir", 2),
        ["ReseauEndpoints.cs"] = ("MultiOfficines", 16),            // 16 = + liste du stock du groupe, ses officines et pages vues (« go stock réseau », script central 130) ; réseau d'officines (RS1, 2026-11-29) : le partage passe par le serveur central ; 10 = + lecture et confirmation du groupe (script central 060), « Mes réseaux » (061), état et recherche dans les réseaux (RS4, 062, désactivée par l'interrupteur de l'éditeur) ; 14 = + exceptions de réglage par réseau (script 192 : lecture, enregistrement, retour à la catégorie) et départ d'un réseau depuis le poste (script central 066) ; 16 = + recherche en cascade et lieux du référentiel (script central 067) ; 18 = + reprises de recherches refusées pour indisponibilité et leur fermeture (2026-11-30) ; 21 = + équivalent en stock et raison (script 202) ; pack G recentré (2026-12-11) : réglages, mes réseaux, exceptions, quitter, communes ouverts sans G (8 routes)
    };

    [Fact]
    public void Chaque_fichier_de_pack_garde_ses_filtres()
    {
        var dossier = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Endpoints");
        var ecarts = new List<string>();
        foreach (var (fichier, (pack, routes)) in Attendus)
        {
            var texte = File.ReadAllText(Path.Combine(dossier, fichier));
            var n = texte.Split($"ExigerPack(PacksOffre.{pack})").Length - 1 + texte.Split($"ExigerPack(Pharma.Application.Offre.PacksOffre.{pack})").Length - 1;
            if (n != routes) ecarts.Add($"{fichier} : {n} filtre(s) du pack {pack}, {routes} attendu(s)");
        }
        Assert.True(ecarts.Count == 0, "Filtres de packs changés : " + string.Join(" ; ", ecarts));
    }

    [Fact]
    public void Aucun_autre_fichier_ne_porte_de_filtre_de_pack_sans_etre_inventorie()
    {
        var dossier = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Endpoints");
        var inconnus = Directory.GetFiles(dossier, "*.cs").Select(Path.GetFileName)
            .Where(f => File.ReadAllText(Path.Combine(dossier, f!)).Contains("ExigerPack(") && !Attendus.ContainsKey(f!)).ToList();
        Assert.True(inconnus.Count == 0, "Filtres de packs hors inventaire : " + string.Join(", ", inconnus));
    }
}
