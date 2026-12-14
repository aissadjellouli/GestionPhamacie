using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Cloud.Api.Confreres;
using Pharma.Cloud.Api.Depart;

namespace Pharma.Cloud.Tests;

/// <summary>
/// H2-2 (script central 122, plan 2.3, Q6) : courriels d'arrivée et de rappel au titulaire d'une officine légère. Sans compte SMTP, rien
/// n'est lu ; chaque avis est noté (envoyé ou échec) ; une demande et une nature : un seul suivi ; le texte ne contient que le nom de
/// l'officine qui demande, l'échéance (heure d'Algérie) et le chemin du portail, jamais de produit ni de patient.
/// </summary>
public class AvisDemandesLegereTests
{
    private sealed class FauxDepot(params AvisLegere[] avis) : IDepotAvisLegere
    {
        public int Lectures;
        public readonly List<(Guid, string, bool)> Notes = [];
        public AvisRemiseLegere[] Remises = [];
        public readonly List<(Guid, bool)> NotesRemises = [];
        public Task<IReadOnlyList<AvisRemiseLegere>> RemisesAEnvoyerAsync(int limite, CancellationToken ct) { Lectures++; return Task.FromResult<IReadOnlyList<AvisRemiseLegere>>(Remises); }
        public Task NoterRemiseAsync(Guid echange, bool envoye, CancellationToken ct) { NotesRemises.Add((echange, envoye)); return Task.CompletedTask; }
        public Task<IReadOnlyList<AvisLegere>> AEnvoyerAsync(int limite, CancellationToken ct) { Lectures++; return Task.FromResult<IReadOnlyList<AvisLegere>>(avis); }
        public Task NoterAsync(Guid demande, string nature, bool envoye, CancellationToken ct) { Notes.Add((demande, nature, envoye)); return Task.CompletedTask; }
        public AvisMouvementLegere[] Mouvements = [];
        public readonly List<(Guid, bool)> NotesMouvements = [];
        public Task<IReadOnlyList<AvisMouvementLegere>> MouvementsAEnvoyerAsync(int limite, CancellationToken ct) { Lectures++; return Task.FromResult<IReadOnlyList<AvisMouvementLegere>>(Mouvements); }
        public Task NoterMouvementAsync(Guid mouvement, bool envoye, CancellationToken ct) { NotesMouvements.Add((mouvement, envoye)); return Task.CompletedTask; }
        public AvisRelationLegere[] Relations = [];
        public readonly List<(Guid, bool)> NotesRelations = [];
        public int Purges;
        public Task<IReadOnlyList<AvisRelationLegere>> RelationsAEnvoyerAsync(int limite, CancellationToken ct) { Lectures++; return Task.FromResult<IReadOnlyList<AvisRelationLegere>>(Relations); }
        public Task NoterRelationAsync(Guid relation, bool envoye, CancellationToken ct) { NotesRelations.Add((relation, envoye)); return Task.CompletedTask; }
        public Task<int> PurgerInvitationsAsync(CancellationToken ct) { Purges++; return Task.FromResult(0); }
    }

    private sealed class FauxCourriel(Func<string, bool>? echoue = null) : IEnvoiCourriel
    {
        public readonly List<(string Adresse, string Objet, string Texte, NatureCourriel Nature)> Envoyes = [];
        public Task EnvoyerAsync(string adresse, string objet, string texte, CancellationToken ct) => EnvoyerAsync(adresse, objet, texte, NatureCourriel.Autre, ct);
        public Task EnvoyerAsync(string adresse, string objet, string texte, NatureCourriel nature, CancellationToken ct)
        {
            if (echoue?.Invoke(adresse) == true) throw new IOException("serveur muet");
            Envoyes.Add((adresse, objet, texte, nature));
            return Task.CompletedTask;
        }
    }

    private static readonly DateTimeOffset Echeance = new(2026, 12, 12, 19, 30, 0, TimeSpan.Zero);
    private static AvisLegere A(Guid d, string nature, string email = "titulaire@exemple.invalid") => new(d, nature, email, "Pharmacie Équipée", Echeance);

    [Fact]
    public async Task Sans_compte_SMTP_rien_n_est_lu_ni_envoye()
    {
        var depot = new FauxDepot(A(Guid.NewGuid(), "arrivee"));
        var avis = new AvisDemandesLegere(depot, () => null, null, NullLogger.Instance);
        Assert.Equal(0, await avis.PasserAsync(CancellationToken.None));
        Assert.Equal(0, depot.Lectures);
        Assert.Empty(depot.Notes);
    }

