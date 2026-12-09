using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Pharma.Application.Administration;
using Pharma.Application.Stock;
using Pharma.Infrastructure.Impression;
using PdfSharp.Pdf.IO;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Bon d'échange entre officines (2026-12-09) : PDF A4 produit sans erreur ; officine qui cède et officine qui reçoit selon le sens ;
/// wilaya du confrère avec son nom ; décharge du décret exécutif 19-379, art. 29 pour les psychotropes seulement.
/// </summary>
public class BonEchangeTests
{
    private static readonly IdentitePharmacie Nous = new("Pharmacie Essai", "Dr Essai", "1 rue Essai", "000", null, null, "fr");
    private static readonly Confrere Lui = new(10, "Pharmacie du Centre", "Dr Confrère", "2 rue Confrère", "16", "Alger", null, "Bab El Oued",
        "021000000", null, false, null, true);

    private static Echange Echange(string sens, bool psychotrope, DateOnly? notifie = null) => new(7, "ECH-2026-00007",
        new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc), 10, "Pharmacie du Centre", sens, "achat", 240m, 2, psychotrope, notifie, "Employé Essai",
        "Rupture chez le confrère", [new("Doliprane 1 g", "L100", new(2027, 6, 30), 2, 120m)]);

    private static string Texte(Document doc)
    {
        var morceaux = new List<string>();
        void Lire(System.Collections.IEnumerable elements)
        {
            foreach (var e in elements)
                switch (e)
                {
                    case Paragraph p: Lire(p.Elements); break;
                    case FormattedText f: Lire(f.Elements); break;
                    case Text t: morceaux.Add(t.Content ?? ""); break;
                    case Table t:
                        for (var i = 0; i < t.Rows.Count; i++)
                            for (var j = 0; j < t.Columns.Count; j++) Lire(t.Rows[i].Cells[j].Elements);
                        break;
                }
        }
        foreach (var o in doc.Sections) if (o is Section s) Lire(s.Elements);
        return string.Join(" ", morceaux);
    }

    /// <summary>Texte de la cellule (ligne, colonne) du premier tableau : l'officine qui cède est en colonne 0.</summary>
    private static string Cellule(Document doc, int ligne, int colonne)
    {
        var t = doc.Sections[0].Elements.OfType<Table>().First();
        var morceaux = new List<string>();
        foreach (var e in t.Rows[ligne].Cells[colonne].Elements)
            if (e is Paragraph p)
                foreach (var x in p.Elements) if (x is Text tx) morceaux.Add(tx.Content ?? "");
        return string.Join(" ", morceaux);
    }

    [Fact]
    public void Pdf_genere_et_lisible()
    {
        var pdf = new DocumentsPdf().BonEchange(new ContenuBonEchange(Nous, Lui, Echange("donne", false)));
        using var lu = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        Assert.True(lu.PageCount >= 1);
    }

    [Theory]
    [InlineData("donne", "Pharmacie Essai", "Pharmacie du Centre")]
    [InlineData("recu", "Pharmacie du Centre", "Pharmacie Essai")]
    public void Cedant_et_beneficiaire_selon_le_sens(string sens, string cedant, string beneficiaire)
    {
        var doc = DocumentsPdf.DocumentBonEchange(new ContenuBonEchange(Nous, Lui, Echange(sens, false)));
        Assert.StartsWith(cedant, Cellule(doc, 1, 0));
        Assert.StartsWith(beneficiaire, Cellule(doc, 1, 1));
    }

    [Fact]
    public void Contenu_numero_produits_wilaya_avec_nom_et_signatures()
    {
        var texte = Texte(DocumentsPdf.DocumentBonEchange(new ContenuBonEchange(Nous, Lui, Echange("donne", false))));
        Assert.Contains("ECH-2026-00007", texte);
        Assert.Contains("Doliprane 1 g", texte);
        Assert.Contains("L100", texte);
        Assert.Contains("06/2027", texte);
        Assert.Contains("Wilaya : 16 · Alger", texte);
        Assert.Contains("2 rue Confrère, Bab El Oued", texte);
        Assert.Contains("prix d'achat", texte);
        Assert.Contains("Rupture chez le confrère", texte);
        Assert.Contains("Signature et cachet de l’officine qui cède", texte);
        Assert.Contains("Signature et cachet de l’officine qui reçoit", texte);
        Assert.DoesNotContain("19-379", texte);
    }

    [Fact]
    public void Psychotrope_decharge_et_notification_a_faire()
    {
        var texte = Texte(DocumentsPdf.DocumentBonEchange(new ContenuBonEchange(Nous, Lui, Echange("donne", true))));
        Assert.Contains("décharge", texte);
        Assert.Contains("19-379, art. 29", texte);
        Assert.Contains("à faire", texte);
    }

    [Fact]
    public void Psychotrope_notifie_porte_la_date()
    {
        var texte = Texte(DocumentsPdf.DocumentBonEchange(new ContenuBonEchange(Nous, Lui, Echange("recu", true, new DateOnly(2026, 12, 10)))));
        Assert.Contains("Notifiée à la commission de wilaya le 10/12/2026", texte);
    }
}
