using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Pharma.Shared.Vitrine;

// ---- Tracodex Qarib (vitrine publique), contrat « vitrine-v1 » de l'instantané envoyé par le central au service vitrine ----
// Plan P0 § 6.2. Partagé par le service vitrine (lot S1, qui le lit) et le serveur central (lot C2, qui le produit) : un seul code,
// une seule sérialisation canonique. Aucun autre champ n'est accepté (propriété inconnue refusée), pour qu'aucune donnée ne fuie par
// ajout silencieux. Toute évolution du format passe par un nouveau format (« vitrine-v2 »), jamais par la modification de celui-ci
// (seule exception : l'objet « mentions », ajouté le 2026-12-01 avant tout déploiement réel, script central 085).

/// <summary>Instantané complet « vitrine-v1 » (ordre des propriétés fixe : celui de la déclaration).</summary>
public sealed record InstantaneVitrineV1(
    [property: JsonPropertyName("format"), JsonPropertyOrder(0)] string Format,
    [property: JsonPropertyName("numero"), JsonPropertyOrder(1)] long Numero,
    [property: JsonPropertyName("genereLe"), JsonPropertyOrder(2)] DateTimeOffset GenereLe,
    [property: JsonPropertyName("etat"), JsonPropertyOrder(3)] string Etat,
    [property: JsonPropertyName("fuseau"), JsonPropertyOrder(4)] string Fuseau,
    [property: JsonPropertyName("referentiel"), JsonPropertyOrder(5)] ReferentielVitrineV1 Referentiel,
    [property: JsonPropertyName("feries"), JsonPropertyOrder(6)] IReadOnlyList<FerieVitrineV1> Feries,
    [property: JsonPropertyName("officines"), JsonPropertyOrder(7)] IReadOnlyList<OfficineVitrineV1> Officines,
    [property: JsonPropertyName("gardes"), JsonPropertyOrder(8)] IReadOnlyList<GardeVitrineV1> Gardes,
    [property: JsonPropertyName("mentions"), JsonPropertyOrder(9)] MentionsVitrineV1 Mentions);

/// <summary>
/// Mentions légales de Tracodex Qarib (script central 085), tenues par l'éditeur au central. TOUTES les valeurs sont facultatives : null = « À COMPLÉTER »
/// dans l'application. Liste fermée de clés : éditeur, hébergeur, contact pour exercer ses droits (loi 18-07) et durée du journal d'accès du proxy.
/// </summary>
public sealed record MentionsVitrineV1(
    [property: JsonPropertyName("editeur"), JsonPropertyOrder(0)] MentionsEditeurV1 Editeur,
    [property: JsonPropertyName("hebergeur"), JsonPropertyOrder(1)] MentionsHebergeurV1 Hebergeur,
    [property: JsonPropertyName("droits"), JsonPropertyOrder(2)] MentionsDroitsV1 Droits,
    [property: JsonPropertyName("journalProxyJours"), JsonPropertyOrder(3)] int? JournalProxyJours)
{
    /// <summary>Mentions entièrement vides (rien renseigné par l'éditeur).</summary>
    public static MentionsVitrineV1 Vides { get; } = new(new MentionsEditeurV1(null, null, null, null, null, null, null, null),
        new MentionsHebergeurV1(null, null, null), new MentionsDroitsV1(null, null), null);
}

public sealed record MentionsEditeurV1(
    [property: JsonPropertyName("raisonSociale"), JsonPropertyOrder(0)] string? RaisonSociale,
    [property: JsonPropertyName("formeJuridique"), JsonPropertyOrder(1)] string? FormeJuridique,
    [property: JsonPropertyName("adresse"), JsonPropertyOrder(2)] string? Adresse,
    [property: JsonPropertyName("rc"), JsonPropertyOrder(3)] string? Rc,
    [property: JsonPropertyName("nif"), JsonPropertyOrder(4)] string? Nif,
    [property: JsonPropertyName("directeur"), JsonPropertyOrder(5)] string? Directeur,
    [property: JsonPropertyName("telephone"), JsonPropertyOrder(6)] string? Telephone,
    [property: JsonPropertyName("courriel"), JsonPropertyOrder(7)] string? Courriel);