    /// <summary>
    /// Recommandation 2 de H2-1 (décision du titulaire du 2026-12-12, script central 129) : courriel au titulaire léger pour une demande de
    /// mise en relation, avec le nom et la wilaya (code et nom) de l'officine qui demande ; sans adresse du portail, le chemin seulement ;
    /// sans compte SMTP, rien n'est envoyé mais la purge des invitations passe.
    /// </summary>
    [Fact]
    public async Task Demande_de_mise_en_relation_courriel_au_titulaire_leger_et_purge_meme_sans_SMTP()
    {
        var r = Guid.NewGuid();
        var depot = new FauxDepot { Relations = [new AvisRelationLegere(r, "legere@exemple.invalid", "Pharmacie Équipée", "16", "Alger", Echeance)] };
        Assert.Equal(0, await new AvisDemandesLegere(depot, () => null, null, NullLogger.Instance).PasserAsync(CancellationToken.None));
        Assert.Equal(1, depot.Purges);
        Assert.Empty(depot.NotesRelations);

        var courriel = new FauxCourriel();
        Assert.Equal(1, await new AvisDemandesLegere(depot, () => courriel, null, NullLogger.Instance).PasserAsync(CancellationToken.None));
        var e = Assert.Single(courriel.Envoyes);
        Assert.Equal(("legere@exemple.invalid", AvisDemandesLegere.ObjetRelation), (e.Adresse, e.Objet));
        Assert.Contains("Pharmacie Équipée (wilaya 16 Alger)", e.Texte);
        Assert.Contains("lien « Mises en relation »", e.Texte);
        Assert.DoesNotContain("http", e.Texte);
        Assert.Equal([(r, true)], depot.NotesRelations);
        Assert.Contains("https://portail.exemple.invalid/mes-officines",
            AvisDemandesLegere.TexteRelation(depot.Relations[0], "https://portail.exemple.invalid/"));
    }

    [Fact]
    public async Task Chaque_avis_est_envoye_puis_note_un_echec_est_note_aussi()
    {
        Guid d1 = Guid.NewGuid(), d2 = Guid.NewGuid();
        var depot = new FauxDepot(A(d1, "arrivee"), A(d2, "rappel", "panne@exemple.invalid"));
        var courriel = new FauxCourriel(a => a.StartsWith("panne", StringComparison.Ordinal));
        var avis = new AvisDemandesLegere(depot, () => courriel, "https://portail.exemple.invalid/", NullLogger.Instance);
        Assert.Equal(1, await avis.PasserAsync(CancellationToken.None));
        var e = Assert.Single(courriel.Envoyes);
        Assert.Equal(("titulaire@exemple.invalid", AvisDemandesLegere.ObjetArrivee, NatureCourriel.Alerte), (e.Adresse, e.Objet, e.Nature));
        Assert.Equal([(d1, "arrivee", true), (d2, "rappel", false)], depot.Notes);
    }

    [Fact]
    public async Task Une_demande_et_une_nature_un_seul_suivi()
    {
        var d = Guid.NewGuid();
        var depot = new FauxDepot(A(d, "arrivee", "a@exemple.invalid"), A(d, "arrivee", "b@exemple.invalid"));
        var courriel = new FauxCourriel();
        await new AvisDemandesLegere(depot, () => courriel, null, NullLogger.Instance).PasserAsync(CancellationToken.None);
        Assert.Equal(2, courriel.Envoyes.Count);
        Assert.Equal([(d, "arrivee", true)], depot.Notes);
    }

    [Fact]
    public void Texte_sans_produit_ni_patient_avec_echeance_a_l_heure_d_Algerie()
    {
        var texte = AvisDemandesLegere.Texte(A(Guid.NewGuid(), "arrivee"), "https://portail.exemple.invalid/");
        Assert.Contains("L'officine Pharmacie Équipée vous demande un produit", texte);
        Assert.Contains("20:30", texte);   // 19:30 UTC = 20:30 à Alger (UTC+1 toute l'année)
        Assert.Contains("https://portail.exemple.invalid/mes-officines", texte);
        Assert.Contains("ne contient ni le nom des produits ni aucune donnée de patient", texte);
        var rappel = AvisDemandesLegere.Texte(A(Guid.NewGuid(), "rappel"), null);
        Assert.Contains("toujours sans réponse", rappel);
        Assert.Contains("lien « Demandes reçues »", rappel);
        Assert.DoesNotContain("http", rappel);
        Assert.Equal(AvisDemandesLegere.ObjetRappel, AvisDemandesLegere.Objet("rappel"));
        Assert.Equal(AvisDemandesLegere.ObjetArrivee, AvisDemandesLegere.Objet("arrivee"));
    }

