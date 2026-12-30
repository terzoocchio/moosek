#!/bin/bash
# Fa Moosek.app e il suo DMG, poi monta il DMG e prova l'app da lì. Va eseguito su un Mac.
#   bash strumenti/mac.sh arm64|x64 cartella-dei-resoconti
set -euo pipefail
tipo=$1; esito=$(mkdir -p "$2" && cd "$2" && pwd)
cd "$(dirname "$0")/.."
versione=$(sed -n 's#.*<Version>\(.*\)</Version>.*#\1#p' src/Moosek.Mac/Moosek.Mac.csproj)
lavoro=$(mktemp -d)
app="$lavoro/disco/Moosek.app"

echo "== Compilo Moosek $versione per $tipo"
dotnet publish src/Moosek.Mac -c Release -r "osx-$tipo" --self-contained -p:PublishSingleFile=true -o "$lavoro/pub" 2>&1 | grep -E "error|warning IL|->" | sort -u || true
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$lavoro/pub/" "$app/Contents/MacOS/"
cp src/Moosek.Mac/Moosek.icns "$app/Contents/Resources/"
sed "s/VERSIONE/$versione/g" src/Moosek.Mac/Info.plist > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
ls -la "$app/Contents/MacOS"
# Firma locale: senza, sui Mac con processore Apple un programma non parte affatto. Non è una firma da sviluppatore registrato.
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict --verbose=2 "$app"

echo "== Faccio il DMG"
ln -s /Applications "$lavoro/disco/Applicazioni"
dmg="$esito/Moosek-$versione-$([ "$tipo" = arm64 ] && echo Apple-Silicon || echo Intel).dmg"
for i in 1 2 3; do hdiutil create -volname Moosek -srcfolder "$lavoro/disco" -fs HFS+ -format UDZO -ov "$dmg" && break; sleep 5; done
hdiutil verify "$dmg"
ls -la "$dmg"; shasum -a 256 "$dmg"; du -sh "$app"

echo "== Provo l'app dal DMG"
hdiutil attach -nobrowse -mountpoint "$lavoro/volume" "$dmg" > /dev/null
trap 'hdiutil detach "$lavoro/volume" -force > /dev/null 2>&1 || true' EXIT
musica="$lavoro/musica"; profilo="$lavoro/profilo"; mkdir -p "$musica" "$profilo"
cp tests/Moosek.Tests/Samples/tono.mp3 tests/Moosek.Tests/Samples/rumore.flac "$musica/"
exe="$lavoro/volume/Moosek.app/Contents/MacOS/Moosek"
"$exe" --profilo "$profilo" "$musica/tono.mp3" "$musica/rumore.flac" > "$esito/app.txt" 2>&1 &
pid=$!
sleep 12
screencapture -x "$esito/schermo.png" || echo "schermo non disponibile"
kill -0 $pid && echo "L'app è aperta: $(ps -o rss=,%cpu= -p $pid) (KB, % processore)"
osascript -e 'tell application "System Events" to get name of every window of (first process whose unix id is '$pid')' 2>&1 | head -3 || true
kill -TERM $pid; sleep 2; kill -0 $pid 2>/dev/null && { echo "Non si è chiusa"; kill -9 $pid; } || echo "Si è chiusa"
find "$profilo" -type f | sed "s#$lavoro/##"
errori=$(find "$profilo" "$HOME/Library" -name errori.txt 2>/dev/null | head -1)
if [ -n "$errori" ]; then echo "== Errori annotati dall'app"; cat "$errori"; exit 1; fi
grep -cE "org.skia.ganesh" "$esito/app.txt" || true
echo "== Finito"
