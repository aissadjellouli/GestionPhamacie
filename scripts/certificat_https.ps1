#Requires -Version 5.1

<#
.SYNOPSIS
    Met l'API de la pharmacie en HTTPS sur le réseau, avec UNE seule autorité de certification pour toute la pharmacie
    (PC serveur principal, 2e serveur, PC de secours) : HTTPS seul sur le réseau, HTTP seulement sur le PC lui-même.

.DESCRIPTION
    Principe : les postes et les téléphones font confiance UNE fois à l'autorité de la pharmacie (autorite-pharmacie.crt).
    Cette autorité signe le certificat de chaque PC qui sert l'API. Une bascule vers le 2e serveur ou le PC de secours ne
    demande donc rien de plus sur les postes, à condition que le nom ou l'adresse utilisé figure dans le certificat de ce PC.

    QUATRE MODES (jeux de paramètres exclusifs) :

    1. PRINCIPAL (par défaut) : sur le PC serveur principal. Administrateur.
         - Première exécution : crée l'autorité (valable 10 ans) et sauvegarde sa clé UNE fois dans un fichier PFX
           (-FichierSauvegardeAutorite), protégé par une phrase de passe saisie à l'écran (12 caractères au moins, jamais
           en paramètre, jamais écrite ni journalisée). Ce PFX est destiné au COFFRE, hors ligne (clé USB rangée), à part
           du certificat public. Dans le magasin Windows de ce PC, la clé de l'autorité est ensuite NON exportable : le
           PFX est le seul exemplaire de sauvegarde. Il ne peut pas être refait plus tard.
         - Crée le certificat de ce PC, signé par l'autorité (825 jours), pour son nom, ses adresses et celles demandées.
         - Écrit appsettings.Https.json (http -> localhost:5080, https -> 0.0.0.0:5443), exporte le certificat PUBLIC de
           l'autorité et son empreinte SHA-256 dans -DossierExport (clé USB des postes), ouvre le pare-feu (-PareFeu).
    2. -CertificatPourAutrePc : sur le principal. Génère le certificat du 2e serveur ou du PC de secours, signé par
       l'autorité, pour les noms (-NomsAutrePc) et adresses (-AdressesAutrePc) donnés (rien n'est deviné), exporté en PFX
       protégé par une phrase de passe saisie à l'écran (-FichierCertificat), à copier sur clé USB. Ne modifie ni la
       configuration ni le pare-feu.
    3. -Importer : sur le 2e serveur ou le PC de secours. Importe ce PFX dans le magasin Windows (clé NON exportable),
       écrit appsettings.Https.json et ouvre le pare-feu (-PareFeu), exactement comme sur le principal. Aucune autorité
       n'est créée sur ces PC.
    4. -RestaurerAutorite : si le principal est détruit ou remplacé. Importe le PFX de l'autorité (celui du coffre) dans le
       magasin du nouveau PC pour continuer à signer, sans rien réinstaller sur les postes. Puis relancer le mode
       PRINCIPAL (sans -FichierSauvegardeAutorite) pour créer le certificat de ce PC.

    Idempotent : relancé, il réutilise l'autorité, ne recrée le certificat que si les noms/adresses changent ou s'il expire
    dans moins d'un mois (mode PRINCIPAL), remplace sa règle de pare-feu au lieu d'en ajouter une. Un certificat serveur
    ancien du même sujet n'est retiré qu'après la mise en place du nouveau.

    Renouvellement : le certificat d'un PC dure 825 jours. Principal : relancer le mode PRINCIPAL avant l'échéance.
    2e serveur / PC de secours : relancer -CertificatPourAutrePc sur le principal, puis -Importer sur l'autre PC.
    Voir docs/mise-en-production.md.

    ANCIENNE AUTORITÉ « PAR PC » : une version précédente du script créait une autorité « PharmaOfficine Autorite locale »
    propre à chaque PC, à clé non exportable. Si elle est trouvée, un avertissement donne la procédure. Elle n'est
    JAMAIS supprimée automatiquement.

    Simulation : -WhatIf n'écrit rien (ni magasin de certificats, ni pare-feu, ni configuration, ni fichier), ne demande
    aucune phrase de passe, et affiche ce qui serait fait.

.PARAMETER DossierApi
    Dossier d'installation de l'API (là où se trouve Tracodex.Api.exe). Modes PRINCIPAL et -Importer.

.PARAMETER DossierExport
    Dossier où écrire autorite-pharmacie.crt (public) et l'empreinte, par exemple la clé USB des postes (E:\). Créé s'il
    n'existe pas. Mode PRINCIPAL.

.PARAMETER FichierSauvegardeAutorite
    Chemin du PFX de l'autorité (extension .pfx). Mode PRINCIPAL : fichier à créer à la première exécution (clé USB du
    coffre, dossier existant, fichier inexistant, différent de -DossierExport). Mode -RestaurerAutorite : fichier à lire.

