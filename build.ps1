param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$payload = Join-Path $root "artifacts\app"
$installer = Join-Path $root "artifacts\installer\MouseWithoutBordersSetup-0.0.27-standalone.msi"

New-Item -ItemType Directory -Path $payload -Force | Out-Null

dotnet publish (Join-Path $root "src\MouseWithoutBorders\MouseWithoutBorders.csproj") -c $Configuration -o $payload
dotnet publish (Join-Path $root "src\MouseWithoutBorders\Helper\MouseWithoutBordersHelper.Standalone.csproj") -c $Configuration -o $payload
dotnet publish (Join-Path $root "src\MouseWithoutBorders\Service\MouseWithoutBordersService.Standalone.csproj") -c $Configuration -o $payload
dotnet build (Join-Path $root "installer\MouseWithoutBordersSetup\MouseWithoutBordersSetup.wixproj") -c $Configuration

if (-not (Test-Path -LiteralPath $installer)) {
    throw "Installer was not produced: $installer"
}

$sharedFolder = "C:\share"
if (Test-Path -LiteralPath $sharedFolder) {
    Copy-Item -LiteralPath $installer -Destination $sharedFolder -Force
}

Write-Output $installer
