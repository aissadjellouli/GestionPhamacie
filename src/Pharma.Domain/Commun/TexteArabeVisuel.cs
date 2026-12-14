using System.Text;

namespace Pharma.Domain.Commun;

/// <summary>
/// Mise en forme d'un texte arabe pour un générateur de PDF qui ne la fait pas (PDFsharp-MigraDoc 6.2 dessine les caractères un à un, de
/// gauche à droite, sans formes contextuelles) — ticket de caisse en arabe (lot « petits correctifs », 2026-12-13) :
/// <list type="number">
/// <item>formes des lettres : chaque lettre arabe prend sa forme isolée, initiale, médiane ou finale (Arabic Presentation Forms-B,
/// U+FE70 à U+FEFF) selon ses voisines ; lam suivi d'un alif : ligature (لا, لأ, لإ, لآ) ; voyelles brèves transparentes ;</item>
/// <item>ordre visuel, paragraphe de droite à gauche : les suites de lettres latines et de chiffres (avec les espaces et signes entre
/// eux : « 1 234,56 ») gardent leur ordre, le reste est retourné ; parenthèses et guillemets inversés.</item>
/// </list>
/// Un texte sans lettre arabe est rendu tel quel. Algorithme simplifié (pas l'algorithme bidirectionnel complet d'Unicode) : suffisant
/// pour les libellés du ticket, une ligne à la fois.
/// </summary>
public static class TexteArabeVisuel
{
    // Formes (isolée, finale, initiale, médiane) ; 0 : forme absente (lettre qui ne se lie pas à la suivante)
    private static readonly Dictionary<char, (char Iso, char Fin, char Ini, char Med)> Formes = new()
    {
        ['ء'] = ('ﺀ', '\0', '\0', '\0'),
        ['آ'] = ('ﺁ', 'ﺂ', '\0', '\0'),
        ['أ'] = ('ﺃ', 'ﺄ', '\0', '\0'),
        ['ؤ'] = ('ﺅ', 'ﺆ', '\0', '\0'),
        ['إ'] = ('ﺇ', 'ﺈ', '\0', '\0'),
        ['ئ'] = ('ﺉ', 'ﺊ', 'ﺋ', 'ﺌ'),
        ['ا'] = ('ﺍ', 'ﺎ', '\0', '\0'),
        ['ب'] = ('ﺏ', 'ﺐ', 'ﺑ', 'ﺒ'),
        ['ة'] = ('ﺓ', 'ﺔ', '\0', '\0'),
        ['ت'] = ('ﺕ', 'ﺖ', 'ﺗ', 'ﺘ'),
        ['ث'] = ('ﺙ', 'ﺚ', 'ﺛ', 'ﺜ'),
        ['ج'] = ('ﺝ', 'ﺞ', 'ﺟ', 'ﺠ'),
        ['ح'] = ('ﺡ', 'ﺢ', 'ﺣ', 'ﺤ'),
        ['خ'] = ('ﺥ', 'ﺦ', 'ﺧ', 'ﺨ'),
        ['د'] = ('ﺩ', 'ﺪ', '\0', '\0'),
        ['ذ'] = ('ﺫ', 'ﺬ', '\0', '\0'),
        ['ر'] = ('ﺭ', 'ﺮ', '\0', '\0'),
        ['ز'] = ('ﺯ', 'ﺰ', '\0', '\0'),
        ['س'] = ('ﺱ', 'ﺲ', 'ﺳ', 'ﺴ'),
        ['ش'] = ('ﺵ', 'ﺶ', 'ﺷ', 'ﺸ'),
        ['ص'] = ('ﺹ', 'ﺺ', 'ﺻ', 'ﺼ'),
        ['ض'] = ('ﺽ', 'ﺾ', 'ﺿ', 'ﻀ'),
        ['ط'] = ('ﻁ', 'ﻂ', 'ﻃ', 'ﻄ'),
        ['ظ'] = ('ﻅ', 'ﻆ', 'ﻇ', 'ﻈ'),
        ['ع'] = ('ﻉ', 'ﻊ', 'ﻋ', 'ﻌ'),
        ['غ'] = ('ﻍ', 'ﻎ', 'ﻏ', 'ﻐ'),
        ['ف'] = ('ﻑ', 'ﻒ', 'ﻓ', 'ﻔ'),
        ['ق'] = ('ﻕ', 'ﻖ', 'ﻗ', 'ﻘ'),
        ['ك'] = ('ﻙ', 'ﻚ', 'ﻛ', 'ﻜ'),
        ['ل'] = ('ﻝ', 'ﻞ', 'ﻟ', 'ﻠ'),
        ['م'] = ('ﻡ', 'ﻢ', 'ﻣ', 'ﻤ'),
        ['ن'] = ('ﻥ', 'ﻦ', 'ﻧ', 'ﻨ'),
        ['ه'] = ('ﻩ', 'ﻪ', 'ﻫ', 'ﻬ'),
        ['و'] = ('ﻭ', 'ﻮ', '\0', '\0'),
        ['ى'] = ('ﻯ', 'ﻰ', '\0', '\0'),
        ['ي'] = ('ﻱ', 'ﻲ', 'ﻳ', 'ﻴ'),
    };