.PARAMETER Adresses
    Remplace la liste par défaut (nom du PC et ses adresses IPv4 privées) : noms ou adresses IP de ce PC. Mode PRINCIPAL.

.PARAMETER NomsSupplementaires
    Noms en plus (ex. nom de ce PC dans le VPN). A renseigner seulement si ce nom est réellement utilisé pour joindre l'API.

.PARAMETER AdressesSupplementaires
    Adresses IP en plus (ex. adresse VPN du serveur). Rien n'est deviné : à saisir telles quelles.

.PARAMETER CertificatPourAutrePc
    Mode : générer le certificat du 2e serveur ou du PC de secours (à lancer sur le principal).

.PARAMETER NomsAutrePc
    Noms sous lesquels les postes joignent l'autre PC (ex. SERVEUR2). Au moins un nom ou une adresse (-AdressesAutrePc).

.PARAMETER AdressesAutrePc
    Adresses IP sous lesquelles les postes joignent l'autre PC. Ce sont celles à saisir dans « PC de secours » des postes.

.PARAMETER FichierCertificat
    Mode -CertificatPourAutrePc : PFX à créer. Mode -Importer : PFX à importer.

.PARAMETER Importer
    Mode : importer le certificat généré pour ce PC (à lancer sur le 2e serveur ou le PC de secours).

.PARAMETER RestaurerAutorite
    Mode : importer l'autorité depuis le PFX du coffre (-FichierSauvegardeAutorite).

.EXAMPLE
    .\certificat_https.ps1 -DossierApi "C:\Program Files\Tracodex\Api" -DossierExport E:\ -FichierSauvegardeAutorite F:\autorite-pharmacie.pfx -PareFeu

.EXAMPLE
    .\certificat_https.ps1 -CertificatPourAutrePc -NomsAutrePc SECOURS -AdressesAutrePc 192.168.1.30 -FichierCertificat E:\certificat-secours.pfx

.EXAMPLE
    .\certificat_https.ps1 -Importer -FichierCertificat E:\certificat-secours.pfx -DossierApi "C:\Program Files\Tracodex\Api" -PareFeu

.EXAMPLE
    .\certificat_https.ps1 -RestaurerAutorite -FichierSauvegardeAutorite F:\autorite-pharmacie.pfx

.EXAMPLE
    .\certificat_https.ps1 -DossierApi "C:\Program Files\Tracodex\Api" -DossierExport E:\ -PareFeu -WhatIf
#>
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName = "Principal")]
param(
    [Parameter(Mandatory, ParameterSetName = "Principal")]
    [Parameter(Mandatory, ParameterSetName = "Importer")]
    [string] $DossierApi,

    [Parameter(Mandatory, ParameterSetName = "Principal")]
    [string] $DossierExport,

    # Principal : PFX de l'autorité à créer (première exécution) ; RestaurerAutorite : PFX du coffre à lire
    [Parameter(ParameterSetName = "Principal")]
    [Parameter(Mandatory, ParameterSetName = "Restaurer")]
    [string] $FichierSauvegardeAutorite,

    # Remplace la liste par défaut : nom du PC et ses adresses IPv4 privées
    [Parameter(ParameterSetName = "Principal")] [string[]] $Adresses,
    [Parameter(ParameterSetName = "Principal")] [string[]] $NomsSupplementaires = @(),
    [Parameter(ParameterSetName = "Principal")] [string[]] $AdressesSupplementaires = @(),

    [Parameter(Mandatory, ParameterSetName = "AutrePc")] [switch] $CertificatPourAutrePc,
    [Parameter(ParameterSetName = "AutrePc")] [string[]] $NomsAutrePc = @(),
    [Parameter(ParameterSetName = "AutrePc")] [string[]] $AdressesAutrePc = @(),

    [Parameter(Mandatory, ParameterSetName = "AutrePc")]
    [Parameter(Mandatory, ParameterSetName = "Importer")]
    [string] $FichierCertificat,

    [Parameter(Mandatory, ParameterSetName = "Importer")] [switch] $Importer,
    [Parameter(Mandatory, ParameterSetName = "Restaurer")] [switch] $RestaurerAutorite,

    [Parameter(ParameterSetName = "Principal")]
    [Parameter(ParameterSetName = "Importer")]
    [int] $PortHttps = 5443,
    [Parameter(ParameterSetName = "Principal")]
    [Parameter(ParameterSetName = "Importer")]
    [int] $PortHttp = 5080,

    [ValidateSet("LocalMachine", "CurrentUser")] [string] $Magasin = "LocalMachine",

    [Parameter(ParameterSetName = "Principal")]
    [Parameter(ParameterSetName = "Importer")]
    [switch] $PareFeu
)

. (Join-Path $PSScriptRoot 'garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'certificat_https' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
