using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Win32;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>Image d'ordonnance prête à afficher, lire et envoyer au serveur (JPEG ou PNG).</summary>
public sealed record ImageOrdonnance(byte[] Contenu, string TypeMime)
{
    private readonly Lazy<string> url = new(() => ApercuOrdonnance.UrlDonnees(Contenu, TypeMime));

    /// <summary>
    /// Adresse d'affichage dans la page : APERÇU réduit (2026-12-02), jamais l'image entière. Une image de plusieurs Mo, encodée
    /// en base64 dans la page, part en un seul message vers le moteur web (WebView2) : le poste s'est fermé deux fois dans
    /// EmbeddedBrowserWebView.dll en important une ordonnance « depuis un fichier ». L'image entière (Contenu) reste celle lue
    /// par l'OCR et envoyée au serveur. Calculé une seule fois.
    /// </summary>
    public string UrlDonnees => url.Value;
}

/// <summary>Aperçu d'affichage d'une ordonnance : 1 600 pixels au plus sur le grand côté, JPEG, orientation de la photo appliquée.</summary>
public static class ApercuOrdonnance
{
    public const int CoteMax = 1600;
    /// <summary>En dessous de cette taille et de ces dimensions, l'image est affichée telle quelle.</summary>
    public const int OctetsSansReduction = 600_000;

    public static string UrlDonnees(byte[] contenu, string typeMime)
    {
        var (octets, mime) = Reduire(contenu, typeMime);
        return $"data:{mime};base64,{Convert.ToBase64String(octets)}";
    }

    public static (byte[] Octets, string TypeMime) Reduire(byte[] contenu, string typeMime)
    {
        try
        {
            using var flux = new MemoryStream(contenu, writable: false);
            var image = System.Windows.Media.Imaging.BitmapFrame.Create(flux, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var grandCote = Math.Max(image.PixelWidth, image.PixelHeight);
            var rotation = RotationExif(image.Metadata as System.Windows.Media.Imaging.BitmapMetadata);
            if (grandCote <= CoteMax && contenu.Length <= OctetsSansReduction && rotation == 0) return (contenu, typeMime);

            var echelle = Math.Min(1.0, (double)CoteMax / grandCote);
            var transformation = new System.Windows.Media.TransformGroup();
            transformation.Children.Add(new System.Windows.Media.ScaleTransform(echelle, echelle));
            if (rotation != 0) transformation.Children.Add(new System.Windows.Media.RotateTransform(rotation));
            var reduite = new System.Windows.Media.Imaging.TransformedBitmap(image, transformation);
            var encodeur = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 85 };
            encodeur.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(reduite));
            using var sortie = new MemoryStream();
            encodeur.Save(sortie);
            return (sortie.ToArray(), "image/jpeg");
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException or COMException)
        {
            // Format illisible par WPF : affichage de l'image telle quelle (comportement d'avant)
            return (contenu, typeMime);
        }
    }

    /// <summary>Orientation EXIF d'une photo de téléphone (1 normale, 3 = 180°, 6 = 90°, 8 = 270°) ; miroirs ignorés.</summary>
    private static double RotationExif(System.Windows.Media.Imaging.BitmapMetadata? meta)
    {
        try
        {
            return (meta?.GetQuery("System.Photo.Orientation") is ushort o ? o : (ushort)1) switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException) { return 0; }
    }
}

/// <summary>
/// Capture de l'ordonnance (scanner WIA, fichier image ou PDF, caméra) et lecture du texte par l'OCR de Windows,
/// sur le poste et sans internet. L'OCR lit l'imprimé ; le manuscrit reste à saisir en regardant l'image.
/// </summary>
public static class LectureOrdonnance
{
    private const string FormatJpegWia = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";

