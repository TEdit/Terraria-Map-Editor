#requires -Version 7.3
<#
.SYNOPSIS
Build the browser version of TEdit as a folder of static files.
.DESCRIPTION
Needs the .NET 11 SDK and its wasm-tools workload. Ahead-of-time compilation takes several minutes.
The output is ready for the Worker in deploy/web: files over the 25 MiB Workers limit are kept only
as Brotli copies, which the Worker serves. Use -KeepLargeFiles for any other static file server.
.EXAMPLE
./build-web.ps1 -Version 5.3-beta6
#>
[CmdletBinding()]
param(
    # A release tag, such as 5.3-beta6 or 5.3.0. Without it, the project's own version is used.
    [ValidatePattern('^$|^\d+\.\d+(\.\d+){0,2}(-[0-9A-Za-z.-]+)?$')]
    [string] $Version = '',
    [string] $ReleasePath = (Join-Path $PSScriptRoot 'release/web'),
    [switch] $KeepLargeFiles
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'
$limit = 25MB
$project = Join-Path $PSScriptRoot 'src/TEdit5.Browser'
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReleasePath)
if ((Test-Path -LiteralPath $destination) -and (Get-ChildItem -LiteralPath $destination -Force | Select-Object -First 1) -and
    !(Test-Path -LiteralPath (Join-Path $destination '_framework'))) {
    throw "$destination holds other files. Choose an empty folder."
}

$options = @()
if ($Version) {
    # Match the desktop packages: 5.3-beta6 is version 5.3.0-beta.6.
    $number, $suffix = $Version -split '-', 2
    if ($number -notmatch '\.\d+\.') { $number += '.0' }
    $options += "-p:VersionPrefix=$number"
    if ($suffix) { $options += "-p:VersionSuffix=$($suffix -creplace '^beta(\d+)$', 'beta.$1')" }
}

# Reused object files can produce a site that stops at the loading screen.
foreach ($folder in 'obj/Release', 'bin/Release') {
    $path = Join-Path $project $folder
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
}
$work = Join-Path ([IO.Path]::GetTempPath()) "tedit-web-$([Guid]::NewGuid().ToString('N'))"
try {
    dotnet publish $project -c Release -o $work @options
    if ($LASTEXITCODE -ne 0) { throw 'The web build failed.' }
    $site = Join-Path $work 'wwwroot'
    foreach ($name in 'index.html', 'main.js', 'data/Vanilla.tpack', 'data/MapColors.xml', '_framework',
        'fonts/NotoSansCJKsc-Regular.otf', 'fonts/NotoSansCJKtc-Regular.otf',
        'fonts/NotoSansCJKjp-Regular.otf', 'fonts/NotoSansCJKkr-Regular.otf',
        'fonts/OFL-Noto.txt') {
        if (!(Test-Path -LiteralPath (Join-Path $site $name))) { throw "Missing $name in the web build." }
    }

    # Cloudflare compresses files itself, so the other precompressed copies are not needed.
    $large = @()
    if (!$KeepLargeFiles) { $large = @(Get-ChildItem -LiteralPath $site -Recurse -File | Where-Object Length -GT $limit) }
    foreach ($file in $large) {
        $copy = Get-Item -LiteralPath "$($file.FullName).br"
        if ($file.Extension -cne '.wasm' -or $file.Directory.Name -cne '_framework' -or $copy.Length -gt $limit) {
            throw "The Worker cannot serve $($file.Name)."
        }
        Remove-Item -LiteralPath $file.FullName
    }
    $keep = @($large | ForEach-Object { "$($_.FullName).br" })
    Get-ChildItem -LiteralPath $site -Recurse -File |
        Where-Object { $_.Extension -in '.br', '.gz', '.map' -and $_.FullName -notin $keep } |
        Remove-Item

    # Names in _framework contain a content hash. Font files are unhashed, so cache them for a week.
    Set-Content -LiteralPath (Join-Path $site '_headers') -Encoding utf8 -Value @(
        '/_framework/*', '  Cache-Control: public, max-age=31536000, immutable',
        '/fonts/*', '  Cache-Control: public, max-age=604800')

    if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
    [void][IO.Directory]::CreateDirectory((Split-Path $destination))
    Copy-Item -LiteralPath $site -Destination $destination -Recurse
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}

$files = Get-ChildItem -LiteralPath $destination -Recurse -File
'{0}: {1} files, {2:N1} MB' -f $destination, $files.Count, (($files | Measure-Object Length -Sum).Sum / 1MB)
foreach ($file in $large) { "Brotli only: $($file.Name)" }
