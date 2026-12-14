using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pharma.Patient;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Patient.Relais;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Tests;

/// <summary>Horloge réglable des tests.</summary>
public sealed class HorlogeFixe(DateTimeOffset depart) : TimeProvider
{
    public DateTimeOffset Maintenant { get; set; } = depart;
    public override DateTimeOffset GetUtcNow() => Maintenant;
    public void Avancer(TimeSpan duree) => Maintenant += duree;
}

/// <summary>Recherche des fichiers et de la connexion du dépôt, depuis le dossier des tests.</summary>
public static class Chemins
{
    public static readonly DateTimeOffset Depart = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Dossier database/migration/qarib du dépôt (ou de la copie de travail) : cherché en remontant depuis le dossier des tests.</summary>
    public static string DossierPatient()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidat = Path.Combine(d.FullName, "database", "migration", "qarib");
            if (File.Exists(Path.Combine(candidat, "001_schema_patient.sql"))) return candidat;
        }
        throw new DirectoryNotFoundException("database/migration/qarib introuvable depuis " + AppContext.BaseDirectory);
    }

    /// <summary>
    /// Connexion d'administration de la base d'essai : variable PHARMA_TEST_CNX, sinon la connexion de développement de l'API locale
    /// (src/Pharma.Api/appsettings.Development.json, fichier hors git). Le compte doit avoir le droit CREATEDB.
    /// </summary>
    public static string ChaineConnexion()
    {
        if (Environment.GetEnvironmentVariable("PHARMA_TEST_CNX") is { Length: > 0 } cnx) return cnx;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            foreach (var nom in new[] { "appsettings.Development.json", "appsettings.json" })
            {
                var fichier = Path.Combine(d.FullName, "src", "Pharma.Api", nom);
                if (!File.Exists(fichier)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(fichier), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
                if (doc.RootElement.TryGetProperty("ConnectionStrings", out var cs) && cs.TryGetProperty("Pharmacie", out var p) && p.GetString() is { } s) return s;
            }
        }
        throw new FileNotFoundException("Connexion d'essai introuvable : définir PHARMA_TEST_CNX.");
    }
}

/// <summary>
/// Base PostgreSQL jetable « qarib_patient_essai_… » créée par le script 001 puis supprimée. Ne touche à aucune base existante.
/// </summary>
public sealed class BaseJetable : IDisposable
{
    public const string VariableExiger = "PHARMA_EXIGER_BASE";
    private readonly string administration;
    private readonly NpgsqlConnectionStringBuilder modele;

    public string Nom { get; }

    /// <summary>Connexion du propriétaire (administration des essais de schéma).</summary>
    public string ConnexionProprietaire { get; }

    /// <summary>Connexion qui prend le rôle applicatif qarib_patient_app dès l'ouverture (droits réels du service : lignes seulement).</summary>
    public string ConnexionApplicative { get; }

    private BaseJetable(string administration, NpgsqlConnectionStringBuilder modele, string nom)
    {
        this.administration = administration;
        this.modele = modele;
        Nom = nom;
        ConnexionProprietaire = new NpgsqlConnectionStringBuilder(modele.ConnectionString) { Database = nom, Pooling = false }.ConnectionString;
        ConnexionApplicative = new NpgsqlConnectionStringBuilder(modele.ConnectionString) { Database = nom, Options = "-c role=qarib_patient_app" }.ConnectionString;
    }