    /// <summary>
    /// Raison pour laquelle le bouton « Scanner » est grisé (2026-12-16) : composant WIA absent, ou aucun scanner vu par Windows (liste des
    /// appareils WIA, sans ouvrir de fenêtre) ; null si un scanner est présent, ou si la liste n'a pas pu être lue (le bouton reste actif
    /// et l'erreur est dite au clic, comme avant).
    /// </summary>
    public static Task<string?> ScannerAbsentAsync() => Task.Run<string?>(() =>
    {
        try
        {
            var type = Type.GetTypeFromProgID("WIA.DeviceManager");
            if (type is null) return "Numérisation Windows (WIA) absente de ce poste.";
            dynamic gestionnaire = Activator.CreateInstance(type)!;
            foreach (dynamic info in gestionnaire.DeviceInfos)
                if ((int)info.Type == TypeScannerWia) return null;
            return MessageAucunScanner;
        }
        catch (Exception)
        {
            // Toute erreur (accès refusé au service WIA, composant abîmé…) : bouton laissé actif, l'erreur est dite au clic (revue du 2026-12-16)
            return null;
        }
    });

    private const int TypeScannerWia = 1;
    private const string MessageAucunScanner = "Aucun scanner détecté : vérifiez qu’il est branché et allumé.";

    /// <summary>Numérise avec le scanner de documents (fenêtre WIA de Windows). Null si l'employé annule.</summary>
    public static async Task<ImageOrdonnance?> ScannerAsync()
    {
        var type = Type.GetTypeFromProgID("WIA.CommonDialog")
                   ?? throw new InvalidOperationException("Composant de numérisation Windows (WIA) absent de ce poste.");
        dynamic dialogue = Activator.CreateInstance(type)!;
        dynamic? image;
        try
        {
            // Scanner, couleur, qualité maximale, JPEG, sans choisir l'appareil s'il n'y en a qu'un, réglages WIA affichés
            // Fenêtre WIA modale ouverte hors de l'événement du moteur web (Dialogues.ModaleAsync, 2026-12-02)
            image = await Dialogues.ModaleAsync<dynamic?>(() => dialogue.ShowAcquireImage(1, 1, 131072, FormatJpegWia, false, true, false));
        }
        catch (COMException e) when ((uint)e.HResult == 0x80210015)
        {
            throw new InvalidOperationException(MessageAucunScanner);
        }
        if (image is null) return null;
        byte[] octets = (byte[])image.FileData.BinaryData;
        return await NormaliserAsync(octets);
    }

