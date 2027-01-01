param(
    [string] $ReleasePath = ".\release",
    [string] $VersionPrefix = "5.1.0",
    [string] $VersionSuffix = $null,
    [string] $Channel = "stable",
    [ValidateSet("win-x64", "win-arm64")]
    [string] $Platform = "win-x64"
)

$velopackPublishPath = "publish\velopack"
$zipPublishPath = "publish\legacy"

$platforms = $(
    ## linux builds ##
    # "linux-arm64",
    # "linux-musl-x64",
    # "linux-x64",
    # "linux-musl-arm64",
    ## windows ##
    $Platform
    ## mac ##
    # "osx-x64",
    # "osx-arm64"
)

if (Test-Path -Path ".\publish") { Remove-Item -Path ".\publish" -Force -Recurse }

$fullVersion = $VersionPrefix
if (![String]::IsNullOrWhitespace($VersionSuffix)) {
    $fullVersion = "$VersionPrefix-$VersionSuffix"
}
$archiveVersion = $fullVersion
# Normalize the short beta tag and git-describe builds to numeric SemVer for Velopack.
if ($fullVersion -cmatch '^([0-9]+\.[0-9]+)-beta(0|[1-9][0-9]*)(\.ci\.[0-9]+)?$') {
    $VersionPrefix = "$($Matches[1]).0"
    $VersionSuffix = "beta.$($Matches[2])$($Matches[3])"
    $fullVersion = "$VersionPrefix-$VersionSuffix"
}

$platforms | ForEach-Object {
    # 1. Velopack publish (non-single-file, needed for delta packages)
    $velopackArgs = @(
        "publish"
        "-c"
        "Release"
        "-r"
        $_
        "--self-contained"
        "true"
        "-o"
        ".\$velopackPublishPath\$_"
        "/p:VersionPrefix=""$VersionPrefix"""
        "/p:VersionSuffix=""$VersionSuffix"""
    )

    $velopackArgs += ".\src\TEdit\TEdit.csproj"

    Write-Host "Publishing for Velopack ($_ )..."
    & dotnet $velopackArgs
    if ($LASTEXITCODE) { throw "WPF publish failed with exit code $LASTEXITCODE." }

    if (Test-Path -Path ".\schematics") { Copy-Item -Path ".\schematics" -Destination ".\$velopackPublishPath\$_\" -Recurse }

    # 2. Zip publish (single-file for portable users)
    $zipArgs = @(
        "publish"
        "-c"
        "Release"
        "-r"
        $_
        "--self-contained"
        "true"
        "-p:PublishSingleFile=true"
        "-o"
        ".\$zipPublishPath\$_"
        "/p:VersionPrefix=""$VersionPrefix"""
        "/p:VersionSuffix=""$VersionSuffix"""
    )

    $zipArgs += ".\src\TEdit\TEdit.csproj"

    Write-Host "Publishing for portable zip ($_ )..."
    & dotnet $zipArgs
    if ($LASTEXITCODE) { throw "WPF portable publish failed with exit code $LASTEXITCODE." }

    if (Test-Path -Path ".\schematics") { Copy-Item -Path ".\schematics" -Destination ".\$zipPublishPath\$_\" -Recurse }

    # 3. Create ZIP release (portable)
    $archiveSuffix = if ($_ -eq "win-arm64") { "-arm64" } else { "" }
    $filename = ".\$ReleasePath\TEdit-$archiveVersion$archiveSuffix.zip"

    Compress-Archive -Path ".\$zipPublishPath\$_\*" -DestinationPath $filename

    # Bundling the mixed-mode WPF libraries crashes before the splash screen (#2575).
    # Check the actual ZIP against the unbundled self-contained publish.
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $filename).Path)
    try {
        foreach ($name in 'DirectWriteForwarder.dll', 'System.Printing.dll', 'ijwhost.dll') {
            $entry = $archive.GetEntry($name)
            if (!$entry -or !$entry.Length) { throw "Missing WPF dependency $name in $filename." }
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath ".\$velopackPublishPath\$_\$name").Hash) {
                throw "Incorrect WPF dependency $name in $filename."
            }
        }
    } finally { $archive.Dispose() }

    # The update channels contain only x64 packages, so Arm64 is a portable zip without updates.
    if ($_ -eq "win-arm64") { return }

    # 4. Pack with Velopack
    Write-Host "Packing with Velopack (channel: $Channel)..."
    vpk pack -u TEdit -v $fullVersion -p ".\$velopackPublishPath\$_" --channel $Channel --icon ".\src\TEdit\Images\tedit.ico" --packAuthors "BinaryConstruct" -o ".\$ReleasePath"
    if ($LASTEXITCODE) { throw "WPF packaging failed with exit code $LASTEXITCODE." }
}