    // Lam + alif : (isolée, finale)
    private static readonly Dictionary<char, (char Iso, char Fin)> LamAlif = new()
    {
        ['آ'] = ('ﻵ', 'ﻶ'),
        ['أ'] = ('ﻷ', 'ﻸ'),
        ['إ'] = ('ﻹ', 'ﻺ'),
        ['ا'] = ('ﻻ', 'ﻼ'),
    };

    private const char Tatweel = 'ـ';

    /// <summary>Lettre arabe ou forme de présentation : écriture de droite à gauche.</summary>
    public static bool EstArabe(char c) => c is >= '؀' and <= 'ۿ' or >= 'ﭐ' and <= '﷿' or >= 'ﹰ' and <= '﻿';

    public static bool ContientArabe(string? texte) => texte is not null && texte.Any(EstArabe);

    /// <summary>Texte prêt à dessiner de gauche à droite : formes des lettres, puis ordre visuel de droite à gauche. Sans arabe : inchangé.</summary>
    public static string Visuel(string? texte)
    {
        if (string.IsNullOrEmpty(texte) || !ContientArabe(texte)) return texte ?? "";
        return OrdreVisuel(Former(texte));
    }

    private static bool Transparent(char c) => c is >= 'ً' and <= 'ٟ' or 'ٰ';

    private static bool Liante(char c) => c == Tatweel || Formes.ContainsKey(c);

    /// <summary>Se lie à la lettre suivante (lettre à quatre formes, ou tatweel).</summary>
    private static bool LieSuivante(char c) => c == Tatweel || (Formes.TryGetValue(c, out var f) && f.Ini != '\0');

    /// <summary>Formes contextuelles et ligatures lam-alif, dans l'ordre logique.</summary>
    public static string Former(string texte)
    {
        var sb = new StringBuilder(texte.Length);
        for (var i = 0; i < texte.Length; i++)
        {
            var c = texte[i];
            if (!Formes.TryGetValue(c, out var f)) { sb.Append(c); continue; }
            var precedente = Voisine(texte, i, -1);
            var suivanteIndex = Indice(texte, i, +1);
            var suivante = suivanteIndex >= 0 ? texte[suivanteIndex] : '\0';
            var lieAvant = precedente != '\0' && LieSuivante(precedente);
            if (c == 'ل' && suivanteIndex >= 0 && LamAlif.TryGetValue(suivante, out var la))
            {
                sb.Append(lieAvant ? la.Fin : la.Iso);
                // voyelles brèves entre le lam et l'alif gardées, l'alif absorbé
                for (var k = i + 1; k < suivanteIndex; k++) sb.Append(texte[k]);
                i = suivanteIndex;
                continue;
            }
            var lieApres = f.Ini != '\0' && suivante != '\0' && Liante(suivante);
            sb.Append((lieAvant, lieApres) switch
            {
                (true, true) => f.Med,
                (true, false) => f.Fin != '\0' ? f.Fin : f.Iso,
                (false, true) => f.Ini,
                _ => f.Iso
            });
        }
        return sb.ToString();
    }

    private static int Indice(string t, int i, int pas)
    {
        for (var k = i + pas; k >= 0 && k < t.Length; k += pas)
            if (!Transparent(t[k])) return Liante(t[k]) ? k : -1;
        return -1;
    }

    private static char Voisine(string t, int i, int pas) => Indice(t, i, pas) is var k and >= 0 ? t[k] : '\0';

    private static bool Gauche(char c) => !EstArabe(c) && char.IsLetterOrDigit(c);

    /// <summary>Ordre visuel d'un paragraphe de droite à gauche (texte déjà formé).</summary>
    public static string OrdreVisuel(string texte)
    {
        // Sens de chaque caractère : latin et chiffres de gauche à droite ; un neutre entre deux caractères de gauche à droite le devient
        var gauche = new bool[texte.Length];
        for (var i = 0; i < texte.Length; i++) gauche[i] = Gauche(texte[i]);
        for (var i = 0; i < texte.Length; i++)
        {
            if (gauche[i] || EstArabe(texte[i])) continue;
            var j = i;
            while (j < texte.Length && !gauche[j] && !EstArabe(texte[j])) j++;
            if (i > 0 && gauche[i - 1] && j < texte.Length && gauche[j])
                for (var k = i; k < j; k++) gauche[k] = true;
            i = j - 1;
        }
        // Suites de même sens, de la dernière à la première ; une suite de droite à gauche est retournée
        var suites = new List<string>();
        for (var i = 0; i < texte.Length;)
        {
            var j = i;
            while (j < texte.Length && gauche[j] == gauche[i]) j++;
            var morceau = texte[i..j];
            suites.Add(gauche[i] ? morceau : new string(morceau.Reverse().Select(Miroir).ToArray()));
            i = j;
        }
        suites.Reverse();
        return string.Concat(suites);
    }

    private static char Miroir(char c) => c switch
    {
        '(' => ')', ')' => '(', '[' => ']', ']' => '[', '{' => '}', '}' => '{', '<' => '>', '>' => '<', '«' => '»', '»' => '«',
        _ => c
    };
}
