using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Pharma.Application.Psychotropes;
using Pharma.Domain.Factures;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Éditions légales des psychotropes (script 250) : registre des entrées (annexe 12) et ordonnancier (annexe 13) du décret exécutif 19-379
/// du 31/12/2019, impression quotidienne signée et édition immédiate pour l'inspection (art. 32), inventaire trimestriel (art. 35 et 36),
/// décharge d'échange en deux exemplaires et notification à la commission de wilaya (art. 29), signalement à la DSP (loi 23-05, art. 5 bis 7).
/// Une donnée absente s'imprime « à compléter » : jamais inventée. Wilaya toujours avec son nom. Pagination « page X / Y ».
/// </summary>
public sealed partial class DocumentsPdf : IDocumentsPsychotropesLegaux
{
    private const string ACompleter = IdentiteReglementaire.ACompleter;
    private static string Ou(string? valeur) => string.IsNullOrWhiteSpace(valeur) ? ACompleter : valeur;

    public byte[] Registre(EditionRegistre e) => Rendre(DocumentRegistreLegal(e));

    public static Document DocumentRegistreLegal(EditionRegistre e)
    {
        var titre = e.Nature switch
        {
            NaturesEditionLegale.Quotidienne => $"Mouvement du registre des psychotropes du {e.Du.ToString("dd/MM/yyyy", Fr)}",
            NaturesEditionLegale.Entrees => "Registre des entrées pour officines (annexe 12)",
            NaturesEditionLegale.Ordonnancier => "Ordonnancier d’officine (annexe 13)",
            _ => "Registre des psychotropes : édition pour l’autorité de contrôle et d’inspection"
        };
        var doc = NouveauDocument(titre, e.Entete.Pharmacie.Nom);
        var section = doc.LastSection;
        Paysage(section);
        doc.Styles[StyleNames.Normal]!.Font.Size = 7.5;
        Pagination(section, e.Nature == NaturesEditionLegale.Quotidienne ? $"registre du {e.Du.ToString("dd/MM/yyyy", Fr)}" : titre);
        Titre(section, titre);
        EnteteOfficine(section, e.Entete);
        var periode = e.Du == e.Au ? $"Journée du {e.Du.ToString("dd/MM/yyyy", Fr)}" : $"Du {e.Du.ToString("dd/MM/yyyy", Fr)} au {e.Au.ToString("dd/MM/yyyy", Fr)}";
        var info = section.AddParagraph(periode + $" · édité le {e.EditeLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}"
            + (string.IsNullOrEmpty(e.EditePar) ? "" : $" par {e.EditePar}")
            + (e.NomsMasques ? " · noms des malades abrégés (édition hors titulaire)" : ""));
        info.Format.SpaceAfter = Unit.FromPoint(6);

        var avecEntrees = e.Nature != NaturesEditionLegale.Ordonnancier;
        var avecSorties = e.Nature != NaturesEditionLegale.Entrees;
        if (avecEntrees)
        {
            if (e.Nature != NaturesEditionLegale.Entrees) SousTitre(section, "Registre des entrées (annexe 12)");
            var t = TableauLegal(section, [2.0, 2.4, 3.6, 6.5, 1.6, 2.4, 2.0, 2.0, 4.8],
                ["Date", "Numéro de facture", "Fournisseur", "Désignation", "Quantité", "Numéro de lot", "Date de péremption", "PPA", "Observation"]);
            foreach (var l in e.Entrees)
                LigneLegale(t, l.Date.ToLocalTime().ToString("dd/MM/yyyy", Fr), Ou(l.NumeroFacture), Ou(l.Fournisseur), l.Designation,
                    l.Quantite.ToString("N0", Fr), l.NumeroLot, l.DatePeremption.ToString("dd/MM/yyyy", Fr), l.Ppa is { } ppa ? Da(ppa) : ACompleter,
                    $"N° d’ordre {l.NumeroOrdre}" + (l.Observation is { } o ? $" · {o}" : ""));
            if (e.Entrees.Count == 0) Vide(t, "Aucune entrée sur la période.");
        }
        if (avecSorties)
        {
            if (e.Nature != NaturesEditionLegale.Ordonnancier) SousTitre(section, "Ordonnancier (annexe 13)");
            // Annexe 13 : un tableau par mois, en-tête « Mois : … Année : … »
            var mois = e.Sorties.GroupBy(s => (s.Date.ToLocalTime().Year, s.Date.ToLocalTime().Month)).OrderBy(g => g.Key).ToList();
            if (mois.Count == 0) mois = [new Groupe((e.Du.Year, e.Du.Month))];
            foreach (var g in mois)
            {
                var entete = section.AddParagraph($"Mois : {Fr.DateTimeFormat.GetMonthName(g.Key.Item2)}          Année : {g.Key.Item1}");
                entete.Format.Font.Bold = true;
                entete.Format.SpaceBefore = Unit.FromPoint(4);
                entete.Format.SpaceAfter = Unit.FromPoint(3);
                entete.Format.KeepWithNext = true;
                var t = TableauLegal(section, [1.9, 1.4, 3.6, 2.2, 2.3, 1.4, 1.9, 5.2, 4.0, 3.4],
                    ["Date", "N° d’ordre", "Spécialité", "Forme", "Conditionnement en unité de prise", "Quantité délivrée", "Date de soin",
                     "Nom, prénom, adresse et n° d’identité du malade (du porteur de l’ordonnance)", "Nom et adresse du prescripteur", "Prescription"]);
                foreach (var s in g)
                {
                    var malade = Ou(s.Malade) + (s.PorteurNom is { } porteur
                        ? $"\nPorteur : {porteur}, {Ou(s.AdresseMalade)}, pièce {Ou(s.IdentiteMalade)}"
                        : $"\nAdresse : {ACompleter} · n° d’identité : {ACompleter}");
                    LigneLegale(t, s.Date.ToLocalTime().ToString("dd/MM/yyyy", Fr), s.NumeroOrdre.ToString(Fr), s.Specialite, Ou(s.Forme), Ou(s.Conditionnement),
                        s.Quantite.ToString("N0", Fr), s.DateSoin?.ToString("dd/MM/yyyy", Fr) ?? ACompleter, malade,
                        $"{Ou(s.Prescripteur)}\n{Ou(s.AdressePrescripteur)}",
                        $"Ordonnance n° {Ou(s.NumeroOrdonnance)}" + (s.DateSoin is { } d ? $" du {d.ToString("dd/MM/yyyy", Fr)}" : ""));
                }
                if (!g.Any()) Vide(t, "Aucune délivrance sur la période.");
            }
        }
        if (e.Nature is NaturesEditionLegale.Quotidienne or NaturesEditionLegale.Inspection)
        {
            SousTitre(section, "Autres mouvements (retours, destructions, écarts d’inventaire, échanges)");
            var t = TableauLegal(section, [2.6, 1.6, 7.0, 2.6, 4.0, 1.6, 1.6, 6.3],
                ["Date", "N° d’ordre", "Produit", "Lot", "Opération", "Entrée", "Sortie", "Référence"]);
            foreach (var a in e.Autres)
                LigneLegale(t, a.Date.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr), a.NumeroOrdre.ToString(Fr), a.Produit, a.NumeroLot,
                    Pharma.Application.Stock.RegistreCsv.Libelle(a.Type), a.Entree?.ToString(Fr) ?? "", a.Sortie?.ToString(Fr) ?? "", a.Reference ?? "");
            if (e.Autres.Count == 0) Vide(t, "Aucun autre mouvement sur la période.");
        }

