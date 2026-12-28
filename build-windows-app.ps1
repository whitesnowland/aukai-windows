param(
    [string]$Configuration = "Release",
    [switch]$Msix
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$Dotnet = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $Dotnet)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $Dotnet = $cmd.Source } else { throw ".NET 8 SDK (dotnet) nao encontrado." }
}

$AppProj = Join-Path $RepoRoot "src\AukaiApp\AukaiApp.csproj"
$DistDir = Join-Path $RepoRoot "dist"
New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

$pkgType = if ($Msix) { "MSIX" } else { "None" }
Write-Host "Compilando Aukai (WinUI 3 / .NET 8, WindowsPackageType=$pkgType, Configuration=$Configuration)..."

& $Dotnet publish $AppProj `
    -c $Configuration `
    -r win-x64 `
    --self-contained false `
    -p:Platform=x64 `
    -p:WindowsPackageType=$pkgType `
    -o $DistDir

if ($LASTEXITCODE -ne 0) {
    throw "Falha ao compilar AukaiApp (WinUI 3)."
}

$AppExe = Join-Path $DistDir "Aukai.exe"
if (-not (Test-Path $AppExe)) {
    throw "Artefato esperado nao encontrado: $AppExe"
}

Write-Host "Build WinUI 3 concluido com sucesso: $AppExe"
