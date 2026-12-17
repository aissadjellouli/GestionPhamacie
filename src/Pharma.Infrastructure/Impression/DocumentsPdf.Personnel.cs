using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Pharma.Application.Personnel;
using Pharma.Domain.Personnel;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Paie et avances du personnel (script 262, décisions du titulaire du 2026-12-17) : reçu d'une avance à faire signer par le membre, et
/// état mensuel des salaires et avances. Imprimés seulement sur demande du titulaire. Pas un bulletin de paie (ni cotisations, ni IRG).
/// </summary>
public sealed partial class DocumentsPdf : IDocumentsPersonnel, IDocumentsServices
{
    public byte[] RecuService(RecuServicePonctuel recu) => Rendre(DocumentRecuService(recu));

    /// <summary>Reçu d'un service ponctuel (script 263) : signé par la personne payée ; ni salaire ni avance.</summary>
    public static Document DocumentRecuService(RecuServicePonctuel r)
    {
        const string titre = "Reçu pour service rendu";
        var doc = NouveauDocument(titre, r.Pharmacie);
        var section = doc.LastSection;
        Titre(section, titre);
        var infos = section.AddParagraph($"Paiement n° SP-{r.Id:D6} du {r.Date.ToString("dd/MM/yyyy", Fr)}" + (r.Annule ? " — ANNULÉ" : ""));
        infos.Format.Font.Bold = true;
        infos.Format.SpaceAfter = Unit.FromPoint(8);

        var t = Tableau(section, 6, 11);
        t.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        LigneRecu(t, "Payé à", r.Beneficiaire);
        LigneRecu(t, "Service rendu", r.Service + (r.Precision is { } p ? $" : {p}" : ""));
        LigneRecu(t, "Montant", Da(r.Montant));
        LigneRecu(t, "En lettres", Pharma.Domain.Factures.MontantEnLettres.Dinars(r.Montant));
        LigneRecu(t, "Payé depuis", (r.Source == RegleAvancePersonnel.SourceTiroir ? "le tiroir de la caisse, bon " : "le compte ") + r.Origine);
        if (!string.IsNullOrWhiteSpace(r.Note)) LigneRecu(t, "Note", r.Note!);
        LigneRecu(t, "Enregistré par", r.Employe);

        var texte = section.AddParagraph("Je reconnais avoir reçu cette somme en paiement du service indiqué ci-dessus, rendu ponctuellement. " +
            "Ce paiement ne constitue ni un salaire ni une avance.");
        texte.Format.SpaceBefore = Unit.FromPoint(10);

        Signatures(section, "Signature de la personne payée :", "Signature et cachet du titulaire :");
        return doc;
    }

    public byte[] RecuAvance(RecuAvancePersonnel recu) => Rendre(DocumentRecuAvance(recu));

    public byte[] EtatMensuel(EtatMensuelPersonnel etat) => Rendre(DocumentEtatMensuel(etat));

    public static Document DocumentRecuAvance(RecuAvancePersonnel r)
    {
        const string titre = "Reçu d'avance sur salaire";
        var doc = NouveauDocument(titre, r.Pharmacie);
        var section = doc.LastSection;
        Titre(section, titre);
        var infos = section.AddParagraph($"Avance n° AV-{r.Id:D6} du {r.Date.ToString("dd/MM/yyyy", Fr)}" + (r.Annulee ? " — ANNULÉE" : ""));
        infos.Format.Font.Bold = true;
        infos.Format.SpaceAfter = Unit.FromPoint(8);

        var t = Tableau(section, 6, 11);
        t.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        LigneRecu(t, "Membre du personnel", r.Membre + (r.Fonction is { } f ? $" ({f})" : ""));
        LigneRecu(t, "Montant", Da(r.Montant));
        LigneRecu(t, "En lettres", Pharma.Domain.Factures.MontantEnLettres.Dinars(r.Montant));
        LigneRecu(t, "Versée depuis", (r.Source == RegleAvancePersonnel.SourceTiroir ? "le tiroir de la caisse, bon " : "le compte ") + r.Origine);
        LigneRecu(t, "Reste à retenir sur les prochains salaires", Da(r.ResteARetenir));
        if (!string.IsNullOrWhiteSpace(r.Note)) LigneRecu(t, "Note", r.Note!);
        LigneRecu(t, "Enregistrée par", r.Employe);

        var texte = section.AddParagraph("Je reconnais avoir reçu cette somme à titre d'avance sur mon salaire. Elle sera retenue sur le prochain " +
            "versement de mon salaire ; si elle le dépasse, le reste sera retenu le mois suivant.");
        texte.Format.SpaceBefore = Unit.FromPoint(10);

        Signatures(section, "Signature du membre du personnel :", "Signature et cachet du titulaire :");
        return doc;
    }

