using System.Security.AccessControl;
using System.Security.Principal;
using Pharma.Api.Securite;
using Pharma.Infrastructure.Offre;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Droits propres de la clé de l'offre (décision du titulaire du 2026-11-29) : construction du descripteur de sécurité CNG (« Security Descr »)
/// pour le compte virtuel du service de l'API, commandes --autoriser-cle-serveur et --retirer-cle-serveur, appel par passer-api-compte-service.ps1.
/// Aucun essai sur une vraie clé : seuls les octets du descripteur sont construits et relus.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class DescripteurCleServeurTests
{
    // SID d'un compte de service virtuel (S-1-5-80-…) : valeur d'essai, ne correspond à aucun compte réel
    private static readonly SecurityIdentifier Service = new("S-1-5-80-1111111111-2222222222-3333333333-4444444444-5555555555");
    private static readonly SecurityIdentifier AutreService = new("S-1-5-80-9999999999-8888888888-7777777777-6666666666-5555555555");
    private static readonly SecurityIdentifier Systeme = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    private static IReadOnlyList<CommonAce> Aces(byte[] descripteur) =>
        new RawSecurityDescriptor(descripteur, 0).DiscretionaryAcl!.Cast<GenericAce>().OfType<CommonAce>().ToList();

    [Fact]
    public void Le_descripteur_de_base_garde_SYSTEM_et_Administrateurs_seulement()
    {
        var octets = DescripteurCleServeur.Construire();
        var sd = new RawSecurityDescriptor(octets, 0);
        Assert.True(sd.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected));   // « P » : n'hérite de rien
        var aces = Aces(octets);
        Assert.Equal(2, aces.Count);
        Assert.All(aces, a => Assert.Equal(AceQualifier.AccessAllowed, a.AceQualifier));
        Assert.Contains(aces, a => a.SecurityIdentifier == Systeme && a.AccessMask == unchecked((int)0x10000000));   // GA
        Assert.Contains(aces, a => a.SecurityIdentifier == Admins && a.AccessMask == unchecked((int)0x10000000));
        Assert.Equal(octets, Octets(new RawSecurityDescriptor(DescripteurCleServeur.DroitsDeBase)));              // même forme qu'avant la décision
        Assert.Empty(DescripteurCleServeur.ComptesAutorises(octets));
    }

    [Fact]
    public void Le_compte_du_service_recoit_lecture_et_usage_sans_ecriture_et_rien_d_autre_ne_change()
    {
        var octets = DescripteurCleServeur.Construire([Service]);
        var aces = Aces(octets);
        Assert.Equal(3, aces.Count);
        var ace = Assert.Single(aces, a => a.SecurityIdentifier == Service);
        Assert.Equal(AceQualifier.AccessAllowed, ace.AceQualifier);
        Assert.Equal(DescripteurCleServeur.LectureEtUsage, ace.AccessMask);   // GENERIC_READ seulement
        Assert.Equal(0, ace.AccessMask & 0x40000000);                          // pas GENERIC_WRITE
        Assert.Equal(0, ace.AccessMask & 0x10000000);                          // pas GENERIC_ALL
        Assert.Equal(0, ace.AccessMask & 0x00040000);                          // pas WRITE_DAC
        Assert.Equal(AceFlags.None, ace.AceFlags);
        Assert.Contains(aces, a => a.SecurityIdentifier == Systeme && a.AccessMask == unchecked((int)0x10000000));
        Assert.Contains(aces, a => a.SecurityIdentifier == Admins && a.AccessMask == unchecked((int)0x10000000));
        Assert.True(new RawSecurityDescriptor(octets, 0).ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected));
        Assert.True(DescripteurCleServeur.Autorise(octets, Service));
        Assert.False(DescripteurCleServeur.Autorise(octets, AutreService));
        Assert.Equal([Service], DescripteurCleServeur.ComptesAutorises(octets));
    }

    [Fact]
    public void Autoriser_est_idempotent_et_ne_donne_le_droit_qu_au_compte_demande()
    {
        var une = DescripteurCleServeur.Autoriser(DescripteurCleServeur.Construire(), Service);
        var deux = DescripteurCleServeur.Autoriser(une, Service);
        Assert.Equal(une, deux);
        Assert.Equal(une, DescripteurCleServeur.Construire([Service]));
        Assert.Equal(3, Aces(deux).Count);
        // Un autre compte s'ajoute à côté, sans toucher au premier
        var tous = DescripteurCleServeur.Autoriser(deux, AutreService);
        Assert.Equal(4, Aces(tous).Count);
        Assert.True(DescripteurCleServeur.Autorise(tous, Service));
        Assert.True(DescripteurCleServeur.Autorise(tous, AutreService));
        // SYSTEM et Administrateurs : rien à ajouter, rien n'est retiré
        Assert.Equal(une, DescripteurCleServeur.Autoriser(une, Systeme));
        Assert.Equal(une, DescripteurCleServeur.Autoriser(une, Admins));
    }

    [Fact]
    public void Retirer_ramene_au_descripteur_de_base_et_ne_retire_jamais_SYSTEM_ni_les_Administrateurs()
    {
        var base_ = DescripteurCleServeur.Construire();
        var avec = DescripteurCleServeur.Construire([Service, AutreService]);
        var sans = DescripteurCleServeur.Retirer(avec, Service);
        Assert.False(DescripteurCleServeur.Autorise(sans, Service));
        Assert.True(DescripteurCleServeur.Autorise(sans, AutreService));
        Assert.Equal(base_, DescripteurCleServeur.Retirer(sans, AutreService));
        Assert.Equal(base_, DescripteurCleServeur.Retirer(base_, Service));   // idempotent
        Assert.Throws<InvalidOperationException>(() => DescripteurCleServeur.Retirer(avec, Systeme));
        Assert.Throws<InvalidOperationException>(() => DescripteurCleServeur.Retirer(avec, Admins));
    }

    [Theory]
    [InlineData("S-1-1-0")]                          // Tout le monde
    [InlineData("S-1-5-11")]                         // Utilisateurs authentifiés
    [InlineData("S-1-5-32-545")]                     // Utilisateurs
    [InlineData("S-1-5-32-546")]                     // Invités
    [InlineData("S-1-5-7")]                          // Anonyme
    [InlineData("S-1-5-2")]                          // Accès réseau
    [InlineData("S-1-5-4")]                          // Ouverture de session interactive
    [InlineData("S-1-2-0")]                          // Local
    [InlineData("S-1-5-21-1-2-3-513")]               // Utilisateurs du domaine
    [InlineData("S-1-5-21-1-2-3-514")]               // Invités du domaine
    [InlineData("S-1-5-21-1-2-3-500")]               // Administrateur intégré
    [InlineData("S-1-5-21-1-2-3-501")]               // Invité intégré
    public void Un_groupe_ou_un_compte_large_est_refuse(string sid)
    {
        var compte = new SecurityIdentifier(sid);
        Assert.False(DescripteurCleServeur.CompteAcceptable(compte));
        var base_ = DescripteurCleServeur.Construire();
        Assert.Throws<InvalidOperationException>(() => DescripteurCleServeur.Autoriser(base_, compte));
        Assert.Throws<InvalidOperationException>(() => DescripteurCleServeur.Construire([compte]));
    }

    [Theory]
    [InlineData("S-1-5-80-1111111111-2222222222-3333333333-4444444444-5555555555")]   // compte de service virtuel
    [InlineData("S-1-5-19")]                                                            // Service local
    [InlineData("S-1-5-20")]                                                            // Service réseau
    [InlineData("S-1-5-21-1-2-3-1001")]                                                 // compte local ou de domaine individuel
    public void Un_compte_de_service_ou_individuel_est_accepte(string sid) =>
        Assert.True(DescripteurCleServeur.CompteAcceptable(new SecurityIdentifier(sid)));

    [Fact]
    public void Un_descripteur_sans_liste_de_controle_d_acces_est_refuse_sans_rien_changer()
    {
        var sd = new RawSecurityDescriptor(ControlFlags.None, Systeme, null, null, null);
        Assert.Throws<InvalidOperationException>(() => DescripteurCleServeur.Autoriser(Octets(sd), Service));
    }

    private static byte[] Octets(RawSecurityDescriptor sd)
    {
        var octets = new byte[sd.BinaryLength];
        sd.GetBinaryForm(octets, 0);
        return octets;
    }

    // ---- Commande de l'API ------------------------------------------------------------------------------------------

    private sealed class CleEspion : ICleServeurLocale
    {
        public List<string> Appels { get; } = [];
        public bool Existe { get; set; } = true;
        public byte[]? ClePublique() => null;
        public byte[]? Signer(byte[] donnees) => null;
        public InfoCleServeur? Lire() => Existe ? new InfoCleServeur("Fournisseur d'essai", false, new string('a', 64), false) : null;
        public InfoCleServeur CreerSiAbsente() => CreerSiAbsente(null);
        public InfoCleServeur CreerSiAbsente(string? compteAutorise)
        {
            Appels.Add("creer:" + compteAutorise);
            var creee = !Existe;
            Existe = true;
            return new InfoCleServeur("Fournisseur d'essai", false, new string('a', 64), creee);
        }
        public void AutoriserCompte(string compte) => Appels.Add("autoriser:" + compte);
        public void RetirerCompte(string compte) => Appels.Add("retirer:" + compte);
    }

    private static (int Code, string Sortie, string Erreurs, CleEspion Cle) Lancer(CleEspion? cle, params string[] args)
    {
        cle ??= new CleEspion();
        var sortie = new StringWriter();
        var erreurs = new StringWriter();
        return (ConsoleCleServeur.Executer(args, cle, sortie, erreurs), sortie.ToString(), erreurs.ToString(), cle);
    }

    [Fact]
    public void La_commande_autoriser_donne_le_droit_a_un_seul_compte_sur_la_cle_existante()
    {
        const string compte = @"NT SERVICE\PharmaOfficine API";
        Assert.True(ConsoleCleServeur.Concerne([ConsoleCleServeur.ArgumentAutoriser, compte]));
        Assert.True(ConsoleCleServeur.Concerne([ConsoleCleServeur.ArgumentRetirer, compte]));
        var (code, sortie, erreurs, cle) = Lancer(null, ConsoleCleServeur.ArgumentAutoriser, compte);
        Assert.Equal(0, code);
        Assert.Equal([$"autoriser:{compte}"], cle.Appels);
        Assert.Contains("PharmaOfficine API", sortie);
        Assert.Empty(erreurs);
    }

    [Fact]
    public void La_commande_retirer_enleve_le_droit_du_compte()
    {
        var (code, _, _, cle) = Lancer(null, ConsoleCleServeur.ArgumentRetirer, "compte.essai");
        Assert.Equal(0, code);
        Assert.Equal(["retirer:compte.essai"], cle.Appels);
    }

    [Fact]
    public void La_creation_pose_le_droit_des_la_creation_et_une_cle_existante_le_recoit_ensuite()
    {
        var (code, sortie, _, cle) = Lancer(new CleEspion { Existe = false }, ConsoleCleServeur.ArgumentCreer, ConsoleCleServeur.ArgumentAutoriser, "compte.essai");
        Assert.Equal(0, code);
        Assert.Equal(["creer:compte.essai"], cle.Appels);   // clé créée : le droit est dans le descripteur de création, pas de seconde écriture
        Assert.Contains("créée", sortie);
        var (code2, _, _, cle2) = Lancer(new CleEspion { Existe = true }, ConsoleCleServeur.ArgumentCreer, ConsoleCleServeur.ArgumentAutoriser, "compte.essai");
        Assert.Equal(0, code2);
        Assert.Equal(["creer:compte.essai", "autoriser:compte.essai"], cle2.Appels);   // clé existante gardée, droit ajouté
        var (code3, _, _, cle3) = Lancer(new CleEspion { Existe = false }, ConsoleCleServeur.ArgumentCreer);
        Assert.Equal(0, code3);
        Assert.Equal(["creer:"], cle3.Appels);               // sans compte : comme avant
    }

    [Theory]
    [InlineData("--autoriser-cle-serveur")]
    [InlineData("--retirer-cle-serveur")]
    [InlineData("--autoriser-cle-serveur", "--creer-cle-serveur")]
    [InlineData("--autoriser-cle-serveur", "a", "--retirer-cle-serveur", "b")]
    public void Sans_compte_ou_avec_deux_comptes_la_commande_est_refusee_et_rien_n_est_change(params string[] args)
    {
        var (code, _, erreurs, cle) = Lancer(null, args);
        Assert.Equal(1, code);
        Assert.Contains("Usage", erreurs);
        Assert.Empty(cle.Appels);
    }

    [Fact]
    public void Un_refus_de_la_cle_est_rendu_proprement_sans_trace_d_appel_interne()
    {
        var cle = new CleRefusant();
        var sortie = new StringWriter();
        var erreurs = new StringWriter();
        Assert.Equal(1, ConsoleCleServeur.Executer([ConsoleCleServeur.ArgumentAutoriser, "Tout le monde"], cle, sortie, erreurs));
        Assert.Contains("Refusé : compte refusé pour l'essai", erreurs.ToString());
    }

    private sealed class CleRefusant : ICleServeurLocale
    {
        public byte[]? ClePublique() => null;
        public byte[]? Signer(byte[] donnees) => null;
        public InfoCleServeur? Lire() => null;
        public InfoCleServeur CreerSiAbsente() => throw new InvalidOperationException("création refusée pour l'essai");
        public void AutoriserCompte(string compte) => throw new InvalidOperationException("compte refusé pour l'essai");
    }

    // ---- Script du compte de service ---------------------------------------------------------------------------------

    [Fact]
    public void Le_script_du_compte_de_service_appelle_la_commande_et_la_retire_avec_Annuler()
    {
        var racine = BaseJetableM4.RacineDepot();
        var script = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Outils", "PasserApiCompteService.cs"));
        Assert.Contains("CommandeCleApiAsync(\"--autoriser-cle-serveur\", compte)", script);
        Assert.Contains("CommandeCleApiAsync(\"--retirer-cle-serveur\", compte)", script);
        Assert.Contains("a.Texte(\"DossierApi\", \"C:\\\\Program Files\\\\Tracodex\\\\Api\")", script);
        var annuler = script[script.IndexOf("if (annuler)", StringComparison.Ordinal)..];
        annuler = annuler[..annuler.IndexOf("== Compte du service", StringComparison.Ordinal)];
        Assert.Contains("RetirerDescripteurCleOffreAsync", annuler);
        Assert.Contains("DonnerDescripteurCleOffreAsync", script[script.IndexOf("droits des journaux", StringComparison.Ordinal)..]);
        // Le droit est posé AVANT le changement de compte du service (aucune coupure)
        Assert.True(script.LastIndexOf("await DonnerDescripteurCleOffreAsync()", StringComparison.Ordinal) < script.IndexOf("ConfigurerCompteAsync(c, service, compte, ct)", StringComparison.Ordinal));
        // La clé n'est jamais touchée sans administrateur ni sans -WhatIf respecté
        Assert.Contains("ExigerAdministrateur(simulation", script);
        Assert.Contains("if (simulation) { Simule(", script);
        // Les commandes sont portées par l'API (jamais de SDDL ni d'icacls sur la clé elle-même dans l'outil)
        Assert.DoesNotContain("Security Descr", script.Replace("propriété CNG « Security Descr »", ""));
        var api = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Api", "Securite", "ConsoleCleServeur.cs"));
        Assert.Contains("--autoriser-cle-serveur", api);
        Assert.Contains("--retirer-cle-serveur", api);
    }

    [Fact]
    public void La_creation_de_la_cle_construit_son_descripteur_par_DescripteurCleServeur_et_la_commande_relit_la_cle_apres_ecriture()
    {
        var cng = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Infrastructure", "Offre", "CleServeur.cs"));
        Assert.Contains("DescripteurCleServeur.Construire(", cng);
        Assert.Contains("ResoudreCompte(compteAutorise)", cng);                                   // compte contrôlé avant de créer la clé
        Assert.Contains("DescripteurCleServeur.Autoriser(actuel, sid)", cng);
        Assert.Contains("DescripteurCleServeur.Retirer(actuel, sid)", cng);
        Assert.Contains("cle.GetProperty(ProprieteDescripteur, DaclSecurityInformation)", cng);   // relu avant (compléter) et après (contrôler)
        Assert.DoesNotContain("OverwriteExistingKey", cng.Replace("jamais OverwriteExistingKey", ""));
    }
}
