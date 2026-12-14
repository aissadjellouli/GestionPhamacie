using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Pharma.Application.Patients.Qarib;
using Pharma.Cloud.Api.Depart;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Version légère, sous-lot 1f (script central 113) : écrans de l'éditeur pour les premières demandes d'adhésion. Accès éditeur seul, code
/// propre à l'action « demande », un message par statut de la base, indice de l'adresse, courriels (le code jamais avec le lien), photo de
/// l'agrément déchiffrée avec la clé de l'éditeur (domaine « tracodex-agrement-v1 » seul), nettoyée sans décodage, gardée 2 minutes pour la
/// même session.
/// </summary>
public class DemandesEcransTests
{
    private static readonly string[] Actions = ["/actions/legeres/demandes/lien", "/actions/legeres/demandes/lien/annuler", "/actions/legeres/demandes/piece",
        "/actions/legeres/demandes/decider", "/actions/legeres/demandes/effacer", "/actions/legeres/demandes/modifier"];

    private static SessionEcran S(string role, long id = 1) => new(id, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string ActionsSource => Source("Points", "ActionsDemandes.cs");
    private static string Page => Source("Composants", "Pages", "LegereDemandes.razor");

    private sealed class Horloge(DateTimeOffset depart) : TimeProvider
    {
        public DateTimeOffset Maintenant { get; set; } = depart;
        public override DateTimeOffset GetUtcNow() => Maintenant;
    }

    // ------------------------------------------------------------------------------------------------------------ accès et actions

    [Fact]
    public void Ecrans_image_et_actions_de_l_editeur_seulement()
    {
        foreach (var c in Actions.Append(DemandeLibelles.Page).Append(DemandeLibelles.RoutePiece))
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Chaque_action_est_mappee_utilisee_verifie_la_session_limite_le_debit_et_demande_le_code_demande()
    {
        var source = ActionsSource;
        var posts = Regex.Matches(source, @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        var cibles = Regex.Matches(Page, @"<form method=""post"" action=""([^""]+)""").Select(m => "/" + m.Groups[1].Value).Distinct().Order();
        Assert.Equal(Actions.Order(), cibles);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}( session)?\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Demande, code\)").Count);
        var champs = Regex.Matches(Page, @"<ChampCode Action=""([a-z_]+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(6, champs.Count);
        Assert.All(champs, a => Assert.Equal(ActionsCode.Demande, a));
        Assert.Contains("ActionsDemandes.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        Assert.Contains("ActionsDemandes.MapperImage(app);", Source("Points", "ActionsEcrans.cs"));
        var a = ActionsCode.Trouver(ActionsCode.Demande);
        Assert.NotNull(a);
        Assert.Equal("action", ActionsCode.ObjetBase(a.Cle));
    }

    [Fact]
    public void Chaque_statut_de_la_base_a_son_message()
    {
        // Statuts rendus par les fonctions d'écran du script 113 (hors statuts du code de confirmation, qui ont leurs messages)
        foreach (var s in new[] { "email", "indice", "format", "sans_cle", "motif", "inconnu", "deja_utilise", "deja_annule", "inconnue", "deja_traitee", "decision",
                     "sans_piece", "quoi", "cle_absente", "illisible", "type_refuse", "sans_adresse",
                     // script 114 (correction de la demande par l'éditeur)
                     "inchange", "formule", "nom", "adresse", "wilaya", "commune", "telephone", "titulaire", "titulaire_telephone", "agrement" })
            Assert.Equal("demande_" + s, ActionsDemandes.Cle(s));
        foreach (var s in new[] { "faux", "expire", "epuise", "aucun", "autre_action" }) Assert.Equal(s, ActionsDemandes.Cle(s));
        Assert.Equal("demande_refuse", ActionsDemandes.Cle("inattendu"));
        foreach (var s in new[] { "demande_inconnue", "demande_traitee", "demande_formule" }) Assert.Equal("legere_" + s, ActionsLegere.Cle(s));
        foreach (var ok in new[] { "demande_lien_envoye", "demande_lien_annule", "demande_decidee", "demande_piece_effacee", "demande_effacee", "demande_piece_ouverte", "demande_modifiee" })
            Assert.NotNull(Messages.Reussite(ok));
    }

    [Fact]
    public void Le_retour_en_liste_retire_la_fenetre_et_la_reference_de_la_photo()
    {
        Assert.Equal("/legeres/demandes?page=2&etat=recue",
            ActionsDemandes.ListeSans("/legeres/demandes?page=2&demande=8e7e5a51-0000-0000-0000-000000000001&rubrique=piece&ref=00ff&etat=recue&avis=echec"));
        Assert.Equal("/legeres/demandes?page=1", ActionsDemandes.ListeSans("/legeres/demandes?lien=x&nouveau=1"));
        Assert.Equal("/legeres/demandes?page=1", ActionsDemandes.ListeSans("/legeres/demandes?demande=x&rubrique=modifier&wilaya_modif=02"));
    }

    [Fact]
    public void La_correction_ne_touche_jamais_l_adresse_e_mail_et_la_creation_rappelle_les_demandes_en_attente()
    {
        // Script 114 : l'e-mail est celui que le lien a prouvé (les identifiants du titulaire y partent) : aucun champ « email » dans le formulaire
        // de correction, ni dans l'action, ni dans la fonction de la base
        var page = Page;
        var debut = page.IndexOf("action=\"actions/legeres/demandes/modifier\"", StringComparison.Ordinal);
        var formulaire = page[debut..page.IndexOf("</form>", debut, StringComparison.Ordinal)];
        Assert.DoesNotContain("name=\"email", formulaire);
        Assert.Contains("disabled", formulaire);
        var action = ActionsSource;
        var mod = action[action.IndexOf("/legeres/demandes/modifier", StringComparison.Ordinal)..];
        Assert.DoesNotContain("email", mod[..mod.IndexOf("RequireRateLimiting", StringComparison.Ordinal)], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", typeof(DemandeCorrigee).GetProperties().Select(p => p.Name.ToLowerInvariant()));
        // La création à la main propose d'abord les demandes « légères » reçues
        var nouvelle = Source("Composants", "Pages", "LegereNouvelle.razor");
        Assert.Contains("DemandeListeAsync(jeton, null, \"recue\", \"legere\"", nouvelle);
        Assert.Contains("Partir de la demande", nouvelle);
    }

    // ------------------------------------------------------------------------------------------------------------ courriels

    [Fact]
    public void Indice_de_l_adresse_sans_jamais_l_adresse()
    {
        Assert.Equal("p***@exemple.dz", DemandeLibelles.Indice(" Pharmacien@Exemple.dz "));
        Assert.Null(DemandeLibelles.Indice("pas une adresse"));
        Assert.Null(DemandeLibelles.Indice("@exemple.dz"));
        Assert.Null(DemandeLibelles.Indice("a@b@c.dz"));
        Assert.Null(DemandeLibelles.Indice(null));
    }

    [Fact]
    public void Sans_adresse_publique_un_seul_avertissement_et_aucun_formulaire()
    {
        var debut = Page.IndexOf("<h2 id=\"t-nouveau\">", StringComparison.Ordinal);
        var fin = Page.IndexOf("</FenetreFiche>", debut, StringComparison.Ordinal);
        var fenetre = Page[debut..fin];
        var avertissement = fenetre.IndexOf("@if (Reglages.AdresseDemande is null)", StringComparison.Ordinal);
        var sinon = fenetre.IndexOf("else", avertissement, StringComparison.Ordinal);
        Assert.True(avertissement >= 0 && sinon > avertissement);
        // Formulaire et « Envoyer un code » seulement dans la branche où l'adresse existe.
        Assert.True(fenetre.IndexOf("<form", StringComparison.Ordinal) > sinon);
        Assert.True(fenetre.IndexOf("<ChampCode", StringComparison.Ordinal) > sinon);
        // Le message rouge du refus n'est pas répété sous l'avertissement.
        Assert.Contains("Titre=\"t-nouveau\" Fermer=\"/legeres/demandes?vue=liens\" Erreur=\"@(Reglages.AdresseDemande is null ? null : Erreur)\"", Page);
        // Le serveur garde son refus de dernier recours.
        Assert.Contains("demande_sans_adresse", ActionsSource);
    }

    [Fact]
    public void Le_lien_et_le_code_partent_dans_deux_courriels_distincts()
    {
        const string jeton = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdE";
        var lien = AvisDemande.TexteLien("https://www.exemple.dz/", jeton, new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        Assert.Contains("https://www.exemple.dz/demande.html#" + jeton, lien.Corps);
        Assert.Contains("17/12/2026 11:00", lien.Corps);   // heure d'Alger
        var code = AvisDemande.TexteCode("975310", "00112233445566aa");
        Assert.Contains("975310", code.Corps);
        // Audit 1e : identifiant ENTIER de la clé (64 bits), en 4 groupes de 4 ; jamais un préfixe de 8 caractères seul
        Assert.Contains("0011 2233 4455 66aa", code.Corps);
        Assert.Throws<ArgumentException>(() => AvisDemande.TexteCode("975310", "00112233"));
        Assert.DoesNotContain(jeton, code.Corps);
        Assert.DoesNotContain("975310", lien.Corps);
        Assert.DoesNotContain("motif", AvisDemande.TexteRefus().Corps, StringComparison.OrdinalIgnoreCase);
        // Le code ne part que si le lien est parti
        Assert.Contains("sortLien == \"ok\" ? await EnvoyerAsync(envoi, email, TexteCode(", ActionsSource);
    }

    // ------------------------------------------------------------------------------------------------------------ photo de l'agrément

    private static byte[] Segment(byte marqueur, byte[] contenu)
    {
        var s = new byte[4 + contenu.Length];
        s[0] = 0xFF; s[1] = marqueur;
        BinaryPrimitives.WriteUInt16BigEndian(s.AsSpan(2), (ushort)(contenu.Length + 2));
        contenu.CopyTo(s, 4);
        return s;
    }

    private static byte[] Jpeg(bool metadonnees, bool apres, ushort largeur = 1, ushort hauteur = 1, bool sof = true)
    {
        var l = new List<byte> { 0xFF, 0xD8 };
        if (metadonnees)
        {
            l.AddRange(Segment(0xE1, Encoding.ASCII.GetBytes("Exif\0\0GPS 36.75N 3.06E")));
            l.AddRange(Segment(0xFE, Encoding.ASCII.GetBytes("commentaire")));
            l.AddRange(Segment(0xE0, Encoding.ASCII.GetBytes("JFIF\0\x01\x01")));   // APP0 (vignette possible) : retiré depuis l'audit 1e
        }
        l.AddRange(Segment(0xDB, new byte[65]));
        if (sof) l.AddRange(Segment(0xC0, [8, (byte)(hauteur >> 8), (byte)hauteur, (byte)(largeur >> 8), (byte)largeur, 1, 1, 0x11, 0]));
        l.AddRange(Segment(0xDA, new byte[10]));
        l.AddRange([0x12, 0x34, 0xFF, 0x00, 0x56, 0xFF, 0xD0, 0x78, 0xFF, 0xD9]);
        if (apres) l.AddRange(Encoding.ASCII.GetBytes("<script>apres la fin</script>"));
        return [.. l];
    }

    private static byte[] Bloc(string type, byte[] donnees, bool crcFaux = false)
    {
        var b = new byte[12 + donnees.Length];
        BinaryPrimitives.WriteUInt32BigEndian(b, (uint)donnees.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(b, 4);
        donnees.CopyTo(b, 8);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8 + donnees.Length), PieceSure.Crc32(b.AsSpan(4, 4 + donnees.Length)) ^ (crcFaux ? 1u : 0u));
        return b;
    }

    private static byte[] Png(params byte[][] blocs) => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. blocs.SelectMany(x => x)];

    private static readonly byte[] Ihdr = Bloc("IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
    private static readonly byte[] Idat = Bloc("IDAT", [0x78, 0x9C, 0x63, 0x60, 0x00, 0x00]);
    private static readonly byte[] Iend = Bloc("IEND", []);

    [Fact]
    public void Jpeg_nettoye_sans_metadonnees_ni_octets_apres_la_fin()
    {
        var propre = PieceSure.Nettoyer(Jpeg(metadonnees: true, apres: true));
        Assert.NotNull(propre);
        Assert.Equal("image/jpeg", propre.Value.Type);
        Assert.Equal(Jpeg(metadonnees: false, apres: false), propre.Value.Octets);
        var texte = Encoding.ASCII.GetString(propre.Value.Octets);
        Assert.DoesNotContain("GPS", texte);
        Assert.DoesNotContain("script", texte);
    }

    [Fact]
    public void Png_nettoye_blocs_critiques_seuls_crc_controle()
    {
        var avec = Png(Ihdr, Bloc("tEXt", Encoding.ASCII.GetBytes("Auteur\0quelqu'un")), Idat, Iend, Encoding.ASCII.GetBytes("apres"));
        var propre = PieceSure.Nettoyer(avec);
        Assert.NotNull(propre);
        Assert.Equal("image/png", propre.Value.Type);
        Assert.Equal(Png(Ihdr, Idat, Iend), propre.Value.Octets);
        Assert.Null(PieceSure.Nettoyer(Png(Ihdr, Bloc("IDAT", [1, 2, 3], crcFaux: true), Iend)));
        Assert.Null(PieceSure.Nettoyer(Png(Ihdr, Bloc("ABCD", [1]), Idat, Iend)));   // bloc critique inconnu
        Assert.Null(PieceSure.Nettoyer(Png(Idat, Ihdr, Iend)));                       // IHDR d'abord
        Assert.Null(PieceSure.Nettoyer(Png(Ihdr, Iend)));                             // sans image
    }

    [Fact]
    public void Image_trop_grande_ou_sans_dimensions_refusee()
    {
        // Audit 1e, point 6 : au plus 40 Mpx (bombe de décompression dans le navigateur de l'éditeur), jamais une dimension nulle
        Assert.NotNull(PieceSure.Nettoyer(Jpeg(false, false, largeur: 8000, hauteur: 5000)));
        Assert.Null(PieceSure.Nettoyer(Jpeg(false, false, largeur: 65535, hauteur: 65535)));
        Assert.Null(PieceSure.Nettoyer(Jpeg(false, false, largeur: 0, hauteur: 10)));
        Assert.Null(PieceSure.Nettoyer(Jpeg(false, false, sof: false)));            // données sans dimensions connues
        static byte[] IhdrDe(uint l, uint h) { var d = new byte[13]; BinaryPrimitives.WriteUInt32BigEndian(d, l); BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(4), h); d[8] = 8; d[9] = 2; return Bloc("IHDR", d); }
        Assert.NotNull(PieceSure.Nettoyer(Png(IhdrDe(8000, 5000), Idat, Iend)));
        Assert.Null(PieceSure.Nettoyer(Png(IhdrDe(65535, 65535), Idat, Iend)));
        Assert.Null(PieceSure.Nettoyer(Png(IhdrDe(0, 1), Idat, Iend)));
        Assert.Equal(40_000_000, PieceSure.PixelsMax);
    }

    [Fact]
    public void Autre_forme_refusee()
    {
        Assert.Null(PieceSure.Nettoyer(Encoding.ASCII.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script/></svg>")));
        Assert.Null(PieceSure.Nettoyer(Encoding.ASCII.GetBytes("GIF89a.................")));
        var tronque = Jpeg(false, false);
        Assert.Null(PieceSure.Nettoyer(tronque[..^2]));   // sans fin d'image
        Assert.Null(PieceSure.Nettoyer(new byte[PieceSure.OctetsMax + 1]));
    }

    /// <summary>Enveloppe v1 pour la clé publique donnée (même procédé que la page publique), avec la chaîne « info » voulue.</summary>
    private static byte[] Chiffrer(byte[] publique, string info, byte[] contenu)
    {
        using var eph = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var e = eph.ExportParameters(false);
        byte[] epk = [4, .. e.Q.X!, .. e.Q.Y!];
        var id = SHA256.HashData(publique)[..8];
        using var dest = ECDiffieHellman.Create(new ECParameters
            { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = publique[1..33], Y = publique[33..65] } });
        var secret = eph.DeriveRawSecretAgreement(dest.PublicKey);
        var sel = RandomNumberGenerator.GetBytes(16);
        var iv = RandomNumberGenerator.GetBytes(12);
        var cle = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, sel, [.. Encoding.ASCII.GetBytes(info), .. id]);
        byte[] entete = [1, .. id, .. epk, .. sel];
        var chiffre = new byte[contenu.Length];
        var etiquette = new byte[16];
        using (var aes = new AesGcm(cle, 16)) aes.Encrypt(iv, contenu, chiffre, etiquette, entete);
        return [.. entete, .. iv, .. chiffre, .. etiquette];
    }

    private static byte[] Contenu(params (byte Type, byte[] Octets)[] pages)
    {
        var l = new List<byte> { (byte)pages.Length };
        foreach (var (type, octets) in pages)
        {
            l.Add(type);
            var n = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(n, (uint)octets.Length);
            l.AddRange(n);
            l.AddRange(octets);
        }
        return [.. l];
    }

    [Fact]
    public void Photo_dechiffree_avec_la_cle_de_l_editeur_dans_son_seul_domaine_puis_nettoyee()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "cles-demande-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cles = CleDemandeEditeur.Depuis(dossier)!;
            var (id, publiqueB64) = cles.Generer();
            Assert.Equal(87, publiqueB64.Length);
            var publique = EnveloppeQarib.DepuisBase64Url(publiqueB64);
            Assert.Equal(id, CleDemandeEditeur.Identifiant(publique));
            // La clé privée est protégée : le fichier ne contient jamais la clé PKCS#8 en clair
            var fichier = File.ReadAllBytes(Path.Combine(dossier, $"demande-{id}.cle"));
            // Audit 1e : droits réservés au compte qui l'a créée, héritage du dossier coupé
            var droits = new FileInfo(Path.Combine(dossier, $"demande-{id}.cle")).GetAccessControl();
            Assert.True(droits.AreAccessRulesProtected);
            var regles = droits.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
                .Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            Assert.Equal(System.Security.Principal.WindowsIdentity.GetCurrent().User, Assert.Single(regles).IdentityReference);
            using (var cle = cles.Charger(id)!)
            {
                var pkcs8 = cle.ExportPkcs8PrivateKey();
                Assert.Equal(-1, fichier.AsSpan().IndexOf(pkcs8.AsSpan(pkcs8.Length - 32)));
            }

            var image = Jpeg(metadonnees: true, apres: false);
            var (ok, sort) = ActionsDemandes.Ouvrir(Chiffrer(publique, ActionsDemandes.InfoAgrement, Contenu((1, image))), id, cles);
            Assert.Equal("affichee", sort);
            Assert.Equal(Jpeg(false, false), ok!.Value.Octets);

            // Une enveloppe d'ordonnance (autre domaine) ne s'ouvre jamais comme une photo d'agrément
            Assert.Equal("illisible", ActionsDemandes.Ouvrir(Chiffrer(publique, EnveloppeQarib.Info, Contenu((1, image))), id, cles).Sort);
            Assert.Equal("type_refuse", ActionsDemandes.Ouvrir(Chiffrer(publique, ActionsDemandes.InfoAgrement, Contenu((1, image), (1, image))), id, cles).Sort);
            Assert.Equal("type_refuse", ActionsDemandes.Ouvrir(Chiffrer(publique, ActionsDemandes.InfoAgrement, Contenu((2, image))), id, cles).Sort);   // annoncé PNG
            Assert.Equal("type_refuse", ActionsDemandes.Ouvrir(Chiffrer(publique, ActionsDemandes.InfoAgrement, Contenu((3, image))), id, cles).Sort);   // WebP refusé
            Assert.Equal("cle_absente", ActionsDemandes.Ouvrir([1, 2, 3], "ffffffffffffffff", cles).Sort);
            Assert.Equal("cle_absente", ActionsDemandes.Ouvrir([1, 2, 3], id, null).Sort);
        }
        finally
        {
            if (Directory.Exists(dossier)) Directory.Delete(dossier, true);
        }
    }

    [Fact]
    public void Les_cles_ne_sont_jamais_dans_un_depot_de_sources()
    {
        Assert.Null(CleDemandeEditeur.Depuis(Path.Combine(Depot.Racine(), "cles")));
        Assert.Null(CleDemandeEditeur.Depuis(null));
        Assert.Null(CleDemandeEditeur.Depuis(Path.GetTempPath())?.Charger("pas-un-id"));
    }

    [Fact]
    public void Photo_gardee_deux_minutes_pour_la_meme_session_et_la_meme_demande()
    {
        var horloge = new Horloge(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        var pieces = new PiecesAffichees(horloge);
        var demande = Guid.NewGuid();
        var octets = new byte[] { 1, 2, 3 };
        var r = pieces.Garder(7, demande, octets, "image/jpeg");
        Assert.Matches("^[0-9a-f]{32}$", r);
        Assert.NotNull(pieces.Lire(r, 7, demande));
        Assert.NotNull(pieces.Lire(r, 7, demande));   // rechargement de la page
        Assert.Null(pieces.Lire(r, 8, demande));
        Assert.Null(pieces.Lire(r, 7, Guid.NewGuid()));
        Assert.Null(pieces.Lire("autre", 7, demande));
        horloge.Maintenant += TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1);
        Assert.Null(pieces.Lire(r, 7, demande));
        Assert.Equal(0, pieces.Nombre);
        Assert.Equal(new byte[3], octets);   // octets effacés à l'échéance
    }

    [Fact]
    public void Photo_effacee_par_la_minuterie_et_servie_en_copie()
    {
        // Audit 1e, point 4 : purge sans nouvel appel (minuterie) ; copie servie, jamais le tableau effacé à l'échéance
        var horloge = new Horloge(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        using var pieces = new PiecesAffichees(horloge);
        var demande = Guid.NewGuid();
        var octets = new byte[] { 4, 5, 6 };
        var r = pieces.Garder(7, demande, octets, "image/png");
        var servie = pieces.Lire(r, 7, demande)!.Value.Octets;
        Assert.NotSame(octets, servie);
        horloge.Maintenant += TimeSpan.FromMinutes(3);
        pieces.Purger();   // ce que fait la minuterie toutes les 30 secondes
        Assert.Equal(0, pieces.Nombre);
        Assert.Equal(new byte[3], octets);
        Assert.Equal(new byte[] { 4, 5, 6 }, servie);   // la copie en cours d'envoi n'est pas vidée
        Assert.Equal(TimeSpan.FromSeconds(30), PiecesAffichees.Purge);
    }

    [Fact]
    public void L_image_est_servie_isolee_et_jamais_mise_en_cache()
    {
        var source = ActionsSource;
        Assert.Contains("h.ContentSecurityPolicy = \"default-src 'none'; sandbox\";", source);
        Assert.Contains("h.CacheControl = \"no-store\";", source);
        Assert.Contains("h.XContentTypeOptions = \"nosniff\";", source);
        // La page ne montre l'image que par la route des écrans (CSP img-src 'self' : jamais d'image « data: »)
        Assert.DoesNotContain("data:image", Page);
    }

    [Fact]
    public void Aucune_decision_n_est_choisie_d_avance()
    {
        // « go décision vide » (2026-12-10) : option vide obligatoire en tête de la liste « Décision », refusée par le serveur web sans appel à la base
        var liste = Regex.Match(Page, @"<select id=""decision"" name=""decision"" required>.*?</select>", RegexOptions.Singleline).Value;
        Assert.Matches(@"^<select[^>]*>\s*<option value="""" selected=""@\(!Saisie\.Choisi\(FDecider, ""decision"", ""suite_commerciale""\) && !Saisie\.Choisi\(FDecider, ""decision"", ""refusee""\)\)"">Choisir…</option>", liste);
        Assert.Contains("Pour accepter : <a class=\"lien\"", Page);
        Assert.Contains("if (choisie is null) return Resultat(retour, id, \"decision\", \"decider\"", ActionsSource);
        Assert.Contains("Choisissez une décision", Messages.Erreurs["demande_decision"]);
    }

    [Fact]
    public void Correction_de_l_editeur_sans_caractere_invisible()
    {
        // Script central 117 (audit 1e, point 5) : refus champ par champ avant le CHECK de la base
        Assert.True(TexteSaisi.SansInvisibles("صيدلية الأمل"));
        Assert.True(TexteSaisi.SansInvisibles(null));
        Assert.False(TexteSaisi.SansInvisibles("X\u202EY"));
        Assert.False(TexteSaisi.SansInvisibles("X\uFEFF"));
        Assert.False(TexteSaisi.SansInvisibles("X\U000E0041"));
        Assert.Contains("if (invisible is not null) return Resultat(retour, id, invisible,", ActionsSource);
    }
}
