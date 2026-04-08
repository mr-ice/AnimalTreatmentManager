# Build self-contained publish + Inno Setup installer (optional).
# Run from repo root in PowerShell:  .\installer\build-installer.ps1
# Or from installer folder:  .\build-installer.ps1

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$Project = Join-Path $Root "src\AnimalTreatmentManager\AnimalTreatmentManager.csproj"
$PublishDir = Join-Path $Root "src\AnimalTreatmentManager\bin\Release\net10.0-windows\win-x64\publish"
$Iss = Join-Path $PSScriptRoot "AnimalTreatmentManager.iss"

Write-Host "Publishing (self-contained, win-x64)..."
dotnet publish $Project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $PublishDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    Write-Host ""
    Write-Host "Publish succeeded: $PublishDir"
    Write-Host "Inno Setup 6 not found. Install from https://jrsoftware.org/isdl.php"
    Write-Host "Then: open installer\AnimalTreatmentManager.iss in Inno Setup and Build -> Compile"
    exit 0
}

Write-Host "Compiling installer with: $iscc"
& $iscc $Iss
exit $LASTEXITCODE
