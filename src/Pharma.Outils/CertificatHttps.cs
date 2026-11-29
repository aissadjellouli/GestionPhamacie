using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// Met l'API de la pharmacie en HTTPS sur le réseau, avec UNE seule autorité de certification pour toute la pharmacie (script livré certificat_https.ps1).
/// Quatre modes : PRINCIPAL (par défaut : autorité, certificat du PC, appsettings.Https.json, export public, pare-feu), -CertificatPourAutrePc (certificat du
/// 2e serveur ou du PC de secours, en PFX), -Importer (sur cet autre PC), -RestaurerAutorite (PFX du coffre). Les phrases de passe sont saisies à l'écran,
/// jamais en paramètre, jamais écrites ni journalisées ; la clé importée dans le magasin Windows est NON exportable. -WhatIf : rien n'est écrit.
/// </summary>
public sealed class CertificatHttps : CommandeOutil
{
    private const int LongueurPhraseMin = 12;

    public override string Nom => "certificat_https";
    public override IReadOnlyList<string> Parametres =>
    [
        "DossierApi", "DossierExport", "FichierSauvegardeAutorite", "Adresses", "NomsSupplementaires", "AdressesSupplementaires", "CertificatPourAutrePc",
        "NomsAutrePc", "AdressesAutrePc", "FichierCertificat", "Importer", "RestaurerAutorite", "PortHttps", "PortHttp", "Magasin", "PareFeu", "WhatIf", "Confirm",
    ];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        try { return await new Execution(a, c).LancerAsync(); }
        catch (Exception e) when (e is CryptographicException or UnauthorizedAccessException or IOException)
        {
            throw new ExceptionOutil($"Opération refusée par Windows : {e.Message}");
        }
    }

    private sealed class Execution
    {
        private readonly ArgumentsOutil _a;
        private readonly ContexteOutil _c;
        private readonly bool _simulation;
        private readonly bool _confirmer;
        private readonly string _magasin;
        private readonly string _store;
        private readonly string _etiquette;
        private readonly int _portHttps;
        private readonly int _portHttp;
        private readonly string _dossierApi;

        public Execution(ArgumentsOutil a, ContexteOutil c)
        {
            _a = a;
            _c = c;
            _simulation = a.Drapeau("WhatIf");
            _confirmer = a.Drapeau("Confirm");
            _magasin = a.Texte("Magasin", "LocalMachine");
            if (_magasin is not ("LocalMachine" or "CurrentUser")) throw new ExceptionOutil("Magasin : LocalMachine ou CurrentUser.");
            _store = $"Cert:\\{_magasin}\\My";
            _etiquette = _simulation ? "[SIMULATION] " : "";
            _portHttps = a.Entier("PortHttps", 5443);
            _portHttp = a.Entier("PortHttp", 5080);
            _dossierApi = a.Texte("DossierApi");
        }

        private static string Date(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        private void Ligne(string texte) => _c.Sortie.EcrireLigne(texte);
        private static string Cn(string sujet) => sujet[3..];

        private IReadOnlyList<X509Certificate2> Magasin(string nom = "My") => _c.Certificats.Lister(nom, _magasin);

        public Task<int> LancerAsync()
        {
            if (_a.Drapeau("RestaurerAutorite")) return Task.FromResult(Restaurer());
            if (_a.Drapeau("CertificatPourAutrePc")) return Task.FromResult(AutrePc());
            if (_a.Drapeau("Importer")) return Task.FromResult(Importer());
            return Task.FromResult(Principal());
        }

        // ---- Phrases de passe : toujours saisies à l'écran, jamais en paramètre, jamais écrites ----

        private string LirePhraseNouvelle(string invite)
        {
            var p1 = _c.Saisie.DemanderSecret(invite);
            if (p1.Length < LongueurPhraseMin) throw new ExceptionOutil($"La phrase de passe doit comporter {LongueurPhraseMin} caractères au moins : rien n'a été écrit.");
            var p2 = _c.Saisie.DemanderSecret("Saisir de nouveau la phrase de passe");
            if (!string.Equals(p1, p2, StringComparison.Ordinal)) throw new ExceptionOutil("Les deux saisies sont différentes : rien n'a été écrit.");
            return p1;
        }

        private static void ControlerDossierDeFichier(string chemin, string nomParametre)
        {
            var dossier = Path.GetDirectoryName(chemin);
            if (string.IsNullOrEmpty(dossier)) dossier = Directory.GetCurrentDirectory();
            if (!Directory.Exists(dossier)) throw new ExceptionOutil($"Dossier introuvable pour {nomParametre} : {dossier} (clé USB branchée ?).");
            if (!Path.GetExtension(chemin).Equals(".pfx", StringComparison.OrdinalIgnoreCase)) throw new ExceptionOutil($"{nomParametre} doit se terminer par .pfx : {chemin}");
        }

        // ---- Ancienne autorité « par PC » : détectée et signalée, jamais supprimée ----

        private void SignalerAncienneAutorite()
        {
            var anciennes = new List<(string Magasin, string Empreinte)>();
            foreach (var emplacement in new[] { "My", "Root" })
                foreach (var cert in Magasin(emplacement).Where(x => x.Subject == FabriqueCertificats.SujetAutoriteAncienne))
                    anciennes.Add((emplacement, cert.Thumbprint));
            if (anciennes.Count == 0) return;
            _c.Avertissement($"Ancienne autorité « par PC » trouvée sur ce PC ({anciennes.Count} certificat(s) « {Cn(FabriqueCertificats.SujetAutoriteAncienne)} ») : empreintes " +
                string.Join(" ; ", anciennes.Select(x => $"{x.Magasin} {x.Empreinte}")) +
                $". Elle n'est PAS supprimée et ne sert plus : le certificat du serveur est désormais signé par l'autorité unique « {Cn(FabriqueCertificats.SujetAutorite)} ». Procédure : " +
                "(1) installer la nouvelle autorité (autorite-pharmacie.crt) sur les postes et téléphones ; " +
                $"(2) quand tous fonctionnent, retirer l'ancienne à la main, sur ce PC : Get-ChildItem Cert:\\{_magasin}\\My | Where-Object Subject -eq '{FabriqueCertificats.SujetAutoriteAncienne}' | Remove-Item, " +
                "et sur chaque poste : certutil -delstore Root \"PharmaOfficine Autorite locale\" (docs/mise-en-production.md, « Ancienne autorité par PC »).");
        }

        // ---- Configuration de l'API et pare-feu (communs au mode PRINCIPAL et au mode -Importer) ----

        private void EcrireConfigurationApi()
        {
            // Aucun secret : le certificat est lu dans le magasin Windows.
            // http : « localhost » = 127.0.0.1 et [::1], ce PC seulement. https : tout le réseau.
            var config = new
            {
                Kestrel = new
                {
                    Endpoints = new
                    {
                        Http = new { Url = $"http://localhost:{_portHttp}" },
                        Https = new
                        {
                            Url = $"https://0.0.0.0:{_portHttps}",
                            Certificate = new { Subject = "PharmaOfficine Mobile", Store = "My", Location = _magasin, AllowInvalid = true },
                        },
                    },
                },
            };
            var fichier = Path.Combine(_dossierApi, "appsettings.Https.json");
            var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            if (_simulation) { Ligne($"{_etiquette}Configuration qui serait écrite dans {fichier} :"); Ligne(json); }
            else { File.WriteAllText(fichier, json, new UTF8Encoding(false)); Ligne($"Configuration écrite : {fichier}"); }
        }

        private void RegleDuPareFeu()
        {
            if (_a.Drapeau("PareFeu"))
            {
                var nom = $"Tracodex API (https {_portHttps})";
                string[] noms = [nom, $"PharmaOfficine API (https {_portHttps})", $"PharmaOfficine scanner mobile (https {_portHttps})"];
                var anciennes = _c.PareFeu.Regles().Where(r => noms.Contains(r.Nom, StringComparer.OrdinalIgnoreCase)).ToList();
                if (_simulation) Ligne($"{_etiquette}Pare-feu : {anciennes.Count} règle(s) « {nom} » remplacée(s) par une règle unique (port {_portHttps}, profil Privé).");
                else
                {
                    foreach (var n in noms) _c.PareFeu.Supprimer(n);
                    _c.PareFeu.AjouterEntrante(nom, _portHttps, null, "API Tracodex Officine en https (scripts/certificat_https.ps1)");
                    Ligne($"Pare-feu : port {_portHttps} ouvert (profil Privé).");
                }
            }
            foreach (var r in _c.PareFeu.Regles().Where(r => r.Entrante && r.Active && r.Autorise && OutilsPareFeu.PortOuvert(r, _portHttp)))
                _c.Avertissement($"Le pare-feu ouvre encore le port {_portHttp} (règle « {r.Nom} »). Une fois tous les postes en https, la désactiver : Disable-NetFirewallRule -DisplayName '{r.Nom}'");
        }

        /// <summary>Retire les anciens certificats de serveur du même sujet, APRÈS la mise en place du nouveau (jamais deux certificats pour Kestrel).</summary>
        private void RetirerAnciensCertificatsServeur(string empreinteAGarder)
        {
            var autres = Magasin().Where(x => x.Subject == FabriqueCertificats.SujetServeur && x.Thumbprint != empreinteAGarder).ToList();
            if (autres.Count > 0 && OutilsPareFeu.Autorise(_c, _simulation, _confirmer, $"{autres.Count} ancien(s) certificat(s) du serveur", "Supprimer"))
            {
                foreach (var x in autres) _c.Certificats.Retirer(x.Thumbprint, "My", _magasin);
                Ligne($"{autres.Count} ancien(s) certificat(s) du serveur retiré(s) du magasin.");
            }
        }

        // ---- Mode -RestaurerAutorite ----

        private int Restaurer()
        {
            var fichier = _a.Obligatoire("FichierSauvegardeAutorite");
            if (!File.Exists(fichier)) throw new ExceptionOutil($"Fichier de l'autorité introuvable : {fichier}");
            SignalerAncienneAutorite();
            var presentes = Magasin().Where(x => x.Subject == FabriqueCertificats.SujetAutorite).ToList();
            if (_simulation)
            {
                Ligne($"{_etiquette}L'autorité serait importée depuis {fichier} dans {_store} (clé non exportable), après saisie de la phrase de passe ({presentes.Count} autorité(s) déjà présente(s)).");
                Ligne("Simulation terminée : rien n'a été modifié.");
                return 0;
            }
            var phrase = _c.Saisie.DemanderSecret("Phrase de passe du fichier de l'autorité (coffre)");
            var lue = FabriqueCertificats.LirePfx(fichier, phrase);
            if (lue.Subject != FabriqueCertificats.SujetAutorite || !FabriqueCertificats.EstAutorite(lue))
                throw new ExceptionOutil($"Ce fichier n'est pas l'autorité de la pharmacie ({FabriqueCertificats.SujetAutorite}) : sujet lu « {lue.Subject} ».");
            if (!lue.HasPrivateKey) throw new ExceptionOutil("Le fichier ne contient pas la clé privée de l'autorité : il ne permettrait pas de signer.");
            if (lue.NotAfter <= _c.Systeme.Maintenant()) throw new ExceptionOutil($"L'autorité de ce fichier a expiré le {Date(lue.NotAfter)}.");
            var empreinte = FabriqueCertificats.Empreinte(lue);
            if (presentes.Any(x => x.Thumbprint == lue.Thumbprint)) Ligne("Cette autorité est déjà présente dans le magasin de ce PC : rien à faire.");
            else if (presentes.Count > 0)
                throw new ExceptionOutil($"Une autre autorité « {Cn(FabriqueCertificats.SujetAutorite)} » (empreinte {presentes[0].Thumbprint}) est déjà dans le magasin de ce PC. Rien n'est écrasé : vérifier laquelle est la bonne, puis retirer l'autre à la main.");
            else
            {
                _c.Certificats.Ajouter(File.ReadAllBytes(fichier), phrase, _magasin, null);
                Ligne($"Autorité importée dans {_store} (clé non exportable) : {lue.Thumbprint}, valable jusqu'au {Date(lue.NotAfter)}.");
            }
            Ligne($"Empreinte SHA-256 de l'autorité : {empreinte}");
            Ligne("Elle doit être identique à celle notée à la création et à celle des postes. Aucune réinstallation n'est nécessaire sur les postes.");
            Ligne("Suite : relancer ce script en mode principal (sans -FichierSauvegardeAutorite) pour créer le certificat de ce PC.");
            return 0;
        }

        // ---- Mode -CertificatPourAutrePc ----

        private static List<string> NomsUniques(IEnumerable<string> noms) =>
            noms.Where(n => !string.IsNullOrEmpty(n)).Select(n => n.Trim())
                .GroupBy(n => n.ToLowerInvariant()).Select(g => g.First()).OrderBy(n => n.ToLowerInvariant(), StringComparer.InvariantCultureIgnoreCase).ToList();

        private int AutrePc()
        {
            var nomsAutrePc = _a.Liste("NomsAutrePc");
            var adressesAutrePc = _a.Liste("AdressesAutrePc");
            var fichierCertificat = _a.Obligatoire("FichierCertificat");
            foreach (var x in adressesAutrePc) if (!FabriqueCertificats.EstAdresseIp(x)) throw new ExceptionOutil($"Adresse IP invalide : « {x} » (pour un nom, utiliser -NomsAutrePc).");
            foreach (var n in nomsAutrePc) if (string.IsNullOrWhiteSpace(n) || FabriqueCertificats.EstAdresseIp(n)) throw new ExceptionOutil($"Nom invalide : « {n} » (pour une adresse IP, utiliser -AdressesAutrePc).");
            if (nomsAutrePc.Count + adressesAutrePc.Count == 0) throw new ExceptionOutil("Rien n'est deviné : indiquer au moins un nom (-NomsAutrePc) ou une adresse (-AdressesAutrePc) de l'autre PC.");
            ControlerDossierDeFichier(fichierCertificat, "-FichierCertificat");
            if (Path.Exists(fichierCertificat)) throw new ExceptionOutil($"Le fichier existe déjà : {fichierCertificat} (rien n'est écrasé ; choisir un autre nom, par exemple avec la date).");
            var nomsAutre = NomsUniques(["localhost", "127.0.0.1", .. nomsAutrePc, .. adressesAutrePc]);
            Ligne($"{_etiquette}Noms et adresses du certificat de l'autre PC : {string.Join(", ", nomsAutre)}");
            SignalerAncienneAutorite();
            var autorite = Magasin().Where(x => x.Subject == FabriqueCertificats.SujetAutorite && x.NotAfter > _c.Systeme.Maintenant()).OrderByDescending(x => x.NotAfter).FirstOrDefault();
            if (autorite is null)
            {
                if (_simulation) _c.Avertissement($"Aucune autorité « {Cn(FabriqueCertificats.SujetAutorite)} » dans {_store} : ce mode se lance sur le PC principal (ou après -RestaurerAutorite).");
                else throw new ExceptionOutil($"Aucune autorité « {Cn(FabriqueCertificats.SujetAutorite)} » dans {_store} : lancer ce mode sur le PC principal (après le mode principal), ou après -RestaurerAutorite.");
            }
            else if (!autorite.HasPrivateKey) throw new ExceptionOutil($"L'autorité de {_store} n'a pas de clé privée : elle ne peut pas signer. Utiliser -RestaurerAutorite avec le PFX du coffre.");
            if (_simulation)
            {
                Ligne($"{_etiquette}Un certificat serait créé (825 jours), signé par l'autorité, puis exporté dans {fichierCertificat}, protégé par une phrase de passe saisie à l'écran.");
                Ligne("Simulation terminée : rien n'a été modifié.");
                return 0;
            }
            var phrase = LirePhraseNouvelle("Phrase de passe du fichier PFX de l'autre PC (12 caractères au moins)");
            var certificat = FabriqueCertificats.NouveauServeur(autorite!, nomsAutre, FabriqueCertificats.SujetServeur, FabriqueCertificats.JoursServeur);
            File.WriteAllBytes(fichierCertificat, certificat.Export(X509ContentType.Pfx, phrase));
            var relu = FabriqueCertificats.LirePfx(fichierCertificat, phrase);
            if (relu.Thumbprint != certificat.Thumbprint || !relu.HasPrivateKey) throw new ExceptionOutil($"Le fichier écrit n'est pas relisible : {fichierCertificat}");
            Ligne($"Certificat de l'autre PC écrit : {fichierCertificat} (valable jusqu'au {Date(certificat.NotAfter)}).");
            Ligne($"Noms et adresses du certificat : {FabriqueCertificats.Noms(certificat)}");
            Ligne("Copier ce fichier par clé USB (jamais par le réseau, jamais par courriel), puis sur l'autre PC : .\\certificat_https.ps1 -Importer -FichierCertificat <fichier> -DossierApi <dossier de l'API> -PareFeu");
            Ligne("La phrase de passe se transmet à part, oralement ou sur papier.");
            return 0;
        }

        // ---- Mode -Importer ----

        private int Importer()
        {
            var fichierCertificat = _a.Obligatoire("FichierCertificat");
            if (_dossierApi.Length == 0) throw new ExceptionOutil("Paramètre obligatoire manquant : -DossierApi.");
            if (!Path.Exists(_dossierApi)) throw new ExceptionOutil($"Dossier de l'API introuvable : {_dossierApi}");
            if (!File.Exists(fichierCertificat)) throw new ExceptionOutil($"Fichier du certificat introuvable : {fichierCertificat}");
            SignalerAncienneAutorite();
            if (_simulation)
            {
                Ligne($"{_etiquette}Le certificat de {fichierCertificat} serait importé dans {_store} (clé non exportable), après saisie de la phrase de passe ; les anciens certificats « {Cn(FabriqueCertificats.SujetServeur)} » seraient retirés ensuite.");
                Ligne($"{_etiquette}Aucune autorité ne serait créée sur ce PC.");
                EcrireConfigurationApi();
                RegleDuPareFeu();
                Ligne("");
                Ligne("Simulation terminée : rien n'a été modifié.");
                return 0;
            }
            var phrase = _c.Saisie.DemanderSecret("Phrase de passe du fichier du certificat");
            var lu = FabriqueCertificats.LirePfx(fichierCertificat, phrase);
            if (lu.Subject != FabriqueCertificats.SujetServeur) throw new ExceptionOutil($"Ce fichier n'est pas un certificat de serveur de la pharmacie ({FabriqueCertificats.SujetServeur}) : sujet lu « {lu.Subject} ».");
            if (FabriqueCertificats.EstAutorite(lu)) throw new ExceptionOutil("Ce fichier est une autorité : pour l'importer, utiliser -RestaurerAutorite.");
            if (!lu.HasPrivateKey) throw new ExceptionOutil("Le fichier ne contient pas la clé privée du certificat.");
            if (lu.NotAfter <= _c.Systeme.Maintenant()) throw new ExceptionOutil($"Ce certificat a expiré le {Date(lu.NotAfter)} : en générer un nouveau sur le principal (-CertificatPourAutrePc).");
            if (lu.Issuer != FabriqueCertificats.SujetAutorite) _c.Avertissement($"Ce certificat n'est pas signé par « {Cn(FabriqueCertificats.SujetAutorite)} » (émetteur lu : {lu.Issuer}) : les postes risquent de le refuser.");
            var sanTexte = FabriqueCertificats.Noms(lu);
            List<string> nomsLocaux = [OutilsSecondServeur.NomOrdinateur(_c), .. _c.Systeme.AdressesIPv4()];
            if (!nomsLocaux.Any(n => n.Length > 0 && sanTexte.Contains(n, StringComparison.OrdinalIgnoreCase)))
                _c.Avertissement($"Ni le nom ni aucune adresse de ce PC ne figure dans le certificat ({sanTexte}). Les postes ne pourront le joindre que par un nom ou une adresse listé(e).");
            Ligne($"Noms et adresses du certificat : {sanTexte}");
            if (Magasin().Any(x => x.Thumbprint == lu.Thumbprint)) Ligne($"Ce certificat est déjà dans le magasin de ce PC : réutilisé ({lu.Thumbprint}).");
            else
            {
                _c.Certificats.Ajouter(File.ReadAllBytes(fichierCertificat), phrase, _magasin, "PharmaOfficine serveur importé");
                Ligne($"Certificat importé dans {_store} (clé non exportable) : {lu.Thumbprint}, valable jusqu'au {Date(lu.NotAfter)}.");
            }
            RetirerAnciensCertificatsServeur(lu.Thumbprint);
            EcrireConfigurationApi();
            RegleDuPareFeu();
            Ligne("");
            Ligne($"Redémarrez le service « Tracodex API » s'il tourne (sur le 2e serveur et le PC de secours il est arrêté tant qu'il n'y a pas de bascule), puis, après une bascule, ouvrez : https://<nom ou adresse du certificat>:{_portHttps}/api/healthcheck");
            Ligne("Aucune autorité n'a été créée sur ce PC : les postes lui font confiance par l'autorité de la pharmacie déjà installée.");
            return 0;
        }

        // ---- Mode principal (par défaut) ----

        private int Principal()
        {
            var dossierExport = _a.Obligatoire("DossierExport");
            var fichierAutorite = _a.Texte("FichierSauvegardeAutorite");
            var adressesSup = _a.Liste("AdressesSupplementaires");
            var nomsSup = _a.Liste("NomsSupplementaires");
            if (_dossierApi.Length == 0) throw new ExceptionOutil("Paramètre obligatoire manquant : -DossierApi.");
            if (!Path.Exists(_dossierApi)) throw new ExceptionOutil($"Dossier de l'API introuvable : {_dossierApi}");
            foreach (var x in adressesSup) if (!FabriqueCertificats.EstAdresseIp(x)) throw new ExceptionOutil($"Adresse IP supplémentaire invalide : « {x} » (pour un nom, utiliser -NomsSupplementaires).");
            foreach (var n in nomsSup) if (string.IsNullOrWhiteSpace(n) || FabriqueCertificats.EstAdresseIp(n)) throw new ExceptionOutil($"Nom supplémentaire invalide : « {n} » (pour une adresse IP, utiliser -AdressesSupplementaires).");

            var adresses = _a.Liste("Adresses");
            if (adresses.Count == 0)
                adresses = [OutilsSecondServeur.NomOrdinateur(_c), .. _c.Systeme.AdressesIPv4().Where(ip => Regex.IsMatch(ip, @"^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)"))];
            // Liste finale, sans doublon : le poste lui-même (localhost, 127.0.0.1), la liste par défaut ou demandée, les ajouts
            var noms = NomsUniques(["localhost", "127.0.0.1", .. adresses, .. nomsSup, .. adressesSup]);
            Ligne($"{_etiquette}Noms et adresses du certificat : {string.Join(", ", noms)}");

            SignalerAncienneAutorite();

            // 1. Autorité unique de la pharmacie (réutilisée si elle existe déjà)
            var limite = _c.Systeme.Maintenant().AddMonths(1);
            var autorite = Magasin().Where(x => x.Subject == FabriqueCertificats.SujetAutorite && x.NotAfter > limite).OrderByDescending(x => x.NotAfter).FirstOrDefault();
            if (autorite is not null)
            {
                if (!autorite.HasPrivateKey) throw new ExceptionOutil($"L'autorité de {_store} n'a pas de clé privée : elle ne peut pas signer. Utiliser -RestaurerAutorite avec le PFX du coffre.");
                Ligne($"{_etiquette}Autorité de la pharmacie existante réutilisée : {autorite.Thumbprint}");
            }
            else
            {
                if (fichierAutorite.Length == 0)
                    throw new ExceptionOutil("Première exécution : l'autorité de la pharmacie doit être créée et sa clé sauvegardée. Préciser -FichierSauvegardeAutorite <chemin>.pfx " +
                        "(clé USB du coffre, différente de -DossierExport). Si le PC principal a été remplacé : -RestaurerAutorite avec le PFX du coffre.");
                ControlerDossierDeFichier(fichierAutorite, "-FichierSauvegardeAutorite");
                if (Path.Exists(fichierAutorite)) throw new ExceptionOutil($"Le fichier existe déjà : {fichierAutorite} (rien n'est écrasé ; pour utiliser ce fichier : -RestaurerAutorite).");
                var dossierPfx = Path.GetFullPath(Path.GetDirectoryName(fichierAutorite) is { Length: > 0 } d ? d : Directory.GetCurrentDirectory()).TrimEnd('\\');
                if (dossierPfx.Equals(Path.GetFullPath(dossierExport).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    throw new ExceptionOutil("Le PFX de l'autorité (clé privée, pour le coffre) ne doit pas être rangé avec le certificat public destiné aux postes : choisir un autre dossier que -DossierExport.");
                if (_simulation)
                    Ligne($"{_etiquette}L'autorité serait créée (valable 10 ans), sa clé sauvegardée dans {fichierAutorite} (phrase de passe saisie à l'écran), puis importée dans {_store} (clé non exportable).");
                else
                {
                    Ligne($"Création de l'autorité de la pharmacie. Le fichier {fichierAutorite} est LE SEUL exemplaire de sauvegarde de sa clé : le ranger au coffre.");
                    var phrase = LirePhraseNouvelle("Phrase de passe du fichier de l'autorité (12 caractères au moins, à conserver à part du fichier)");
                    var nouvelle = FabriqueCertificats.NouvelleAutorite(FabriqueCertificats.SujetAutorite);
                    var octets = nouvelle.Export(X509ContentType.Pfx, phrase);
                    File.WriteAllBytes(fichierAutorite, octets);
                    var relu = FabriqueCertificats.LirePfx(fichierAutorite, phrase);
                    if (relu.Thumbprint != nouvelle.Thumbprint || !relu.HasPrivateKey)
                        throw new ExceptionOutil($"Le fichier de sauvegarde écrit n'est pas relisible : {fichierAutorite} (l'autorité n'a PAS été importée ; supprimer ce fichier et recommencer).");
                    autorite = _c.Certificats.Ajouter(octets, phrase, _magasin, null);
                    Ligne($"Autorité créée et sauvegardée : {autorite.Thumbprint} ; clé non exportable dans {_store}.");
                }
            }

            // 2. Certificat de ce PC : réutilisé tant que l'autorité et la liste de noms/adresses sont les mêmes (marque dans le nom convivial)
            var san = string.Join(", ", noms);
            string? marque = null;
            if (autorite is not null)
            {
                var liste = SHA256.HashData(Encoding.UTF8.GetBytes(autorite.Thumbprint + "|" + string.Join(",", noms.Select(n => n.ToLowerInvariant()))));
                marque = "PharmaOfficine serveur " + Convert.ToHexStringLower(liste.AsSpan(0, 6));
            }
            var existants = Magasin().Where(x => x.Subject == FabriqueCertificats.SujetServeur).ToList();
            var valide = marque is null ? null
                : existants.Where(x => x.FriendlyName == marque && x.NotAfter > limite).OrderByDescending(x => x.NotAfter).FirstOrDefault();
            if (valide is not null)
            {
                RetirerAnciensCertificatsServeur(valide.Thumbprint);
                Ligne($"{_etiquette}Certificat du serveur existant réutilisé : {valide.Thumbprint}, valable jusqu'au {Date(valide.NotAfter)}");
            }
            else if (_simulation) Ligne($"{_etiquette}Un certificat du serveur serait créé, signé par l'autorité ({existants.Count} ancien(s) remplacé(s) ensuite) pour : {san}");
            else
            {
                var serveur = FabriqueCertificats.NouveauServeur(autorite!, noms, FabriqueCertificats.SujetServeur, FabriqueCertificats.JoursServeur);
                var phraseInterne = FabriqueCertificats.PhraseAleatoire();
                _c.Certificats.Ajouter(serveur.Export(X509ContentType.Pfx, phraseInterne), phraseInterne, _magasin, marque);
                RetirerAnciensCertificatsServeur(serveur.Thumbprint);
                Ligne($"Certificat du serveur créé : {serveur.Thumbprint}, valable jusqu'au {Date(serveur.NotAfter)}");
            }

            // 3. Configuration de l'API
            EcrireConfigurationApi();

            // 4. Certificat public de l'autorité + empreinte SHA-256, exportés pour copie par clé USB (rien n'est servi par le réseau)
            var ancienneCopie = Path.Combine(_dossierApi, "wwwroot", "mobile", "autorite-pharmacie.crt");
            if (Path.Exists(ancienneCopie))
            {
                if (_simulation) Ligne($"{_etiquette}L'ancienne copie publiée par l'API serait supprimée : {ancienneCopie}");
                else { File.Delete(ancienneCopie); Ligne($"Ancienne copie publiée par l'API supprimée : {ancienneCopie}"); }
            }
            var crt = Path.Combine(dossierExport, "autorite-pharmacie.crt");
            var txt = Path.Combine(dossierExport, "empreinte-autorite-pharmacie.txt");
            if (autorite is not null)
            {
                var empreinte = FabriqueCertificats.Empreinte(autorite);
                if (_simulation) Ligne($"{_etiquette}Seraient écrits : {crt} et {txt}");
                else
                {
                    Directory.CreateDirectory(dossierExport);
                    File.WriteAllBytes(crt, autorite.Export(X509ContentType.Cert));
                    File.WriteAllLines(txt,
                    [
                        "Certificat de l'autorité de la pharmacie : autorite-pharmacie.crt",
                        "Empreinte SHA-256 (à comparer avec celle affichée sur l'appareil avant d'installer le certificat) :",
                        empreinte,
                    ], new UTF8Encoding(true));
                    Ligne($"Certificat exporté : {crt}");
                }
                Ligne($"{_etiquette}Empreinte SHA-256 de l'autorité : {empreinte}");
            }
            else Ligne($"{_etiquette}Le certificat de l'autorité et son empreinte seraient exportés dans {dossierExport}.");

            // 5. Pare-feu : https ouvert en réseau privé seulement ; http jamais ouvert (règles existantes signalées)
            RegleDuPareFeu();

            var adresseEssai = noms.FirstOrDefault(n => n != "localhost" && n != "127.0.0.1");
            Ligne("");
            if (_simulation) Ligne("Simulation terminée : rien n'a été modifié.");
            else
            {
                Ligne($"Redémarrez le service « Tracodex API », puis ouvrez : https://{adresseEssai}:{_portHttps}/mobile/");
                Ligne($"Copiez le contenu de {dossierExport} sur clé USB (jamais par le réseau) et installez le certificat sur chaque poste et téléphone.");
                Ligne($"Le PFX de l'autorité ({fichierAutorite}, si créé à l'instant) va au coffre, avec sa phrase de passe rangée à part.");
            }
            return 0;
        }
    }
}
