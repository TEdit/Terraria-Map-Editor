# Shared input and output checks for build-avalonia-{linux,macos}.ps1.
function Expand-UnixApp([string] $ArchivePath, [string] $Platform, [string] $Channel, [string] $Output) {
    $archive = Get-Item -LiteralPath $ArchivePath
    $component = '(?:0|[1-9][0-9]{0,4})'
    $number = '(?:0|[1-9][0-9]{0,8})'
    $suffix = if ($Channel -eq 'stable') { '' } else { "-$Channel\.$number(?:\.$number)?" }
    $target = if ($Platform -eq 'linux') { 'linux-x64' } else { 'osx-(?:arm64|x64)' }
    if ($Channel -eq 'beta' -and $archive.Name -cmatch "^TEditAvalonia-($component\.$component)-beta($number)-($target)\.zip$") {
        $version = "$($Matches[1]).0-beta.$($Matches[2])"
        $rid = $Matches[3]
    } elseif ($archive.Name -cmatch "^TEditAvalonia-($component\.$component\.$component$suffix)-($target)\.zip$") {
        $version = $Matches[1]
        $rid = $Matches[2]
    } else {
        throw "Expected a $Channel $Platform ZIP from build-avalonia.ps1."
    }

    $resources = @('Content/Vanilla.tpack', 'MapColors.xml', 'THIRD-PARTY-NOTICES.txt',
        'schematics/Castle.json', 'schematics/Castle.TEditHGSch',
        'schematics/SampleHouse.json', 'schematics/SampleHouse.TEditHGSch')
    $binaries = @('TEdit5')
    if ($Platform -eq 'linux') {
        $binaries += 'libSDL2-2.0.so.0', 'libopenal.so', 'libSkiaSharp.so', 'libHarfBuzzSharp.so'
    } else {
        $binaries += 'libSDL2-2.0.0.dylib', 'libopenal.dylib', 'libSkiaSharp.dylib',
            'libHarfBuzzSharp.dylib', 'libAvaloniaNative.dylib'
    }

    $zip = [IO.Compression.ZipFile]::OpenRead($archive.FullName)
    try {
        $required = $resources + $binaries
        if ($zip.Entries.Count -ne $required.Count) { throw 'Unexpected ZIP contents.' }
        foreach ($name in $required) {
            $entry = $zip.GetEntry($name)
            if (!$entry -or !$entry.Length -or ($entry.ExternalAttributes -band 0xF0000000) -eq 0xA0000000) {
                throw "Invalid or missing ZIP entry $name."
            }
        }
        [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip, $Output)
    } finally { $zip.Dispose() }

    $pack = [IO.BinaryReader]::new([IO.File]::OpenRead("$Output/Content/Vanilla.tpack"))
    try {
        $magic = $pack.ReadUInt32()
        $index = $pack.ReadInt32()
        if ($magic -ne 0x32504554 -or $index -le 8 -or $index -ge $pack.BaseStream.Length) {
            throw 'Invalid TEP2 texture pack.'
        }
    } finally { $pack.Dispose() }

    $app = [IO.BinaryReader]::new([IO.File]::OpenRead("$Output/TEdit5"))
    try {
        $header = [Convert]::ToHexString($app.ReadBytes(20))
        $pattern = switch ($rid) {
            'linux-x64' { '^7F454C460201.{24}3E00$' } # ELF64 little endian EM_X86_64
            'osx-x64'   { '^CFFAEDFE07000001.{8}02000000' } # Mach-O MH_EXECUTE
            'osx-arm64' { '^CFFAEDFE0C000001.{8}02000000' }
        }
        if ($header -cnotmatch $pattern) { throw "Incorrect TEdit5 apphost for $rid." }
        # The self-contained .NET bundle embeds its deps.json immediately before the bundle manifest.
        $tail = [int][Math]::Min([long]4194304, $app.BaseStream.Length)
        [void]$app.BaseStream.Seek(-$tail, [IO.SeekOrigin]::End)
        $deps = [Text.Encoding]::ASCII.GetString($app.ReadBytes($tail))
        if (!$deps.Contains('"TEdit5/' + $version + '"')) { throw "App version does not match $version." }
    } finally { $app.Dispose() }

    [pscustomobject]@{
        Rid = $rid
        Id = "TEditAvalonia.$rid"
        Feed = "avalonia-$rid-$Channel"
        Version = $version
        Binaries = $binaries
        Resources = $resources
    }
}

