using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Calculs;
using Pharma.Vitrine.Donnees;
using Pharma.Vitrine.Ingestion;

namespace Pharma.Vitrine.Api;

/// <summary>
/// API publique en lecture seule (plan P0 § 5) : GET et HEAD seulement, réponses calculées en mémoire. Résultats bornés (20 par page,
/// 5 pages, 100 par recherche, 50 gardes), ordre par distance puis rotation quotidienne, statut d'ouverture calculé à l'heure d'Algérie.
/// Service fermé (réglage Ouverte faux ou instantané « fermee ») : /etat répond « fermee », les autres routes 503 service_ferme.
/// </summary>
public sealed class ApiPublique
{
    public const string Racine = "/api/v1";
    private static readonly string[] Methodes = ["GET", "HEAD"];
    private static readonly int[] OrdreJours = [7, 1, 2, 3, 4, 5, 6]; // Q20 : dimanche → samedi

    private readonly OptionsVitrine options;
    private readonly EtatCourant etat;
    private readonly TimeProvider horloge;
    private readonly HeureLocale heure;

    public ApiPublique(OptionsVitrine options, EtatCourant etat, TimeProvider horloge)
    {
        this.options = options;
        this.etat = etat;
        this.horloge = horloge;
        heure = new HeureLocale(options.Fuseau);
    }

    public static void Mapper(IEndpointRouteBuilder app)
    {
        app.MapMethods(Racine + "/etat", Methodes, (HttpContext c, ApiPublique a) => a.EtatAsync(c));
        app.MapMethods(Racine + "/mentions", Methodes, (HttpContext c, ApiPublique a) => a.MentionsAsync(c));
        app.MapMethods(Racine + "/referentiel", Methodes, (HttpContext c, ApiPublique a) => a.ReferentielAsync(c));
        app.MapMethods(Racine + "/officines", Methodes, (HttpContext c, ApiPublique a) => a.OfficinesAsync(c));
        app.MapMethods(Racine + "/officines/{id}", Methodes, (HttpContext c, string id, ApiPublique a) => a.FicheAsync(c, id));
        app.MapMethods(Racine + "/gardes", Methodes, (HttpContext c, ApiPublique a) => a.GardesAsync(c));
    }

    // ---------------------------------------------------------------- disponibilité et fraîcheur

    private bool TropAncien(IndexVitrine i, DateTimeOffset maintenant) => maintenant - i.Instantane.GenereLe > TimeSpan.FromDays(options.Fraicheur.AnnuaireJours);

    private bool GardesAJour(IndexVitrine i, DateTimeOffset maintenant) => maintenant - i.Instantane.GenereLe <= TimeSpan.FromHours(options.Fraicheur.GardesHeures);

    /// <summary>
    /// Gardes d'une officine, seulement si elles sont encore à jour (Fraicheur:GardesHeures) : sinon aucune, pour le statut « de garde »
    /// de la liste et de la fiche comme pour la route /gardes (défaut n° 1 de la recette du lot M, 2026-12-01).
    /// </summary>
    private IReadOnlyList<GardeVitrineV1> GardesValides(IndexVitrine i, string idOfficine, DateTimeOffset maintenant) =>
        GardesAJour(i, maintenant) ? i.GardesDe(idOfficine) : [];

    /// <summary>Index servable, ou code 503 (service_ferme, indisponible, instantane_trop_ancien).</summary>
    private (IndexVitrine? Index, string? Code) Disponible(DateTimeOffset maintenant)
    {
        var i = etat.Index;
        if (!options.Ouverte) return (null, "service_ferme");
        if (i is null) return (null, "indisponible");
        if (i.Instantane.Etat == FormatVitrineV1.EtatFermee) return (null, "service_ferme");
        if (TropAncien(i, maintenant)) return (null, "instantane_trop_ancien");
        return (i, null);
    }

    // ---------------------------------------------------------------- routes

