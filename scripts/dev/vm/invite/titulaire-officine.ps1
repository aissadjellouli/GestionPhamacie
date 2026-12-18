# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Parcours A, étapes 8.1 et 8.2 par l'API locale (http://localhost:5080, réservée au PC serveur) : première connexion du titulaire avec le
# mot de passe provisoire, choix du mot de passe d'essai (secret titulaire_officine), état de l'offre, puis autorisation des postes
# « Caisse 1 » et « Caisse 2 » (codes d'enrôlement à saisir dans le programme du poste à sa première ouverture).
$ErrorActionPreference = "Continue"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$base = "http://localhost:5080"
$poste = @{ "X-Pharma-Poste" = "SERVEUR-ESSAI" }
$mdp = Lire titulaire_officine

function Connecter([string]$MotDePasse) {
    $corps = @{ identifiant = "titulaire"; motDePasse = $MotDePasse } | ConvertTo-Json
    Invoke-RestMethod -Method Post -Uri "$base/api/auth/connexion" -Headers $poste -ContentType "application/json" -Body $corps
}

Etape "8.1 Connexion du titulaire"
$r = $null
try { $r = Connecter $mdp; "Mot de passe d'essai déjà en place." }
catch {
    $r = Connecter "Provisoire-2026"
    "Connexion avec le mot de passe provisoire : doit changer = $($r.doitChangerMotDePasse)"
    Etape "8.2 Mot de passe personnel du titulaire"
    $h = $poste + @{ Authorization = "Bearer $($r.jeton)" }
    $corps = @{ actuel = "Provisoire-2026"; nouveau = $mdp; confirmation = $mdp } | ConvertTo-Json
    $c = Invoke-RestMethod -Method Post -Uri "$base/api/auth/mot-de-passe" -Headers $h -ContentType "application/json" -Body $corps
    "Mot de passe changé."
    $r = Connecter $mdp
}
$h = $poste + @{ Authorization = "Bearer $($r.jeton)" }
"Connecté : administration seule = $($r.administrationSeule)"

Etape "Offre"
try { Invoke-RestMethod -Uri "$base/api/offre" -Headers $h | ConvertTo-Json -Depth 4 } catch { "Offre : $($_.Exception.Message) $($_.ErrorDetails.Message)" }

Etape "Postes autorisés : réglages et création de Caisse 1 et Caisse 2"
try { Invoke-RestMethod -Uri "$base/api/admin/postes/reglages" -Headers $h | ConvertTo-Json -Depth 4 } catch { "Réglages : $($_.ErrorDetails.Message)" }
$existants = @()
try { $existants = @((Invoke-RestMethod -Uri "$base/api/admin/postes" -Headers $h).elements) } catch { "Liste : $($_.ErrorDetails.Message)" }
foreach ($nom in "Caisse 1", "Caisse 2") {
    try {
        $p = $existants | Where-Object { $_.nom -eq $nom } | Select-Object -First 1
        $d = if ($p) { Invoke-RestMethod -Method Post -Uri "$base/api/admin/postes/$($p.id)/code" -Headers $h } else {
            Invoke-RestMethod -Method Post -Uri "$base/api/admin/postes" -Headers $h -ContentType "application/json" -Body (@{ nom = $nom } | ConvertTo-Json) }
        "$nom : $($d | ConvertTo-Json -Compress -Depth 3)"
    }
    catch { "$nom : ÉCHEC $($_.Exception.Message) $($_.ErrorDetails.Message)" }
}

Remove-Item -Recurse -Force $S
Etape "Fin"
