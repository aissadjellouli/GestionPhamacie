using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Ticket de caisse imprimé par Windows, sur l'imprimante déclarée pour le poste (variable TRACODEX_IMPRIMANTE_TICKETS,
/// nom tel qu'il apparaît dans Windows) ou, à défaut, l'imprimante par défaut. Largeur du rouleau :
/// TRACODEX_TICKET_LARGEUR_MM (80 par défaut, 58 pour les petits rouleaux).
/// </summary>
public sealed class ImprimanteTickets(ReglagesPoste reglages)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Réglage du poste (Administration, Imprimantes et étiquettes), sinon TRACODEX_IMPRIMANTE_TICKETS.</summary>
    public string? NomDeclare =>
        reglages.Actuelles.ImprimanteTickets is { Length: > 0 } r ? r.Trim()
        : NomsProduit.Variable("TRACODEX_IMPRIMANTE_TICKETS") is { Length: > 0 } n ? n.Trim() : null;

    /// <summary>Largeurs de rouleau du marché (2026-11-15), mêmes valeurs que FormatTicket côté serveur ; défaut 80 mm.</summary>
    public static readonly IReadOnlyList<int> Largeurs = [57, 58, 76, 80, 112];

    public int LargeurMm =>
        reglages.Actuelles.LargeurTicketMm is int r && Largeurs.Contains(r) ? r
        : int.TryParse(NomsProduit.Variable("TRACODEX_TICKET_LARGEUR_MM"), out var l) && Largeurs.Contains(l) ? l : 80;

    public bool Automatique => reglages.Actuelles.TicketAutomatique;

    /// <summary>Imprimantes installées dans Windows sur ce poste (nom, imprimante par défaut).</summary>
    public static IReadOnlyList<(string Nom, bool ParDefaut)> Installees()
    {
        try
        {
            using var serveur = new LocalPrintServer();
            var defaut = LocalPrintServer.GetDefaultPrintQueue()?.FullName;
            return serveur.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections])
                .Select(q => (q.FullName, q.FullName == defaut)).OrderBy(q => q.FullName).ToList();
        }
        catch (Exception e) when (e is PrintQueueException or InvalidOperationException) { return []; }
    }

    /// <summary>
    /// Barre d'état (2026-11-21) : message du dernier ticket (ou reçu) que Windows n'a pas pu imprimer sur ce poste, effacé dès qu'un
    /// ticket repart. Seul état d'imprimante que le logiciel connaît : un ticket accepté par Windows peut encore rester bloqué dans la
    /// file d'impression (imprimante éteinte), ce que le poste ne voit pas. Le ticket d'essai (réglages en cours de saisie) n'y touche pas.
    /// </summary>
    public string? DerniereErreur { get; private set; }

    /// <summary>Levé quand <see cref="DerniereErreur"/> change (la barre d'état se redessine aussitôt).</summary>
    public event Action? EtatChange;

    /// <summary>Ticket fictif pour vérifier l'imprimante et la largeur du rouleau.</summary>
    public Task<string?> ImprimerEssaiAsync(string? pharmacie) => ImprimerFileAsync(new TicketDto(
        "ESSAI", DateTime.Now, "Ticket d’essai", null, "validee", "CNAS", 80m,
        [new LigneTicketDto("Produit d’essai 500 mg cp", 2, 120m, 240m, 0m), new LigneTicketDto("Produit d’essai sirop 125 ml", 1, 350m, 350m, 0m)],
        590m, 0m, 0m, 590m, "especes", pharmacie, null, null, null), 410m);

    /// <summary>
    /// Imprimante de tickets du poste qui enregistre un fichier (Microsoft Print to PDF, XPS, OneNote…) : le ticket est alors montré à
    /// l'écran en PDF au lieu d'ouvrir « Enregistrer sous » (2026-11-15).
    /// </summary>
    public bool ImprimanteFichier
    {
        get
        {
            try
            {
                if (NomDeclare is { } nom) return EstFichier(nom);
                return LocalPrintServer.GetDefaultPrintQueue() is { } defaut && EstFichier(defaut);
            }
            catch (Exception e) when (e is PrintQueueException or InvalidOperationException) { return false; }
        }
    }

    /// <summary>Imprime le ticket ; renvoie un message d'erreur lisible, ou null si l'impression est partie (état gardé pour la barre d'état).</summary>
    public async Task<string?> ImprimerAsync(TicketDto ticket, decimal? rendu = null)
    {
        var erreur = await ImprimerFileAsync(ticket, rendu);
        if (erreur != DerniereErreur)
        {
            DerniereErreur = erreur;
            EtatChange?.Invoke();
        }
        return erreur;
    }

    private Task<string?> ImprimerFileAsync(TicketDto ticket, decimal? rendu = null) =>
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var file = TrouverFile(out var erreur);
                if (file is null) return erreur;
                var doc = Construire(ticket, rendu);
                var dialogue = new PrintDialog { PrintQueue = file };
                dialogue.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, $"Ticket {ticket.Numero}");
                return (string?)null;
            }
            catch (PrintQueueException e) { return $"Impression impossible ({e.Message}) : vérifiez que l’imprimante est allumée et branchée."; }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return $"Impression impossible : {e.Message}";
            }
        }).Task;

    /// <summary>
    /// Imprimante « fichier » de Windows (Microsoft Print to PDF, XPS, OneNote, port FILE: ou PORTPROMPT:…) : elle demande où
    /// enregistrer un fichier au lieu d'imprimer.
    /// </summary>
    public static bool EstFichier(PrintQueue file)
    {
        string port;
        try { port = file.QueuePort?.Name ?? ""; }
        catch (Exception e) when (e is PrintQueueException or InvalidOperationException) { port = ""; }
        return port is "PORTPROMPT:" or "FILE:" or "nul:" || port.StartsWith("XPS", StringComparison.OrdinalIgnoreCase)
            || file.FullName.Contains("Print to PDF", StringComparison.OrdinalIgnoreCase)
            || file.FullName.Contains("XPS Document Writer", StringComparison.OrdinalIgnoreCase)
            || file.FullName.StartsWith("OneNote", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Vrai si l'imprimante de ce nom (installée dans Windows) enregistre un fichier au lieu d'imprimer.</summary>
    public static bool EstFichier(string nom)
    {
        try
        {
            using var serveur = new LocalPrintServer();
            var file = serveur.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections])
                .FirstOrDefault(q => string.Equals(q.FullName, nom, StringComparison.OrdinalIgnoreCase) || string.Equals(q.Name, nom, StringComparison.OrdinalIgnoreCase));
            return file is not null && EstFichier(file);
        }
        catch (Exception e) when (e is PrintQueueException or InvalidOperationException) { return false; }
    }

    /// <summary>Nom de l'imprimante par défaut de Windows si c'est une imprimante « fichier » (Microsoft Print to PDF…) ; sinon null.</summary>
    public static string? DefautFichier()
    {
        try
        {
            var defaut = LocalPrintServer.GetDefaultPrintQueue();
            return defaut is not null && EstFichier(defaut) ? defaut.FullName : null;
        }
        catch (Exception e) when (e is PrintQueueException or InvalidOperationException) { return null; }
    }

    private static string MessageFichier(string nom) =>
        $"Aucune imprimante de tickets n’est choisie pour ce poste, et l’imprimante par défaut de Windows est « {nom} », qui enregistre "
        + "un fichier au lieu d’imprimer : rien n’a été imprimé. Choisissez l’imprimante de tickets dans Administration › Imprimantes et étiquettes.";

    /// <summary>
    /// Raison pour laquelle aucun ticket ne peut partir vers une imprimante (imprimante choisie absente de Windows, aucune imprimante par
    /// défaut) ; null si une imprimante est trouvée. La caisse ouvre alors le ticket en PDF à l'écran (décision du titulaire du 2026-12-16).
    /// Une imprimante installée mais éteinte ou débranchée n'est pas vue ici : Windows la garde dans sa liste.
    /// </summary>
    public string? ImprimanteIntrouvable()
    {
        try
        {
            using var file = TrouverFile(out var erreur);
            return erreur;
        }
        catch (Exception e) when (e is PrintQueueException or InvalidOperationException) { return $"Imprimantes de Windows illisibles ({e.Message})"; }
    }

    private PrintQueue? TrouverFile(out string? erreur)
    {
        erreur = null;
        using var serveur = new LocalPrintServer();
        if (NomDeclare is null)
        {
            var defaut = LocalPrintServer.GetDefaultPrintQueue();
            if (defaut is null) erreur = "Aucune imprimante par défaut dans Windows : installez l’imprimante de tickets ou déclarez-la (TRACODEX_IMPRIMANTE_TICKETS).";
            // Imprimante par défaut « fichier » (Microsoft Print to PDF…) : pas d'impression, une fenêtre « Enregistrer » bloquerait
            // le comptoir ; l'imprimante choisie exprès dans le réglage, elle, est respectée même si c'est un PDF
            else if (EstFichier(defaut)) { erreur = MessageFichier(defaut.FullName); return null; }
            return defaut;
        }
        var file = serveur.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections])
            .FirstOrDefault(q => string.Equals(q.FullName, NomDeclare, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(q.Name, NomDeclare, StringComparison.OrdinalIgnoreCase));
        if (file is null) erreur = $"Imprimante « {NomDeclare} » introuvable dans Windows (TRACODEX_IMPRIMANTE_TICKETS).";
        return file;
    }

    /// <summary>
    /// Ticket de préparation Tracodex Qarib (glissé dans le sachet) sur l'imprimante de tickets du poste, avec les mêmes règles que le ticket de caisse (imprimante déclarée
    /// ou par défaut, refus d'une imprimante « fichier » non choisie). Contenu : voir <see cref="TicketPreparationQarib"/> (aucune autre donnée de santé). Renvoie un message
    /// d'erreur lisible, ou null si l'impression est partie ; l'état de la barre d'état n'est pas touché (ce n'est pas un ticket de caisse).
    /// </summary>
    public Task<string?> ImprimerPreparationAsync(TicketPreparationQarib ticket) =>
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var file = TrouverFile(out var erreur);
                if (file is null) return erreur;
                var dialogue = new PrintDialog { PrintQueue = file };
                dialogue.PrintDocument(((IDocumentPaginatorSource)ConstruirePreparation(ticket)).DocumentPaginator, $"Qarib {ticket.Dossier}");
                return (string?)null;
            }
            catch (PrintQueueException e) { return $"Impression impossible ({e.Message}) : vérifiez que l’imprimante est allumée et branchée."; }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return $"Impression impossible : {e.Message}"; }
        }).Task;

    private FlowDocument ConstruirePreparation(TicketPreparationQarib t)
    {
        var largeur = LargeurMm * 96 / 25.4;
        var doc = new FlowDocument
        {
            PageWidth = largeur, ColumnWidth = largeur, PagePadding = new Thickness(6, 4, 6, 4),
            FontFamily = new FontFamily("Arial"), FontSize = LargeurMm < 70 ? 9 : 10.5
        };
        void P(string texte, bool gras = false, TextAlignment alignement = TextAlignment.Left, double? taille = null)
        {
            var p = new Paragraph(new Run(texte)) { Margin = new Thickness(0, 0, 0, 1), TextAlignment = alignement };
            if (gras) p.FontWeight = FontWeights.Bold;
            if (taille is { } s) p.FontSize = s;
            doc.Blocks.Add(p);
        }
        void Separateur() => doc.Blocks.Add(new Paragraph(new Run(new string('-', LargeurMm < 70 ? 32 : 44))) { Margin = new Thickness(0, 2, 0, 2), TextAlignment = TextAlignment.Center });
        P(TicketPreparationQarib.Titre, gras: true, TextAlignment.Center, doc.FontSize + 2);
        P(t.Officine, alignement: TextAlignment.Center);
        Separateur();
        P(t.Prenom is { Length: > 0 } prenom ? $"Patient : {prenom}" : "Patient", gras: true);
        P($"Dossier n° {t.Dossier}");
        P(t.CodeMasque, gras: true);
        Separateur();
        // Aucun prix ni total (décision du titulaire du 2026-12-13) : produit et quantité seulement
        foreach (var l in t.Lignes) P($"{l.Quantite} × {l.Produit}", gras: true);
        Separateur();
        P(t.Limite, gras: true);
        P(TicketPreparationQarib.MentionSansEngagement);
        return doc;
    }

    private FlowDocument Construire(TicketDto t, decimal? rendu)
    {
        var largeur = LargeurMm * 96 / 25.4;
        var doc = new FlowDocument
        {
            PageWidth = largeur, ColumnWidth = largeur, PagePadding = new Thickness(6, 4, 6, 4),
            FontFamily = new FontFamily("Arial"), FontSize = LargeurMm < 70 ? 9 : 10.5
        };
        // Langue du ticket (réglage de l'éditeur, 2026-12-13) : en arabe, libellés traduits et document de droite à gauche (WPF met en
        // forme les lettres arabes et inverse les colonnes) ; noms des produits et coordonnées inchangés. [À VÉRIFIER sur imprimante réelle]
        var langue = t.Langue;
        string L(string cle) => LibellesTicket.Texte(langue, cle);
        string Da(decimal montant) => LibellesTicket.Montant(langue, montant);
        if (LibellesTicket.EstArabe(langue)) doc.FlowDirection = FlowDirection.RightToLeft;
        Paragraph P(string texte, bool gras = false, TextAlignment alignement = TextAlignment.Left, double? taille = null)
        {
            var p = new Paragraph(new Run(texte)) { Margin = new Thickness(0, 0, 0, 1), TextAlignment = alignement };
            if (gras) p.FontWeight = FontWeights.Bold;
            if (taille is { } s) p.FontSize = s;
            doc.Blocks.Add(p);
            return p;
        }
        void Separateur() => doc.Blocks.Add(new Paragraph(new Run(new string('-', LargeurMm < 70 ? 32 : 44))) { Margin = new Thickness(0, 2, 0, 2), TextAlignment = TextAlignment.Center });
        void Montant(string libelle, decimal montant, bool gras = false)
        {
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
            table.Columns.Add(new TableColumn { Width = new GridLength(3, GridUnitType.Star) });
            table.Columns.Add(new TableColumn { Width = new GridLength(2, GridUnitType.Star) });
            var groupe = new TableRowGroup();
            var ligne = new TableRow();
            ligne.Cells.Add(new TableCell(new Paragraph(new Run(libelle)) { Margin = new Thickness(0) }));
            ligne.Cells.Add(new TableCell(new Paragraph(new Run(Da(montant))) { Margin = new Thickness(0), TextAlignment = TextAlignment.Right }));
            if (gras) ligne.FontWeight = FontWeights.Bold;
            groupe.Rows.Add(ligne);
            table.RowGroups.Add(groupe);
            doc.Blocks.Add(table);
        }

        P(t.Pharmacie ?? "Pharmacie", gras: true, TextAlignment.Center, doc.FontSize + 2);
        if (t.Adresse is { Length: > 0 } a) P(a, alignement: TextAlignment.Center);
        if (t.Telephone is { Length: > 0 } tel) P($"{L("tel")} {tel}", alignement: TextAlignment.Center);
        if (t.Nif is { Length: > 0 } nif) P($"NIF {nif}", alignement: TextAlignment.Center);
        Separateur();
        // Reçu d'un encaissement de dette (numéro RC-…) : titre propre (2026-11-15)
        P(LibellesTicket.Titre(langue, t.Numero), gras: true);
        P($"{t.Date.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)} · {t.Vendeur}{(t.Poste is null ? "" : $" · {t.Poste}")}");
        if (t.Client is { Length: > 0 } client) P($"{L("client")} : {client}");
        if (t.Statut == "annulee") P(L("annulee_maj"), gras: true, TextAlignment.Center);
        Separateur();
        foreach (var l in t.Lignes)
        {
            P(l.Designation, gras: true);   // prestation : avec son taux de TVA (script 105)
            Montant($"  {l.Quantite} × {Da(l.PrixUnitaire)}", l.Montant);
            // Remise par produit (ou don partiel sur un médicament) : pourcentage et montant sous la ligne
            if (l.Reduction > 0) Montant($"  {L(l.DonPartiel ? "don" : "remise")} {l.PctReduction:0} %", -l.Reduction);
            if (l.Posologie is { } posologie) P($"  {posologie}");   // vente avec ordonnance hors Chifa (2026-12-16)
        }
        Separateur();
        // Médicaments et autres produits (parapharmacie…), SHP compris dans les prix
        var autres = t.Lignes.Where(l => !l.Medicament).Sum(l => l.Montant);
        if (autres > 0)
        {
            Montant(L("t_medicaments"), t.Lignes.Where(l => l.Medicament).Sum(l => l.Montant));
            Montant(L("t_autres"), autres);
        }
        var shp = t.Lignes.Sum(l => l.Shp * l.Quantite);
        if (shp > 0) Montant(L("dont_shp"), shp);
        // Montant initial, remises (produits) et don partiel (médicaments), puis le net
        if (t.Remise > 0 || t.DonPartiel > 0 || t.PartOrganisme > 0) Montant(t.Remise > 0 || t.DonPartiel > 0 ? L("montant_initial") : L("total"), t.MontantBrut);
        if (t.Remise > 0) Montant(L("remises"), -t.Remise);
        if (t.DonPartiel > 0) Montant(L("don_partiel"), -t.DonPartiel);
        if (t.PartOrganisme > 0)
            Montant($"{L("part")} {t.Organisme ?? L("organisme")}{(t.TauxTiersPayant is { } taux ? $" ({taux:0.##} %)" : "")}", -t.PartOrganisme);
        if (t.EcartChifa > 0) Montant(L("ecart_chifa"), t.EcartChifa);
        // Majoration Chifa (D-3) : ajoutée à la part de l'organisme, jamais payée par le patient
        if (t.MajorationChifa > 0) P($"Majoration Chifa{(t.MajorationLibelle is { } ml ? $" ({ml})" : "")} à la charge de {t.Organisme ?? "l’organisme"} : {Da(t.MajorationChifa)}");
        // FAE de la facture Chifa (script 203) : à la charge de l'organisme, jamais du patient
        if (t.FaeChifa > 0) P($"FAE à la charge de {t.Organisme ?? "l’organisme"} : {Da(t.FaeChifa)}");
        // Vignettes à coller (lot A, 2026-12-01) : vente CNAS ou CASNOS, boîtes des lignes remboursées
        if (t.Vignettes > 0) P($"{L("vignettes")} : {t.Vignettes}");
        Montant(L("a_payer"), t.PartPatient, gras: true);
        // Droit de timbre (2026-12-13) : ligne seulement s'il est dû (réglage actif, part payée en espèces) ; jamais de ligne à 0
        if (t.DroitTimbre > 0) Montant(L("droit_timbre"), t.DroitTimbre);
        // Part payée par l'avoir du patient (script 106)
        if (t.PayeParAvoir > 0) Montant(L("paye_avoir"), t.PayeParAvoir);
        // D9 (2026-11-15) : montant payé dans chaque mode (avoir ci-dessus, puis le mode de la vente)
        if (t.Mode is { } mode && t.PayeParAvoir < t.PartPatient) Montant($"{L("reglement")} {LibellesTicket.Mode(langue, mode)}", t.PartPatient - Math.Max(t.PayeParAvoir, 0));
        if (rendu is > 0) Montant(L("rendu"), rendu.Value);
        if (t.Retours is { Count: > 0 } retours)
        {
            Separateur();
            foreach (var ret in retours) P(ret);
        }
        // Liste CHIFA (passerelle P1, 2026-12-01) : code CNAS, nom CNAS, quantité, durée, à recopier dans CHIFA-Officine ; vente CNAS ou CASNOS seulement
        if (t.ListeChifa is { Count: > 0 } listeChifa)
        {
            Separateur();
            P(LigneListeChifaDto.Titre, gras: true, TextAlignment.Center);
            foreach (var l in listeChifa)
            {
                P(l.Designation, gras: true);
                P($"  {l.QuantiteDuree}");
                if (l.TextePosologie is { } posologie) P($"  {posologie}");   // lot 2 du connecteur Chifa (script 261)
            }
        }
        Separateur();
        P(L("merci"), alignement: TextAlignment.Center);
        // Pharmacie de garde du jour (lot RSG, 2026-11-29) : lignes préparées par le serveur de l'officine à partir des gardes lues au central
        // (mémoire, jamais d'attente du central à l'impression) ; la première est le titre. Rien lu aujourd'hui : rien d'imprimé.
        if (t.Garde is { Count: > 0 } garde)
        {
            Separateur();
            for (var i = 0; i < garde.Count; i++) P(garde[i], gras: i == 0, TextAlignment.Center);
        }
        // QR de Tracodex Qarib (chantier « Diffusion »), tout en bas : présent seulement si l'option, l'interrupteur de l'éditeur et la publication de
        // l'officine sont réunis (le serveur de l'officine ne le met dans le ticket que dans ce cas) ; rien d'imprimé sinon
        if (t.Qr is { } qr) AjouterQr(doc, qr, LargeurMm, doc.FontSize);
        return doc;
    }

    /// <summary>
    /// Largeur du code QR sur le rouleau (mm) : 32 sur les rouleaux de 57 et 58 mm (zone imprimable d'environ 48 mm), 40 sur 80 mm et plus
    /// étroits que 112 mm ; chaque module fait au moins 0,7 mm pour qu'une imprimante thermique à 203 points par pouce le rende net.
    /// </summary>
    public static double LargeurQrMm(int largeurRouleauMm) => largeurRouleauMm < 70 ? 32 : largeurRouleauMm < 100 ? 40 : 46;

    /// <summary>Séparateur, code QR centré (modules noirs sur fond blanc, marge de 4 modules) puis le texte en français et en arabe (de droite à gauche).</summary>
    public static void AjouterQr(FlowDocument doc, QrTicketDto qr, int largeurRouleauMm, double taillePolice)
    {
        doc.Blocks.Add(new Paragraph(new Run(new string('-', largeurRouleauMm < 70 ? 32 : 44))) { Margin = new Thickness(0, 2, 0, 2), TextAlignment = TextAlignment.Center });
        var modules = Pharma.Shared.Qr.CodeQr.Modules(qr.Adresse);
        var n = modules.GetLength(0);
        var marge = Pharma.Shared.Qr.CodeQr.Marge;
        var total = n + 2 * marge;
        var cote = LargeurQrMm(largeurRouleauMm) * 96 / 25.4;   // unités indépendantes de l'appareil (1/96 pouce)
        var pas = cote / total;
        var groupe = new DrawingGroup();
        groupe.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, cote, cote))));
        var noir = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
                if (modules[y, x]) noir.Children.Add(new RectangleGeometry(new Rect((x + marge) * pas, (y + marge) * pas, pas, pas)));
        groupe.Children.Add(new GeometryDrawing(Brushes.Black, null, noir));
        groupe.Freeze();
        var image = new Image { Source = new DrawingImage(groupe), Width = cote, Height = cote, Stretch = Stretch.Fill, SnapsToDevicePixels = true, UseLayoutRounding = true, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetEdgeMode(image, EdgeMode.Aliased);
        doc.Blocks.Add(new BlockUIContainer(image) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 2) });
        doc.Blocks.Add(new Paragraph(new Run(qr.TexteFr)) { Margin = new Thickness(0, 0, 0, 1), TextAlignment = TextAlignment.Center, FontSize = taillePolice - 0.5 });
        doc.Blocks.Add(new Paragraph(new Run(qr.TexteAr)) { Margin = new Thickness(0, 0, 0, 1), TextAlignment = TextAlignment.Center, FlowDirection = FlowDirection.RightToLeft, FontSize = taillePolice - 0.5 });
    }

    private static string Mode(string mode) => mode switch
    {
        "especes" => "espèces",
        "carte" => "carte",
        "cheque" => "chèque",
        "credit" => "crédit (à régler)",
        "avoir" => "avoir du patient",
        _ => mode
    };

    private static string Da(decimal montant) => montant.ToString("N2", Fr) + " DA";
}
