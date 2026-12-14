using MigraDoc.DocumentObjectModel;
using Pharma.Application.ProtectionDonnees;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Extrait du carnet automatisé des opérations remis à l'ANPDP (loi 18-07 art. 41 bis 3 ; script 253) : qui, quand, quoi, objet, motif,
/// destinataire, poste ; transmissions au central présentées comme des transmissions au sous-traitant. Sans les détails libres des actions
/// (minimisation). L'empreinte SHA-256 du fichier est calculée sur le fichier remis : elle est montrée à l'écran et inscrite au carnet.
/// </summary>
public sealed partial class DocumentsPdf : IDocumentsCarnet
{
    public byte[] ExtraitCarnet(ContenuExtraitCarnet contenu) => Rendre(DocumentExtraitCarnet(contenu));

    public static Document DocumentExtraitCarnet(ContenuExtraitCarnet c)
    {
        const string titre = "Extrait du carnet des opérations";
        var ph = c.Pharmacie;
        var doc = NouveauDocument(titre, ph?.Nom);
        var section = doc.LastSection;
        section.PageSetup.Orientation = Orientation.Landscape;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(1.2);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
        doc.Styles[StyleNames.Normal]!.Font.Size = 8;
        Titre(section, titre);
        var infos = section.AddParagraph();
        infos.Format.SpaceAfter = Unit.FromPoint(6);
        if (ph is not null)
        {
            if (ph.Nom is { Length: > 0 } nom) infos.AddFormattedText(nom, TextFormat.Bold);
            if (ph.Titulaire is { Length: > 0 } tit) infos.AddText($" · titulaire : {tit}");
            if (ph.Adresse is { Length: > 0 } adr) infos.AddText($" · {adr}");
            infos.AddText("\n");
        }
        infos.AddText($"Période du {c.Du.ToString("dd/MM/yyyy", Fr)} au {c.Au.ToString("dd/MM/yyyy", Fr)} · {c.Filtres} · {c.Lignes.Count} opération(s) · " +
                      $"édité le {c.EditeLeUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}" + (c.EditePar.Length > 0 ? $" par {c.EditePar}" : ""));
        var mention = section.AddParagraph("Carnet automatisé des opérations (loi n° 18-07 du 10 juin 2018, art. 41 bis 3, dans sa rédaction issue de la loi n° 25-11). " +
            "Journal des actions en ajout seul et chaîné ; les transmissions au serveur central de l’éditeur (sous-traitant) se font sous pseudonyme. " +
            "Les détails des actions ne figurent pas dans l’extrait. L’empreinte SHA-256 de ce fichier est inscrite au carnet de l’officine.");
        mention.Format.Font.Size = 7;
        mention.Format.SpaceAfter = Unit.FromPoint(6);

        var t = section.AddTable();
        t.Borders.Color = Color.FromRgb(0xE4, 0xE7, 0xEC);
        t.Borders.Width = 0.5;
        t.Format.Font.Size = 7;
        foreach (var largeur in new[] { 2.6, 2.4, 3.2, 2.2, 4.4, 3.4, 4.0, 5.0 }) t.AddColumn(Unit.FromCentimeter(largeur));
        var entete = t.AddRow();
        entete.HeadingFormat = true;
        entete.Shading.Color = Color.FromRgb(0xF9, 0xFA, 0xFB);
        entete.Format.Font.Bold = true;
        string[] titres = ["Date et heure", "Source", "Employé", "Poste", "Opération", "Objet", "Motif", "Destinataire"];
        for (var i = 0; i < titres.Length; i++) entete.Cells[i].AddParagraph(titres[i]);
        foreach (var l in c.Lignes)
        {
            var row = t.AddRow();
            row.TopPadding = row.BottomPadding = Unit.FromPoint(1.5);
            var transmission = l.Source == CarnetDesOperations.SourceTransmission;
            string[] valeurs =
            [
                l.Le.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", Fr), transmission ? "Transmission au sous-traitant" : "Journal des actions",
                l.Employe ?? (transmission ? "automatique" : "—"), l.Poste ?? "", l.Action, CarnetDesOperations.Objet(l),
                l.Motif + (l.MotifTexte is { } m ? $" ({m})" : ""), l.Destinataire
            ];
            for (var i = 0; i < valeurs.Length; i++) row.Cells[i].AddParagraph(valeurs[i]);
        }
        return doc;
    }
}
