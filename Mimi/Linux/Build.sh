#!/usr/bin/env bash
set -euo pipefail

here=$(cd -- "$(dirname -- "$0")" && pwd)
root=$(cd -- "$here/../.." && pwd)
cache=${XDG_CACHE_HOME:-$HOME/.cache}/mimi-patcher-build
version=$(sed -n 's|.*<Version>\([^<]*\)</Version>.*|\1|p' "$here/Patcher/Patcher.Linux.csproj")
name=Mimi-Patcher-$version-linux-x64
repo=https://github.com/isaac-btw/AmericasLauncher-linux
revision=96db4e46fefa101e2c20acffca9b51a7e3a4fac9
stock=AmericasLauncher-v0.1.7-linux-x64
archive=
upstream=
out=$root/Mimi/publish
usage() { echo "Usage: bash Build.sh [--original FILE.tar.gz] [--upstream GIT_CHECKOUT] [--out DIRECTORY]"; }
while (($#)); do
    case "$1" in
        --original) archive=$(realpath -e -- "${2:?missing archive}") ;;
        --upstream) upstream=$(realpath -e -- "${2:?missing checkout}") ;;
        --out) out=${2:?missing output folder} ;;
        -h|--help) usage; exit 0 ;;
        *) usage >&2; exit 2 ;;
    esac
    shift 2
done

mkdir -p -- "$cache" "$out"
out=$(realpath -- "$out")
job=$(mktemp -d "$cache/build.XXXXXXXX")
if [[ ${MIMI_KEEP_BUILD:-0} == 1 ]]; then
    echo "Working directory $job"
else
    trap 'rm -rf -- "$job"' EXIT
fi
verify() {
    local actual
    actual=$(sha256sum < "$1")
    [[ ${actual%% *} == "$2" ]] || { echo "SHA-256 mismatch for $1" >&2; exit 1; }
}

if [[ -z $archive ]]; then
    archive=$cache/$stock.tar.gz
    if [[ ! -f $archive ]]; then
        curl -fLsS --retry 3 "$repo/releases/download/v0.1.7/$stock.tar.gz" -o "$job/download"
        verify "$job/download" 879a406d10a383386fd60edfa372b13a7a8f1989d82063189d586c4f6ef0360a
        mv -- "$job/download" "$archive"
    fi
fi
verify "$archive" 879a406d10a383386fd60edfa372b13a7a8f1989d82063189d586c4f6ef0360a
tar -xzf "$archive" -C "$job" "$stock/AmericasLauncher"
original=$job/$stock/AmericasLauncher
verify "$original" b0502cea09257203ed131f7f786c617d72d9af69071d5260b7694e8322ce712f
if [[ -z $upstream ]]; then
    upstream=$cache/upstream-0.1.7
    if [[ ! -d $upstream ]]; then
        git clone --branch v0.1.7 --depth 1 "$repo.git" "$job/checkout"
        mv -T -- "$job/checkout" "$upstream"
    fi
fi
src=$job/mimi
launcher=$src/launcher-src
mkdir -p "$launcher" "$src/src/AmericasLauncher/Data"
git -C "$upstream" archive "$revision" LICENSE README.md src linux packaging | tar -xf - -C "$launcher"
sed 's/\r$//' "$here/GTA-VI-Linux.patch" | patch --batch --fuzz=0 -p1 -d "$launcher"
tar -C "$root" --exclude=bin --exclude=obj --exclude=publish --exclude=.git -cf - \
    LICENSE Mimi src/AmericasLauncher/Services/{DiscordMessage,DiscordRpcService,SaveScanner,VerifiedZip}.cs | tar -xf - -C "$src"
cp "$launcher/src/AmericasLauncher/Data/runners.json" "$src/src/AmericasLauncher/Data/"
cd "$src"
bsdtar --format zip -cf "$job/source.zip" LICENSE Mimi src launcher-src
sed -i -e 's/net8\.0/net10.0/g' -e 's|</PropertyGroup>|<DefineConstants>$(DefineConstants);LINUX</DefineConstants></PropertyGroup>|' \
    Mimi/Tests/Presence.csproj Mimi/MakeDelta/MakeDelta.csproj
dotnet run -c Release --project Mimi/Tests
flags=(-c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none)
dotnet publish "$launcher/src/AmericasLauncher.Linux/AmericasLauncher.Linux.csproj" "${flags[@]}" -p:Version=0.1.7 -o "$job/patched"
sha256sum "$job/patched/AmericasLauncher"
mkdir -p Mimi/Linux/Patcher/obj
cp "$job/source.zip" Mimi/Linux/Patcher/obj/
dotnet run -c Release --project Mimi/MakeDelta -- "$original" "$job/patched/AmericasLauncher" "$src/Mimi/Linux/Patcher/obj/launcher.delta"
dotnet publish Mimi/Linux/Patcher/Patcher.Linux.csproj "${flags[@]}" -p:EnableCompressionInSingleFile=true -o "$job/app"
mkdir "$job/$name"
install -m755 "$job/app/mimi-patcher" "$job/$name/"
install -m644 LICENSE Mimi/Dotnet-{License,Notices}.txt Mimi/Linux/{mimi-patcher.desktop,mimi-patcher.png,README-Linux.txt,Third-Party-Notices.txt,Patcher/fonts/OFL.txt} "$job/$name/"
"$job/$name/mimi-patcher" --create "$original" "$job/Play"
test -x "$job/Play/AmericasLauncher"
cmp "$job/Play/AmericasLauncher" "$job/patched/AmericasLauncher"
cmp "$job/Play/Data/runners.json" "$job/patched/Data/runners.json"
tar -czf "$job/$name.tar.gz" -C "$job" "$name"
digest=$(sha256sum < "$job/$name.tar.gz")
sed -e "s/@SHA256@/${digest%% *}/" -e "s/^pkgver=.*/pkgver=$version/" Mimi/Linux/PKGBUILD > "$job/PKGBUILD"
install -m644 "$job/$name.tar.gz" "$job/PKGBUILD" "$out/"
echo "Verified $out/$name.tar.gz"
