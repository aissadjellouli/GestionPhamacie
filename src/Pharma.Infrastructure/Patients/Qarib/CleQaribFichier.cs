using System.Security.Cryptography;
using Pharma.Application.Patients.Qarib;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// Clé PRIVÉE Qarib de l'officine (ECDH P-256, tirée sur ce PC) : un fichier par clé (<c>qarib-cle-&lt;identifiant&gt;.dat</c>) dans le dossier « Qarib »
/// des données du PC serveur (par défaut C:\ProgramData\Tracodex\Qarib), protégée comme la clé de synchronisation (DPAPI machine sous Windows,
/// DataProtection ailleurs, fichier et dossier réservés au système, aux administrateurs et au compte de l'API). JAMAIS en base, jamais envoyée, jamais
/// dans le dépôt, jamais dans un journal ; le 2e serveur, qui reçoit la base par réplication, n'a pas ce fichier : sa copie est à faire par la procédure
/// de bascule (À VÉRIFIER). Seule la clé publique sort (<see cref="Generer"/>).
/// </summary>
public sealed class CleQaribFichier(string dossier, IProtectionDonnees protection) : IMagasinCleQarib
{
    private const string Usage = "PharmaOfficine.Qarib";
    private const string Prefixe = "qarib-cle-", Suffixe = ".dat";
    private readonly Lock verrou = new();

    public string Dossier => dossier;

    public (string CleId, string ClePublique) Generer()
    {
        using var cle = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = cle.ExportParameters(false);
        var point = new byte[EnveloppeQarib.TaillePointP256];
        point[0] = 4;
        p.Q.X!.CopyTo(point, 1);
        p.Q.Y!.CopyTo(point, 33);
        var cleId = EnveloppeQarib.IdentifiantCle(point);
        lock (verrou)
        {
            Directory.CreateDirectory(dossier);
            FichiersProteges.RestreindreDossier(dossier);
            var chemin = Chemin(cleId);
            var temporaire = chemin + ".partiel";
            var clair = cle.ExportPkcs8PrivateKey();
            try { File.WriteAllBytes(temporaire, protection.Proteger(clair, Usage)); }
            finally { CryptographicOperations.ZeroMemory(clair); }
            FichiersProteges.Restreindre(temporaire);
            File.Move(temporaire, chemin, overwrite: true);
        }
        return (cleId, EnveloppeQarib.VersBase64Url(point));
    }

    public bool Existe(string cleId) => RegleQarib.CleIdValide(cleId) && File.Exists(Chemin(cleId));

    public ContenuOrdonnance Dechiffrer(string cleId, byte[] enveloppe)
    {
        if (!Existe(cleId)) throw new EnveloppeInvalideException("Clé absente de ce serveur.");
        byte[] clair;
        try
        {
            lock (verrou) clair = protection.Deproteger(File.ReadAllBytes(Chemin(cleId)), Usage);
        }
        catch (CryptographicException) { throw new EnveloppeInvalideException("Clé illisible sur ce PC."); }
        try
        {
            using var cle = ECDiffieHellman.Create();
            cle.ImportPkcs8PrivateKey(clair, out _);
            return EnveloppeQarib.Dechiffrer(enveloppe, cle);
        }
        finally { CryptographicOperations.ZeroMemory(clair); }
    }

    public void Supprimer(string cleId)
    {
        if (!RegleQarib.CleIdValide(cleId)) return;
        lock (verrou)
        {
            var chemin = Chemin(cleId);
            if (File.Exists(chemin)) File.Delete(chemin);
        }
    }

    private string Chemin(string cleId) => Path.Combine(dossier, Prefixe + cleId + Suffixe);
}

/// <summary>
/// Central injoignable ou pas encore livré : implémentation par défaut de l'accès au central pour « Ordonnance et réservation ». Le central (lots C4
/// à C6) n'existe pas encore ; toute demande est refusée comme « service absent » (route 404 du central). Remplacée par le client HTTP au lot C6.
/// </summary>
public sealed class ClientQaribCentralAbsent : IClientQaribCentral, IClientQaribReservations, IClientQaribReservationsTerminees, IClientQaribRefus
{
    private static Pharma.Application.Synchronisation.ServeurCentralException Absent() =>
        new("Tracodex Qarib (ordonnance et réservation) n'est pas encore disponible sur le serveur central.", 404);

    public Task<IReadOnlyList<DemandeCentrale>> ReleverAsync(string adresse, CancellationToken ct = default) => throw Absent();
    public Task<byte[]> TelechargerEnveloppeAsync(string adresse, string dossierId, CancellationToken ct = default) => throw Absent();
    public Task AccuserReceptionAsync(string adresse, string dossierId, string empreinteHex, CancellationToken ct = default) => throw Absent();
    public Task EnvoyerJugementAsync(string adresse, JugementCentral jugement, CancellationToken ct = default) => throw Absent();
    public Task<string> DeclinerAsync(string adresse, string dossierId, string motif, long employeId, CancellationToken ct = default) => throw Absent();
    public Task SignalerAsync(string adresse, string dossierId, string motif, string? commentaire, long employeId, CancellationToken ct = default) => throw Absent();
    public Task<CharteQarib> CharteAsync(string adresse, string langue, CancellationToken ct = default) => throw Absent();
    public Task<PropositionCentrale> OfficinesProposablesAsync(string adresse, string dossierId, CancellationToken ct = default) => throw Absent();
    public Task<ResultatProposerCentral> ProposerAsync(string adresse, string dossierId, string officineId, long employeId, CancellationToken ct = default) => throw Absent();
    public Task<IReadOnlyList<ComplementCentral>> ComplementsAsync(string adresse, CancellationToken ct = default) => throw Absent();
    public Task<ResultatReponseCentral> RepondreComplementAsync(string adresse, long complementId, bool confirme, string? motif, IReadOnlyList<LigneReponseCentrale>? lignes,
        long employeId, CancellationToken ct = default) => throw Absent();
    public Task<ActivationLueCentrale> LireActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default) => throw Absent();
    public Task<ResultatActivationCentral> ConfirmerActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default) => throw Absent();
    public Task<RetraitOuvertCentral> OuvrirRetraitAsync(string adresse, string code, CancellationToken ct = default) => throw Absent();
    public Task<string> ConsommerRetraitAsync(string adresse, string reservationId, string reference, long employeId, CancellationToken ct = default) => throw Absent();
    public Task<IReadOnlyList<string>> OrdresEffacementAsync(string adresse, CancellationToken ct = default) => throw Absent();
    public Task<string> AccuserEffacementAsync(string adresse, string dossierId, CancellationToken ct = default) => throw Absent();
    public Task<IReadOnlyList<ReservationCentrale>> ReservationsAsync(string adresse, string? dossierId, CancellationToken ct = default) => throw Absent();
    public Task<IReadOnlyList<ReservationTerminee>> ReservationsTermineesAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default) => throw Absent();
    public Task<ResultatAnnulationCentral> AnnulerReservationAsync(string adresse, string reservationId, long employeId, CancellationToken ct = default) => throw Absent();
}
