using MigraDoc.DocumentObjectModel;
using Pharma.Application.Caisse;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Bon d'instance d'ordonnance (script 229, décisions du titulaire du 2026-12-09) remis au patient : boîtes prises sans ordonnance, rien
/// payé, date limite pour apporter l'ordonnance, mention « à régulariser avec l'ordonnance ». Le prix est celui du jour de la reprise.
/// </summary>
public sealed partial class DocumentsPdf : IDocumentsInstances
{
    public byte[] BonInstance(ContenuBonInstance contenu) => Rendre(DocumentBonInstance(contenu));

    public static Document DocumentBonInstance(ContenuBonInstance c)
    {
        var i = c.Instance;
        const string titre = "Bon d'instance d'ordonnance";
        var doc = NouveauDocument(titre, c.Pharmacie.Nom);
        var section = doc.LastSection;
        Titre(section, titre);
        var infos = section.AddParagraph($"N° {i.Numero} du {i.CreeLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)} · Patient : {i.Patient}");
        infos.Format.Font.Bold = true;
        infos.Format.SpaceAfter = Unit.FromPoint(8);

        var mention = section.AddParagraph("À régulariser avec l'ordonnance au plus tard le " + i.DateLimite.ToString("dddd dd/MM/yyyy", Fr) + ".");
        mention.Format.Font.Bold = true;
        mention.Format.Font.Size = 12;
        mention.Format.SpaceAfter = Unit.FromPoint(6);
        section.AddParagraph("Rien n'a été payé : tout se règle au retour avec l'ordonnance, au prix du jour du retour (tiers payant ou paiement " +
            "par le patient selon l'ordonnance).");

        SousTitre(section, "Médicaments remis");
        var t = Tableau(section, 7.6, 2.8, 2.4, 1.8, 2.4);
        t.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        Entete(t, "Médicament", "N° de lot", "Péremption", "Boîtes", "Remis le");
        foreach (var l in i.Lignes)
        {
            var r = t.AddRow();
            r.TopPadding = r.BottomPadding = Unit.FromPoint(3);
            r.Cells[0].AddParagraph(l.Produit);
            r.Cells[1].AddParagraph(l.NumeroLot);
            r.Cells[2].AddParagraph(l.Peremption.ToString("MM/yyyy", Fr));
            r.Cells[3].AddParagraph(l.Quantite.ToString("N0", Fr));
            r.Cells[4].AddParagraph(l.PriseLe.ToLocalTime().ToString("dd/MM/yyyy", Fr));
        }
        var total = t.AddRow();
        total.Format.Font.Bold = true;
        total.TopPadding = total.BottomPadding = Unit.FromPoint(3);
        total.Cells[0].MergeRight = 2;
        total.Cells[0].AddParagraph("Total");
        total.Cells[3].AddParagraph(i.Boites.ToString("N0", Fr));

        var par = section.AddParagraph($"Remis par {i.Employe}.");
        par.Format.SpaceBefore = Unit.FromPoint(6);
        if (!string.IsNullOrWhiteSpace(i.Commentaire)) section.AddParagraph($"Commentaire : {i.Commentaire}");

        var note = section.AddParagraph("Présentez ce bon avec l'ordonnance. Après la date limite, le pharmacien titulaire peut prolonger le délai, " +
            "facturer les boîtes sans ordonnance au prix plein ou demander leur retour.");
        note.Format.SpaceBefore = Unit.FromPoint(10);
        note.Format.Font.Size = 8;
        note.Format.Font.Color = Color.FromRgb(0x47, 0x54, 0x67);
        return doc;
    }
}
