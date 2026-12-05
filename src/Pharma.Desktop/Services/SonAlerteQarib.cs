using System.IO;
using System.Media;
using System.Runtime.InteropServices;

namespace Pharma.Desktop.Services;

/// <summary>
/// Son des alertes Tracodex Qarib (décisions du titulaire du 2026-12-05) : chaque alerte DOIT s'entendre, même si le son de Windows est
/// coupé ; son n° 4 « alerte rapide » par défaut, choisi par poste parmi 5 dans Réglages › Imprimantes et matériel (réglage SonQaribChoix).
/// Le volume du périphérique de sortie par défaut est lu ; s'il est coupé ou trop bas, il est remis le temps du son (au moins 60 %), puis
/// rétabli tel qu'il était. Les sons sont générés en mémoire (aucun fichier). Toute erreur audio est avalée : l'alerte visible reste.
/// </summary>
public sealed class SonAlerteQarib(ReglagesPoste reglages)
{
    public const int ParDefaut = 4;
    private const float VolumeMinimal = 0.6f;

    /// <summary>Les 5 sons proposés : numéro, nom affiché et notes (fréquence Hz, durée ms, cloche 0/1 ; 0 Hz = silence).</summary>
    public static readonly IReadOnlyList<(int Numero, string Nom, double[][] Notes)> Sons =
    [
        (1, "Double bip", [[880, 180, 0], [0, 70, 0], [1175, 180, 0], [0, 70, 0], [1175, 180, 0]]),
        (2, "Carillon 3 notes", [[784, 260, 1], [988, 260, 1], [1175, 520, 1]]),
        (3, "Ding-dong de comptoir", [[1047, 380, 1], [784, 620, 1]]),
        (4, "Alerte rapide", [[1400, 90, 0], [0, 50, 0], [1400, 90, 0], [0, 50, 0], [1400, 90, 0], [0, 50, 0], [1400, 90, 0]]),
        (5, "Cloche douce", [[659, 700, 1], [0, 120, 0], [659, 500, 1]]),
    ];

    private static readonly Dictionary<int, byte[]> Cache = [];
    private readonly SemaphoreSlim unSeul = new(1, 1);

    /// <summary>Numéro du son du poste (1 à 5), 4 par défaut ou si le réglage est hors bornes.</summary>
    public int Choix => reglages.Actuelles.SonQaribChoix is >= 1 and <= 5 and var n ? n : ParDefaut;

    /// <summary>Joue le son du poste (ou celui demandé, pour « Écouter » dans les réglages).</summary>
    public async Task JouerAsync(int? numero = null)
    {
        if (!OperatingSystem.IsWindows() || !await unSeul.WaitAsync(0)) return;   // un son à la fois
        try { var n = numero is >= 1 and <= 5 ? numero.Value : Choix; await Task.Run(() => JouerSurWindows(Wav(n))); }
        catch (Exception e) when (e is COMException or InvalidOperationException or IOException or UnauthorizedAccessException) { }
        finally { unSeul.Release(); }
    }

    private static byte[] Wav(int numero)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(numero, out var w)) Cache[numero] = w = Fabriquer(Sons.First(s => s.Numero == numero).Notes);
            return w;
        }
    }

    private static void JouerSurWindows(byte[] wav)
    {
        IAudioEndpointVolume? volume = null;
        bool? coupeAvant = null; float? niveauAvant = null;
        try
        {
            volume = VolumeParDefaut();
            if (volume is not null)
            {
                volume.GetMute(out var coupe); volume.GetMasterVolumeLevelScalar(out var niveau);
                (coupeAvant, niveauAvant) = (coupe, niveau);
                var contexte = Guid.Empty;
                if (coupe) volume.SetMute(false, ref contexte);
                if (niveau < VolumeMinimal) volume.SetMasterVolumeLevelScalar(VolumeMinimal, ref contexte);
            }
        }
        catch (COMException) { volume = null; }

        using (var flux = new MemoryStream(wav))
        using (var lecteur = new SoundPlayer(flux)) lecteur.PlaySync();

        if (volume is not null)
        {
            try
            {
                var contexte = Guid.Empty;
                if (niveauAvant is { } n) volume.SetMasterVolumeLevelScalar(n, ref contexte);
                if (coupeAvant is { } c) volume.SetMute(c, ref contexte);
            }
            catch (COMException) { }
            Marshal.ReleaseComObject(volume);
        }
    }

    /// <summary>WAV PCM 16 bits mono 22 050 Hz ; enveloppe douce (sans claquement), décroissance de cloche pour les sons « cloche ».</summary>
    private static byte[] Fabriquer(double[][] notes)
    {
        const int frequence = 22050;
        var echantillons = new List<short>();
        foreach (var n in notes)
        {
            var (hz, ms, cloche) = (n[0], (int)n[1], n[2] > 0);
            var total = frequence * ms / 1000;
            for (var i = 0; i < total; i++)
            {
                var t = (double)i / frequence;
                var enveloppe = Math.Min(1.0, Math.Min(i, total - i) / (frequence * 0.012));
                var v = hz == 0 ? 0 : Math.Sin(2 * Math.PI * hz * t) + (cloche ? 0.35 * Math.Sin(2 * Math.PI * hz * 2 * t) * Math.Exp(-3 * t) : 0);
                if (cloche) enveloppe *= Math.Exp(-2.2 * t);
                echantillons.Add((short)(v * 0.6 * short.MaxValue * enveloppe));
            }
        }
        using var ms2 = new MemoryStream();
        using var w = new BinaryWriter(ms2);
        var donnees = echantillons.Count * 2;
        w.Write("RIFF"u8); w.Write(36 + donnees); w.Write("WAVE"u8); w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(frequence); w.Write(frequence * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(donnees);
        foreach (var s in echantillons) w.Write(s);
        w.Flush();
        return ms2.ToArray();
    }

    // ---- Volume du périphérique de sortie par défaut (Core Audio, Windows) ----
    private static IAudioEndpointVolume? VolumeParDefaut()
    {
        var enumerateur = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            if (enumerateur.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var peripherique) != 0 || peripherique is null) return null;
            try
            {
                var iid = typeof(IAudioEndpointVolume).GUID;
                return peripherique.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var o) == 0 ? (IAudioEndpointVolume)o : null;
            }
            finally { Marshal.ReleaseComObject(peripherique); }
        }
        finally { Marshal.ReleaseComObject(enumerateur); }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int NotImpl1();
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr pNotify);
        int UnregisterControlChangeNotify(IntPtr pNotify);
        int GetChannelCount(out int pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }
}
