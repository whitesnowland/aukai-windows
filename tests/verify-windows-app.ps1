$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$BuildScript = Join-Path $RepoRoot "build-windows-app.ps1"
$Dotnet = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $Dotnet)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $Dotnet = $cmd.Source } else { throw ".NET 8 SDK (dotnet) nao encontrado." }
}

Write-Host "=== 1. Validando manifesto MSIX (Package.appxmanifest) ==="
$ManifestPath = Join-Path $RepoRoot "src\AukaiApp\Package.appxmanifest"
[xml]$manifest = Get-Content -Path $ManifestPath -Raw
$rawManifest = Get-Content -Path $ManifestPath -Raw
if ($rawManifest -notmatch 'runFullTrust') { throw "Package.appxmanifest nao declara runFullTrust" }
if ($rawManifest -notmatch '10\.0\.17763\.0') { throw "Package.appxmanifest nao declara suporte minimo Windows 10 1809 (10.0.17763.0)" }
Write-Host "PASS: Package.appxmanifest valido (runFullTrust + Windows 10 1809+/11)"

Write-Host "=== 2. Executando build do app WinUI 3 ==="
& $BuildScript -Configuration Release

$AppExe = Join-Path $RepoRoot "dist\Aukai.exe"
if (-not (Test-Path $AppExe)) { throw "Artefato ausente: $AppExe" }
Write-Host "PASS: dist/Aukai.exe (WinUI 3) gerado com sucesso"

Write-Host "=== 3. Compilando e executando AukaiCore.Tests (.NET 8) ==="
$TestProj = Join-Path $RepoRoot "tests\AukaiCore.Tests\AukaiCore.Tests.csproj"
& $Dotnet run --project $TestProj -c Release
if ($LASTEXITCODE -ne 0) {
    throw "AukaiCore.Tests falhou com exit code $LASTEXITCODE"
}

Write-Host "=== Verificacao completa do aukai-windows (WinUI 3) aprovada ==="