    [Fact]
    public async Task H2_3_chaque_remise_est_annoncee_au_titulaire_puis_notee()
    {
        Guid r1 = Guid.NewGuid(), r2 = Guid.NewGuid();
        var depot = new FauxDepot { Remises = [new(r1, "titulaire@exemple.invalid", "Pharmacie Équipée", "DEM-2026-00012", 301.5m, Echeance),
                                               new(r2, "panne@exemple.invalid", "Pharmacie Équipée", "DEM-2026-00013", 10m, Echeance)] };
        var courriel = new FauxCourriel(a => a.StartsWith("panne", StringComparison.Ordinal));
        Assert.Equal(1, await new AvisDemandesLegere(depot, () => courriel, null, NullLogger.Instance).PasserAsync(CancellationToken.None));
        var e = Assert.Single(courriel.Envoyes);
        Assert.Equal((AvisDemandesLegere.ObjetRemise, NatureCourriel.Alerte), (e.Objet, e.Nature));
        Assert.Equal([(r1, true), (r2, false)], depot.NotesRemises);
    }

    [Fact]
    public void H2_3_texte_de_remise_sans_produit_ni_patient()
    {
        var texte = AvisDemandesLegere.TexteRemise(new(Guid.NewGuid(), "t@exemple.invalid", "Pharmacie Équipée", "DEM-2026-00012", 1250.5m, Echeance));
        Assert.Contains("demande DEM-2026-00012 de l'officine Pharmacie Équipée", texte);
        Assert.Contains("20:30", texte);
        Assert.Contains("1 250,50 DA", texte.Replace('\u202f', ' ').Replace('\u00a0', ' '));
        Assert.Contains("Si ce n'est pas vous", texte);
        Assert.Contains("ne contient ni le nom des produits ni aucune donnée de patient", texte);
        var sql = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "123_remise_registre_officine_legere.sql"));
        Assert.Contains("RETURNS TABLE (echange_id uuid, email text, officine text, demande_numero text, valeur numeric, echange_le timestamptz)", sql);
    }

    [Fact]
    public void La_base_ne_rend_ni_produit_ni_patient_pour_le_courriel()
    {
        var sql = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "122_reponse_officine_legere.sql"));
        Assert.Contains("RETURNS TABLE (demande_id uuid, nature text, email text, officine text, echeance timestamptz)", sql);
    }

    [Fact]
    public async Task H2_4_un_courriel_par_mouvement_note_envoye_ou_en_echec()
    {
        Guid m1 = Guid.NewGuid(), m2 = Guid.NewGuid(), m3 = Guid.NewGuid();
        var depot = new FauxDepot
        {
            Mouvements = [new(m1, "reglement_annonce", "titulaire@exemple.invalid", "Pharmacie Équipée", "verse", 50m, Echeance),
                          new(m2, "reglement_declare", "titulaire@exemple.invalid", "Pharmacie Équipée", "recu", 200m, Echeance),
                          new(m3, "echange_annonce", "panne@exemple.invalid", "Pharmacie Équipée", "recu", 540.5m, Echeance)],
        };
        var courriel = new FauxCourriel(a => a.StartsWith("panne", StringComparison.Ordinal));
        Assert.Equal(2, await new AvisDemandesLegere(depot, () => courriel, "https://portail.exemple.invalid/", NullLogger.Instance).PasserAsync(CancellationToken.None));
        Assert.Equal([AvisDemandesLegere.ObjetAConfirmer, AvisDemandesLegere.ObjetReglementDeclare], courriel.Envoyes.Select(e => e.Objet));
        Assert.All(courriel.Envoyes, e => Assert.Equal(NatureCourriel.Alerte, e.Nature));
        Assert.Equal([(m1, true), (m2, true), (m3, false)], depot.NotesMouvements);
    }

    [Fact]
    public void H2_4_textes_des_mouvements_sans_produit_ni_patient()
    {
        string T(string nature, string sens) => AvisDemandesLegere.TexteMouvement(
            new(Guid.NewGuid(), nature, "t@exemple.invalid", "Pharmacie Équipée", sens, 1250.5m, Echeance), "https://portail.exemple.invalid/").Replace('\u202f', ' ').Replace('\u00a0', ' ');
        var annonce = T("reglement_annonce", "verse");
        Assert.Contains("règlement de 1 250,50 DA versé par votre officine", annonce);
        Assert.Contains("qu'après votre confirmation", annonce);
        Assert.Contains("(https://portail.exemple.invalid)", annonce);
        Assert.Contains("20:30", annonce);
        var declare = T("reglement_declare", "recu");
        Assert.Contains("1 250,50 DA reçus de l'officine Pharmacie Équipée", declare);
        Assert.Contains("Si ce n'est pas vous", declare);
        var echange = T("echange_annonce", "recu");
        Assert.Contains("échange de produits", echange);
        Assert.Contains("ne contient ni le nom des produits ni aucune donnée de patient", echange);
        var sql = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "124_reglements_officine_legere.sql"));
        Assert.Contains("RETURNS TABLE (mouvement_id uuid, nature text, email text, officine text, sens text, montant numeric, le timestamptz)", sql);
    }
}
