using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Pharma.Application.Reprise;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Rapport de reprise des données en PDF. Données personnelles : seulement des comptes, des nombres, des numéros de ligne et des
/// identifiants techniques ; les lignes rejetées montrent le n° de ligne du fichier et la raison, jamais une valeur de la ligne.
/// </summary>
public sealed partial class DocumentsPdf : IDocumentsRapportReprise
{
    public byte[] Rapport(RapportReprise r, string? pharmacie)
    {
        var titre = $"Rapport de reprise n° {r.SessionId}";
        var doc = NouveauDocument(titre, pharmacie);
        var section = doc.LastSection;
        Titre(section, titre);

        static string Quand(DateTime d) => d.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr);
        var id = Tableau(section, 5, 12);
        id.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        Ligne(id, "Ancien logiciel (nom, version)", r.Logiciel);
        Ligne(id, "Issue", RapportsReprise.LibelleIssue(r.Issue) + (r.Issue == "charge" ? "" : " : rien n’a été chargé dans la base"));
        Ligne(id, "Reprise lancée", Quand(r.Debut) + (r.LancePar is { } lp ? $" par {lp}" : ""));
        Ligne(id, r.Issue == "charge" ? "Chargement" : "Abandon", Quand(r.TermineLe) + (r.TerminePar is { } tp ? $" par {tp}" : ""));
        Ligne(id, "Rapport établi le", Quand(r.CreeLe));

        SousTitre(section, "Fichiers lus");
        if (r.Contenu.Fichiers.Count == 0)
            section.AddParagraph("Aucune empreinte de fichier conservée pour cette reprise.");
        else
        {
            var f = Tableau(section, 3, 4.2, 1.9, 7.9);
            for (var i = 0; i < 4; i++) f.Columns[i].Format.Alignment = ParagraphAlignment.Left;
            Entete(f, "Catégorie", "Fichier ou table", "Taille", "Empreinte SHA-256");
            foreach (var x in r.Contenu.Fichiers)
            {
                var ligne = f.AddRow();
                ligne.TopPadding = ligne.BottomPadding = Unit.FromPoint(3);
                ligne.Cells[0].AddParagraph(RapportsReprise.Libelle(x.Categorie));
                ligne.Cells[1].AddParagraph(x.NomFichier ?? x.TableSource);
                ligne.Cells[2].AddParagraph(x.Octets is { } o ? Taille(o) : "—");
                var p = ligne.Cells[3].AddParagraph(x.Sha256 ?? "aucun fichier (base ODBC)");
                p.Format.Font.Size = 6.5;
            }
        }

        SousTitre(section, "Lignes par catégorie");
        if (r.Contenu.Categories.Count == 0)
            section.AddParagraph("Aucune ligne lue.");
        else
        {
            var c = Tableau(section, 5, 2.4, 2.4, 2.4, 2.4, 2.4);
            Entete(c, "Catégorie", "Lues", "Importées", "Rejetées", "Fusionnées", "Non chargées");
            foreach (var x in r.Contenu.Categories) Lignes(c, false, x.Libelle, Nb(x.Lues), Nb(x.Importees), Nb(x.Rejetees), Nb(x.Fusionnees), Nb(x.NonChargees));
            Lignes(c, true, "Total", Nb(r.Lues), Nb(r.Importees), Nb(r.Rejetees), Nb(r.Fusionnees), Nb(r.Contenu.Categories.Sum(x => x.NonChargees)));
            var note = section.AddParagraph("Importées : lignes créées dans la base. Fusionnées : produits rapprochés d’un produit du catalogue, lignes de stock regroupées dans " +
                                            "un même lot, clients en doublon de n° d’assuré. Rejetées : refusées à la lecture. Non chargées : lues mais sans effet " +
                                            "(quantité nulle, date illisible, reprise abandonnée).");
            note.Format.SpaceBefore = Unit.FromPoint(4);
            note.Format.Font.Size = 8;
            note.Format.Font.Color = Gris;
        }