    /// <summary>Null si une base jetable peut être créée ; sinon la raison, en une phrase.</summary>
    public static string? Indisponibilite()
    {
        try
        {
            var m = new NpgsqlConnectionStringBuilder(Chemins.ChaineConnexion());
            using var cx = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(m.ConnectionString) { Database = "postgres", Pooling = false, Timeout = 5 }.ConnectionString);
            cx.Open();
            using var droit = new NpgsqlCommand("SELECT (rolcreatedb OR rolsuper) AND (rolcreaterole OR rolsuper) FROM pg_roles WHERE rolname = current_user", cx);
            return droit.ExecuteScalar() is true ? null : "le compte de connexion n'a pas les droits CREATEDB et CREATEROLE.";
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or IOException or FileNotFoundException or JsonException or KeyNotFoundException)
        {
            return "serveur injoignable ou connexion introuvable (" + e.GetType().Name + ").";
        }
    }

    /// <summary>Crée la base jetable (vide, ou avec les scripts donnés passés dans l'ordre).</summary>
    public static BaseJetable Creer(params string[] scripts)
    {
        var modele = new NpgsqlConnectionStringBuilder(Chemins.ChaineConnexion());
        var nom = "qarib_patient_essai_" + Guid.NewGuid().ToString("N")[..8];
        var administration = new NpgsqlConnectionStringBuilder(modele.ConnectionString) { Database = "postgres", Pooling = false }.ConnectionString;
        using (var cx = new NpgsqlConnection(administration))
        {
            cx.Open();
            using var creer = new NpgsqlCommand($"CREATE DATABASE \"{nom}\" ENCODING 'UTF8' TEMPLATE template0", cx);
            creer.ExecuteNonQuery();
        }
        var b = new BaseJetable(administration, modele, nom);
        try
        {
            foreach (var s in scripts) b.Passer(s);
        }
        catch
        {
            b.Dispose();
            throw;
        }
        return b;
    }

    /// <summary>Passe un script SQL (texte intégral, sans commande psql) sur cette base, avec le compte propriétaire.</summary>
    public void Passer(string chemin)
    {
        using var cx = new NpgsqlConnection(ConnexionProprietaire);
        cx.Open();
        using var c = new NpgsqlCommand(File.ReadAllText(chemin), cx) { CommandTimeout = 60 };
        c.ExecuteNonQuery();
    }

    public T Scalaire<T>(string sql, params (string, object)[] parametres)
    {
        using var cx = new NpgsqlConnection(ConnexionProprietaire);
        cx.Open();
        using var c = new NpgsqlCommand(sql, cx);
        foreach (var (n, v) in parametres) c.Parameters.AddWithValue(n, v);
        return (T)c.ExecuteScalar()!;
    }

    public int Executer(string sql, params (string, object)[] parametres)
    {
        using var cx = new NpgsqlConnection(ConnexionProprietaire);
        cx.Open();
        using var c = new NpgsqlCommand(sql, cx);
        foreach (var (n, v) in parametres) c.Parameters.AddWithValue(n, v);
        return c.ExecuteNonQuery();
    }

    public void Dispose()
    {
        NpgsqlConnection.ClearAllPools();
        try
        {
            using var cx = new NpgsqlConnection(administration);
            cx.Open();
            using var supprimer = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Nom}\" WITH (FORCE)", cx);
            supprimer.ExecuteNonQuery();
        }
        catch (NpgsqlException) { /* base restée : supprimable à la main (préfixe qarib_patient_essai_) */ }
    }
}

/// <summary>Test qui exige la base jetable ; sinon IGNORÉ avec la raison (jamais vert en silence). PHARMA_EXIGER_BASE=1 : il échoue au lieu d'être ignoré.</summary>
internal sealed class FactBaseAttribute : FactAttribute
{
    private static readonly Lazy<string?> Raison = new(BaseJetable.Indisponibilite);

    public FactBaseAttribute()
    {
        if (Raison.Value is { } raison && Environment.GetEnvironmentVariable(BaseJetable.VariableExiger) != "1")
            Skip = "PostgreSQL indisponible, test ignoré : " + raison;
    }
}

/// <summary>Base partagée par tous les tests de base (créée une fois, supprimée à la fin).</summary>
public sealed class FixtureBase : IDisposable
{
    public BaseJetable? Base { get; }
    public CoffreCles Coffre { get; } = CoffreCles.Depuis(CoffreCles.NouvelleCle(), CoffreCles.NouvelleCle());
    private readonly NpgsqlDataSource? source;

    public FixtureBase()
    {
        if (BaseJetable.Indisponibilite() is not null && Environment.GetEnvironmentVariable(BaseJetable.VariableExiger) != "1") return;
        Base = BaseJetable.Creer(Path.Combine(Chemins.DossierPatient(), "001_schema_patient.sql"), Path.Combine(Chemins.DossierPatient(), "003_ordonnances_relais.sql"), Path.Combine(Chemins.DossierPatient(), "004_reservations_non_retirees.sql"),
            Path.Combine(Chemins.DossierPatient(), "005_limites_envoi.sql"), Path.Combine(Chemins.DossierPatient(), "006_interrupteur_envois.sql"),
            Path.Combine(Chemins.DossierPatient(), "007_demandes_tracodex.sql"), Path.Combine(Chemins.DossierPatient(), "008_consentements_empreinte_texte.sql"),
            Path.Combine(Chemins.DossierPatient(), "009_carnet_operations.sql"));
        source = NpgsqlDataSource.Create(Base.ConnexionApplicative);
        Base.Executer(OuvrirEnvois);   // envois fermés sans état reçu du central (2026-12-13) : la base des essais est ouverte explicitement
    }

    /// <summary>Interrupteur de l'éditeur ouvert, comme le central l'envoie une fois Qarib ouvert.</summary>
    public const string OuvrirEnvois = "INSERT INTO reglage_interrupteur (id, envois_ouverts, recu_le) VALUES (1, true, now()) ON CONFLICT (id) DO UPDATE SET envois_ouverts = true, recu_le = now()";

