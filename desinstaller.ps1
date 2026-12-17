# 3esas - desinstallation. Fichier ASCII uniquement.
# Dans un terminal administrateur :
#   powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\3esas\desinstaller.ps1"
# Enleve la tache planifiee et les fichiers de Program Files ; les donnees seulement si vous le demandez.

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
    Write-Host 'Droits administrateur requis : lancez ce script depuis un terminal administrateur.' -ForegroundColor Yellow
    exit 1
}

$dest = Join-Path $env:ProgramFiles '3esas'
$exe = Join-Path $dest '3esas.exe'

# Utilisateur concerne : celui de la tache planifiee, sinon celui de la session ouverte.
$utilisateur = $null
$tache = Get-ScheduledTask -TaskName '3esas' -ErrorAction SilentlyContinue
if ($tache) { $utilisateur = $tache.Principal.UserId }
if (-not $utilisateur) { try { $utilisateur = (Get-CimInstance -ClassName Win32_ComputerSystem).UserName } catch { } }
if (-not $utilisateur) { $utilisateur = "$env:USERDOMAIN\$env:USERNAME" }

Write-Host ''
Write-Host '3esas - desinstallation' -ForegroundColor White
Write-Host "  Tache planifiee : 3esas"
Write-Host "  Dossier         : $dest"
Write-Host ''
if (-not (Demander 'Desinstaller 3esas ?' $false)) { Write-Host 'Desinstallation annulee.'; exit 0 }

Set-Location $env:SystemRoot
if ($tache) {
    Stop-ScheduledTask -TaskName '3esas' -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName '3esas' -Confirm:$false
    Write-Host 'Tache planifiee supprimee.'
}
Get-Process -Name '3esas' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Seconds 1
if (Test-Path -LiteralPath $dest) {
    Remove-Item -LiteralPath $dest -Recurse -Force
    Write-Host "Dossier $dest supprime."
}

# Donnees de l'utilisateur : %LOCALAPPDATA%\3esas et HKCU\Software\3esas (cle HMAC)
$sid = $null
$profil = $null
try {
    $sid = (New-Object Security.Principal.NTAccount($utilisateur)).Translate([Security.Principal.SecurityIdentifier]).Value
    $profil = (Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$sid").ProfileImagePath
} catch { }
if ($profil) {
    $donnees = Join-Path $profil 'AppData\Local\3esas'
    Write-Host ''
    Write-Host "Donnees de $utilisateur : $donnees"
    Write-Host '(reference, alertes.jsonl, reglages, journal 3esas.log)'
    if (Demander 'Supprimer aussi ces donnees ? Elles ne pourront pas etre recuperees.' $false) {
        if (Test-Path -LiteralPath $donnees) { Remove-Item -LiteralPath $donnees -Recurse -Force }
        $cle = "Registry::HKEY_USERS\$sid\Software\3esas"
        if (Test-Path -LiteralPath $cle) { Remove-Item -LiteralPath $cle -Recurse -Force }
        Write-Host 'Donnees supprimees.'
    } else {
        Write-Host 'Donnees conservees.'
    }
} else {
    Write-Host "Profil de $utilisateur introuvable : supprimez a la main %LOCALAPPDATA%\3esas si besoin."
}

Write-Host ''
Write-Host "Si vous aviez active l'audit 4698 a l'installation, vous pouvez le remettre par defaut avec :"
Write-Host '  auditpol /set /subcategory:"{0CCE9227-69AE-11D9-BED3-505054503030}" /success:disable'
Write-Host ''
Write-Host 'Desinstallation terminee.' -ForegroundColor Green
