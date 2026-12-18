# Writes the winget manifest for one release. The release workflow attaches the result to the
# GitHub release, from where the package source picks it up (see README.md in this folder).
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $InstallerPath,
    [Parameter(Mandatory)] [string] $OutFile
)

$ErrorActionPreference = 'Stop'

$installer = Get-Item $InstallerPath
$hash = (Get-FileHash $installer -Algorithm SHA256).Hash

$manifest = @"
PackageIdentifier: xelossan.AzSwitch
PackageVersion: $Version
PackageLocale: en-US
Publisher: xelossan
PackageName: AzSwitch
PackageUrl: https://github.com/xelossan/AzSwitch
License: Not specified
ShortDescription: Tray switcher for Azure CLI accounts, tenants and subscriptions.
Moniker: azswitch
Installers:
  - Architecture: x64
    InstallerType: inno
    Scope: user
    InstallerUrl: https://github.com/xelossan/AzSwitch/releases/download/v$Version/$($installer.Name)
    InstallerSha256: $hash
    ProductCode: '{52122D74-6713-4D96-8884-09550A939CFE}_is1'
    UpgradeBehavior: install
ManifestType: singleton
ManifestVersion: 1.6.0
"@

# winget expects LF or CRLF consistently and UTF-8 without a byte order mark
[IO.File]::WriteAllText($OutFile, ($manifest -replace "`r", '') + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "Wrote $OutFile for $Version ($hash)"