        SousTitre(section, "Totaux de contrôle : fichier source / base");
        if (r.Contenu.Totaux.Count == 0)
            section.AddParagraph("Aucun total de contrôle.");
        else
        {
            var t = Tableau(section, 7, 3.3, 3.3, 3.4);
            Entete(t, "Indicateur", "Fichier source", "Base", "Écart");
            foreach (var x in r.Contenu.Totaux)
                Lignes(t, false, x.Indicateur, x.Source.ToString("N2", Fr), x.Charge?.ToString("N2", Fr) ?? "—", x.Ecart is { } e ? (e == 0 ? "identique" : e.ToString("N2", Fr)) : "—");
        }

        SousTitre(section, "Avertissements");
        if (r.Contenu.Avertissements.Count == 0) section.AddParagraph("Aucun avertissement.");
        foreach (var a in r.Contenu.Avertissements)
        {
            var p = section.AddParagraph("•  " + a);
            p.Format.LeftIndent = Unit.FromCentimeter(0.5);
            p.Format.FirstLineIndent = Unit.FromCentimeter(-0.5);
            p.Format.SpaceAfter = Unit.FromPoint(3);
        }

        SousTitre(section, $"Lignes rejetées ({Nb(r.RejetsTotal)})");
        if (r.RejetsTotal == 0) section.AddParagraph("Aucune ligne rejetée.");
        else
        {
            var j = Tableau(section, 5, 2.5, 9.5);
            j.Columns[2].Format.Alignment = ParagraphAlignment.Left;
            Entete(j, "Catégorie", "N° de ligne", "Raison");
            foreach (var x in r.Contenu.Rejets)
                Lignes(j, false, RapportsReprise.Libelle(x.Categorie), x.Ligne?.ToString(Fr) ?? "?", x.Raison);
            var suite = section.AddParagraph(r.RejetsTotal > r.Contenu.Rejets.Count
                ? $"{Nb(r.Contenu.Rejets.Count)} lignes sur {Nb(r.RejetsTotal)} sont listées ici : " + (r.AUnCsv
                    ? "la liste des lignes rejetées est dans le fichier CSV joint au rapport (écran de la reprise)."
                    : "les autres ne sont que comptées.")
                : "Le n° de ligne est celui de la ligne de données (la première sous l’en-tête est la 1).");
            suite.Format.SpaceBefore = Unit.FromPoint(4);
            suite.Format.Font.Size = 8;
            suite.Format.Font.Color = Gris;
        }

        var signature = section.AddParagraph("Signature du pharmacien titulaire : ____________________");
        signature.Format.SpaceBefore = Unit.FromCentimeter(1.5);
        signature.Format.KeepTogether = true;
        var rgpd = section.AddParagraph("Ce rapport ne contient que des comptes, des nombres, des numéros de ligne et des identifiants techniques : aucun nom de patient.");
        rgpd.Format.SpaceBefore = Unit.FromPoint(8);
        rgpd.Format.Font.Size = 8;
        rgpd.Format.Font.Color = Gris;
        return Rendre(doc);
    }

    private static string Nb(int n) => n.ToString("N0", Fr);

    private static string Taille(long octets) => octets switch
    {
        < 1024 => $"{octets} o",
        < 1024 * 1024 => $"{(octets / 1024.0).ToString("0.#", Fr)} Ko",
        _ => $"{(octets / 1024.0 / 1024).ToString("0.#", Fr)} Mo"
    };

    private static readonly Color Gris = Color.FromRgb(0x47, 0x54, 0x67);

    private static void Lignes(Table t, bool gras, params string[] cellules)
    {
        var row = t.AddRow();
        row.TopPadding = row.BottomPadding = Unit.FromPoint(3);
        row.Format.Font.Bold = gras;
        for (var i = 0; i < cellules.Length && i < row.Cells.Count; i++) row.Cells[i].AddParagraph(cellules[i]);
    }
}
