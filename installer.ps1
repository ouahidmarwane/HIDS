# 3esas - installation. Fichier ASCII uniquement.
# Lance par installer_3esas.bat (clic droit > Executer en tant qu'administrateur).
# Copie 3esas dans Program Files et cree la tache planifiee "3esas" (ouverture de session, privileges les plus eleves).

$ErrorActionPreference = 'Stop'

function Demander([string]$question, [bool]$defaut) {
    $suffixe = if ($defaut) { '(O/n)' } else { '(o/N)' }
    while ($true) {
        $r = (Read-Host "$question $suffixe").Trim().ToUpper()
        if ($r -eq '') { return $defaut }
        if ($r -eq 'O') { return $true }
        if ($r -eq 'N') { return $false }
    }
}

$identite = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal($identite)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "Droits administrateur requis : clic droit sur installer_3esas.bat > Executer en tant qu'administrateur." -ForegroundColor Yellow
    exit 1
}

$source = $PSScriptRoot
$dest = Join-Path $env:ProgramFiles '3esas'
$fichiers = @('3esas.exe', 'desinstaller.ps1', 'LISEZMOI.md')

foreach ($f in $fichiers) {
    if (-not (Test-Path -LiteralPath (Join-Path $source $f))) {
        Write-Host "Fichier manquant : $f (il doit etre a cote de installer.ps1)." -ForegroundColor Red
        exit 1
    }
}

Write-Host ''
Write-Host '3esas - installation' -ForegroundColor White
Write-Host ''
Write-Host 'Empreintes SHA-256 des fichiers a installer :'
foreach ($f in $fichiers) {
    $h = Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $source $f)
    Write-Host ('  {0}  {1}' -f $h.Hash.ToLower(), $f)
}
Write-Host 'Comparez-les avec celles donnees par la personne qui vous a transmis 3esas.'
Write-Host ''

# Utilisateur de la session ouverte : c'est lui qui verra l'icone et dont les donnees seront dans %LOCALAPPDATA%\3esas.
$utilisateur = $null
try { $utilisateur = (Get-CimInstance -ClassName Win32_ComputerSystem).UserName } catch { }
if (-not $utilisateur) { $utilisateur = "$env:USERDOMAIN\$env:USERNAME" }

$estAdmin = $true
try {
    $sid = (New-Object Security.Principal.NTAccount($utilisateur)).Translate([Security.Principal.SecurityIdentifier]).Value
    $membres = @(Get-LocalGroupMember -SID 'S-1-5-32-544' -ErrorAction Stop | ForEach-Object { $_.SID.Value })
    $estAdmin = $membres -contains $sid
} catch { }

Write-Host "Destination      : $dest"
Write-Host "Tache planifiee  : 3esas, a l'ouverture de session de $utilisateur, privileges les plus eleves"
Write-Host "Donnees          : %LOCALAPPDATA%\3esas de cet utilisateur"
if (-not $estAdmin) {
    Write-Host "Attention : $utilisateur n'est pas administrateur. 3esas ne pourra pas lire le journal Securite ni les taches planifiees." -ForegroundColor Yellow
}
Write-Host ''
if (-not (Demander 'Installer 3esas ?' $false)) { Write-Host 'Installation annulee.'; exit 0 }

# Arret de l'ancienne version (uniquement le 3esas.exe installe dans Program Files)
$exe = Join-Path $dest '3esas.exe'
if (Get-ScheduledTask -TaskName '3esas' -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName '3esas' -ErrorAction SilentlyContinue
}
Get-Process -Name '3esas' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Seconds 1

New-Item -ItemType Directory -Force -Path $dest | Out-Null
foreach ($f in $fichiers) {
    Copy-Item -LiteralPath (Join-Path $source $f) -Destination (Join-Path $dest $f) -Force
    Unblock-File -LiteralPath (Join-Path $dest $f)
}
Write-Host "Fichiers copies dans $dest"

$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $dest
$declencheur = New-ScheduledTaskTrigger -AtLogOn -User $utilisateur
$declencheur.Delay = 'PT20S'
$principal = New-ScheduledTaskPrincipal -UserId $utilisateur -LogonType Interactive -RunLevel Highest
# Portable : demarre et continue sur batterie, pas de limite de duree (72 h par defaut), redemarre si 3esas plante.
$reglages = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) `
    -MultipleInstances IgnoreNew -StartWhenAvailable
Register-ScheduledTask -TaskName '3esas' -Description '3esas : surveillance du poste (HIDS). Detecte et alerte, ne modifie rien.' `
    -Action $action -Trigger $declencheur -Principal $principal -Settings $reglages -Force | Out-Null
Write-Host "Tache planifiee '3esas' creee."
Write-Host ''

Write-Host "Option : l'evenement 4698 (tache planifiee creee) n'est pas journalise par defaut sur Windows."
Write-Host "3esas surveille deja le dossier des taches ; activer cet audit ajoute seulement le nom de l'auteur."
if (Demander "Activer l'audit 'Autres evenements d'acces a l'objet' ?" $false) {
    & auditpol.exe /set /subcategory:"{0CCE9227-69AE-11D9-BED3-505054503030}" /success:enable | Out-Null
    if ($LASTEXITCODE -eq 0) { Write-Host 'Audit active.' } else { Write-Host "auditpol a echoue (code $LASTEXITCODE)." -ForegroundColor Yellow }
}
Write-Host ''

if (Demander 'Demarrer 3esas maintenant ?' $true) {
    Start-ScheduledTask -TaskName '3esas'
    Write-Host "3esas demarre : l'icone apparait dans la barre des taches dans quelques secondes."
}
Write-Host ''
Write-Host 'Installation terminee. Premier jour : mode apprentissage (les changements sont notes sans alerte).' -ForegroundColor Green