    /// <summary>Choix d'un fichier image ou PDF (première page). Null si l'employé annule.</summary>
    public static async Task<ImageOrdonnance?> ChoisirFichierAsync()
    {
        var dialogue = new OpenFileDialog
        {
            Title = "Ordonnance à importer",
            Filter = "Ordonnances (images, PDF)|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.pdf|Tous les fichiers|*.*"
        };
        if (await Dialogues.ModaleAsync(() => dialogue.ShowDialog()) != true) return null;
        return Path.GetExtension(dialogue.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? await PremierePagePdfAsync(dialogue.FileName)
            : await NormaliserAsync(await File.ReadAllBytesAsync(dialogue.FileName));
    }

    /// <summary>Photo prise par la caméra (JPEG encodé en base64 par la page).</summary>
    public static ImageOrdonnance DepuisCamera(string base64Jpeg) => new(Convert.FromBase64String(base64Jpeg), "image/jpeg");

    /// <summary>En dessous de cette taille (plus grand côté, en pixels), une seconde lecture de l'image agrandie complète la première.</summary>
    private const int TaillePetiteImage = 2000;

    /// <summary>
    /// Rangées de texte reconnues, de haut en bas (2026-12-16) : les lignes d'une même hauteur sont rassemblées de gauche à droite
    /// (« EXFORGE 5MG/80MG QSP 3 mois » : l'OCR rend la colonne de droite après celle de gauche, voir <see cref="RangeesOcr"/>). Photo
    /// petite (téléphone, messagerie) : seconde lecture de l'image agrandie deux fois, qui lit mieux les posologies ; ses lignes ne
    /// font que compléter la première lecture, qui lit mieux les noms.
    /// </summary>
    public static async Task<IReadOnlyList<string>> LireTexteAsync(byte[] image)
    {
        var moteur = OcrEngine.TryCreateFromLanguage(new Language("fr-FR"))
                     ?? OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? throw new InvalidOperationException("Aucune langue de reconnaissance de texte installée dans Windows.");

        using var flux = new InMemoryRandomAccessStream();
        await flux.WriteAsync(image.AsBuffer());
        flux.Seek(0);
        var decodeur = await BitmapDecoder.CreateAsync(flux);

        // L'OCR refuse les images trop grandes : réduction proportionnelle si besoin
        double max = OcrEngine.MaxImageDimension;
        double cote = Math.Max(decodeur.OrientedPixelWidth, decodeur.OrientedPixelHeight);
        var echelle = Math.Min(1.0, max / cote);
        var lignes = await LireAsync(moteur, decodeur, echelle, echelle);
        if (cote * echelle < TaillePetiteImage && Math.Min(2 * echelle, max / cote) is var agrandie && agrandie > echelle)
            lignes = RangeesOcr.Completer(lignes, await LireAsync(moteur, decodeur, agrandie, echelle));
        return RangeesOcr.Rangees(lignes);
    }

    /// <summary>Lignes lues à l'échelle donnée, coordonnées ramenées à l'échelle de référence.</summary>
    private static async Task<IReadOnlyList<LigneOcr>> LireAsync(OcrEngine moteur, BitmapDecoder decodeur, double echelle, double reference)
    {
        var transformation = new BitmapTransform
        {
            ScaledWidth = (uint)(decodeur.PixelWidth * echelle),
            ScaledHeight = (uint)(decodeur.PixelHeight * echelle),
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        using var bitmap = await decodeur.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transformation, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var resultat = await moteur.RecognizeAsync(bitmap);
        var r = reference / echelle;
        return resultat.Lines.Where(l => l.Words.Count > 0 && !string.IsNullOrWhiteSpace(l.Text)).Select(l =>
        {
            var x = l.Words.Min(w => w.BoundingRect.X);
            var y = l.Words.Min(w => w.BoundingRect.Y);
            var droite = l.Words.Max(w => w.BoundingRect.X + w.BoundingRect.Width);
            var bas = l.Words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height);
            return new LigneOcr(l.Text, x * r, y * r, (droite - x) * r, (bas - y) * r);
        }).ToList();
    }

    /// <summary>JPEG et PNG sont gardés tels quels ; les autres formats (BMP, TIFF) sont convertis en PNG.</summary>
    private static async Task<ImageOrdonnance> NormaliserAsync(byte[] octets)
    {
        if (octets is [0xFF, 0xD8, 0xFF, ..]) return new ImageOrdonnance(octets, "image/jpeg");
        if (octets is [0x89, 0x50, 0x4E, 0x47, ..]) return new ImageOrdonnance(octets, "image/png");

        using var entree = new InMemoryRandomAccessStream();
        await entree.WriteAsync(octets.AsBuffer());
        entree.Seek(0);
        var decodeur = await BitmapDecoder.CreateAsync(entree);
        using var bitmap = await decodeur.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        using var sortie = new InMemoryRandomAccessStream();
        var encodeur = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, sortie);
        encodeur.SetSoftwareBitmap(bitmap);
        await encodeur.FlushAsync();
        return new ImageOrdonnance(await LireAsync(sortie), "image/png");
    }

    private static async Task<ImageOrdonnance> PremierePagePdfAsync(string chemin)
    {
        var fichier = await StorageFile.GetFileFromPathAsync(chemin);
        var pdf = await PdfDocument.LoadFromFileAsync(fichier);
        if (pdf.PageCount == 0) throw new InvalidOperationException("Le PDF ne contient aucune page.");
        using var page = pdf.GetPage(0);
        using var sortie = new InMemoryRandomAccessStream();
        // Environ 200 dpi pour une page A4 : bon compromis lisibilité et taille
        await page.RenderToStreamAsync(sortie, new PdfPageRenderOptions { DestinationWidth = 1700 });
        return new ImageOrdonnance(await LireAsync(sortie), "image/png");
    }

    private static async Task<byte[]> LireAsync(IRandomAccessStream flux)
    {
        var octets = new byte[flux.Size];
        using var lecteur = new DataReader(flux.GetInputStreamAt(0));
        await lecteur.LoadAsync((uint)flux.Size);
        lecteur.ReadBytes(octets);
        return octets;
    }
}
