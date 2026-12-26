param(
    [string]$Configuration = 'Release',
    [string]$Platform = 'x86',
    [string]$TargetFrameworkVersion = 'v4.7.2',
    [string]$SignSubject = 'CN=Anddoom Dev',
    [switch]$SkipSign
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$csproj = Join-Path $repoRoot 'EarTrumpet\EarTrumpet.csproj'
$releaseDir = Join-Path $repoRoot "Build\$Configuration"
$exePath = Join-Path $releaseDir 'EarTrumpet.exe'
$issPath = Join-Path $repoRoot 'installer\EarTrumpetFork.iss'
$setupExe = Join-Path $repoRoot 'Build\Installer\EarTrumpetFork-Setup.exe'
$signScript = Join-Path $PSScriptRoot 'sign-local.ps1'

# Locate MSBuild
$msbuild = Get-ChildItem 'C:\Program Files\Microsoft Visual Studio', 'C:\Program Files (x86)\Microsoft Visual Studio' -Filter 'MSBuild.exe' -Recurse -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName

if (-not $msbuild) {
    throw 'MSBuild.exe não encontrado.'
}

# Locate latest versioned Windows.winmd directory (ignore "Facade")
$winmdDir = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\UnionMetadata' -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^\d+\.' -and (Test-Path (Join-Path $_.FullName 'Windows.winmd')) } |
    Sort-Object { [version]$_.Name } -Descending |
    Select-Object -First 1 -ExpandProperty FullName

# Locate Inno Setup compiler
$iscc = Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $iscc) {
    $iscc = Get-ChildItem "$env:LocalAppData\Programs\Inno Setup*", 'C:\Program Files (x86)\Inno Setup*', 'C:\Program Files\Inno Setup*' -Filter 'ISCC.exe' -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $iscc) {
    throw 'ISCC.exe (Inno Setup) não encontrado.'
}

# Build Release binary
$buildArgs = @(
    $csproj,
    '/t:Build',
    "/p:Configuration=$Configuration",
    "/p:Platform=$Platform",
    "/p:TargetFrameworkVersion=$TargetFrameworkVersion",
    '/v:minimal'
)
if ($winmdDir) {
    $buildArgs += "/p:ReferencePath=$winmdDir"
}

Write-Host "Compilando $Configuration|$Platform..."
& $msbuild @buildArgs
if ($LASTEXITCODE -ne 0) {
    throw "MSBuild falhou com código $LASTEXITCODE"
}

if (-not (Test-Path $exePath)) {
    throw "Executável não encontrado após build: $exePath"
}

# Restore auto-modified Package.appxmanifest if untouched by user
& git -C $repoRoot checkout -- EarTrumpet.Package/Package.appxmanifest 2>$null | Out-Null

# Read version from built binary
$verInfo = (Get-Item $exePath).VersionInfo.FileVersion
if ([string]::IsNullOrWhiteSpace($verInfo)) {
    $verInfo = '2.3.0'
}
Write-Host "Versão detectada: $verInfo"

# Sign EarTrumpet.exe before packaging if certificate exists
$hasCert = $null -ne (Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq $SignSubject -and $_.NotAfter -gt (Get-Date) })

if (-not $SkipSign -and $hasCert) {
    & $signScript -TargetExe $exePath -Subject $SignSubject
} elseif (-not $SkipSign) {
    Write-Warning "Certificado '$SignSubject' não encontrado; gerando instalador sem assinatura."
}

# Build installer with Inno Setup
Write-Host "Gerando instalador com Inno Setup..."
& $iscc "/DMyAppVersion=$verInfo" $issPath
if ($LASTEXITCODE -ne 0) {
    throw "ISCC falhou com código $LASTEXITCODE"
}

# Sign final setup executable
if (-not $SkipSign -and $hasCert -and (Test-Path $setupExe)) {
    & $signScript -TargetExe $setupExe -Subject $SignSubject
}

Write-Host "Concluído: $setupExe"
