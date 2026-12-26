param(
    [string]$TargetExe = (Join-Path $PSScriptRoot '..\Build\Debug\EarTrumpet.exe'),
    [string]$Subject = 'CN=Anddoom Dev',
    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $TargetExe)) {
    throw "Executável não encontrado: $TargetExe"
}

$signtool = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Filter 'signtool.exe' -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName

if (-not $signtool) {
    $signtool = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Filter 'signtool.exe' -Recurse -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}

if (-not $signtool) {
    throw 'signtool.exe não encontrado no Windows SDK.'
}

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq $Subject -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    throw "Certificado '$Subject' não encontrado em Cert:\CurrentUser\My. Crie um com New-SelfSignedCertificate -Type CodeSigningCert -Subject `"$Subject`" -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy Exportable"
}

Write-Host "Assinando $TargetExe com $($cert.Subject) ($($cert.Thumbprint))..."
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint /tr $TimestampUrl /td SHA256 $TargetExe

if ($LASTEXITCODE -ne 0) {
    Write-Warning "Falha com timestamp ($TimestampUrl). Tentando assinar sem timestamp..."
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $TargetExe
    if ($LASTEXITCODE -ne 0) {
        throw "signtool falhou com código $LASTEXITCODE"
    }
}

Get-AuthenticodeSignature $TargetExe | Select-Object Status, StatusMessage, @{ Name = 'Signer'; Expression = { $_.SignerCertificate.Subject } } | Format-List
