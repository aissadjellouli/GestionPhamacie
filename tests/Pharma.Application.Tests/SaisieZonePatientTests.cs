using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Caisse, zone patient (2026-12-14) : une saisie validée par Entrée dans la recherche du patient n'est renvoyée à la zone produit que
/// si elle a la forme d'un code produit (EAN-13, EAN-8, Data Matrix GS1, QR du volet Chifa) ; jamais un n° d'assuré, un téléphone ou un nom.
/// </summary>
public class SaisieZonePatientTests
{
    private const string Gs = "\u001d";

    [Theory]
    // EAN-13 et EAN-8 (exactement 13 ou 8 chiffres ; espaces autour ignorés)
    [InlineData("6130000000011")]
    [InlineData("3400930000001")]
    [InlineData(" 6130000000011 ")]
    [InlineData("12345678")]
    // Data Matrix GS1 : « 01 » + GTIN de 14 chiffres suivi d'autres données
    [InlineData("01061300000000111729042610P8831")]
    [InlineData("010613000000004217280322240REF10MB07")]
    // Data Matrix GS1 : séparateur GS, même court ou avec des lettres
    [InlineData("0106130000000042" + "10MB07" + Gs + "240REF17280322")]
    [InlineData("10ABC" + Gs + "21XYZ")]
    // Data Matrix GS1 : préfixe d'identification « ]d2 »
    [InlineData("]d201061300000000111729042610P8831")]
    // QR du volet Chifa (champs séparés par « ; »)
    [InlineData("690755008888;02;2026-12-01;123456;CNAS;A1")]
    public void Un_code_produit_est_renvoye_a_la_zone_produit(string saisie) =>
        Assert.True(SaisieZonePatient.EstCodeProduit(saisie));

    [Theory]
    // N° d'assuré réel (docs/chifa.md) : 12 chiffres, avec ou sans suffixe « /NN »
    [InlineData("690755008888")]
    [InlineData("690755008888/02")]
    [InlineData("690755007777/80")]
    [InlineData("690755003842 / 01")]
    [InlineData("690755003842/1")]
    // Autres formes des données : 9 chiffres, lettres-lettres-chiffre
    [InlineData("123546789")]
    [InlineData("AB-CD-1")]
    // Téléphone, noms, recherche courte
    [InlineData("0550123456")]
    [InlineData("+213550123456")]
    [InlineData("amo")]
    [InlineData("Benali")]
    [InlineData("Benali Ahmed")]
    // Longueurs voisines des EAN : jamais renvoyées
    [InlineData("1234567")]
    [InlineData("123456789012345")]
    [InlineData("12345678901234")]
    // 13 ou 8 caractères avec une lettre
    [InlineData("613000000001A")]
    [InlineData("1234567A")]
    // « 01 » + 14 chiffres seulement (16 caractères), ou « 01 » suivi de moins de 14 chiffres
    [InlineData("0106130000000011")]
    [InlineData("0106130000ABCD1729042610P8831")]
    // « ; » dans un texte court (jamais pris pour un volet)
    [InlineData("Benali;Ahmed")]
    // Vide
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Un_n_d_assure_un_telephone_ou_un_nom_reste_dans_la_zone_patient(string? saisie) =>
        Assert.False(SaisieZonePatient.EstCodeProduit(saisie));
}