function Invoke-UnixPack($App, $InputDirectory, $Output, $Icon, [string[]] $Options) {
    if (Get-ChildItem Env:VPK_*) { throw 'Remove VPK_* environment overrides before packaging.' }
    & vpk --skip-updates pack --runtime $App.Rid --packId $App.Id --channel $App.Feed --packVersion $App.Version --packAuthors TEdit --packTitle TEdit --packDir $InputDirectory --outputDir $Output --mainExe TEdit5 --icon $Icon --delta None @Options
    if ($LASTEXITCODE) { throw "Velopack failed ($LASTEXITCODE)." }
}

function Assert-AppManifest($App, [xml] $Manifest, [string] $Source = 'sq.version') {
    # Velopack records the executable relative to --packDir, which is the .app root on macOS.
    $expected = @{
        id = $App.Id
        channel = $App.Feed
        version = $App.Version
        rid = $App.Rid
        mainExe = if ($App.Rid -clike 'osx-*') { 'Contents/MacOS/TEdit5' } else { 'TEdit5' }
    }
    foreach ($field in $expected.Keys) {
        $nodes = $Manifest.SelectNodes("/*[local-name()='package']/*[local-name()='metadata']/*[local-name()='$field']")
        if ($nodes.Count -ne 1) { throw "Expected one $field in $Source, found $($nodes.Count)." }
        $value = $nodes[0].InnerText
        if ($value -cne $expected[$field]) {
            # Log only short package identifiers and paths, never arbitrary XML or control characters.
            $actual = if ($value -cmatch '\A[A-Za-z0-9._/-]{1,128}\z') { $value } else { '<invalid>' }
            throw "Incorrect $field in $Source. Expected '$($expected[$field])', got '$actual'."
        }
    }
}

function Assert-UnixFeed($App, $Output, $Payload, [string[]] $ResourceLinks = @()) {
    $id = $App.Id
    $feed = $App.Feed
    $package = Get-Item -LiteralPath "$Output/$id-$($App.Version)-$feed-full.nupkg"
    $index = Get-Content -LiteralPath "$Output/releases.$feed.json" -Raw | ConvertFrom-Json
    $asset = $index.Assets[0]
    if ($index.Assets.Count -ne 1 -or $asset.Type -cne 'Full' -or $asset.PackageId -cne $id -or
        $asset.Version -cne $App.Version -or $asset.FileName -cne $package.Name -or
        $asset.Size -ne $package.Length -or $asset.SHA256 -ne (Get-FileHash -LiteralPath $package.FullName).Hash) {
        throw 'Update feed does not match the full package.'
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $reader = [IO.StreamReader]::new($zip.GetEntry("$id.nuspec").Open())
        try { Assert-AppManifest $App $reader.ReadToEnd() "$id.nuspec" }
        finally { $reader.Dispose() }
        foreach ($path in $Payload.Keys) {
            $stream = $zip.GetEntry("lib/app/$path").Open()
            try { $hash = (Get-FileHash -InputStream $stream).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath $Payload[$path]).Hash) { throw "Update payload mismatch for $path." }
        }
        # Velopack EasyZip represents internal links as files containing their relative targets.
        foreach ($link in $ResourceLinks) {
            $entry = $zip.GetEntry("lib/app/Contents/MacOS/$link.__symlink")
            if (!$entry) { throw "Missing update resource link for $link." }
            $reader = [IO.StreamReader]::new($entry.Open())
            try { $target = $reader.ReadToEnd().TrimEnd('/') }
            finally { $reader.Dispose() }
            if ($target -cne "../Resources/$link") { throw "Incorrect update resource link for $link." }
        }
    } finally { $zip.Dispose() }
}

function Get-NewPackageDirectory([string] $Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'ReleasePath cannot be empty.' }
    $destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    if (Test-Path -LiteralPath $destination) { throw "Choose a new output directory. $destination already exists." }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
    return $destination
}
