param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$projDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projFile = Join-Path $projDir "SharpExplorer.Plugin.Pdf.csproj"
$targetDir = Join-Path $env:LOCALAPPDATA "SharpExplorer\plugins\sharpexplorer.plugin.pdf"

Write-Host "Building SharpExplorer.Plugin.Pdf ($Configuration)..."
dotnet build $projFile -c $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$outDir = Join-Path $projDir "bin\$Configuration\net10.0-windows10.0.19041.0\win-x64"
if (-not (Test-Path $outDir)) {
    throw "Build output directory not found: $outDir"
}

New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
Copy-Item -Path (Join-Path $outDir "*") -Destination $targetDir -Recurse -Force

Write-Host "Installed PDF preview plugin to: $targetDir"
Write-Host "Tip: Click 'Reload' in SharpExplorer -> Settings -> Plugins (or restart SharpExplorer)."
