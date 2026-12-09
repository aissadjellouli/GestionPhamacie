using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Pharma.Application.Stock;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Bon d'échange entre officines (script 222, décisions du titulaire du 2026-12-09) : cédant, bénéficiaire, produits et valeur, signatures et
/// cachets des deux officines. Psychotropes : décharge précisant la nature et la quantité (décret exécutif 19-379, art. 29).
/// </summary>
public sealed partial class DocumentsPdf : IDocumentsEchanges
{
    public byte[] BonEchange(ContenuBonEchange contenu) => Rendre(DocumentBonEchange(contenu));

    public static Document DocumentBonEchange(ContenuBonEchange c)
    {
        var e = c.Echange;
        var titre = e.SousRegistre ? "Bon d'échange et décharge entre officines" : "Bon d'échange entre officines";
        var doc = NouveauDocument(titre, c.Pharmacie.Nom);
        var section = doc.LastSection;
        Titre(section, titre);
        var infos = section.AddParagraph($"N° {e.Numero} du {e.Le.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}");
        infos.Format.Font.Bold = true;
        infos.Format.SpaceAfter = Unit.FromPoint(8);

        var donne = e.Sens == RegleEchanges.Donne;
        var nous = Officine(c.Pharmacie.Nom, c.Pharmacie.Titulaire, c.Pharmacie.Adresse, null, c.Pharmacie.Telephone);
        var lui = Officine(c.Confrere.Nom, c.Confrere.Pharmacien, Adresse(c.Confrere), WilayaTexte(c.Confrere), c.Confrere.Telephone);
        var parties = Tableau(section, 8.5, 8.5);
        parties.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        Entete(parties, "Officine qui cède", "Officine qui reçoit");
        var row = parties.AddRow();
        row.TopPadding = row.BottomPadding = Unit.FromPoint(4);
        row.Cells[0].AddParagraph(donne ? nous : lui);
        row.Cells[1].AddParagraph(donne ? lui : nous);

        SousTitre(section, "Produits échangés");
        var t = Tableau(section, 5.6, 2.6, 2.2, 1.6, 2.5, 2.5);
        t.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        Entete(t, "Produit (nature)", "N° de lot", "Péremption", "Boîtes", "Prix par boîte", "Valeur");
        foreach (var l in e.Lignes)
        {
            var r = t.AddRow();
            r.TopPadding = r.BottomPadding = Unit.FromPoint(3);
            r.Cells[0].AddParagraph(l.Produit);
            r.Cells[1].AddParagraph(l.NumeroLot);
            r.Cells[2].AddParagraph(l.DatePeremption.ToString("MM/yyyy", Fr));
            r.Cells[3].AddParagraph(l.Quantite.ToString("N0", Fr));
            r.Cells[4].AddParagraph(Da(l.PrixUnitaire));
            r.Cells[5].AddParagraph(Da(l.PrixUnitaire * l.Quantite));
        }
        var total = t.AddRow();
        total.Format.Font.Bold = true;
        total.TopPadding = total.BottomPadding = Unit.FromPoint(3);
        total.Cells[0].MergeRight = 2;
        total.Cells[0].AddParagraph("Total");
        total.Cells[3].AddParagraph(e.Boites.ToString("N0", Fr));
        total.Cells[5].AddParagraph(Da(e.Valeur));

        var valeur = section.AddParagraph($"Valeur retenue : {Valorisation(e.Valorisation)}. Échange enregistré par {e.Employe}.");
        valeur.Format.SpaceBefore = Unit.FromPoint(6);
        if (!string.IsNullOrWhiteSpace(e.Commentaire)) section.AddParagraph($"Commentaire : {e.Commentaire}");

        if (e.SousRegistre)
        {
            SousTitre(section, "Décharge (psychotropes)");
            section.AddParagraph("Décharge établie selon le décret exécutif n° 19-379, art. 29 : elle précise la nature et la quantité des produits " +
                "cédés et reçus, et est notifiée à la commission de wilaya (aux deux commissions si les wilayas des officines diffèrent).");
            var notif = section.AddParagraph(e.NotifieLe is { } n
                ? $"Notifiée à la commission de wilaya le {n.ToString("dd/MM/yyyy", Fr)}."
                : "Notification à la commission de wilaya : à faire (date à noter dans l'écran Échanges entre officines).");
            notif.Format.SpaceBefore = Unit.FromPoint(4);
            notif.Format.Font.Bold = true;
        }

        var signatures = Tableau(section, 8.5, 8.5);
        signatures.Borders.Visible = false;
        signatures.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        var s = signatures.AddRow();
        s.TopPadding = Unit.FromCentimeter(1.2);
        s.Cells[0].AddParagraph("Signature et cachet de l’officine qui cède :");
        s.Cells[1].AddParagraph("Signature et cachet de l’officine qui reçoit :");
        s.Height = Unit.FromCentimeter(4);
        s.HeightRule = RowHeightRule.AtLeast;

        var note = section.AddParagraph("Bon établi en deux exemplaires, un pour chaque officine. L'échange n'est jamais modifié : une erreur se corrige par un échange en sens inverse.");
        note.Format.SpaceBefore = Unit.FromPoint(10);
        note.Format.Font.Size = 8;
        note.Format.Font.Color = Color.FromRgb(0x47, 0x54, 0x67);
        return doc;
    }

    private static string Officine(string? nom, string? pharmacien, string? adresse, string? wilaya, string? telephone) =>
        string.Join("\n", new[] { nom ?? "—", pharmacien is null ? null : $"Pharmacien : {pharmacien}", adresse, wilaya,
            telephone is null ? null : $"Tél. : {telephone}" }.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static string? Adresse(Confrere c) =>
        string.Join(", ", new[] { c.Adresse, c.Commune }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } a ? a : null;

    /// <summary>Wilaya toujours avec son nom à côté du code.</summary>
    private static string? WilayaTexte(Confrere c) =>
        c.WilayaCode is { } code ? $"Wilaya : {code}{(c.Wilaya is { } nom ? $" · {nom}" : "")}" : null;

    private static string Valorisation(string v) => v switch
    {
        "achat" => "prix d'achat",
        "public" => "prix public",
        "libre" => "montant libre",
        _ => v
    };
}
