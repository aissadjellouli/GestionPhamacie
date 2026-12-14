using MigraDoc.DocumentObjectModel;
using Pharma.Application.Patients;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Édition de toutes les données personnelles d'un patient détenues par l'officine (loi 18-07, art. 35 ; script 243) : remise gratuite à la
/// personne qui a exercé son droit d'accès. Aucun montant à payer : seules les données y figurent, section par section.
/// </summary>
public sealed partial class DocumentsPdf : IDocumentsDroitsPersonnes
{
    public byte[] EditionDonnees(ContenuEditionDonnees contenu) => Rendre(DocumentEditionDonnees(contenu));

    public static Document DocumentEditionDonnees(ContenuEditionDonnees c)
    {
        const string titre = "Données personnelles détenues par la pharmacie";
        var ph = c.Pharmacie;
        var doc = NouveauDocument(titre, ph?.Nom);
        var section = doc.LastSection;
        if (ph is not null)
        {
            var entete = section.AddParagraph();
            entete.Format.SpaceAfter = Unit.FromPoint(10);
            if (ph.Nom is { Length: > 0 } nom) entete.AddFormattedText(nom + "\n", TextFormat.Bold);
            if (ph.Titulaire is { Length: > 0 } tit) entete.AddText($"Titulaire : {tit}\n");
            if (ph.Adresse is { Length: > 0 } adr) entete.AddText(adr + "\n");
            if (ph.Telephone is { Length: > 0 } tel) entete.AddText($"Tél. : {tel}");
        }
        Titre(section, titre);
        var infos = section.AddParagraph();
        infos.Format.SpaceAfter = Unit.FromPoint(8);
        infos.AddText("Personne concernée : ");
        infos.AddFormattedText(c.Patient, TextFormat.Bold);
        infos.AddText($"\n{c.Demande} reçue en vue d’une réponse avant le {c.Echeance.ToString("dd/MM/yyyy", Fr)} · édité le {c.Date.ToString("dd/MM/yyyy", Fr)}");
        var mention = section.AddParagraph("Document remis gratuitement (loi n° 18-07 du 10 juin 2018, article 35). Il reprend toutes les données qui vous concernent " +
            "dans le logiciel de la pharmacie. Pour faire corriger une donnée inexacte, adressez-vous au comptoir.");
        mention.Format.Font.Size = 9;
        mention.Format.SpaceAfter = Unit.FromPoint(6);

        foreach (var s in c.Sections)
        {
            SousTitre(section, s.Titre);
            if (s.Lignes.Count == 0)
            {
                var vide = section.AddParagraph("Aucune donnée.");
                vide.Format.Font.Italic = true;
                continue;
            }
            var largeur = 17.0 / s.Colonnes.Count;
            var t = section.AddTable();
            t.Borders.Color = Color.FromRgb(0xE4, 0xE7, 0xEC);
            t.Borders.Width = 0.5;
            t.Format.Font.Size = 8;
            for (var i = 0; i < s.Colonnes.Count; i++)
            {
                // Dernière colonne des ventes (produits) plus large : les autres se partagent le reste
                var l = s.Colonnes.Count >= 7 ? (i == s.Colonnes.Count - 1 ? 5.0 : 12.0 / (s.Colonnes.Count - 1)) : largeur;
                t.AddColumn(Unit.FromCentimeter(l));
            }
            var entete = t.AddRow();
            entete.HeadingFormat = true;
            entete.Shading.Color = Color.FromRgb(0xF9, 0xFA, 0xFB);
            entete.Format.Font.Bold = true;
            for (var i = 0; i < s.Colonnes.Count; i++) entete.Cells[i].AddParagraph(s.Colonnes[i]);
            foreach (var ligne in s.Lignes)
            {
                var row = t.AddRow();
                row.TopPadding = row.BottomPadding = Unit.FromPoint(2);
                for (var i = 0; i < s.Colonnes.Count; i++) row.Cells[i].AddParagraph(ligne[i]);
            }
        }
        return doc;
    }
}