    private Task EtatAsync(HttpContext ctx)
    {
        var maintenant = horloge.GetUtcNow();
        var i = etat.Index;
        EtatVitrineDto dto;
        if (!options.Ouverte || i?.Instantane.Etat == FormatVitrineV1.EtatFermee) dto = new EtatVitrineDto("fermee", null, false, null);
        else if (i is null) dto = new EtatVitrineDto("indisponible", null, false, null);
        else
            dto = new EtatVitrineDto(TropAncien(i, maintenant) ? "indisponible" : "ouverte", heure.Local(i.Instantane.GenereLe),
                GardesAJour(i, maintenant) && !TropAncien(i, maintenant), i.Instantane.Referentiel.Version);
        ctx.Response.Headers.CacheControl = "no-cache";
        return EcrireJsonAsync(ctx, dto);
    }

    /// <summary>
    /// Mentions légales de Tracodex Qarib (éditeur, hébergeur, contact des droits, durée du journal du proxy), telles que signées dans l'instantané ;
    /// null = non renseigné (« À COMPLÉTER » côté application). Servies tant qu'un instantané est en mémoire, même « fermee » ou ancien (une mention
    /// légale ne périme pas avec les gardes) ; 503 seulement si le service est fermé par réglage ou sans instantané. Limite de /etat.
    /// </summary>
    private Task MentionsAsync(HttpContext ctx)
    {
        if (!Langue(ctx, out var langue)) return Erreur(ctx, 400, "parametres", "langue", Textes.Fr);
        var i = etat.Index;
        if (!options.Ouverte) return Erreur(ctx, 503, "service_ferme", "attendre", langue);
        if (i is null) return Erreur(ctx, 503, "indisponible", "attendre", langue);
        var m = i.Instantane.Mentions;
        var dto = new MentionsDto(
            new MentionsEditeurDto(m.Editeur.RaisonSociale, m.Editeur.FormeJuridique, m.Editeur.Adresse, m.Editeur.Rc, m.Editeur.Nif, m.Editeur.Directeur, m.Editeur.Telephone, m.Editeur.Courriel),
            new MentionsHebergeurDto(m.Hebergeur.Nom, m.Hebergeur.Adresse, m.Hebergeur.Telephone),
            new MentionsDroitsDto(m.Droits.Adresse, m.Droits.Courriel), m.JournalProxyJours);
        var etag = "\"m-" + Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(dto, Problemes.Json)))[..16] + "\"";
        ctx.Response.Headers.CacheControl = "public, max-age=300";
        if (NonModifie(ctx, etag)) return Task.CompletedTask;
        return EcrireJsonAsync(ctx, dto);
    }

    private Task ReferentielAsync(HttpContext ctx)
    {
        var (i, code) = Disponible(horloge.GetUtcNow());
        if (i is null) return Erreur(ctx, 503, code!, "attendre", Textes.Fr);
        var r = i.Instantane.Referentiel;
        var etag = "\"" + r.Version + "\"";
        ctx.Response.Headers.CacheControl = "public, max-age=86400";
        if (NonModifie(ctx, etag)) return Task.CompletedTask;
        var dto = new ReferentielDto(r.Version,
            r.Wilayas.Select(w => new WilayaRefDto(w.Code, w.Nom, w.NomAr)).ToList(),
            r.Communes.Select(c => new CommuneRefDto(c.Id, c.Wilaya, c.Daira, c.Nom, c.NomAr, c.Lat, c.Lon, c.Approchee)).ToList());
        return EcrireJsonAsync(ctx, dto);
    }

    private Task OfficinesAsync(HttpContext ctx)
    {
        if (!Langue(ctx, out var langue)) return Erreur(ctx, 400, "parametres", "langue", Textes.Fr);
        var maintenant = horloge.GetUtcNow();
        var (i, code) = Disponible(maintenant);
        if (i is null) return Erreur(ctx, 503, code!, "attendre", langue);
        if (!LireLieu(ctx, i, out var lieu, out var motif)) return Erreur(ctx, 400, "parametres", motif, langue);
        if (!Entier(ctx, "page", 1, 1, PagesMax, out var page) || !Entier(ctx, "taille", options.Limites.TailleMax, 1, options.Limites.TailleMax, out var taille))
            return Erreur(ctx, 400, "parametres", "page", langue);
        if (!Booleen(ctx, "ouvertes", out var ouvertes)) return Erreur(ctx, 400, "parametres", "ouvertes", langue);

        var etag = Etag(ctx, i, maintenant);
        ctx.Response.Headers.CacheControl = "public, max-age=60";
        if (NonModifie(ctx, etag)) return Task.CompletedTask;

        var aujourdhui = heure.Jour(maintenant);
        var candidats = Candidats(i, lieu)
            .OrderBy(x => x.Km).ThenBy(x => Rotation.Cle(x.Officine.Id, aujourdhui)).ThenBy(x => x.Officine.Id, StringComparer.Ordinal);
        var retenus = new List<(OfficineVitrineV1 Officine, double Km, bool Meme, StatutOuvertureDto? Statut)>();
        foreach (var (o, km, meme) in candidats)
        {
            if (retenus.Count >= options.Limites.ResultatsMax) break;
            StatutOuvertureDto? statut = null;
            if (ouvertes)
            {
                statut = CalculHoraires.Statut(o, i.Feries, GardesValides(i, o.Id, maintenant), maintenant, heure, langue);
                if (!CalculHoraires.OuverteOuDeGarde(statut)) continue;
            }
            retenus.Add((o, km, meme, statut));
        }
        var elements = retenus.Skip((page - 1) * taille).Take(taille).Select(x =>
        {
            var statut = x.Statut ?? CalculHoraires.Statut(x.Officine, i.Feries, GardesValides(i, x.Officine.Id, maintenant), maintenant, heure, langue);
            var commune = i.Communes[x.Officine.Commune];
            return new OfficineResumeDto(x.Officine.Id, x.Officine.Nom, x.Officine.Adresse, Commune(commune, langue), Wilaya(i, commune.Wilaya, langue),
                x.Officine.Telephones[0], x.Officine.Telephones.Count > 1 ? x.Officine.Telephones[1] : null, statut,
                Distance.Arrondie(x.Km), x.Meme, statut.Code == CalculHoraires.CodeDeGarde);
        }).ToList();
        return EcrireJsonAsync(ctx, new PageDto<OfficineResumeDto>(elements, page, taille, retenus.Count, heure.Local(i.Instantane.GenereLe)));
    }

    private int PagesMax => Math.Max(1, (int)Math.Ceiling(options.Limites.ResultatsMax / (double)options.Limites.TailleMax));

    private Task FicheAsync(HttpContext ctx, string id)
    {
        if (!Langue(ctx, out var langue)) return Erreur(ctx, 400, "parametres", "langue", Textes.Fr);
        var maintenant = horloge.GetUtcNow();
        var (i, code) = Disponible(maintenant);
        if (i is null) return Erreur(ctx, 503, code!, "attendre", langue);
        if (!ControleContenu.IdPublic().IsMatch(id)) return Erreur(ctx, 400, "parametres", "id", langue);
        // Inconnue ou retirée : même réponse (on ne révèle pas qu'elle a existé)
        if (!i.OfficinesParId.TryGetValue(id, out var o)) return Erreur(ctx, 404, "officine_inconnue", null, langue);

        var etag = Etag(ctx, i, maintenant);
        ctx.Response.Headers.CacheControl = "public, max-age=60";
        if (NonModifie(ctx, etag)) return Task.CompletedTask;

        var aujourdhui = heure.Jour(maintenant);
        var commune = i.Communes[o.Commune];
        var wilaya = Wilaya(i, commune.Wilaya, langue);
        LieuDto? daira = commune.Daira is { } d && i.Communes.TryGetValue(d, out var chefLieu) ? Commune(chefLieu, langue) : null;
        var gardes = GardesValides(i, o.Id, maintenant);
        var semaine = OrdreJours.Select(j => new JourHorairesDto(j, Textes.Jour(j, langue, titre: true),
            Plages(o.Semaine.FirstOrDefault(s => s.Jour == j)?.Plages ?? []))).ToList();
        var exceptions = o.Exceptions.Where(e => e.Au >= aujourdhui && e.Du <= aujourdhui.AddDays(30))
            .Select(e => new ExceptionDto(e.Du, e.Au, e.Nature, Plages(e.Plages))).ToList();
        var prochainesGardes = gardes.Where(g => g.Fin > maintenant && g.Debut < maintenant.AddDays(8))
            .Select(g => new GardeResumeDto(g.Type, heure.Local(g.Debut), heure.Local(g.Fin))).ToList();
        var lien = "geo:0,0?q=" + Uri.EscapeDataString($"{o.Adresse}, {commune.Nom}, {i.Wilayas[commune.Wilaya].Nom}");
        var dto = new OfficineFicheDto(o.Id, o.Nom, o.Adresse, Commune(commune, langue), daira, wilaya,
            new PositionDto(commune.Lat, commune.Lon, commune.Approchee ? "commune_approchee" : "commune"),
            o.Telephones[0], o.Telephones.Count > 1 ? o.Telephones[1] : null,
            CalculHoraires.Statut(o, i.Feries, gardes, maintenant, heure, langue),
            semaine, exceptions, o.Feries, prochainesGardes, lien, heure.Local(o.MajLe));
        return EcrireJsonAsync(ctx, dto);
    }

    private Task GardesAsync(HttpContext ctx)
    {
        if (!Langue(ctx, out var langue)) return Erreur(ctx, 400, "parametres", "langue", Textes.Fr);
        var maintenant = horloge.GetUtcNow();
        var (i, code) = Disponible(maintenant);
        if (i is null) return Erreur(ctx, 503, code!, "attendre", langue);
        if (!LireLieu(ctx, i, out var lieu, out var motif)) return Erreur(ctx, 400, "parametres", motif, langue);
        if (!Unique(ctx, "quand", out var quandBrut)) return Erreur(ctx, 400, "parametres", "double", langue);
        var quand = quandBrut ?? "maintenant";
        if (quand is not ("maintenant" or "aujourdhui" or "demain")) return Erreur(ctx, 400, "parametres", "quand", langue);

        var etag = Etag(ctx, i, maintenant);
        ctx.Response.Headers.CacheControl = "public, max-age=60";
        if (NonModifie(ctx, etag)) return Task.CompletedTask;

        var majLe = heure.Local(i.Instantane.GenereLe);
        // Q12 : instantané de plus de 6 h ⇒ gardes masquées (jamais une garde périmée affichée)
        if (!GardesAJour(i, maintenant)) return EcrireJsonAsync(ctx, new GardesDto(false, majLe, quand, []));

        var aujourdhui = heure.Jour(maintenant);
        Func<GardeVitrineV1, bool> periode = quand switch
        {
            "aujourdhui" => Recouvre(heure.Instant(aujourdhui, 0), heure.Instant(aujourdhui.AddDays(1), 0)),
            "demain" => Recouvre(heure.Instant(aujourdhui.AddDays(1), 0), heure.Instant(aujourdhui.AddDays(2), 0)),
            _ => g => g.Debut <= maintenant && maintenant < g.Fin,
        };
        var (refLat, refLon) = PointDeReference(i, lieu);
        var wilayaRef = lieu.Commune is { } cRef ? i.Communes[cRef].Wilaya : lieu.Wilaya!;
        var voisines = lieu.Type == "autour" ? i.Voisines[lieu.Commune!.Value].ToHashSet() : null;
        bool MemeWilaya(GardeVitrineV1 g) => i.Communes[g.Commune].Wilaya == wilayaRef;
        var enPeriode = i.Gardes.Where(periode).ToList();
        var retenues = lieu.Type switch
        {
            "commune" => enPeriode.Where(g => g.Commune == lieu.Commune || (g.Zone == FormatVitrineV1.ZoneWilaya && MemeWilaya(g))).ToList(),
            "wilaya" => enPeriode.Where(MemeWilaya).ToList(),
            _ => enPeriode.Where(g => voisines!.Contains(g.Commune) || (g.Zone == FormatVitrineV1.ZoneWilaya && MemeWilaya(g))).ToList(),
        };
        if (lieu.Type == "autour" && retenues.Count < options.Limites.SeuilElargissement)
            retenues = retenues.Union(enPeriode.Where(MemeWilaya)).ToList();

        var liste = retenues
            .Select(g => (Garde: g, Km: lieu.Type == "commune" && g.Commune == lieu.Commune ? 0 : KmVers(i, g.Commune, refLat, refLon)))
            .OrderBy(x => x.Km).ThenBy(x => x.Garde.Debut)
            .ThenBy(x => Rotation.Cle(x.Garde.Officine ?? x.Garde.Nom + "|" + x.Garde.Commune.ToString(CultureInfo.InvariantCulture), aujourdhui))
            .Take(options.Limites.GardesMax)
            .Select(x =>
            {
                var commune = i.Communes[x.Garde.Commune];
                var publiee = x.Garde.Officine is { } idPublic && i.OfficinesParId.ContainsKey(idPublic) ? idPublic : null;
                return new GardeDto(publiee, x.Garde.Nom, x.Garde.Adresse, x.Garde.Telephone, Commune(commune, langue), Wilaya(i, commune.Wilaya, langue),
                    x.Garde.Type, x.Garde.Zone, heure.Local(x.Garde.Debut), heure.Local(x.Garde.Fin),
                    x.Garde.Debut <= maintenant && maintenant < x.Garde.Fin, Distance.Arrondie(x.Km),
                    lieu.Type != "wilaya" && x.Garde.Commune == lieu.Commune);
            }).ToList();
        return EcrireJsonAsync(ctx, new GardesDto(true, majLe, quand, liste));
    }

    private static Func<GardeVitrineV1, bool> Recouvre(DateTimeOffset debut, DateTimeOffset fin) => g => g.Debut < fin && g.Fin > debut;

    // ---------------------------------------------------------------- lieux, distances

    internal sealed record Lieu(string Type, int? Commune, string? Wilaya);

    /// <summary>Exactement un de commune, wilaya, autour ; commune et wilaya connues du référentiel.</summary>
    private static bool LireLieu(HttpContext ctx, IndexVitrine i, out Lieu lieu, out string motif)
    {
        lieu = new Lieu("", null, null);
        if (!Unique(ctx, "commune", out var commune) || !Unique(ctx, "wilaya", out var wilaya) || !Unique(ctx, "autour", out var autour))
        { motif = "double"; return false; }
        var nombre = (commune is null ? 0 : 1) + (wilaya is null ? 0 : 1) + (autour is null ? 0 : 1);
        if (nombre != 1) { motif = "lieu"; return false; }
        if (wilaya is not null)
        {
            if (!i.Wilayas.ContainsKey(wilaya)) { motif = "wilaya"; return false; }
            lieu = new Lieu("wilaya", null, wilaya);
            motif = "";
            return true;
        }
        var texte = commune ?? autour!;
        if (texte.Length is 0 or > 9 || !int.TryParse(texte, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !i.Communes.ContainsKey(id))
        { motif = "commune"; return false; }
        lieu = new Lieu(commune is not null ? "commune" : "autour", id, null);
        motif = "";
        return true;
    }

    private static (double Lat, double Lon) PointDeReference(IndexVitrine i, Lieu lieu) =>
        lieu.Commune is { } c ? (i.Communes[c].Lat, i.Communes[c].Lon) : i.CentresWilaya[lieu.Wilaya!];

    private static double KmVers(IndexVitrine i, int commune, double lat, double lon) =>
        Distance.Km(lat, lon, i.Communes[commune].Lat, i.Communes[commune].Lon);

    private IEnumerable<(OfficineVitrineV1 Officine, double Km, bool Meme)> Candidats(IndexVitrine i, Lieu lieu)
    {
        var (lat, lon) = PointDeReference(i, lieu);
        switch (lieu.Type)
        {
            case "commune":
                return (i.OfficinesParCommune.GetValueOrDefault(lieu.Commune!.Value) ?? []).Select(o => (o, 0.0, true));
            case "wilaya":
                return (i.OfficinesParWilaya.GetValueOrDefault(lieu.Wilaya!) ?? []).Select(o => (o, KmVers(i, o.Commune, lat, lon), false));
            default:
                var c = lieu.Commune!.Value;
                var proches = i.Voisines[c].SelectMany(v => i.OfficinesParCommune.GetValueOrDefault(v) ?? []).ToList();
                // Élargissement à la wilaya si moins de 5 résultats
                if (proches.Count < options.Limites.SeuilElargissement)
                    proches = proches.Concat(i.OfficinesParWilaya.GetValueOrDefault(i.Communes[c].Wilaya) ?? [])
                        .DistinctBy(o => o.Id, StringComparer.Ordinal).ToList();
                return proches.Select(o => (o, o.Commune == c ? 0.0 : KmVers(i, o.Commune, lat, lon), o.Commune == c));
        }
    }

    private static LieuDto Commune(CommuneVitrineV1 c, string langue) =>
        new(c.Id.ToString(CultureInfo.InvariantCulture), langue == Textes.Ar && !string.IsNullOrEmpty(c.NomAr) ? c.NomAr : c.Nom);

    private static LieuDto Wilaya(IndexVitrine i, string code, string langue)
    {
        var w = i.Wilayas[code];
        return new LieuDto(w.Code, langue == Textes.Ar && !string.IsNullOrEmpty(w.NomAr) ? w.NomAr : w.Nom);
    }

    private static List<PlageDto> Plages(IReadOnlyList<IReadOnlyList<int>> plages) =>
        plages.Where(p => p.Count == 2).Select(p => new PlageDto(CalculHoraires.Heure(p[0]), CalculHoraires.Heure(p[1]))).ToList();

    // ---------------------------------------------------------------- paramètres

    private static bool Unique(HttpContext ctx, string nom, out string? valeur)
    {
        var v = ctx.Request.Query[nom];
        valeur = v.Count == 1 ? v[0] : null;
        return v.Count <= 1;
    }

    private static bool Langue(HttpContext ctx, out string langue)
    {
        langue = Textes.Fr;
        if (!Unique(ctx, "langue", out var v)) return false;
        if (v is null) return true;
        if (!Textes.LangueConnue(v)) return false;
        langue = v;
        return true;
    }

    private static bool Entier(HttpContext ctx, string nom, int defaut, int min, int max, out int valeur)
    {
        valeur = defaut;
        if (!Unique(ctx, nom, out var v)) return false;
        if (v is null) return true;
        return v.Length is > 0 and <= 4 && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out valeur) && valeur >= min && valeur <= max;
    }

    private static bool Booleen(HttpContext ctx, string nom, out bool valeur)
    {
        valeur = false;
        if (!Unique(ctx, nom, out var v)) return false;
        if (v is null) return true;
        if (v == "true") { valeur = true; return true; }
        return v == "false";
    }

    // ---------------------------------------------------------------- réponses, cache

    /// <summary>
    /// ETag = « numéro de l'instantané - empreinte de la route, des paramètres et de la minute locale » : la minute est comprise parce que
    /// le statut d'ouverture change avec l'heure sans nouvel instantané (sinon un 304 garderait un statut périmé).
    /// </summary>
    private string Etag(HttpContext ctx, IndexVitrine i, DateTimeOffset maintenant)
    {
        var requete = string.Join('&', ctx.Request.Query.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value));
        var cle = (ctx.Request.Path.Value ?? "") + "?" + requete + "|" + heure.Local(maintenant).ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        return "\"" + i.Numero.ToString(CultureInfo.InvariantCulture) + "-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cle)))[..16] + "\"";
    }

    private static bool NonModifie(HttpContext ctx, string etag)
    {
        ctx.Response.Headers.ETag = etag;
        var demande = ctx.Request.Headers.IfNoneMatch.ToString();
        if (demande.Length == 0 || !demande.Split(',').Any(e => e.Trim() == etag)) return false;
        ctx.Response.StatusCode = StatusCodes.Status304NotModified;
        return true;
    }

    private static Task EcrireJsonAsync<T>(HttpContext ctx, T valeur)
    {
        ctx.Response.ContentType = "application/json; charset=utf-8";
        if (HttpMethods.IsHead(ctx.Request.Method)) return Task.CompletedTask;
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(valeur, Problemes.Json), ctx.RequestAborted);
    }

    private Task Erreur(HttpContext ctx, int statut, string code, string? detail, string langue) =>
        Problemes.EcrireAsync(ctx, statut, code, Problemes.Titre(code, langue), Problemes.Detail(detail, langue), options.Public.UrlPublique);
}
