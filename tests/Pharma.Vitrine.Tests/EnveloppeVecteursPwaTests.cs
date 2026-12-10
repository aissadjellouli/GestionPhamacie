using System.Diagnostics;
using System.Text.Json;

namespace Pharma.Vitrine.Tests;

/// <summary>
/// Tracodex Qarib, lot W2 : le chiffrement de la PWA (wwwroot/js/chiffrement.js) doit produire EXACTEMENT les octets des vecteurs communs
/// docs/qarib-vecteurs-enveloppe-v1.json (clé éphémère, sel et IV imposés), et refuser toutes les enveloppes altérées.
/// Le module est exécuté tel quel par Node.js (WebCrypto) : une copie « .mjs » est faite dans un dossier temporaire, le fichier du dépôt n'est jamais modifié.
/// Si Node.js n'est pas installé sur le poste, la partie qui l'exécute est ignorée (la structure du fichier de vecteurs reste contrôlée).
/// </summary>
public class EnveloppeVecteursPwaTests
{
    private static string FichierVecteurs()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "docs", "qarib-vecteurs-enveloppe-v1.json");
            if (File.Exists(f)) return f;
        }
        throw new FileNotFoundException("docs/qarib-vecteurs-enveloppe-v1.json introuvable depuis " + AppContext.BaseDirectory);
    }

    private const string Script = """
        import { readFileSync } from 'node:fs';
        const [, , fichierVecteurs, fichierModule] = process.argv;
        const m = await import(new URL('file:///' + fichierModule.replaceAll('\\', '/')).href);
        const v = JSON.parse(readFileSync(fichierVecteurs, 'utf8'));
        const hex = (s) => Uint8Array.from(s.match(/../g) ?? [], (x) => parseInt(x, 16));
        const versHex = (o) => Array.from(o, (x) => x.toString(16).padStart(2, '0')).join('');
        const officine = { clePublique: v.officine.publique_base64url };
        const publique = hex(v.officine.publique_hex);
        const d = hex(v.officine.privee_d_hex);
        const jwk = { kty: 'EC', crv: 'P-256', x: m.versBase64Url(publique.slice(1, 33)), y: m.versBase64Url(publique.slice(33, 65)), d: m.versBase64Url(d), ext: true };
        const privee = await crypto.subtle.importKey('jwk', jwk, m.COURBE, false, ['deriveBits']);
        let echecs = [];
        for (const c of v.cas_valides) {
          const pages = c.pages.map((p) => ({ type: p.type, octets: hex(p.octets_hex) }));
          const e = await m.chiffrerEnveloppe(pages, officine, { ephemereD: hex(c.ephemere_privee_d_hex), ephemerePublique: hex(c.ephemere_publique_hex), sel: hex(c.sel_hex), iv: hex(c.iv_hex) });
          if (versHex(e) !== c.enveloppe_hex) echecs.push('chiffrement différent : ' + c.nom);
          const ouvertes = await m.ouvrirEnveloppe(e, privee, publique);
          if (ouvertes.length !== pages.length || ouvertes.some((p, i) => p.type !== pages[i].type || versHex(p.octets) !== c.pages[i].octets_hex)) echecs.push('réouverture différente : ' + c.nom);
        }
        for (const c of v.cas_invalides) {
          let refuse = false;
          try { await m.ouvrirEnveloppe(hex(c.enveloppe_hex), privee, publique); } catch { refuse = true; }
          if (!refuse) echecs.push('enveloppe altérée acceptée : ' + c.nom);
        }
        // Sous-lot 1f : photo de l'agrément, domaine « tracodex-agrement-v1 » ; jamais ouverte comme une ordonnance (ni l'inverse)
        const c0 = v.cas_valides[0];
        const pages0 = c0.pages.map((p) => ({ type: p.type, octets: hex(p.octets_hex) }));
        const agrement = await m.chiffrerEnveloppe(pages0, officine,
          { ephemereD: hex(c0.ephemere_privee_d_hex), ephemerePublique: hex(c0.ephemere_publique_hex), sel: hex(c0.sel_hex), iv: hex(c0.iv_hex) }, m.INFO_AGREMENT);
        if (versHex(agrement) === c0.enveloppe_hex) echecs.push('agrément : même enveloppe qu\'une ordonnance');
        let ouverteCommeOrdonnance = true;
        try { await m.ouvrirEnveloppe(agrement, privee, publique); } catch { ouverteCommeOrdonnance = false; }
        if (ouverteCommeOrdonnance) echecs.push('agrément ouvert comme une ordonnance');
        const relue = await m.ouvrirEnveloppe(agrement, privee, publique, m.INFO_AGREMENT);
        if (versHex(relue[0].octets) !== c0.pages[0].octets_hex) echecs.push('agrément : réouverture différente');
        if (echecs.length > 0) { console.log(echecs.join('\n')); process.exit(1); }
        console.log(`OK ${v.cas_valides.length} valides, ${v.cas_invalides.length} invalides`);
        console.log('AGREMENT ' + versHex(agrement));
        """;

    [Fact]
    public void Le_fichier_de_vecteurs_contient_des_cas_valides_et_invalides()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FichierVecteurs()));
        Assert.True(doc.RootElement.GetProperty("cas_valides").GetArrayLength() >= 2);
        Assert.True(doc.RootElement.GetProperty("cas_invalides").GetArrayLength() >= 5);
        Assert.Equal(87, doc.RootElement.GetProperty("officine").GetProperty("publique_base64url").GetString()!.Length);
    }

    [Fact]
    public async Task Le_chiffrement_de_la_PWA_reproduit_les_vecteurs_et_refuse_les_enveloppes_alterees()
    {
        var module = Path.Combine(ApplicationWeb.Racine(), "js", "chiffrement.js");
        Assert.True(File.Exists(module));
        var dossier = Directory.CreateTempSubdirectory("qarib-vecteurs-").FullName;
        try
        {
            var copie = Path.Combine(dossier, "chiffrement.mjs");
            File.Copy(module, copie);
            var script = Path.Combine(dossier, "verifier.mjs");
            await File.WriteAllTextAsync(script, Script);

            var info = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = dossier };
            foreach (var a in new[] { script, FichierVecteurs(), copie }) info.ArgumentList.Add(a);
            Process? p;
            try { p = Process.Start(info); }
            catch (System.ComponentModel.Win32Exception) { return; }   // Node.js absent de ce poste : seule la structure du fichier est contrôlée
            using (p)
            {
                var sortie = await p!.StandardOutput.ReadToEndAsync();
                var erreur = await p.StandardError.ReadToEndAsync();
                using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await p.WaitForExitAsync(delai.Token);
                Assert.True(p.ExitCode == 0, sortie + erreur);
                Assert.StartsWith("OK ", sortie);
                // L'enveloppe d'agrément de la page se déchiffre par .NET avec la seule chaîne « tracodex-agrement-v1 » (procédé des écrans du central)
                var agrement = Convert.FromHexString(sortie.Split('\n').Single(l => l.StartsWith("AGREMENT ", StringComparison.Ordinal))[9..].Trim());
                using var doc = JsonDocument.Parse(File.ReadAllText(FichierVecteurs()));
                var officine = doc.RootElement.GetProperty("officine");
                var c0 = doc.RootElement.GetProperty("cas_valides")[0];
                var attendu = Convert.FromHexString(c0.GetProperty("pages")[0].GetProperty("octets_hex").GetString()!);
                var cle = Convert.FromHexString(officine.GetProperty("privee_d_hex").GetString()!);
                var pub = Convert.FromHexString(officine.GetProperty("publique_hex").GetString()!);
                Assert.Equal(attendu, Premiere_page(agrement, cle, pub, "tracodex-agrement-v1"));
                Assert.Throws<System.Security.Cryptography.AuthenticationTagMismatchException>(() => Premiere_page(agrement, cle, pub, "qarib-ordonnance-v1"));
            }
        }
        finally { try { Directory.Delete(dossier, true); } catch (IOException) { /* nettoyage au mieux */ } }
    }

    /// <summary>Déchiffrement .NET indépendant de l'enveloppe v1 (ECDH P-256, HKDF-SHA-256 avec « info » || cle_id, AES-256-GCM) : octets de la 1re page.</summary>
    private static byte[] Premiere_page(byte[] e, byte[] d, byte[] publique, string info)
    {
        using var cle = System.Security.Cryptography.ECDiffieHellman.Create(new System.Security.Cryptography.ECParameters
        {
            Curve = System.Security.Cryptography.ECCurve.NamedCurves.nistP256, D = d,
            Q = new System.Security.Cryptography.ECPoint { X = publique[1..33], Y = publique[33..65] },
        });
        using var eph = System.Security.Cryptography.ECDiffieHellman.Create(new System.Security.Cryptography.ECParameters
        {
            Curve = System.Security.Cryptography.ECCurve.NamedCurves.nistP256,
            Q = new System.Security.Cryptography.ECPoint { X = e[10..42], Y = e[42..74] },
        });
        var secret = cle.DeriveRawSecretAgreement(eph.PublicKey);
        var aes = System.Security.Cryptography.HKDF.DeriveKey(System.Security.Cryptography.HashAlgorithmName.SHA256, secret, 32, e[74..90],
            [.. System.Text.Encoding.ASCII.GetBytes(info), .. e[1..9]]);
        var clair = new byte[e.Length - 90 - 12 - 16];
        using (var gcm = new System.Security.Cryptography.AesGcm(aes, 16)) gcm.Decrypt(e[90..102], e[102..^16], e[^16..], clair, e[..90]);
        var longueur = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(clair.AsSpan(2, 4));
        return clair[6..(6 + longueur)];
    }
}
