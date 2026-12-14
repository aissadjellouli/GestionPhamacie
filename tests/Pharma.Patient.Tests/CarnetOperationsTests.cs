using Npgsql;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;

namespace Pharma.Patient.Tests;

/// <summary>
/// Carnet des opérations de la base Qarib (script 009, loi n° 25-11 art. 41 bis 3, écart E10) : chaque opération du service sur des données
/// personnelles laisse une ligne écrite par la base, avec l'origine et le motif précisés par le service ; jamais de téléphone en clair.
/// </summary>
[Collection("base")]
public class CarnetOperationsTests(FixtureBase fixture)
{
    private BaseJetable Base => fixture.Base!;

    private sealed record Ligne(string Operation, string Origine, string? Motif, byte[]? Hmac, string? Destinataire, string Detail, string RoleBase);

    private List<Ligne> Lignes(string filtre, params (string, object)[] p)
    {
        using var cx = new NpgsqlConnection(Base.ConnexionProprietaire);
        cx.Open();
        using var c = new NpgsqlCommand("SELECT operation, origine, motif, telephone_hmac, destinataire, detail::text, role_base FROM journal_operation WHERE " + filtre + " ORDER BY id", cx);
        foreach (var (n, v) in p) c.Parameters.AddWithValue(n, v);
        using var r = c.ExecuteReader();
        var l = new List<Ligne>();
        while (r.Read())
            l.Add(new Ligne(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : (byte[])r[3], r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), r.GetString(6)));
        return l;
    }

    private List<Ligne> DuCompte(Guid compteId) => Lignes("compte_pseudonyme = @p", ("p", fixture.Coffre.Pseudonyme(compteId)));

    [FactBase]
    public async Task Creation_et_activation_sont_inscrites_avec_l_empreinte_du_numero_seulement()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, tel) = await ctx.CreerAsync(activer: true, prenom: "Nadia");
        var lignes = DuCompte(cree.CompteId);

        var creation = Assert.Single(lignes, l => l.Operation == "compte_cree");
        Assert.Equal(("patient", "inscription", "qarib_patient_app"), (creation.Origine, creation.Motif, creation.RoleBase));
        Assert.Equal(fixture.Coffre.EmpreinteTelephone("+213" + tel[1..]), creation.Hmac);
        var consentement = Assert.Single(lignes, l => l.Operation == "consentement_donne");
        Assert.Contains("\"type\": \"compte\"", consentement.Detail);
        Assert.Contains("texte_empreinte", consentement.Detail);
        var activation = Assert.Single(lignes, l => l.Operation == "compte_active");
        Assert.Equal(("comptoir", "activation_comptoir", "off-1"), (activation.Origine, activation.Motif, activation.Destinataire));

        // Jamais le numéro ni le prénom dans le carnet
        var texte = Base.Scalaire<string>("SELECT string_agg(row_to_json(j)::text, ' ') FROM journal_operation j WHERE compte_pseudonyme = @p", ("p", fixture.Coffre.Pseudonyme(cree.CompteId)));
        Assert.DoesNotContain(tel[1..], texte);
        Assert.DoesNotContain("Nadia", texte);
    }

    [FactBase]
    public async Task La_reponse_neutre_ne_laisse_aucune_ligne()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, tel) = await ctx.CreerAsync();
        Assert.True((await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Succes);
        var empreinte = fixture.Coffre.EmpreinteTelephone("+213" + tel[1..]);
        Assert.Single(Lignes("operation = 'compte_cree' AND telephone_hmac = @h", ("h", empreinte)));
        Assert.Single(DuCompte(cree.CompteId), l => l.Operation == "compte_cree");
    }

    [FactBase]
    public async Task Retrait_de_consentement_et_suppression_du_compte_sont_inscrits()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        s = s with { Etat = EtatsCompte.Actif };
        Assert.True((await ctx.Consentements.DonnerAsync(s, TypesConsentement.Ordonnance, ctx.Options.Textes.VersionOrdonnance, default)).Succes);
        Assert.True((await ctx.Consentements.RetirerAsync(s, TypesConsentement.Ordonnance, default)).Succes);
        Assert.True((await ctx.Comptes.SupprimerAsync(s, default)).Valeur);

        var lignes = DuCompte(cree.CompteId);
        Assert.Contains(lignes, l => l.Operation == "consentement_donne" && l.Motif == "acceptation" && l.Detail.Contains("\"type\": \"ordonnance\""));
        var retrait = Assert.Single(lignes, l => l.Operation == "consentement_retire");
        Assert.Equal(("patient", "retrait_patient"), (retrait.Origine, retrait.Motif));
        var effacement = Assert.Single(lignes, l => l.Operation == "compte_efface");
        Assert.Equal(("patient", "demande_patient"), (effacement.Origine, effacement.Motif));
        Assert.NotNull(effacement.Hmac);
    }

    [FactBase]
    public async Task Les_effacements_automatiques_sont_inscrits_avec_leur_motif()
    {
        var ctx = fixture.Nouveau();
        var (jamais, _, _) = await ctx.CreerAsync();
        var (inactif, _, _) = await ctx.CreerAsync(activer: true);
        ctx.Horloge.Avancer(TimeSpan.FromDays(ctx.Options.Inactivite.ComptesJours + 1));
        await ctx.Entretien.ExecuterAsync(default);

        var a = Assert.Single(DuCompte(jamais.CompteId), l => l.Operation == "compte_efface");
        Assert.Equal(("entretien", "jamais_active"), (a.Origine, a.Motif));
        var b = Assert.Single(DuCompte(inactif.CompteId), l => l.Operation == "compte_efface");
        Assert.Equal(("entretien", "inactivite"), (b.Origine, b.Motif));
    }

    [FactBase]
    public async Task Depot_transmission_et_purge_des_photos_sont_inscrits()
    {
        var ctx = fixture.Nouveau(AideOrdonnances.Options());
        var s = await ctx.ActifAsync();
        var officine = ctx.Officine();
        var transmise = await ctx.EnvoyerAsync(s, officine);
        var oubliee = await ctx.EnvoyerAsync(s, officine);

        var depot = Assert.Single(Lignes("objet_id = @o AND operation = 'ordonnance_deposee'", ("o", transmise.Id)));
        Assert.Equal(("patient", "depot_ordonnance", officine.Id), (depot.Origine, depot.Motif, depot.Destinataire));

        var ids = ctx.Sortants("ordonnance", transmise.Id).Select(e => e.Id).ToList();
        await ctx.Depot.TransactionAsync(async tx => await ctx.DepotOrd.AccuserAsync(tx, ids, ctx.Horloge.GetUtcNow(), default), default);
        var envoi = Assert.Single(Lignes("objet_id = @o AND operation = 'ordonnance_transmise'", ("o", transmise.Id)));
        Assert.Equal(("relais", "accuse_central", "central"), (envoi.Origine, envoi.Motif, envoi.Destinataire));

        ctx.Horloge.Avancer(TimeSpan.FromDays(8));
        await ctx.Entretien.ExecuterAsync(default);
        var purge = Assert.Single(Lignes("objet_id = @o AND operation = 'ordonnance_photos_effacees'", ("o", oubliee.Id)));
        Assert.Equal(("entretien", "conservation_7_jours"), (purge.Origine, purge.Motif));
    }

    [FactBase]
    public async Task Le_role_applicatif_ecrit_le_carnet_sans_pouvoir_le_lire_ni_le_purger_par_defaut()
    {
        using var cx = new NpgsqlConnection(Base.ConnexionApplicative);
        cx.Open();
        foreach (var sql in new[] { "SELECT count(*) FROM journal_operation", "UPDATE journal_operation SET motif = 'x'", "DELETE FROM journal_operation", "TRUNCATE journal_operation", "UPDATE reglage_carnet SET purge_active = true" })
        {
            using var c = new NpgsqlCommand(sql, cx);
            var e = Assert.Throws<PostgresException>(() => c.ExecuteNonQuery());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, e.SqlState);
        }
        Assert.Equal(0, await new DepotPatient(fixture.Source).PurgerCarnetAsync(default));
        Assert.False(Base.Scalaire<bool>("SELECT purge_active FROM reglage_carnet WHERE id = 1"));
        Assert.Equal(6, Base.Scalaire<short>("SELECT conservation_annees FROM reglage_carnet WHERE id = 1"));
    }
}
