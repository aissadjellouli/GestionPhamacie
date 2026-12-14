using Pharma.Infrastructure.Patients;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Droit d'accès (script 243) sur une vraie base, revue du 2026-12-14 : le document remis à une personne ne montre jamais les médicaments
/// d'un autre patient qu'elle a seulement récupérés (« remis à ») ; ses propres ventes gardent leurs produits.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class DroitAccesProduitsSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Les_produits_d_une_vente_recuperee_pour_un_autre_patient_ne_sont_pas_communiques()
    {
        var d = copie.Donnees;
        var employe = await d.UtilisateurAsync();
        var personne = await d.PatientAsync();
        var autre = await d.PatientAsync();
        var sienne = await d.VenteValideeAsync(employe, personne, 50m);
        await d.LignePrestationAsync(sienne, 50m);
        var recuperee = await d.VenteValideeAsync(employe, autre, 70m);
        await d.LignePrestationAsync(recuperee, 70m);
        await d.ExecuterAsync("UPDATE vente SET remis_a_patient_id = @p WHERE id = @v", ("p", personne), ("v", recuperee));

        var donnees = await new DemandesDroitsPersonnesSql(copie.Source).DonneesAsync(personne);
        var ventes = donnees!.Sections.Single(s => s.Titre == "Ventes (patient, personne qui récupère ou bénéficiaire)");
        var produits = ventes.Colonnes.ToList().IndexOf("Produits");
        var role = ventes.Colonnes.ToList().IndexOf("Rôle");
        Assert.Equal(2, ventes.Lignes.Count);
        Assert.Contains("Prestation Essai", ventes.Lignes.Single(l => l[role] == "patient")[produits]);
        var autreLigne = ventes.Lignes.Single(l => l[role] == "remis à");
        Assert.DoesNotContain("Prestation Essai", autreLigne[produits]);
        Assert.StartsWith("non communiqués", autreLigne[produits]);
    }
}