    public static Document DocumentEtatMensuel(EtatMensuelPersonnel e)
    {
        var titre = $"État des salaires et avances — {e.Mois.ToString("MMMM yyyy", Fr)}";
        var doc = NouveauDocument(titre, e.Pharmacie);
        var section = doc.LastSection;
        Titre(section, titre);

        var t = Tableau(section, 4.2, 2.6, 2.4, 2.2, 2.2, 2.2, 2.2);
        t.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        Entete(t, "Membre", "Fonction", "Salaire net", "Avances du mois", "Retenue", "Versé", "Reste à retenir");
        foreach (var l in e.Lignes)
        {
            var r = t.AddRow();
            r.TopPadding = r.BottomPadding = Unit.FromPoint(3);
            r.Cells[0].AddParagraph(l.Nom);
            r.Cells[1].AddParagraph(l.Fonction ?? "");
            r.Cells[2].AddParagraph(Da(l.Salaire));
            r.Cells[3].AddParagraph(Da(l.AvancesDuMois));
            r.Cells[4].AddParagraph(l.MoisVerse ? Da(l.Retenue) : "—");
            r.Cells[5].AddParagraph(l.MoisVerse ? Da(l.Verse) : "non versé");
            r.Cells[6].AddParagraph(Da(l.Report));
        }
        var total = t.AddRow();
        total.Format.Font.Bold = true;
        total.TopPadding = total.BottomPadding = Unit.FromPoint(3);
        total.Cells[0].MergeRight = 1;
        total.Cells[0].AddParagraph("Total");
        total.Cells[2].AddParagraph(Da(e.Lignes.Sum(l => l.Salaire)));
        total.Cells[3].AddParagraph(Da(e.Lignes.Sum(l => l.AvancesDuMois)));
        total.Cells[4].AddParagraph(Da(e.Lignes.Where(l => l.MoisVerse).Sum(l => l.Retenue)));
        total.Cells[5].AddParagraph(Da(e.Lignes.Where(l => l.MoisVerse).Sum(l => l.Verse)));
        total.Cells[6].AddParagraph(Da(e.Lignes.Sum(l => l.Report)));

        var note = section.AddParagraph("Salaire net saisi par le titulaire : ce document n'est pas un bulletin de paie (ni cotisations, ni IRG). " +
            "Salaire non versé : salaire de la fiche. Reste à retenir : avances qui seront retenues sur les prochains salaires.");
        note.Format.SpaceBefore = Unit.FromPoint(8);
        note.Format.Font.Size = 8;
        note.Format.Font.Color = Color.FromRgb(0x47, 0x54, 0x67);

        Signatures(section, "Établi par :", "Signature et cachet du titulaire :");
        return doc;
    }

    private static void LigneRecu(Table t, string libelle, string valeur)
    {
        var r = t.AddRow();
        r.TopPadding = r.BottomPadding = Unit.FromPoint(3);
        r.Cells[0].AddParagraph(libelle).Format.Font.Bold = true;
        r.Cells[1].AddParagraph(valeur);
    }

    private static void Signatures(Section section, string gauche, string droite)
    {
        var signatures = Tableau(section, 8.5, 8.5);
        signatures.Borders.Visible = false;
        signatures.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        var s = signatures.AddRow();
        s.TopPadding = Unit.FromCentimeter(1.2);
        s.Cells[0].AddParagraph(gauche);
        s.Cells[1].AddParagraph(droite);
        s.Height = Unit.FromCentimeter(3);
        s.HeightRule = RowHeightRule.AtLeast;
    }
}
