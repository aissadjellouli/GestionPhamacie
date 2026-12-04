using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pharma.Application.Patients.Qarib;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Tracodex Qarib, lot L1 : enveloppe chiffrée de la photo d'ordonnance, format v1. Les vecteurs de docs/qarib-vecteurs-enveloppe-v1.json ont été calculés
/// avec WebCrypto (Node.js) : l'officine les déchiffre, et le chiffrement refait ici avec les mêmes entrées donne EXACTEMENT les mêmes octets (la PWA, lot W1,
/// réutilise le même fichier). Toute altération est refusée, jamais de contenu partiel.
/// </summary>
public class EnveloppeQaribTests
{
    internal static JsonElement Vecteurs()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "docs", "qarib-vecteurs-enveloppe-v1.json");
            if (File.Exists(f)) return JsonDocument.Parse(File.ReadAllText(f)).RootElement.Clone();
        }
        throw new FileNotFoundException("docs/qarib-vecteurs-enveloppe-v1.json introuvable en remontant depuis " + AppContext.BaseDirectory);
    }

    private static byte[] Hex(JsonElement e, string nom) => Convert.FromHexString(e.GetProperty(nom).GetString()!);

    internal static ECDiffieHellman ClePrivee(byte[] d, byte[] pointNonCompresse) => ECDiffieHellman.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        D = d,
        Q = new ECPoint { X = pointNonCompresse[1..33], Y = pointNonCompresse[33..65] }
    });

    internal static ECDiffieHellman CleOfficineDesVecteurs()
    {
        var o = Vecteurs().GetProperty("officine");
        return ClePrivee(Hex(o, "privee_d_hex"), Hex(o, "publique_hex"));
    }

    /// <summary>Chiffrement tel que la PWA le fait (procédure du fichier de vecteurs), avec clé éphémère, sel et IV imposés.</summary>
    internal static byte[] Chiffrer(byte[] cleOfficinePublique, byte[] ephemereD, byte[] ephemerePublique, byte[] sel, byte[] iv, byte[] contenu)
    {
        var idOctets = SHA256.HashData(cleOfficinePublique)[..EnveloppeQarib.TailleIdCle];
        using var eph = ClePrivee(ephemereD, ephemerePublique);
        using var officine = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = cleOfficinePublique[1..33], Y = cleOfficinePublique[33..65] }
        });
        var secret = eph.DeriveRawSecretAgreement(officine.PublicKey);
        var info = Encoding.ASCII.GetBytes(EnveloppeQarib.Info).Concat(idOctets).ToArray();
        var cleAes = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, sel, info);
        var entete = new byte[] { EnveloppeQarib.Version }.Concat(idOctets).Concat(ephemerePublique).Concat(sel).ToArray();
        var chiffre = new byte[contenu.Length];
        var etiquette = new byte[16];
        using (var aes = new AesGcm(cleAes, 16)) aes.Encrypt(iv, contenu, chiffre, etiquette, entete);
        return entete.Concat(iv).Concat(chiffre).Concat(etiquette).ToArray();
    }

    internal static byte[] Contenu(params (byte Type, byte[] Octets)[] pages)
    {
        var l = new List<byte> { (byte)pages.Length };
        foreach (var (type, octets) in pages)
        {
            l.Add(type);
            var longueur = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(longueur, (uint)octets.Length);
            l.AddRange(longueur);
            l.AddRange(octets);
        }
        return [.. l];
    }

    [Fact]
    public void La_cle_publique_des_vecteurs_donne_l_identifiant_et_la_forme_base64url_attendus()
    {
        var o = Vecteurs().GetProperty("officine");
        var point = Hex(o, "publique_hex");
        Assert.Equal(65, point.Length);
        Assert.Equal(4, point[0]);
        Assert.Equal(o.GetProperty("cle_id").GetString(), EnveloppeQarib.IdentifiantCle(point));
        var b64 = o.GetProperty("publique_base64url").GetString()!;
        Assert.Equal(87, b64.Length);
        Assert.Equal(b64, EnveloppeQarib.VersBase64Url(point));
        Assert.Equal(point, EnveloppeQarib.DepuisBase64Url(b64));
    }

    [Fact]
    public void Chaque_vecteur_valide_se_dechiffre_en_son_contenu()
    {
        using var cle = CleOfficineDesVecteurs();
        var cas = Vecteurs().GetProperty("cas_valides").EnumerateArray().ToList();
        Assert.True(cas.Count >= 2);
        foreach (var v in cas)
        {
            var contenu = EnveloppeQarib.Dechiffrer(Hex(v, "enveloppe_hex"), cle);
            var attendues = v.GetProperty("pages").EnumerateArray().ToList();
            Assert.Equal(attendues.Count, contenu.Pages.Count);
            for (var i = 0; i < attendues.Count; i++)
            {
                Assert.Equal(attendues[i].GetProperty("type").GetInt32(), contenu.Pages[i].Type);
                Assert.Equal(Hex(attendues[i], "octets_hex"), contenu.Pages[i].Octets);
            }
        }
    }

    [Fact]
    public void Le_chiffrement_refait_ici_avec_les_memes_entrees_donne_les_memes_octets_que_WebCrypto()
    {
        var racine = Vecteurs();
        var publique = Hex(racine.GetProperty("officine"), "publique_hex");
        foreach (var v in racine.GetProperty("cas_valides").EnumerateArray())
        {
            var fait = Chiffrer(publique, Hex(v, "ephemere_privee_d_hex"), Hex(v, "ephemere_publique_hex"), Hex(v, "sel_hex"), Hex(v, "iv_hex"), Hex(v, "contenu_hex"));
            Assert.Equal(v.GetProperty("enveloppe_hex").GetString(), Convert.ToHexStringLower(fait));
            Assert.Equal(Hex(v, "aad_hex"), fait[..EnveloppeQarib.TailleEntete]);
        }
    }

    [Fact]
    public void Le_secret_et_la_cle_AES_des_vecteurs_sont_ceux_de_la_procedure()
    {
        var racine = Vecteurs();
        using var officine = CleOfficineDesVecteurs();
        var idOctets = Hex(racine.GetProperty("officine"), "cle_id_octets_hex");
        foreach (var v in racine.GetProperty("cas_valides").EnumerateArray())
        {
            var env = Hex(v, "enveloppe_hex");
            using var eph = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = env[10..42], Y = env[42..74] } });
            var secret = officine.DeriveRawSecretAgreement(eph.PublicKey);
            Assert.Equal(Hex(v, "secret_ecdh_hex"), secret);
            var cle = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, env[74..90], Encoding.ASCII.GetBytes(EnveloppeQarib.Info).Concat(idOctets).ToArray());
            Assert.Equal(Hex(v, "cle_aes_hex"), cle);
        }
    }

    [Fact]
    public void Chaque_vecteur_invalide_est_refuse_sans_contenu()
    {
        using var cle = CleOfficineDesVecteurs();
        var invalides = Vecteurs().GetProperty("cas_invalides").EnumerateArray().ToList();
        Assert.True(invalides.Count >= 6);
        foreach (var v in invalides)
            Assert.Throws<EnveloppeInvalideException>(() => EnveloppeQarib.Dechiffrer(Hex(v, "enveloppe_hex"), cle));
    }

    [Fact]
    public void Une_enveloppe_chiffree_pour_une_autre_cle_est_refusee()
    {
        var v = Vecteurs().GetProperty("cas_valides")[0];
        using var autre = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        Assert.Throws<EnveloppeInvalideException>(() => EnveloppeQarib.Dechiffrer(Hex(v, "enveloppe_hex"), autre));
    }

    [Fact]
    public void Un_aller_retour_avec_des_cles_tirees_au_hasard_redonne_le_contenu()
    {
        using var officine = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var po = officine.ExportParameters(true);
        var publique = new byte[] { 4 }.Concat(po.Q.X!).Concat(po.Q.Y!).ToArray();
        using var eph = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var pe = eph.ExportParameters(true);
        var ephPublique = new byte[] { 4 }.Concat(pe.Q.X!).Concat(pe.Q.Y!).ToArray();
        var page = RandomNumberGenerator.GetBytes(50_000);
        var env = Chiffrer(publique, pe.D!, ephPublique, RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(12), Contenu((1, page), (2, [1, 2, 3])));
        var lu = EnveloppeQarib.Dechiffrer(env, officine);
        Assert.Equal([1, 2], lu.Pages.Select(p => (int)p.Type));
        Assert.Equal(page, lu.Pages[0].Octets);
        Assert.Equal("image/jpeg", lu.Pages[0].TypeMime);
        Assert.Equal("image/png", lu.Pages[1].TypeMime);
        Assert.Equal(EnveloppeQarib.IdentifiantCle(publique), EnveloppeQarib.LireIdentifiantCle(env));
    }

    [Fact]
    public void Un_octet_modifie_n_importe_ou_dans_l_enveloppe_est_refuse()
    {
        using var cle = CleOfficineDesVecteurs();
        var env = Hex(Vecteurs().GetProperty("cas_valides")[0], "enveloppe_hex");
        for (var i = 0; i < env.Length; i++)
        {
            var copie = (byte[])env.Clone();
            copie[i] ^= 0x01;
            Assert.Throws<EnveloppeInvalideException>(() => EnveloppeQarib.Dechiffrer(copie, cle));
        }
    }

    [Theory]
    [InlineData("00")]                                   // aucune page
    [InlineData("05")]                                   // cinq pages annoncées
    [InlineData("01090000000401020304")]                 // type de page inconnu
    [InlineData("0101000000050102")]                     // page tronquée
    [InlineData("01010000000001")]                       // longueur nulle
    [InlineData("0101000000020102FF")]                   // octet en trop
    [InlineData("01010100000001")]                       // longueur au-delà du contenu
    public void Un_contenu_mal_forme_est_refuse(string hex) =>
        Assert.Throws<EnveloppeInvalideException>(() => EnveloppeQarib.LireContenu(Convert.FromHexString(hex)));

    [Fact]
    public void Une_enveloppe_trop_courte_ou_d_une_autre_version_est_refusee()
    {
        Assert.Throws<EnveloppeInvalideException>(() => EnveloppeQarib.LireIdentifiantCle(new byte[EnveloppeQarib.TailleMin - 1]));
        var v2 = new byte[EnveloppeQarib.TailleMin];
        v2[0] = 2;
        Assert.Throws<EnveloppeInvalideException>(() => EnveloppeQarib.LireIdentifiantCle(v2));
    }
}
