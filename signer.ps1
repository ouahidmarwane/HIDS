# 3esas - signature Authenticode du paquet dist\3esas. Fichier ASCII uniquement.
# Appele par "build.bat signer". Aucun outil a installer : Set-AuthenticodeSignature est integre a Windows.
# Le certificat de signature de code doit etre visible dans le magasin Windows de l'utilisateur
# (Certum SimplySign Desktop connecte, jeton USB branche, ou certificat importe).
#
#   build.bat signer                      -> utilise le seul certificat de signature de code present
#   set ESAS_CERT=<empreinte SHA1>        -> choisit un certificat precis s'il y en a plusieurs
#   set ESAS_HORODATAGE=<url>             -> serveur d'horodatage (defaut : Certum)

param(
    [Parameter(Mandatory = $true)][string]$Dossier,
    [string]$Empreinte = $env:ESAS_CERT,
    [string]$Horodatage = $(if ($env:ESAS_HORODATAGE) { $env:ESAS_HORODATAGE } else { 'http://time.certum.pl' })
)

$ErrorActionPreference = 'Stop'

$certs = @(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert) + @(Get-ChildItem Cert:\LocalMachine\My -CodeSigningCert -ErrorAction SilentlyContinue)
$certs = @($certs | Where-Object { $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) })
if ($Empreinte) { $certs = @($certs | Where-Object { $_.Thumbprint -eq ($Empreinte -replace '\s', '').ToUpper() }) }

if ($certs.Count -eq 0) {
    Write-Host 'Aucun certificat de signature de code valide trouve dans le magasin Windows.' -ForegroundColor Red
    Write-Host 'Connectez SimplySign Desktop (ou branchez le jeton), puis relancez : build.bat signer'
    exit 1
}
if ($certs.Count -gt 1) {
    Write-Host 'Plusieurs certificats de signature de code. Choisissez-en un avec : set ESAS_CERT=<empreinte>' -ForegroundColor Yellow
    $certs | ForEach-Object { Write-Host ('  {0}  {1}  (expire le {2:yyyy-MM-dd})' -f $_.Thumbprint, $_.Subject, $_.NotAfter) }
    exit 1
}
$cert = $certs[0]
Write-Host "Certificat : $($cert.Subject)"
Write-Host "Horodatage : $Horodatage"

$fichiers = @('3esas.exe', 'installer.ps1', 'desinstaller.ps1') | ForEach-Object { Join-Path $Dossier $_ }
foreach ($f in $fichiers) {
    $r = Set-AuthenticodeSignature -FilePath $f -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $Horodatage -IncludeChain NotRoot
    if ($r.Status -ne 'Valid') {
        Write-Host "Echec de la signature de $f : $($r.Status) $($r.StatusMessage)" -ForegroundColor Red
        exit 1
    }
    $v = Get-AuthenticodeSignature -FilePath $f
    if ($v.Status -ne 'Valid' -or -not $v.TimeStamperCertificate) {
        Write-Host "Verification echouee pour $f : $($v.Status), horodatage present : $([bool]$v.TimeStamperCertificate)" -ForegroundColor Red
        exit 1
    }
    Write-Host ("Signe et horodate : {0}" -f (Split-Path $f -Leaf))
}
exit 0