public sealed record MentionsHebergeurV1(
    [property: JsonPropertyName("nom"), JsonPropertyOrder(0)] string? Nom,
    [property: JsonPropertyName("adresse"), JsonPropertyOrder(1)] string? Adresse,
    [property: JsonPropertyName("telephone"), JsonPropertyOrder(2)] string? Telephone);

/// <summary>Contact pour exercer ses droits (loi 18-07) : adresse postale et/ou courriel.</summary>
public sealed record MentionsDroitsV1(
    [property: JsonPropertyName("adresse"), JsonPropertyOrder(0)] string? Adresse,
    [property: JsonPropertyName("courriel"), JsonPropertyOrder(1)] string? Courriel);

/// <summary>Référentiel des lieux : wilayas et communes (centre de la commune ; aucune coordonnée d'officine).</summary>
public sealed record ReferentielVitrineV1(
    [property: JsonPropertyName("version"), JsonPropertyOrder(0)] string Version,
    [property: JsonPropertyName("wilayas"), JsonPropertyOrder(1)] IReadOnlyList<WilayaVitrineV1> Wilayas,
    [property: JsonPropertyName("communes"), JsonPropertyOrder(2)] IReadOnlyList<CommuneVitrineV1> Communes);

public sealed record WilayaVitrineV1(
    [property: JsonPropertyName("code"), JsonPropertyOrder(0)] string Code,
    [property: JsonPropertyName("nom"), JsonPropertyOrder(1)] string Nom,
    [property: JsonPropertyName("nomAr"), JsonPropertyOrder(2)] string? NomAr);

/// <summary>Commune du référentiel : Daira = identifiant de la commune chef-lieu de la daïra (null si inconnue).</summary>
public sealed record CommuneVitrineV1(
    [property: JsonPropertyName("id"), JsonPropertyOrder(0)] int Id,
    [property: JsonPropertyName("wilaya"), JsonPropertyOrder(1)] string Wilaya,
    [property: JsonPropertyName("daira"), JsonPropertyOrder(2)] int? Daira,
    [property: JsonPropertyName("nom"), JsonPropertyOrder(3)] string Nom,
    [property: JsonPropertyName("nomAr"), JsonPropertyOrder(4)] string? NomAr,
    [property: JsonPropertyName("lat"), JsonPropertyOrder(5)] double Lat,
    [property: JsonPropertyName("lon"), JsonPropertyOrder(6)] double Lon,
    [property: JsonPropertyName("approchee"), JsonPropertyOrder(7)] bool Approchee);

/// <summary>Jour férié tenu par l'éditeur au central, libellé dans les trois langues.</summary>
public sealed record FerieVitrineV1(
    [property: JsonPropertyName("jour"), JsonPropertyOrder(0)] DateOnly Jour,
    [property: JsonPropertyName("fr"), JsonPropertyOrder(1)] string Fr,
    [property: JsonPropertyName("ar"), JsonPropertyOrder(2)] string Ar,
    [property: JsonPropertyName("en"), JsonPropertyOrder(3)] string En);

/// <summary>
/// Officine publiée (accord donné). Id : identifiant public (12 caractères base32 minuscules). Feries : « ferme » | « normal ».
/// Telephones : 1 ou 2 numéros, dans l'ordre de la fiche (le premier est le principal).
/// </summary>
public sealed record OfficineVitrineV1(
    [property: JsonPropertyName("id"), JsonPropertyOrder(0)] string Id,
    [property: JsonPropertyName("nom"), JsonPropertyOrder(1)] string Nom,
    [property: JsonPropertyName("adresse"), JsonPropertyOrder(2)] string Adresse,
    [property: JsonPropertyName("telephones"), JsonPropertyOrder(3)] IReadOnlyList<string> Telephones,
    [property: JsonPropertyName("commune"), JsonPropertyOrder(4)] int Commune,
    [property: JsonPropertyName("feries"), JsonPropertyOrder(5)] string Feries,
    [property: JsonPropertyName("semaine"), JsonPropertyOrder(6)] IReadOnlyList<JourVitrineV1> Semaine,
    [property: JsonPropertyName("exceptions"), JsonPropertyOrder(7)] IReadOnlyList<ExceptionVitrineV1> Exceptions,
    [property: JsonPropertyName("majLe"), JsonPropertyOrder(8)] DateTimeOffset MajLe);

