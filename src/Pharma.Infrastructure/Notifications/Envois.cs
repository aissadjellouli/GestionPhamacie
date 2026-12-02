using System.IO.Ports;
using System.Security.Cryptography;
using System.Text;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Pharma.Application.Notifications;

namespace Pharma.Infrastructure.Notifications;

/// <summary>
/// Mot de passe SMTP chiffré pour la base : DPAPI en portée machine sous Windows (seul le PC serveur qui l'a enregistré peut le
/// relire), DataProtection ailleurs (seul un serveur qui a le même dossier de clés peut le relire) : IProtectionDonnees.
/// Après restauration de la base sur un autre PC, le mot de passe SMTP est à ressaisir.
/// </summary>
public sealed class ProtectionSecretSmtp(Securite.IProtectionDonnees protection) : IProtectionSecret
{
    private const string Usage = "PharmaOfficine.Notifications.Smtp";

    public byte[] Chiffrer(string secret) => protection.Proteger(Encoding.UTF8.GetBytes(secret), Usage);

    public string Dechiffrer(byte[] chiffre)
    {
        try
        {
            return Encoding.UTF8.GetString(protection.Deproteger(chiffre, Usage));
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Mot de passe SMTP illisible sur ce PC (base restaurée ailleurs ?) : ressaisissez-le dans l'administration.");
        }
    }
}

/// <summary>Envoi par le serveur SMTP de la pharmacie (MailKit) ; aucun service cloud.</summary>
public sealed class EnvoiEmailMailKit : IEnvoiEmail, Pharma.Application.Achats.IEnvoiEmailPieceJointe
{
    public Task EnvoyerAsync(ConnexionSmtp c, string adresse, string objet, string texte, string? html, CancellationToken ct = default) =>
        EnvoyerMessageAsync(c, adresse, objet, new BodyBuilder { TextBody = texte, HtmlBody = html }, ct);

    /// <summary>E-mail avec une pièce jointe (bon de commande PDF au grossiste).</summary>
    public Task EnvoyerAsync(ConnexionSmtp c, string adresse, string objet, string texte, string nomPieceJointe, byte[] pieceJointe,
        string typeMime, CancellationToken ct = default)
    {
        var corps = new BodyBuilder { TextBody = texte };
        corps.Attachments.Add(nomPieceJointe, pieceJointe, ContentType.Parse(typeMime));
        return EnvoyerMessageAsync(c, adresse, objet, corps, ct);
    }

    /// <summary>Expiration d'un e-mail de code (en-tête « Expires », RFC 4021 : Outlook le respecte), après l'envoi.</summary>
    public static readonly TimeSpan ExpirationCode = TimeSpan.FromHours(24);

    /// <summary>Expiration d'un e-mail d'alerte, après l'envoi.</summary>
    public static readonly TimeSpan ExpirationAlerte = TimeSpan.FromDays(60);

    /// <summary>Nom affiché de l'expéditeur : « Logiciel de l'officine — nom » ; sans nom d'officine, « Logiciel de l'officine ».</summary>
    public static string NomExpediteur(string? nomOfficine) =>
        NomPropre(nomOfficine) is { } nom ? $"Logiciel de l'officine — {nom}" : "Logiciel de l'officine";

    /// <summary>Première ligne du texte : « Envoyé par : le logiciel de l'officine nom ».</summary>
    public static string PremiereLigne(string? nomOfficine) =>
        NomPropre(nomOfficine) is { } nom ? $"Envoyé par : le logiciel de l'officine {nom}" : "Envoyé par : le logiciel de l'officine";

    private static string? NomPropre(string? nom)
    {
        var propre = nom is null ? "" : new string(nom.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray()).Trim();
        return propre.Length == 0 ? null : propre;
    }

