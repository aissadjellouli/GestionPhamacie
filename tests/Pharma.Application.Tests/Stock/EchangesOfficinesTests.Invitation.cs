using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// H2-7 (« go all H2 » du 2026-12-11, script central 128, Q9) : invitation d'une pharmacie hors Tracodex depuis la fiche d'un confrère :
/// droit stock.echanger, fiche invitable seulement, wilaya obligatoire, téléphone de l'officine confirmé, données de l'officine seulement,
/// statuts du central, journal.
/// </summary>
public partial class EchangesOfficinesTests
{
    private sealed class CentralInvitationFaux : IClientInvitationLegere
    {
        public string Statut = "ok";
        public bool Panne;
        public InvitationAEnvoyer? Recue;

        public Task<string> InviterAsync(string adresse, InvitationAEnvoyer invitation, CancellationToken ct = default)
        {
            if (Panne) throw new HttpRequestException("panne");
            Recue = invitation;
            return Task.FromResult(Statut);
        }
    }

    private static (InviterConfrere Cas, Faux Base, CentralInvitationFaux Central, JournalEspion Journal) Invitation()
    {
        var b = new Faux();
        b.Confreres[20] = new(20, " Pharmacie des Roses ", "Dr Personne", "1 rue", "16", "Alger", 5, "Bab El Oued", "021 00 00 20", "perso@exemple.invalid",
            false, "note privée", true);
        var central = new CentralInvitationFaux();
        var journal = new JournalEspion();
        return (new InviterConfrere(b, central, SyncReseau(), new CertificatReseau(true), new Horloge(), new Droits(), journal), b, central, journal);
    }

    [Fact]
    public async Task Invitation_envoie_seulement_les_donnees_de_l_officine_et_journalise()
    {
        var (cas, _, central, journal) = Invitation();
        Assert.Contains("Invitation envoyée", await cas.ExecuterAsync(20, null, true, Assistant));
        Assert.Equal(new InvitationAEnvoyer(20, "Pharmacie des Roses", "16", "Bab El Oued", "021 00 00 20"), central.Recue);
        Assert.Equal(["confrere_invite"], journal.Actions);
        Assert.DoesNotContain(journal.Details[0], d => d.Value is string s && (s.Contains("021") || s.Contains("Personne")));
    }

    [Fact]
    public async Task Invitation_refusee_sans_droit_sans_confirmation_ou_fiche_non_invitable()
    {
        var (cas, b, central, _) = Invitation();
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(20, null, true, Vendeur));
        Assert.Equal("telephone_officine", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(20, null, false, Assistant))).Champ);
        Assert.Equal("telephone", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(20, "appelez", true, Assistant))).Champ);
        b.Confreres[21] = b.Confreres[20] with { Id = 21, WilayaCode = null };
        Assert.Equal("wilaya", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(21, null, true, Assistant))).Champ);
        foreach (var autre in new[]
                 {
                     b.Confreres[20] with { Id = 22, EquipeTracodex = true }, b.Confreres[20] with { Id = 23, OfficineReseau = Guid.NewGuid() },
                     b.Confreres[20] with { Id = 24, OfficineLegere = true, RelationEtat = "acceptee" }, b.Confreres[20] with { Id = 25, RelationEtat = "refusee" },
                     b.Confreres[20] with { Id = 26, Actif = false },
                 })
        {
            b.Confreres[autre.Id] = autre;
            await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(autre.Id, null, true, Assistant));
        }
        Assert.Null(central.Recue);
    }

    [Theory]
    [InlineData("deja", "déjà été invitée", false)]
    [InlineData("limite", "10 invitations par jour", true)]
    [InlineData("wilaya", "Wilaya inconnue", true)]
    public async Task Statuts_du_central(string statut, string message, bool refus)
    {
        var (cas, _, central, journal) = Invitation();
        central.Statut = statut;
        if (refus) Assert.Contains(message, (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(20, null, true, Assistant))).Message);
        else Assert.Contains(message, await cas.ExecuterAsync(20, null, true, Assistant));
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task Central_injoignable_message_clair()
    {
        var (cas, _, central, journal) = Invitation();
        central.Panne = true;
        Assert.Contains("injoignable", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(20, " 0550 12 34 56 ", true, Assistant))).Message);
        Assert.Empty(journal.Actions);
    }
}
