using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Calculs;

namespace Pharma.Vitrine.Donnees;

/// <summary>
/// Index en mémoire d'un instantané appliqué (plan P0 § 4.3) : communes, wilayas et leurs centres, communes voisines (centres à moins
/// du rayon réglé, 30 km par défaut, calculées une fois par instantané), officines par commune, par wilaya et par identifiant, gardes
/// triées par début. Immuable : un nouvel instantané produit un nouvel index, basculé d'un coup.
/// </summary>
public sealed class IndexVitrine
{
    public required InstantaneVitrineV1 Instantane { get; init; }
    public required string Empreinte { get; init; }
    public required IReadOnlyDictionary<int, CommuneVitrineV1> Communes { get; init; }
    public required IReadOnlyDictionary<string, WilayaVitrineV1> Wilayas { get; init; }
    public required IReadOnlyDictionary<string, (double Lat, double Lon)> CentresWilaya { get; init; }
    public required IReadOnlyDictionary<int, int[]> Voisines { get; init; }
    public required IReadOnlyDictionary<string, OfficineVitrineV1> OfficinesParId { get; init; }
    public required IReadOnlyDictionary<int, OfficineVitrineV1[]> OfficinesParCommune { get; init; }
    public required IReadOnlyDictionary<string, OfficineVitrineV1[]> OfficinesParWilaya { get; init; }
    public required IReadOnlyDictionary<string, GardeVitrineV1[]> GardesParOfficine { get; init; }
    public required GardeVitrineV1[] Gardes { get; init; }
    public required IReadOnlySet<DateOnly> Feries { get; init; }

    public long Numero => Instantane.Numero;

    public static IndexVitrine Construire(InstantaneVitrineV1 i, string empreinte, double rayonVoisinageKm)
    {
        var communes = i.Referentiel.Communes.ToDictionary(c => c.Id);
        var wilayas = i.Referentiel.Wilayas.ToDictionary(w => w.Code, StringComparer.Ordinal);
        // Centre de la wilaya : moyenne des centres de ses communes (même règle que la cascade du central, script 067)
        var centres = i.Referentiel.Communes.GroupBy(c => c.Wilaya, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (g.Average(c => c.Lat), g.Average(c => c.Lon)), StringComparer.Ordinal);

        // Voisines : préfiltre sur la latitude (1° ≈ 111 km) puis haversine ; la commune elle-même en fait partie
        var triees = i.Referentiel.Communes.OrderBy(c => c.Lat).ToArray();
        var ecartLat = rayonVoisinageKm / 111.0 + 0.01;
        var voisines = new Dictionary<int, int[]>(triees.Length);
        for (var a = 0; a < triees.Length; a++)
        {
            var c = triees[a];
            var liste = new List<int>();
            for (var b = a; b >= 0 && c.Lat - triees[b].Lat <= ecartLat; b--)
                if (Distance.Km(c.Lat, c.Lon, triees[b].Lat, triees[b].Lon) <= rayonVoisinageKm) liste.Add(triees[b].Id);
            for (var b = a + 1; b < triees.Length && triees[b].Lat - c.Lat <= ecartLat; b++)
                if (Distance.Km(c.Lat, c.Lon, triees[b].Lat, triees[b].Lon) <= rayonVoisinageKm) liste.Add(triees[b].Id);
            liste.Sort();
            voisines[c.Id] = [.. liste];
        }

        var parCommune = i.Officines.GroupBy(o => o.Commune).ToDictionary(g => g.Key, g => g.ToArray());
        var parWilaya = i.Officines.Where(o => communes.ContainsKey(o.Commune))
            .GroupBy(o => communes[o.Commune].Wilaya, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        var gardesParOfficine = i.Gardes.Where(g => g.Officine is not null).GroupBy(g => g.Officine!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Debut).ToArray(), StringComparer.Ordinal);

        return new IndexVitrine
        {
            Instantane = i,
            Empreinte = empreinte,
            Communes = communes,
            Wilayas = wilayas,
            CentresWilaya = centres,
            Voisines = voisines,
            OfficinesParId = i.Officines.ToDictionary(o => o.Id, StringComparer.Ordinal),
            OfficinesParCommune = parCommune,
            OfficinesParWilaya = parWilaya,
            GardesParOfficine = gardesParOfficine,
            Gardes = [.. i.Gardes.OrderBy(g => g.Debut)],
            Feries = i.Feries.Select(f => f.Jour).ToHashSet(),
        };
    }

    public IReadOnlyList<GardeVitrineV1> GardesDe(string idOfficine) =>
        GardesParOfficine.TryGetValue(idOfficine, out var g) ? g : [];
}

/// <summary>État courant du service : dernier index appliqué (null : aucun instantané valide), basculé atomiquement.</summary>
public sealed class EtatCourant
{
    private IndexVitrine? index;

    public IndexVitrine? Index => Volatile.Read(ref index);

    public void Basculer(IndexVitrine nouveau) => Volatile.Write(ref index, nouveau);
}
