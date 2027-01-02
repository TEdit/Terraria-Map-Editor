#!/usr/bin/env bash
# Usage: bash packaging/flatpak/build.sh TEditAvalonia-5.3-beta1-linux-x64.zip destination.flatpak 5.3-beta1
# Requires flatpak, ostree, appstream, appstream-compose, desktop-file-utils and python3.
# This repackages a self-contained release. No remote, installed SDK or app installation is needed.
set -euo pipefail

full='^[0-9]+(\.[0-9]+){2,3}(-[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)*)?$'
short='^(0|[1-9][0-9]{0,4})[.](0|[1-9][0-9]{0,4})-beta(0|[1-9][0-9]{0,8})$'
if [[ $# != 3 || $2 != *.flatpak || ! ( $3 =~ $full || $3 =~ $short ) ]]; then
    echo "Usage: $0 ZIP OUTPUT.flatpak VERSION" >&2
    exit 2
fi
zip=$1
output=$2
version=$3
if [[ ${zip##*/} != "TEditAvalonia-$version-linux-x64.zip" || $version == *preflight* ]]; then
    echo "Expected a release ZIP for Linux x64 (glibc) matching version $version" >&2
    exit 2
fi
if [[ -e $output || -L $output ]]; then
    echo "Destination already exists: $output" >&2
    exit 2
fi

here=$(cd -- "$(dirname -- "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
app=dev.tedit.TEdit
branch=stable
release_type=stable
if [[ $version == *-* ]]; then
    branch=beta
    release_type=development
fi
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
build=$work/build
files=$build/files
mkdir -p "$files/lib/tedit" "$build/var"

# Only accept the known portable payload. No archive-supplied paths, symlinks or
# file modes are used to install files into the Flatpak.
python3 - "$zip" "$files/lib/tedit" <<'PY'
import pathlib
import shutil
import struct
import sys
import zipfile

target = pathlib.Path(sys.argv[2])
binaries = {"TEdit5", "libSDL2-2.0.so.0", "libopenal.so", "libSkiaSharp.so", "libHarfBuzzSharp.so"}
assets = {"Content/Vanilla.tpack", "MapColors.xml", "THIRD-PARTY-NOTICES.txt"}
assets.update(f"schematics/{name}.{ext}" for name in ("Castle", "SampleHouse") for ext in ("json", "TEditHGSch"))
expected = binaries | assets
with zipfile.ZipFile(sys.argv[1]) as archive:
    actual = archive.namelist()
    if set(actual) != expected or len(actual) != len(expected):
        raise SystemExit(f"Unexpected, missing or duplicate files in portable ZIP: {set(actual) ^ expected}")
    for name in sorted(expected):
        path = target / name
        path.parent.mkdir(exist_ok=True)
        with archive.open(name) as source, path.open("xb") as dest:
            shutil.copyfileobj(source, dest)
        with path.open("rb") as source:
            header = source.read(4096)
        if not header:
            raise SystemExit(f"Empty payload: {name}")
        if name in binaries and (header[:6] != b"\x7fELF\x02\x01" or header[18:20] != b"\x3e\x00"):
            raise SystemExit(f"Expected a Linux x86-64 ELF binary: {name}")
        if name == "TEdit5" and b"/lib64/ld-linux-x86-64.so.2" not in header:
            raise SystemExit("Expected the glibc Linux apphost")
        if name == "Content/Vanilla.tpack":
            magic, index = struct.unpack("<4sI", header[:8])
            if magic != b"TEP2" or not 8 < index < path.stat().st_size:
                raise SystemExit("Invalid Vanilla.tpack header or index")
        path.chmod(0o755 if name == "TEdit5" else 0o644)
PY

install -Dm644 "$here/metadata" "$build/metadata"
install -Dm755 "$here/tedit" "$files/bin/tedit"
install -Dm644 "$repo/LICENSE" "$files/share/licenses/$app/LICENSE"
install -Dm644 "$repo/docs/Icons/tedit.png" "$files/share/icons/hicolor/128x128/apps/$app.png"
desktop=$files/share/applications/$app.desktop
install -Dm644 "$here/$app.desktop" "$desktop"
install -Dm644 "$here/$app.xml" "$files/share/mime/packages/$app.xml"
metainfo=$files/share/metainfo/$app.metainfo.xml
mkdir -p "$files/share/metainfo"
date=$(date -u +%F)
sed -e "s/@VERSION@/$version/g" -e "s/@DATE@/$date/g" -e "s/@TYPE@/$release_type/g" \
    "$here/$app.metainfo.xml.in" > "$metainfo"
desktop-file-validate "$desktop"
appstreamcli validate --no-net "$metainfo"
appstreamcli compose --no-net --prefix=/ --origin="$app" --components="$app" \
    --result-root="$files" --data-dir="$files/share/app-info/xmls" \
    --icons-dir="$files/share/app-info/icons/flatpak" "$files"

flatpak build-finish --no-inherit-permissions "$build"
flatpak build-export --no-update-summary "$work/repo" "$build" "$branch"
flatpak build-bundle --arch=x86_64 --runtime-repo=https://dl.flathub.org/repo/flathub.flatpakrepo \
    "$work/repo" "$work/tedit.flatpak" "$app" "$branch"

# Import into an independent, disposable OSTree repository. Verify the delivered
# payload and exported launchers without installing or executing the application.
ostree --repo="$work/check" init --mode=archive
flatpak build-import-bundle "$work/check" "$work/tedit.flatpak"
ostree --repo="$work/check" checkout --user-mode "app/$app/x86_64/$branch" "$work/imported"
cmp "$build/metadata" "$work/imported/metadata"
diff -qr "$files" "$work/imported/files"
test -x "$work/imported/files/lib/tedit/TEdit5"
test -x "$work/imported/files/bin/tedit"
test -s "$work/imported/export/share/applications/$app.desktop"
test -s "$work/imported/export/share/mime/packages/$app.xml"
test -s "$work/imported/export/share/icons/hicolor/128x128/apps/$app.png"
test -s "$work/imported/files/share/app-info/xmls/$app.xml.gz"
mkdir -p -- "$(dirname -- "$output")"
mv -T -- "$work/tedit.flatpak" "$output"
printf 'Verified %s\n' "$output"
