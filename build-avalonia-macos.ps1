#requires -Version 7.4
<#
.SYNOPSIS
Build and check a macOS installer and Velopack update artifacts on the target architecture.
.DESCRIPTION
The default is an unsigned QA package. -Signed requires both Developer ID identities
and an existing notarytool profile and submits both the app and installer to Apple.
-Preflight only checks the input ZIP, on any OS, with no external tools or credentials.
#>
[CmdletBinding(DefaultParameterSetName = 'QA')]
param(
    [Parameter(Mandatory)] [string] $ArchivePath,
    [string] $ReleasePath = (Join-Path $PSScriptRoot 'release/installer'),
    [ValidateSet('beta','stable','alpha', IgnoreCase = $false)] [string] $Channel = 'beta',
    [Parameter(ParameterSetName = 'Preflight')] [switch] $Preflight,
    [Parameter(ParameterSetName = 'DeveloperID')] [switch] $Signed
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/packaging/UnixPackaging.ps1"

function New-AppBundle($App, $Raw, $Work) {
    $bundle = "$Work/TEdit.app"
    $bin = "$bundle/Contents/MacOS"
    $resources = "$bundle/Contents/Resources"
    [void][IO.Directory]::CreateDirectory($bin)
    [void][IO.Directory]::CreateDirectory($resources)
    foreach ($name in $App.Binaries) {
        [IO.File]::Copy("$Raw/$name", "$bin/$name")
        & chmod +x "$bin/$name"
    }

    # Keep data out of the signed executable directory, but preserve AppContext.BaseDirectory paths.
    foreach ($name in 'Content', 'schematics') {
        Copy-Item -LiteralPath "$Raw/$name" -Destination "$resources/$name" -Recurse
        [void][IO.Directory]::CreateSymbolicLink("$bin/$name", "../Resources/$name")
    }
    foreach ($name in 'MapColors.xml', 'THIRD-PARTY-NOTICES.txt') {
        [IO.File]::Copy("$Raw/$name", "$resources/$name")
        [void][IO.File]::CreateSymbolicLink("$bin/$name", "../Resources/$name")
    }

    $icons = "$Work/TEdit.iconset"
    [void][IO.Directory]::CreateDirectory($icons)
    foreach ($size in 16,32,128,256,512) {
        $name = "icon_$($size)x$size"
        & sips -z $size $size "$PSScriptRoot/docs/Icons/tedit.png" --out "$icons/$name.png" | Out-Null
        & sips -z ($size*2) ($size*2) "$PSScriptRoot/docs/Icons/tedit.png" --out "$icons/$name@2x.png" | Out-Null
    }
    & iconutil -c icns $icons -o "$resources/TEdit.icns"
    # The numeric marketing version belongs to Apple. sq.version carries the complete update version.
    $version = $App.Version.Split('-')[0]
    $plist = @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>dev.tedit.TEdit</string>
  <key>CFBundleName</key><string>TEdit</string>
  <key>CFBundleDisplayName</key><string>TEdit</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleExecutable</key><string>TEdit5</string>
  <key>CFBundleIconFile</key><string>TEdit.icns</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
"@
    [IO.File]::WriteAllText("$bundle/Contents/Info.plist", $plist)
    & plutil -lint "$bundle/Contents/Info.plist" | Out-Null
    return $bundle
}

function Assert-DeveloperID($Bundle, $Package) {
    & pkgutil --check-signature $Package
    & codesign --verify --deep --strict $Bundle
    & xcrun stapler validate $Bundle
    & xcrun stapler validate $Package
    & spctl --assess --type execute $Bundle
    & spctl --assess --type install $Package
    $entitlements = & codesign --display --entitlements - $Bundle | Out-String
    foreach ($key in 'allow-jit', 'allow-unsigned-executable-memory', 'disable-library-validation', 'allow-dyld-environment-variables') {
        if ($entitlements -notmatch "<key>com\.apple\.security\.cs\.$key</key>\s*<true\s*/>") {
            throw "Missing .NET runtime entitlement $key."
        }
    }
}

$work = [IO.Directory]::CreateTempSubdirectory('tedit-macos-')
try {
    $raw = Join-Path $work.FullName 'portable'
    $app = Expand-UnixApp $ArchivePath osx $Channel $raw
    if ($Preflight) { Write-Host "Verified $($app.Rid) $($app.Version) ZIP."; return }
    $hostRid = 'osx-' + [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
    if (!$IsMacOS -or $hostRid -cne $app.Rid) { throw "Use a native $($app.Rid) host." }

    $destination = Get-NewPackageDirectory $ReleasePath
    $output = Join-Path $work.FullName 'packages'
    $options = @('--noPortable')
    if ($Signed) {
        if ($env:MACOS_APP_IDENTITY -cnotmatch '^Developer ID Application: \S' -or
            $env:MACOS_INSTALLER_IDENTITY -cnotmatch '^Developer ID Installer: \S' -or
            [string]::IsNullOrWhiteSpace($env:MACOS_NOTARY_PROFILE) -or
            ![IO.File]::Exists($env:MACOS_KEYCHAIN)) {
            throw 'Signed packaging requires both Developer ID identities, keychain and notarytool profile.'
        }
        $options += '--signAppIdentity', $env:MACOS_APP_IDENTITY, '--signInstallIdentity', $env:MACOS_INSTALLER_IDENTITY,
            '--keychain', $env:MACOS_KEYCHAIN, '--notaryProfile', $env:MACOS_NOTARY_PROFILE
    }
    $PSNativeCommandUseErrorActionPreference = $true
    $arch = if ($app.Rid -eq 'osx-x64') { 'x86_64' } else { 'arm64' }
    foreach ($file in $app.Binaries) { & lipo "$raw/$file" -verify_arch $arch }
    $bundle = New-AppBundle $app $raw $work.FullName
    Invoke-UnixPack $app $bundle $output "$bundle/Contents/Resources/TEdit.icns" $options

    # Inspect the installer's actual .app without running its postinstall script.
    $package = "$output/$($app.Id)-$($app.Feed)-Setup.pkg"
    $expanded = Join-Path $work.FullName 'expanded'
    & pkgutil --expand-full $package $expanded
    $found = @(Get-ChildItem -LiteralPath $expanded -Directory -Filter 'TEdit.app' -Recurse)
    if ($found.Count -ne 1) { throw 'Expected one TEdit.app in the installer.' }
    $installed = $found[0].FullName
    $bin = "$installed/Contents/MacOS"
    $payload = @{ 'Contents/Info.plist' = "$installed/Contents/Info.plist" }
    foreach ($file in $app.Binaries + 'UpdateMac') {
        & lipo "$bin/$file" -verify_arch $arch
        if (!([IO.File]::GetUnixFileMode("$bin/$file") -band [IO.UnixFileMode]::UserExecute)) {
            throw "Missing execute permission for $file."
        }
        $payload["Contents/MacOS/$file"] = "$bin/$file"
    }
    foreach ($file in $app.Resources) {
        if ((Get-FileHash -LiteralPath "$bin/$file").Hash -ne (Get-FileHash -LiteralPath "$raw/$file").Hash) {
            throw "Incorrect application resource $file."
        }
    }
    foreach ($file in $app.Resources + 'TEdit.icns' + 'sq.version') {
        $payload["Contents/Resources/$file"] = "$installed/Contents/Resources/$file"
    }
    Assert-AppManifest $app ([IO.File]::ReadAllText("$bin/sq.version"))
    Assert-UnixFeed $app $output $payload @('Content','schematics','MapColors.xml','THIRD-PARTY-NOTICES.txt','sq.version')
    if ($Signed) { Assert-DeveloperID $installed $package }
    Move-Item -LiteralPath $output -Destination $destination
    Write-Host "Verified $($app.Rid) installer and update feed in $destination."
} finally { $work.Delete($true) }
