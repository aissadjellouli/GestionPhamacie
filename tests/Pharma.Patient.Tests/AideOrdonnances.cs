using System.Text.Json;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>Un envoi d'essai terminé : identifiant et enveloppes envoyées (par identifiant d'officine).</summary>
public sealed record EnvoiEssai(Guid Id, Dictionary<string, byte[]> Enveloppes);

/// <summary>Outils des essais d'ordonnances : officines enregistrées, envois complets, vues du central, lecture de la file du relais.</summary>
public static class AideOrdonnances
{
    public const int Taille = 40_000;
    public const int Morceau = 16 * 1024;
    public const int NbMorceaux = 3;

    /// <summary>Réglages d'essai : morceaux de 16 Kio (une enveloppe de 40 000 octets fait 3 morceaux).</summary>
    public static OptionsPatient Options(Action<OptionsPatient>? regler = null)
    {
        var o = new OptionsPatient { Ouvert = true, ExposeSansProxy = true };
        o.Ordonnances.TailleMorceauMaxOctets = Morceau;
        regler?.Invoke(o);
        return o;
    }

    private static int communeSuivante = 90_000 + Random.Shared.Next(0, 5_000);

    /// <summary>Enregistre une officine adhérente (annuaire du service) avec une vraie clé P-256.</summary>
    public static OfficineEssai Officine(this Contexte ctx, bool actif = true, int? commune = null, string wilaya = "16", string wilayaNom = "Alger")
    {
        var id = "of" + Guid.NewGuid().ToString("N")[..10];
        var cle = OfficineEssai.NouvelleClePublique();
        var cleId = OfficineEssai.CleIdDe(cle);
        var communeId = commune ?? Interlocked.Increment(ref communeSuivante);
        ctx.Fixture.Base!.Executer("INSERT INTO officine_adherente (id, nom, adresse, commune_id, commune_nom, commune_nom_ar, wilaya_code, wilaya_nom, wilaya_nom_ar, cle_publique, cle_id, actif) "
                                   + "VALUES (@id, @n, '12 rue d''essai', @c, 'Alger-Centre', 'الجزائر الوسطى', @w, @wn, 'الجزائر', @k, @ki, @a)",
            ("id", id), ("n", "Pharmacie " + id), ("c", communeId), ("w", wilaya), ("wn", wilayaNom), ("k", cle), ("ki", cleId), ("a", actif));
        return new OfficineEssai(id, cle, cleId, communeId, wilaya);
    }

    /// <summary>Compte activé au comptoir et sa session.</summary>
    public static async Task<LigneSession> ActifAsync(this Contexte ctx) => (await ctx.CreerAsync(activer: true)).Session;

    /// <summary>Session rechargée (l'état du compte a pu changer : suspension, clôture).</summary>
    public static async Task<LigneSession> RechargerAsync(this Contexte ctx, LigneSession s)
    {
        var compte = await ctx.Depot.CompteParIdAsync(s.CompteId, default);
        return s with { Etat = compte!.Etat };
    }

    public static List<VersionAcceptee> Versions(this Contexte ctx) =>
        [new(TypesConsentement.Ordonnance, ctx.Options.Textes.VersionOrdonnance), new(TypesConsentement.Avertissement, ctx.Options.Textes.VersionAvertissement)];

    public static DemandeEnvoi Demande(this Contexte ctx, int taille = Taille, int morceaux = NbMorceaux, params OfficineEssai[] choix) =>
        new(choix.Select((o, i) => new ChoixDemande(o.Id, i + 1, taille, morceaux)).ToList(), 2, ctx.Versions());

