#requires -Version 7.3
# Build standalone CLI folders without desktop runtimes or an MCP server.
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string[]] $RuntimeIdentifier = @([Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier),
    [string] $ReleasePath = (Join-Path $PSScriptRoot 'release')
)

$ErrorActionPreference = 'Stop'
foreach ($rid in $RuntimeIdentifier) {
    $output = Join-Path $ReleasePath "TEdit.Cli-$rid"
    dotnet publish (Join-Path $PSScriptRoot 'src/TEdit.Cli') -c Release -r $rid --self-contained true -o $output
    if ($LASTEXITCODE) { throw "CLI publish failed for $rid." }
    $deps = Get-Content -LiteralPath (Join-Path $output 'TEdit.Cli.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    if ($deps.libraries.Keys -match '^(TEdit\.Mcp|ModelContextProtocol.*|Avalonia.*|Microsoft\.AspNetCore.*)/') {
        throw "Unexpected server or UI dependency in $rid CLI."
    }
}
