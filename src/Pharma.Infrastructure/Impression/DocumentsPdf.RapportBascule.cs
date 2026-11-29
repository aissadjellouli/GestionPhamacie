using MigraDoc.DocumentObjectModel;
using Pharma.Application.SecondServeur;

namespace Pharma.Infrastructure.Impression;

/// <summary>Rapport de bascule du 2e serveur (décision du titulaire du 2026-11-29) en PDF imprimable : noms de postes et numéros, aucune donnée de patient.</summary>
public sealed partial class DocumentsPdf : IDocumentsRapportBascule
{
    public byte[] RapportBascule(RapportDeBascule r, string? pharmacie)
    {
        const string titre = "Rapport de bascule du 2e serveur";
        var doc = NouveauDocument(titre, pharmacie);
        var section = doc.LastSection;
        Titre(section, titre);
        var infos = section.AddParagraph($"Promotion du {RapportBasculeTexte.Heure(r.PromuLeUtc)} (heure d'Alger)");
        infos.Format.SpaceAfter = Unit.FromPoint(8);

        SousTitre(section, "Panne et promotion");
        var p = Tableau(section, 5.5, 9);
        Ligne(p, "Panne constatée", RapportBasculeTexte.Heure(r.PanneLeUtc));
        Ligne(p, "Promotion du 2e serveur", RapportBasculeTexte.Heure(r.PromuLeUtc));
        Ligne(p, "Cas déclencheur", RapportBasculeTexte.CasLibelle(r.Cas));
        Ligne(p, "Postes ayant signalé la panne", $"{r.PostesSignalants} sur {r.PostesConnus} connus, dont {r.SignalementsAuthentifies} signalement(s) authentifié(s)");

        SousTitre(section, "Dernières données reçues");
        var d = Tableau(section, 5.5, 9);
        Ligne(d, "Dernière donnée du serveur 1", RapportBasculeTexte.Heure(r.DerniereDonneeRecueUtc));
        Ligne(d, "Écart avec le serveur 1", RapportBasculeTexte.Ecart(r));
        Ligne(d, "Dernière vente reçue", r.DerniereVenteNumero is { } v ? $"{v} ({RapportBasculeTexte.Heure(r.DerniereVenteLeUtc)})" : "aucune vente connue sur ce serveur");

        SousTitre(section, "Numéros sautés");
        var s = Tableau(section, 5.5, 9);
        Entete(s, "Compteur", "Numéros sautés");
        foreach (var x in r.Sauts)
            Lignes(s, RapportBasculeTexte.CompteurLibelle(x.Compteur) + (x.Compteur is "facture" or "avoir" && x.Detail is { } a ? $" {a}" : ""),
                $"du {RapportBasculeTexte.Numero(x.Compteur, x.Detail, x.Du)} au {RapportBasculeTexte.Numero(x.Compteur, x.Detail, x.Au)}");
        if (r.Sauts.Count == 0) section.AddParagraph("Aucun saut noté (voir le journal du serveur).");

        SousTitre(section, "Ventes interrompues par la panne");
        section.AddParagraph("Les postes renvoient seuls la vente interrompue après la bascule, une seule fois (même clé d'encaissement). Le serveur ne la distingue pas des autres ventes : à vérifier à la caisse.");

        SousTitre(section, "À faire");
        foreach (var f in r.AFaire) section.AddParagraph("• " + f).Format.SpaceAfter = Unit.FromPoint(3);

        var note = section.AddParagraph("Rapport produit automatiquement à la promotion, conservé en ajout seul. Heures à l'heure d'Alger (UTC+1). Aucune donnée de patient.");
        note.Format.SpaceBefore = Unit.FromPoint(10);
        note.Format.Font.Size = 8;
        note.Format.Font.Color = Color.FromRgb(0x47, 0x54, 0x67);
        return Rendre(doc);
    }
}