/// <summary>Jour de la semaine type (ISO : 1 = lundi … 7 = dimanche) ; plages [début, fin] en minutes depuis minuit, heure d'Algérie (fin 1440 = minuit).</summary>
public sealed record JourVitrineV1(
    [property: JsonPropertyName("jour"), JsonPropertyOrder(0)] int Jour,
    [property: JsonPropertyName("plages"), JsonPropertyOrder(1)] IReadOnlyList<IReadOnlyList<int>> Plages);

/// <summary>Exception du … au … inclus : « fermee » (plages vides) ou « horaires » (plages particulières).</summary>
public sealed record ExceptionVitrineV1(
    [property: JsonPropertyName("du"), JsonPropertyOrder(0)] DateOnly Du,
    [property: JsonPropertyName("au"), JsonPropertyOrder(1)] DateOnly Au,
    [property: JsonPropertyName("nature"), JsonPropertyOrder(2)] string Nature,
    [property: JsonPropertyName("plages"), JsonPropertyOrder(3)] IReadOnlyList<IReadOnlyList<int>> Plages);

/// <summary>
/// Garde (de J−1 à J+8). Officine : identifiant public si l'officine est aussi publiée, sinon null (garde d'une officine sans accord :
/// nom, adresse, téléphone et horaires de garde seulement). Type : nuit | week_end | ferie ; Zone : commune | wilaya.
/// </summary>
public sealed record GardeVitrineV1(
    [property: JsonPropertyName("officine"), JsonPropertyOrder(0)] string? Officine,
    [property: JsonPropertyName("nom"), JsonPropertyOrder(1)] string Nom,
    [property: JsonPropertyName("adresse"), JsonPropertyOrder(2)] string? Adresse,
    [property: JsonPropertyName("telephone"), JsonPropertyOrder(3)] string? Telephone,
    [property: JsonPropertyName("commune"), JsonPropertyOrder(4)] int Commune,
    [property: JsonPropertyName("type"), JsonPropertyOrder(5)] string Type,
    [property: JsonPropertyName("zone"), JsonPropertyOrder(6)] string Zone,
    [property: JsonPropertyName("debut"), JsonPropertyOrder(7)] DateTimeOffset Debut,
    [property: JsonPropertyName("fin"), JsonPropertyOrder(8)] DateTimeOffset Fin);

/// <summary>Instantané illisible : JSON mal formé, propriété inconnue, champ manquant ou nul, type ou date invalide.</summary>
public sealed class InstantaneIllisibleException(string message, Exception? interne = null) : Exception(message, interne);

/// <summary>
/// Sérialisation canonique « vitrine-v1 » : propriétés dans l'ordre déclaré, aucun espace, nulls écrits, dates UTC à la seconde
/// (« 2026-12-01T09:40:05Z »), dates seules « AAAA-MM-JJ », tableaux triés (wilayas par code, communes par id, fériés par jour,
/// officines par id, jours par numéro, plages par début, exceptions par début, gardes par début, fin, commune, nom, type, zone, officine ;
/// les téléphones gardent leur ordre). Textes en UTF-8 sans échappement des lettres (arabe compris) ; « &lt; &gt; &amp; ' " » échappés.
/// Les octets produits sont ceux qui sont signés : le central (C2) et la vitrine (S1) utilisent ce seul code.
/// </summary>
public static class FormatVitrineV1
{
    public const string Format = "vitrine-v1";
    public const string FuseauAlgerie = "Africa/Algiers";
    public const string EtatOuverte = "ouverte";
    public const string EtatFermee = "fermee";
    public const string FeriesFerme = "ferme";
    public const string FeriesNormal = "normal";
    public const string NatureFermee = "fermee";
    public const string NatureHoraires = "horaires";
    public const string GardeNuit = "nuit";
    public const string GardeWeekEnd = "week_end";
    public const string GardeFerie = "ferie";
    public const string ZoneCommune = "commune";
    public const string ZoneWilaya = "wilaya";

    private static readonly JsonSerializerOptions Options = CreerOptions();

