# Build self-contained publish + Inno Setup installer (optional).
# Run from repo root in PowerShell:  .\installer\build-installer.ps1
# Or from installer folder:  .\build-installer.ps1

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$StagingDir = Join-Path $Root "dist-installer"
$Iss = Join-Path $PSScriptRoot "AnimalTreatmentManager.iss"

# Clear staging directory to prevent ghost files
if (Test-Path $StagingDir) {
    Remove-Item $StagingDir -Recurse -Force
}
New-Item $StagingDir -ItemType Directory | Out-Null

Write-Host "Publishing apps (self-contained, win-x64)..."

# Publish main app and tools to staging directory
$projects = @(
    "src\AnimalTreatmentManager\AnimalTreatmentManager.csproj",
    "src\AnimalTreatmentManager.DataLoader\AnimalTreatmentManager.DataLoader.csproj",
    "tools\NeedsAlteredReportTool\NeedsAlteredReportTool.csproj"
)

foreach ($proj in $projects) {
    $projectPath = Join-Path $Root $proj
    Write-Host "  Publishing $proj..."
    dotnet publish $projectPath -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $StagingDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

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