    /// <summary>
    /// Message tel qu'il part (expéditeur nommé, première ligne du texte, expiration selon la nature), construit sans envoi réel.
    /// L'adresse de l'expéditeur reste celle du compte SMTP réglé ; seul le nom affiché change.
    /// </summary>
    public static MimeMessage Construire(ConnexionSmtp c, string adresse, string objet, BodyBuilder corps, DateTimeOffset maintenant)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(NomExpediteur(c.NomOfficine), c.Expediteur));
        message.To.Add(MailboxAddress.Parse(adresse));
        message.Subject = objet;
        var ligne = PremiereLigne(c.NomOfficine);
        corps.TextBody = ligne + "\r\n\r\n" + corps.TextBody;
        if (corps.HtmlBody is { Length: > 0 } html) corps.HtmlBody = AvecPremiereLigne(html, ligne);
        message.Body = corps.ToMessageBody();
        TimeSpan? duree = c.Nature switch { NatureCourriel.Code => ExpirationCode, NatureCourriel.Alerte => ExpirationAlerte, _ => null };
        if (duree is { } d) message.Headers.Add(HeaderId.Expires, MimeKit.Utils.DateUtils.FormatDate(maintenant + d));
        return message;
    }

    /// <summary>Paragraphe « Envoyé par » juste après l'ouverture de &lt;body&gt; (sinon au début du HTML).</summary>
    private static string AvecPremiereLigne(string html, string ligne)
    {
        var paragraphe = $"<p>{System.Net.WebUtility.HtmlEncode(ligne)}</p>";
        var debut = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        var fin = debut < 0 ? -1 : html.IndexOf('>', debut);
        return fin < 0 ? paragraphe + html : html.Insert(fin + 1, paragraphe);
    }

    private static async Task EnvoyerMessageAsync(ConnexionSmtp c, string adresse, string objet, BodyBuilder corps, CancellationToken ct)
    {
        var message = Construire(c, adresse, objet, corps, DateTimeOffset.UtcNow);

        using var client = new SmtpClient { Timeout = 30_000 };
        // Port 465 : TLS direct ; sinon STARTTLS exigé si TLS demandé
        var securite = !c.Tls ? SecureSocketOptions.None : c.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(c.Serveur, c.Port, securite, ct);
        if (!string.IsNullOrEmpty(c.Identifiant))
            await client.AuthenticateAsync(c.Identifiant, c.MotDePasse ?? "", ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}

/// <summary>
/// SMS par modem GSM (commandes AT, mode texte) sur un port série. Un seul envoi à la fois.
/// Fonctionne sans internet : seul le réseau GSM est utilisé.
/// </summary>
public sealed class EnvoiSmsModemGsm : IEnvoiSms, IPresenceModem
{
    /// <summary>Port série présent sur ce PC (liste de Windows, sans ouvrir le port) : vérifié une fois par passe de la file (2026-12-02).</summary>
    public bool PortPresent(string portSerie)
    {
        try { return SerialPort.GetPortNames().Contains(portSerie.Trim(), StringComparer.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException or IOException) { return true; }   // liste illisible : on essaie, comme avant
    }

    private static readonly SemaphoreSlim Verrou = new(1, 1);
    private const char CtrlZ = (char)26;

    public async Task EnvoyerAsync(string portSerie, string numero, string texte, CancellationToken ct = default)
    {
        await Verrou.WaitAsync(ct);
        try
        {
            using var port = new SerialPort(portSerie, 115200, Parity.None, 8, StopBits.One)
            {
                NewLine = "\r", ReadTimeout = 10_000, WriteTimeout = 10_000, Encoding = Encoding.ASCII, DtrEnable = true, RtsEnable = true
            };
            port.Open();
            await Commande(port, "AT", "OK", ct);
            await Commande(port, "AT+CMGF=1", "OK", ct);          // mode texte
            await Commande(port, "AT+CSCS=\"GSM\"", "OK", ct);    // jeu de caractères GSM (texte déjà sans accents)
            port.Write($"AT+CMGS=\"{numero}\"\r");
            await Attendre(port, ">", TimeSpan.FromSeconds(10), ct);
            port.Write(texte + CtrlZ);
            await Attendre(port, "+CMGS", TimeSpan.FromSeconds(60), ct);   // l'opérateur peut mettre du temps à répondre
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException)
        {
            throw new InvalidOperationException($"Modem GSM ({portSerie}) indisponible : {ex.Message}", ex);
        }
        finally
        {
            Verrou.Release();
        }
    }

    private static async Task Commande(SerialPort port, string commande, string attendu, CancellationToken ct)
    {
        port.DiscardInBuffer();
        port.Write(commande + "\r");
        await Attendre(port, attendu, TimeSpan.FromSeconds(5), ct);
    }

    private static async Task Attendre(SerialPort port, string attendu, TimeSpan delai, CancellationToken ct)
    {
        var lu = new StringBuilder();
        var limite = DateTime.UtcNow + delai;
        while (DateTime.UtcNow < limite)
        {
            ct.ThrowIfCancellationRequested();
            if (port.BytesToRead > 0) lu.Append(port.ReadExisting());
            var texte = lu.ToString();
            if (texte.Contains(attendu, StringComparison.Ordinal)) return;
            if (texte.Contains("ERROR", StringComparison.Ordinal))
                throw new InvalidOperationException($"le modem a répondu : {texte.Trim()}");
            await Task.Delay(100, ct);
        }
        throw new TimeoutException($"pas de réponse « {attendu} » du modem.");
    }
}