    private static JsonSerializerOptions CreerOptions()
    {
        var o = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false,
            NumberHandling = JsonNumberHandling.Strict,
            PropertyNameCaseInsensitive = false,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            MaxDepth = 16,
        };
        o.Converters.Add(new DateUtcSeconde());
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    /// <summary>Copie triée et normalisée (dates UTC tronquées à la seconde) : forme canonique de l'instantané.</summary>
    public static InstantaneVitrineV1 Canonicaliser(InstantaneVitrineV1 i) => i with
    {
        GenereLe = Seconde(i.GenereLe),
        Referentiel = i.Referentiel with
        {
            Wilayas = i.Referentiel.Wilayas.OrderBy(w => w.Code, StringComparer.Ordinal).ToList(),
            Communes = i.Referentiel.Communes.OrderBy(c => c.Id).ToList(),
        },
        Feries = i.Feries.OrderBy(f => f.Jour).ToList(),
        Officines = i.Officines.OrderBy(o => o.Id, StringComparer.Ordinal).Select(o => o with
        {
            Telephones = o.Telephones.ToList(),
            Semaine = o.Semaine.OrderBy(j => j.Jour).Select(j => j with { Plages = TrierPlages(j.Plages) }).ToList(),
            Exceptions = o.Exceptions.OrderBy(e => e.Du).ThenBy(e => e.Au).ThenBy(e => e.Nature, StringComparer.Ordinal)
                .Select(e => e with { Plages = TrierPlages(e.Plages) }).ToList(),
            MajLe = Seconde(o.MajLe),
        }).ToList(),
        Gardes = i.Gardes.Select(g => g with { Debut = Seconde(g.Debut), Fin = Seconde(g.Fin) })
            .OrderBy(g => g.Debut).ThenBy(g => g.Fin).ThenBy(g => g.Commune)
            .ThenBy(g => g.Nom, StringComparer.Ordinal).ThenBy(g => g.Type, StringComparer.Ordinal)
            .ThenBy(g => g.Zone, StringComparer.Ordinal).ThenBy(g => g.Officine ?? "", StringComparer.Ordinal).ToList(),
    };

    /// <summary>Octets canoniques (UTF-8, sans BOM) : ce sont eux que le central signe.</summary>
    public static byte[] Serialiser(InstantaneVitrineV1 instantane) =>
        JsonSerializer.SerializeToUtf8Bytes(Canonicaliser(instantane), Options);

    /// <summary>Lecture stricte (propriété inconnue, dupliquée, manquante ou nulle à tort : <see cref="InstantaneIllisibleException"/>).</summary>
    public static InstantaneVitrineV1 Lire(ReadOnlySpan<byte> octets)
    {
        try
        {
            return JsonSerializer.Deserialize<InstantaneVitrineV1>(octets, Options)
                   ?? throw new InstantaneIllisibleException("instantané vide");
        }
        catch (JsonException e)
        {
            // Seul le chemin JSON est repris (jamais une valeur reçue)
            throw new InstantaneIllisibleException("instantané illisible" + (string.IsNullOrEmpty(e.Path) ? "" : " (" + e.Path + ")"), e);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new InstantaneIllisibleException("instantané illisible", e);
        }
    }

    /// <summary>Vrai si les octets sont exactement la forme canonique de leur contenu (même ordre, mêmes tris, aucun espace).</summary>
    public static bool EstCanonique(ReadOnlySpan<byte> octets, InstantaneVitrineV1 lu) => Serialiser(lu).AsSpan().SequenceEqual(octets);

    private static List<IReadOnlyList<int>> TrierPlages(IReadOnlyList<IReadOnlyList<int>> plages) =>
        plages.Select(p => (IReadOnlyList<int>)p.ToList()).OrderBy(p => p.Count > 0 ? p[0] : int.MinValue)
            .ThenBy(p => p.Count > 1 ? p[1] : int.MinValue).ToList();

    private static DateTimeOffset Seconde(DateTimeOffset d)
    {
        var u = d.ToUniversalTime();
        return new DateTimeOffset(u.Ticks - u.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
    }

    /// <summary>Instant UTC écrit et lu sous la seule forme « AAAA-MM-JJTHH:MM:SSZ ».</summary>
    private sealed class DateUtcSeconde : JsonConverter<DateTimeOffset>
    {
        private const string Motif = "yyyy-MM-dd'T'HH:mm:ss'Z'";

        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String) throw new JsonException("date attendue");
            var texte = reader.GetString();
            if (!DateTimeOffset.TryParseExact(texte, Motif, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d))
                throw new JsonException("date invalide (forme attendue : AAAA-MM-JJTHH:MM:SSZ)");
            return d;
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Seconde(value).UtcDateTime.ToString(Motif, CultureInfo.InvariantCulture));
    }
}