    public NpgsqlDataSource Source => source ?? throw new InvalidOperationException("Base indisponible.");

    public Contexte Nouveau(OptionsPatient? options = null) => new(this, options ?? new OptionsPatient { Ouvert = true });

    public void Dispose()
    {
        source?.Dispose();
        Base?.Dispose();
    }
}

[CollectionDefinition("base")]
public sealed class CollectionBase : ICollectionFixture<FixtureBase>;

/// <summary>Services du lot Q1 branchés sur la base d'essai, avec une horloge propre au test.</summary>
public sealed class Contexte
{
    private static int compteur = (int)(DateTime.UtcNow.Ticks % 10_000);

    public FixtureBase Fixture { get; }
    public OptionsPatient Options { get; }
    public HorlogeFixe Horloge { get; } = new(Chemins.Depart);
    public DepotPatient Depot { get; }
    public ServiceComptes Comptes { get; }
    public ServiceSessions Sessions { get; }
    public ServiceConsentements Consentements { get; }
    public ServiceSanctions Sanctions { get; }
    public ServiceEntretien Entretien { get; }
    public DepotOrdonnances DepotOrd { get; }
    public Pharma.Patient.Demandes.ServiceDemandes Demandes { get; }
    public ServiceOrdonnances Ordonnances { get; }
    public ServiceRecours Recours { get; }
    public ServiceRelais Relais { get; }
    public CentralEssai Central { get; } = new();

    public Contexte(FixtureBase fixture, OptionsPatient options)
    {
        Fixture = fixture;
        Options = options;
        Depot = new DepotPatient(fixture.Source);
        Comptes = new ServiceComptes(Depot, fixture.Coffre, options, Horloge, NullLogger<ServiceComptes>.Instance);
        Sessions = new ServiceSessions(Depot, options, Horloge);
        Consentements = new ServiceConsentements(Depot, options, Horloge);
        Sanctions = new ServiceSanctions(Depot, options, Horloge, NullLogger<ServiceSanctions>.Instance);
        Entretien = new ServiceEntretien(Depot, options, Horloge, NullLogger<ServiceEntretien>.Instance);
        DepotOrd = new DepotOrdonnances(fixture.Source);
        Demandes = new Pharma.Patient.Demandes.ServiceDemandes(Depot, new Pharma.Patient.Demandes.DepotDemandes(fixture.Source), options, Horloge, NullLogger<Pharma.Patient.Demandes.ServiceDemandes>.Instance);
        Ordonnances = new ServiceOrdonnances(Depot, DepotOrd, Consentements, options, Horloge, NullLogger<ServiceOrdonnances>.Instance);
        Recours = new ServiceRecours(Depot, DepotOrd, Horloge, NullLogger<ServiceRecours>.Instance);
        options.Relais.EmpreintesClients.Add(Central.Empreinte);
        Relais = new ServiceRelais(Depot, DepotOrd, Comptes, Sanctions, Demandes, options, [Central.ClePublique], Horloge, NullLogger<ServiceRelais>.Instance);
        Depot.EnregistrerTextesConsentementAsync(options.Textes, default).GetAwaiter().GetResult();   // script 008 : textes des versions réglées
    }

    /// <summary>Numéro de mobile fictif unique (07 + 8 chiffres), pour ne jamais heurter un autre test.</summary>
    public static string NumeroUnique()
    {
        var n = Interlocked.Increment(ref compteur) + Random.Shared.Next(0, 9_000) * 10_000;
        return "07" + (n % 100_000_000).ToString("D8");
    }

    public DemandeCreation Demande(string? telephone = null, string prenom = "Fatima", string? langue = null) =>
        new(telephone ?? NumeroUnique(), prenom, langue, Options.Textes.VersionConditions);

    /// <summary>Crée un compte et, si demandé, l'active au comptoir ; renvoie le compte créé et sa session.</summary>
    public async Task<(CompteCree Cree, LigneSession Session, string Telephone)> CreerAsync(bool activer = false, string? telephone = null, string prenom = "Fatima")
    {
        var tel = telephone ?? NumeroUnique();
        var r = await Comptes.CreerAsync(Demande(tel, prenom), default);
        Assert.True(r.Succes, r.Erreur?.Code);
        if (activer) Assert.True((await Comptes.ActiverAsync(r.Valeur!.CodeActivation, "off-1", default)).Succes);
        var s = await Sessions.AuthentifierAsync(r.Valeur!.JetonSession, default);
        Assert.NotNull(s);
        return (r.Valeur, s, tel);
    }
}