        var bilan = section.AddParagraph($"{e.Entrees.Count} entrée(s), {e.Sorties.Count} délivrance(s), {e.Autres.Count} autre(s) mouvement(s). "
            + "Inscriptions numérotées dans l’ordre, sans blanc, rature ni surcharge (décret 19-379, art. 32) ; une erreur se corrige par une écriture d’annulation.");
        bilan.Format.SpaceBefore = Unit.FromPoint(8);
        if (e.Nature == NaturesEditionLegale.Quotidienne)
        {
            var rappel = section.AddParagraph("Impression quotidienne du mouvement du registre (décret 19-379, art. 32) : à signer, conserver et archiver durant cinq (5) années.");
            rappel.Format.Font.Bold = true;
        }
        Signature(section, e.Entete);
        return doc;
    }

    /// <summary>Groupe vide (aucune délivrance) : un mois affiché avec « aucune délivrance ».</summary>
    private sealed class Groupe((int, int) cle) : IGrouping<(int, int), SortieAnnexe13>
    {
        public (int, int) Key => cle;
        public IEnumerator<SortieAnnexe13> GetEnumerator() => Enumerable.Empty<SortieAnnexe13>().GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public byte[] InventaireTrimestriel(ContenuInventaireTrimestriel c) => Rendre(DocumentInventaireTrimestriel(c));

    public static Document DocumentInventaireTrimestriel(ContenuInventaireTrimestriel c)
    {
        var inv = c.Inventaire;
        var titre = $"Inventaire des psychotropes : {inv.Trimestre}{(inv.Trimestre == 1 ? "er" : "e")} trimestre {inv.Annee}";
        var doc = NouveauDocument(titre, c.Entete.Pharmacie.Nom);
        var section = doc.LastSection;
        doc.Styles[StyleNames.Normal]!.Font.Size = 8.5;
        Pagination(section, titre);
        Titre(section, titre);
        EnteteOfficine(section, c.Entete);
        section.AddParagraph($"À l’attention de la commission de wilaya ({c.Entete.Wilaya}), placée auprès de la direction de la santé et de la population. "
            + "Décret 19-379, art. 35 (rédaction du décret 21-196) : inventaire du stock physique trimestriel, en plus de l’inventaire annuel ; "
            + "art. 36 : écarts signalés et justifiés.");
        section.AddParagraph($"Période du {inv.Debut.ToString("dd/MM/yyyy", Fr)} au {inv.Fin.ToString("dd/MM/yyyy", Fr)} · {inv.Comptages} comptage(s) terminé(s) · "
            + $"édité le {c.EditeLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}{(string.IsNullOrEmpty(c.EditePar) ? "" : $" par {c.EditePar}")}")
            .Format.SpaceAfter = Unit.FromPoint(6);
        var t = TableauLegal(section, [5.0, 2.4, 2.0, 1.7, 1.7, 1.5, 3.2], ["Produit", "Lot", "Péremption", "Théorique", "Compté", "Écart", "Justification de l’écart"]);
        foreach (var l in inv.Lignes)
            LigneLegale(t, l.Produit, l.NumeroLot, l.DatePeremption.ToString("MM/yyyy", Fr), l.Theorique.ToString("N0", Fr), l.Compte.ToString("N0", Fr),
                l.Ecart == 0 ? "0" : l.Ecart.ToString("+#;-#", Fr), l.Ecart == 0 ? "" : l.Justification ?? ACompleter);
        if (inv.Lignes.Count == 0) Vide(t, "Aucun lot de psychotrope compté sur le trimestre.");
        var ecarts = inv.Lignes.Where(l => l.Ecart != 0).ToList();
        SousTitre(section, "Signalement des écarts (art. 36)");
        section.AddParagraph(ecarts.Count == 0 ? "Aucun écart constaté."
            : $"{ecarts.Count} écart(s) constaté(s), justifié(s) ci-dessus : {ecarts.Sum(l => l.Ecart).ToString("+#;-#;0", Fr)} unité(s) au total.");
        Signature(section, c.Entete);
        return doc;
    }

    public byte[] Decharge(ContenuDecharge c) => Rendre(DocumentDecharge(c));

    /// <summary>Décharge (format validé le 2026-12-13) : deux exemplaires, 1/2 officine cédante, 2/2 officine bénéficiaire.</summary>
    public static Document DocumentDecharge(ContenuDecharge c)
    {
        var d = c.Decharge;
        var titre = "Décharge d’échange de psychotropes entre officines";
        var doc = NouveauDocument(titre, c.Entete.Pharmacie.Nom);
        doc.Styles[StyleNames.Normal]!.Font.Size = 9;
        var donne = d.Sens == Pharma.Application.Stock.RegleEchanges.Donne;
        for (var ex = 1; ex <= 2; ex++)
        {
            var section = ex == 1 ? doc.LastSection : doc.AddSection();
            if (ex == 2)
            {
                section.PageSetup = doc.Sections[0].PageSetup.Clone();
                var pied = section.Footers.Primary.AddParagraph($"{c.Entete.Pharmacie.Nom} · Tracodex Officine · édité le {c.EditeLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}");
                pied.Format.Font.Size = 8;
            }
            Pagination(section, $"décharge {d.Numero}");
            Titre(section, titre);
            var exemplaire = section.AddParagraph(ex == 1 ? "Exemplaire 1/2 : officine cédante" : "Exemplaire 2/2 : officine bénéficiaire");
            exemplaire.Format.Font.Bold = true;
            section.AddParagraph("Décret exécutif n° 19-379 du 31 décembre 2019 (JO n° 1 du 5 janvier 2020), article 29 : les échanges de substances et "
                + "médicaments ayant des propriétés psychotropes entre officines se font par décharge qui précise la nature et la quantité des produits.");
            var numero = section.AddParagraph($"Décharge n° {d.Numero} · échange {d.NumeroEchange} · le {d.Le.ToLocalTime().ToString("dd/MM/yyyy", Fr)} à {d.Le.ToLocalTime().ToString("HH:mm", Fr)}");
            numero.Format.Font.Bold = true;
            numero.Format.SpaceBefore = Unit.FromPoint(4);
            numero.Format.SpaceAfter = Unit.FromPoint(6);

            var nous = OfficineLegale(c.Entete.Pharmacie.Nom, c.Entete.Identite.NumeroAgrement, c.Entete.Pharmacie.Adresse, c.Entete.Wilaya,
                c.Entete.Pharmacie.Titulaire, c.Entete.Identite.NumeroOrdre);
            var lui = OfficineLegale(d.Confrere, d.NumeroAgrement, d.Adresse,
                d.WilayaCode is null ? null : $"{d.WilayaCode} · {d.Wilaya ?? ACompleter}", d.Pharmacien, d.NumeroOrdre);
            var parties = Tableau(section, 8.5, 8.5);
            parties.Columns[1].Format.Alignment = ParagraphAlignment.Left;
            Entete(parties, "Officine qui cède", "Officine qui reçoit");
            var row = parties.AddRow();
            row.TopPadding = row.BottomPadding = Unit.FromPoint(4);
            row.Cells[0].AddParagraph(donne ? nous : lui);
            row.Cells[1].AddParagraph(donne ? lui : nous);

            SousTitre(section, "Produits");
            var t = TableauLegal(section, [3.6, 1.8, 2.6, 1.8, 1.6, 1.4, 4.2],
                ["Désignation (DCI, dosage)", "Forme", "N° d’enregistrement", "Lot", "Péremption", "Quantité", "Quantité en lettres"]);
            foreach (var l in d.Lignes)
                LigneLegale(t, $"{l.Produit}\n{Ou(l.Dci)}, {Ou(l.Dosage)}", Ou(l.Forme), Ou(l.NumeroEnregistrement), l.NumeroLot,
                    l.DatePeremption.ToString("MM/yyyy", Fr), l.Quantite.ToString("N0", Fr), MontantEnLettres.Nombre(l.Quantite));
            var total = t.AddRow();
            total.Format.Font.Bold = true;
            total.Cells[0].MergeRight = 4;
            total.Cells[0].AddParagraph("Total");
            total.Cells[5].AddParagraph(d.Total.ToString("N0", Fr));
            total.Cells[6].AddParagraph(MontantEnLettres.Nombre(d.Total));

            var motif = section.AddParagraph($"Motif : {Ou(d.Motif)}");
            motif.Format.SpaceBefore = Unit.FromPoint(6);
            section.AddParagraph($"Remis par : ______________________________          Reçu par : ______________________________");
            var signatures = Tableau(section, 8.5, 8.5);
            signatures.Borders.Visible = false;
            signatures.Columns[1].Format.Alignment = ParagraphAlignment.Left;
            var s = signatures.AddRow();
            s.TopPadding = Unit.FromCentimeter(0.6);
            s.Cells[0].AddParagraph("Cachet, griffe et signature de l’officine qui cède :");
            s.Cells[1].AddParagraph("Cachet, griffe et signature de l’officine qui reçoit :");
            s.Height = Unit.FromCentimeter(3);
            s.HeightRule = RowHeightRule.AtLeast;
            var rappel = section.AddParagraph("Rappel : chaque officine notifie l’échange à la commission de wilaya de sa wilaya, placée auprès de la direction de la santé "
                + "et de la population (art. 29 et 38) ; si les wilayas diffèrent, les deux commissions sont notifiées. Décharge reprise au registre des psychotropes "
                + $"(référence {d.Numero}).");
            rappel.Format.Font.Size = 8;
            rappel.Format.SpaceBefore = Unit.FromPoint(6);
        }
        return doc;
    }

    public byte[] Notification(ContenuNotification c) => Rendre(DocumentNotification(c));

    public static Document DocumentNotification(ContenuNotification c)
    {
        var recap = c.Annee is not null;
        var titre = recap ? $"Récapitulatif des échanges de psychotropes : {Fr.DateTimeFormat.GetMonthName(c.Mois!.Value)} {c.Annee}"
                          : "Notification d’un échange de psychotropes entre officines";
        var doc = NouveauDocument(titre, c.Entete.Pharmacie.Nom);
        var section = doc.LastSection;
        doc.Styles[StyleNames.Normal]!.Font.Size = 9;
        Pagination(section, recap ? titre : $"notification {c.Decharges[0].Numero}");
        Titre(section, titre);
        var a = section.AddParagraph($"À Monsieur le président de la commission de wilaya ({c.Entete.Wilaya}), "
            + "placée auprès de la direction de la santé et de la population.");
        a.Format.Font.Bold = true;
        a.Format.SpaceAfter = Unit.FromPoint(6);
        EnteteOfficine(section, c.Entete);
        section.AddParagraph("Objet : notification des quantités échangées (décret exécutif n° 19-379 du 31 décembre 2019, articles 29 et 38).")
            .Format.SpaceAfter = Unit.FromPoint(6);
        foreach (var d in c.Decharges)
        {
            SousTitre(section, $"Décharge {d.Numero} · échange {d.NumeroEchange} du {d.Le.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}");
            var sens = d.Sens == Pharma.Application.Stock.RegleEchanges.Donne ? "Cédé à" : "Reçu de";
            section.AddParagraph($"{sens} : {d.Confrere} · agrément {Ou(d.NumeroAgrement)} · wilaya {(d.WilayaCode is null ? ACompleter : $"{d.WilayaCode} · {d.Wilaya ?? ACompleter}")}"
                + $" · pharmacien {Ou(d.Pharmacien)}, n° d’Ordre {Ou(d.NumeroOrdre)}");
            var t = TableauLegal(section, [4.4, 2.0, 2.8, 2.2, 1.6, 1.6, 2.4],
                ["Désignation (DCI, dosage)", "Forme", "N° d’enregistrement", "Lot", "Péremption", "Quantité", "En lettres"]);
            foreach (var l in d.Lignes)
                LigneLegale(t, $"{l.Produit} ({Ou(l.Dci)}, {Ou(l.Dosage)})", Ou(l.Forme), Ou(l.NumeroEnregistrement), l.NumeroLot,
                    l.DatePeremption.ToString("MM/yyyy", Fr), l.Quantite.ToString("N0", Fr), MontantEnLettres.Nombre(l.Quantite));
        }
        var depot = section.AddParagraph("Notification déposée à la direction de la santé et de la population le : ____ / ____ / ________ "
            + "(date à noter dans Tracodex, écran Échanges entre officines).");
        depot.Format.SpaceBefore = Unit.FromPoint(8);
        Signature(section, c.Entete);
        return doc;
    }

    public byte[] SignalementDsp(ContenuSignalementDsp c) => Rendre(DocumentSignalementDsp(c));

    public static Document DocumentSignalementDsp(ContenuSignalementDsp c)
    {
        var s = c.Signalement;
        var titre = "Signalement d’une ordonnance non conforme";
        var doc = NouveauDocument(titre, c.Entete.Pharmacie.Nom);
        var section = doc.LastSection;
        Pagination(section, $"signalement n° {s.Id}");
        Titre(section, titre);
        var a = section.AddParagraph($"À la direction de la santé et de la population de la wilaya ({c.Entete.Wilaya}).");
        a.Format.Font.Bold = true;
        a.Format.SpaceAfter = Unit.FromPoint(6);
        EnteteOfficine(section, c.Entete);
        section.AddParagraph("Loi n° 04-18 du 25 décembre 2004 relative à la prévention et à la répression de l’usage et du trafic illicites de "
            + "stupéfiants et de substances psychotropes, modifiée et complétée par la loi n° 23-05 du 7 mai 2023, art. 5 bis 7 : « Le pharmacien est "
            + "tenu d’informer immédiatement les services de santé territorialement compétents, de toute ordonnance qui ne satisfait pas aux "
            + "prescriptions fixées par la réglementation en vigueur. »")
            .Format.SpaceAfter = Unit.FromPoint(6);
        var t = Tableau(section, 5, 12);
        t.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        Ligne(t, "N° du signalement", s.Id.ToString(Fr));
        Ligne(t, "Constaté le", s.ConstateLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr) + $" par {s.Employe}");
        Ligne(t, "Motif", SignalementsDsp.Motifs.GetValueOrDefault(s.Motif, s.Motif));
        Ligne(t, "Description", s.Description);
        Ligne(t, "Ordonnance", $"n° {Ou(s.NumeroOrdonnance)} du {s.DatePrescription?.ToString("dd/MM/yyyy", Fr) ?? ACompleter}");
        Ligne(t, "Prescripteur", Ou(s.Prescripteur));
        Ligne(t, "Patient", Ou(s.Patient));
        Ligne(t, "Transmission", s.TransmisLe is { } le ? $"{le.ToString("dd/MM/yyyy", Fr)} ({SignalementsDsp.Modes.GetValueOrDefault(s.ModeTransmission ?? "", s.ModeTransmission ?? "")})" : "à noter après l’envoi");
        section.AddParagraph($"Édité le {c.EditeLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}{(string.IsNullOrEmpty(c.EditePar) ? "" : $" par {c.EditePar}")}.")
            .Format.SpaceBefore = Unit.FromPoint(6);
        Signature(section, c.Entete);
        return doc;
    }

    /// <summary>Art. 9 (décret 21-196) : bon des psychotropes séparé, placé après le bon des autres produits de la même commande.</summary>
    public byte[] BonCommandePsychotropes(BonCommandePsychotropes b)
    {
        var psy = Rendre(DocumentBonCommandePsychotropes(b));
        if (b.AutresProduits is null) return psy;
        using var sortie = new PdfSharp.Pdf.PdfDocument();
        foreach (var partie in new[] { b.AutresProduits, psy })
        {
            using var flux = new MemoryStream(partie);
            using var source = PdfSharp.Pdf.IO.PdfReader.Open(flux, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            foreach (var page in source.Pages) sortie.AddPage(page);
        }
        using var resultat = new MemoryStream();
        sortie.Save(resultat, false);
        return resultat.ToArray();
    }

    public static Document DocumentBonCommandePsychotropes(BonCommandePsychotropes b)
    {
        var titre = $"Bon de commande des psychotropes {b.Numero}";
        var doc = NouveauDocument(titre, b.Entete.Pharmacie.Nom);
        var section = doc.LastSection;
        Pagination(section, $"bon de commande des psychotropes {b.Numero}");
        Titre(section, titre);
        section.AddParagraph("Décret exécutif n° 19-379, art. 9 (rédaction du décret exécutif n° 21-196 du 11 mai 2021) : commande des substances et "
            + "médicaments ayant des propriétés psychotropes formulée séparément des autres médicaments.").Format.SpaceAfter = Unit.FromPoint(6);
        if (b.Brouillon)
        {
            var p = section.AddParagraph("BROUILLON : bon non émis");
            p.Format.Font.Bold = true;
            p.Format.Font.Color = Color.FromRgb(0x91, 0x20, 0x18);
        }
        EnteteOfficine(section, b.Entete);
        section.AddParagraph($"Fournisseur : {b.Fournisseur}{(b.TelephoneFournisseur is null ? "" : " · " + b.TelephoneFournisseur)}\n"
            + $"Commande {b.Numero} du {b.Date.ToLocalTime().ToString("dd/MM/yyyy", Fr)}").Format.SpaceAfter = Unit.FromPoint(8);
        var t = TableauLegal(section, [12.0, 2.5, 2.5], ["Produit", "Quantité", "En lettres"]);
        foreach (var (produit, quantite) in b.Lignes) LigneLegale(t, produit, quantite.ToString("N0", Fr), MontantEnLettres.Nombre(quantite));
        var note = section.AddParagraph("Bon pro forma transmissible par voie électronique ; le bon original papier, signé, est remis au fournisseur à la "
            + "livraison ou à l’enlèvement (art. 9).");
        note.Format.SpaceBefore = Unit.FromPoint(8);
        note.Format.Font.Size = 8;
        Signature(section, b.Entete);
        return doc;
    }

    // ---- Mise en page commune des éditions légales -------------------------------------------------------------------------------

    private static void Paysage(Section section)
    {
        section.PageSetup.Orientation = Orientation.Landscape;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(1.2);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
    }

    /// <summary>Référence et pagination « page X / Y » en pied de page.</summary>
    private static void Pagination(Section section, string reference)
    {
        var p = section.Footers.Primary.AddParagraph($"Réf. Tracodex : {reference} · page ");
        p.AddPageField();
        p.AddText(" / ");
        p.AddNumPagesField();
        p.Format.Font.Size = 8;
        p.Format.Alignment = ParagraphAlignment.Right;
    }

    private static void EnteteOfficine(Section section, EnteteLegal e)
    {
        var t = Tableau(section, 8.5, 8.5);
        t.Borders.Visible = false;
        t.Columns[1].Format.Alignment = ParagraphAlignment.Left;
        var r = t.AddRow();
        r.Cells[0].AddParagraph($"Officine : {Ou(e.Pharmacie.Nom)}\nAdresse : {Ou(e.Pharmacie.Adresse)}\nWilaya : {e.Wilaya}");
        r.Cells[1].AddParagraph($"Pharmacien : {Ou(e.Pharmacie.Titulaire)}\nN° d’agrément de l’officine : {e.Identite.Agrement}\n"
            + $"N° d’inscription à l’Ordre : {e.Identite.Ordre}");
        r.BottomPadding = Unit.FromPoint(6);
    }

    private static string OfficineLegale(string? nom, string? agrement, string? adresse, string? wilaya, string? pharmacien, string? ordre) =>
        $"{Ou(nom)}\nN° d’agrément : {Ou(agrement)}\nAdresse : {Ou(adresse)}\nWilaya : {Ou(wilaya)}\nPharmacien : {Ou(pharmacien)}\n"
        + $"N° d’inscription à l’Ordre : {Ou(ordre)}";

    private static Table TableauLegal(Section s, double[] largeursCm, string[] titres)
    {
        var t = s.AddTable();
        t.Borders.Color = Color.FromRgb(0xC4, 0xC9, 0xD2);
        t.Borders.Width = 0.5;
        foreach (var l in largeursCm) t.AddColumn(Unit.FromCentimeter(l));
        var entete = t.AddRow();
        entete.HeadingFormat = true;
        entete.Shading.Color = Color.FromRgb(0xF2, 0xF4, 0xF7);
        entete.Format.Font.Bold = true;
        for (var i = 0; i < titres.Length; i++) entete.Cells[i].AddParagraph(titres[i]);
        return t;
    }

    private static void LigneLegale(Table t, params string[] cellules)
    {
        var row = t.AddRow();
        row.TopPadding = row.BottomPadding = Unit.FromPoint(2);
        for (var i = 0; i < cellules.Length; i++) row.Cells[i].AddParagraph(cellules[i]);
    }

    private static void Vide(Table t, string texte)
    {
        var row = t.AddRow();
        row.Cells[0].MergeRight = t.Columns.Count - 1;
        row.Cells[0].AddParagraph(texte);
    }

    private static void Signature(Section section, EnteteLegal e)
    {
        var p = section.AddParagraph($"Le pharmacien ({Ou(e.Pharmacie.Titulaire)}, n° d’inscription à l’Ordre {e.Identite.Ordre}) : "
            + "date, signature, griffe et cachet de l’officine : ________________________________");
        p.Format.SpaceBefore = Unit.FromCentimeter(1);
        p.Format.KeepWithNext = false;
    }
}