    /// <summary>Crée l'envoi sans envoyer de morceau.</summary>
    public static async Task<OrdonnanceCreee> CreerEnvoiAsync(this Contexte ctx, LigneSession s, params OfficineEssai[] choix)
    {
        var r = await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: choix), default);
        Assert.True(r.Succes, r.Erreur?.Code);
        return r.Valeur!;
    }

    public static async Task EnvoyerMorceauxAsync(this Contexte ctx, LigneSession s, Guid id, string officineId, byte[] enveloppe, int sauf = -1)
    {
        for (var n = 0; n < NbMorceaux; n++)
        {
            if (n == sauf) continue;
            var morceau = enveloppe.AsSpan(n * Morceau, Math.Min(Morceau, enveloppe.Length - n * Morceau)).ToArray();
            var r = await ctx.Ordonnances.RecevoirMorceauAsync(s, id, officineId, n, morceau, default);
            Assert.True(r.Succes, r.Erreur?.Code);
        }
    }

    /// <summary>Envoi complet : création puis tous les morceaux de chaque enveloppe (une par officine, dans l'ordre des choix).</summary>
    public static async Task<EnvoiEssai> EnvoyerAsync(this Contexte ctx, LigneSession s, params OfficineEssai[] choix)
    {
        var creee = await ctx.CreerEnvoiAsync(s, choix);
        var enveloppes = new Dictionary<string, byte[]>();
        foreach (var o in choix)
        {
            var e = OfficineEssai.Enveloppe(o.CleId, Taille);
            enveloppes[o.Id] = e;
            await ctx.EnvoyerMorceauxAsync(s, creee.Id, o.Id, e);
        }
        return new EnvoiEssai(creee.Id, enveloppes);
    }

    /// <summary>Applique une vue du central directement dans la base (sans passer par le relais).</summary>
    public static async Task<bool> VueAsync(this Contexte ctx, Guid id, string etat, long version = 1, int? choixCourant = null, string? motif = null,
        List<ReservationVueV1>? reservations = null, List<ManquantVueV1>? manquants = null, PropositionVueV1? proposition = null)
    {
        var v = new DossierVueV1(id, version, etat, choixCourant, motif, reservations ?? [], manquants ?? [], proposition);
        var json = JsonSerializer.Serialize(new ContenuVue(v.Reservations, v.Manquants, v.Proposition), JsonRelais.Options);
        return await ctx.Depot.TransactionAsync(async tx => await ctx.DepotOrd.AppliquerVueAsync(tx, v, json, ctx.Horloge.GetUtcNow(), default), default);
    }

    public static ReservationVueV1 Reservation(string officineId, int rang = 1, string code = "ABCD2345") =>
        new(officineId, rang, code, Chemins.Depart.AddHours(30), [new LigneVueV1("Doliprane 1000 mg", 2, 420m), new LigneVueV1("Amoxicilline 500 mg", 1, 1250m)]);

    /// <summary>Éléments de la file du relais pour une ordonnance (lecture directe de la table, par le propriétaire).</summary>
    public static List<ElementReleveV1> Sortants(this Contexte ctx, string? type = null, Guid? ordonnance = null)
    {
        var liste = new List<ElementReleveV1>();
        using var cx = new Npgsql.NpgsqlConnection(ctx.Fixture.Base!.ConnexionProprietaire);
        cx.Open();
        using var c = new Npgsql.NpgsqlCommand("SELECT id, contenu::text FROM relais_sortant WHERE (@t::text IS NULL OR type = @t) AND (@o::uuid IS NULL OR ordonnance_id = @o) ORDER BY id", cx);
        c.Parameters.AddWithValue("t", (object?)type ?? DBNull.Value);
        c.Parameters.AddWithValue("o", (object?)ordonnance ?? DBNull.Value);
        using var r = c.ExecuteReader();
        while (r.Read()) liste.Add(JsonSerializer.Deserialize<ElementReleveV1>(r.GetString(1), JsonRelais.Options)! with { Id = r.GetInt64(0) });
        return liste;
    }

    public static long Morceaux(this Contexte ctx, Guid ordonnance) =>
        ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM ordonnance_morceau WHERE ordonnance_id = @o", ("o", ordonnance));

    public static string Statut(this Contexte ctx, Guid ordonnance) =>
        ctx.Fixture.Base!.Scalaire<string>("SELECT statut FROM ordonnance WHERE id = @o", ("o", ordonnance));

    public static string Etat(this Contexte ctx, Guid ordonnance) =>
        ctx.Fixture.Base!.Scalaire<string>("SELECT etat FROM dossier_vue WHERE ordonnance_id = @o", ("o", ordonnance));
}
