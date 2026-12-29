#!/bin/bash
# Makes a release that installed copies can update to. It uploads nothing.
#   ./release.sh setup owner/repo            once: where releases will live (a GitHub project, or an https:// folder of your own)
#   ./release.sh 0.2.0 "What is new"         builds, signs and checks dist/release/{FinishbellSetup.exe,update.json}
# The private key stays in your user folder, outside the project. Keep a copy somewhere safe: without it, copies that are
# already installed cannot be updated any more. Anyone who has it could update them, so never put it online.
set -e; cd "$(dirname "$0")"; P=src/Finishbell/Finishbell.csproj; KEY="${FINISHBELL_KEY:-$HOME/.finishbell/update-key.pem}"
value() { sed -n "s/.*Include=\"$1\" Value=\"\([^\"]*\)\".*/\1/p" $P; }
public() { openssl pkey -in "$KEY" -pubout -outform DER | openssl base64 -A; }
if [ "$1" = setup ]; then
  case "$2" in https://*) URL="${2%/}/" ;; */*) [[ "$2" =~ ^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$ ]] || { echo "That is not owner/repo."; exit 1; }; URL="https://github.com/$2/releases/latest/download/" ;; *) echo "usage: ./release.sh setup owner/repo   or   https://your.site/folder"; exit 1 ;; esac
  if [ ! -f "$KEY" ]; then
    [ -z "$(value UpdateKey)" ] || { echo "A key is already built in, but $KEY is missing. Put your copy of it back. A new one would cut off every installed copy."; exit 1; }
    mkdir -p "$(dirname "$KEY")"; openssl ecparam -name prime256v1 -genkey -noout -out "$KEY"; chmod 600 "$KEY"; echo "Made a new key: $KEY"; echo "Keep a copy of it somewhere safe."
  fi
  sed -i -e "s|\(Include=\"UpdateUrl\" Value=\"\)[^\"]*|\1$URL|" -e "s|\(Include=\"UpdateKey\" Value=\"\)[^\"]*|\1$(public)|" $P; echo "Updates come from $URL"; exit
fi
V="$1"; NOTES="$2"; OUT="${FINISHBELL_OUT:-dist/release}"
[[ "$V" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "usage: ./release.sh 0.2.0 \"What is new\""; exit 1; }
if [ -z "$FINISHBELL_KEY" ]; then  # a real release, not a test
  [ -n "$(value UpdateUrl)" ] || { echo "First say where releases live: ./release.sh setup owner/repo"; exit 1; }
  [ -f "$KEY" ] || { echo "$KEY is missing. Put your copy of it back."; exit 1; }
  [ "$(public)" = "$(value UpdateKey)" ] || { echo "The key in $KEY is not the one built into the app."; exit 1; }
  sed -i "s|<Version>[^<]*</Version>|<Version>$V</Version>|" Directory.Build.props
fi
export FinishbellVersion="$V"; [ -n "$FINISHBELL_BUILT" ] || ./publish.sh
mkdir -p "$OUT"; F="$OUT/FinishbellSetup.exe"; cp "${FINISHBELL_BUILT:-dist/FinishbellSetup.exe}" "$F"
IS=$(powershell -NoProfile -c "[Reflection.AssemblyName]::GetAssemblyName((Resolve-Path '$F')).Version.ToString(3)" | tr -d '\r'); [ "$IS" = "$V" ] || { echo "The installer says it is $IS, not $V."; exit 1; }
SIZE=$(stat -c %s "$F"); HASH=$(sha256sum "$F" | cut -d' ' -f1); T=$(mktemp -d); trap 'rm -rf "$T"' EXIT
printf 'finishbell-update-1\n%s\n%s\n%s\n%s' "$V" "$SIZE" "$HASH" "$NOTES" > "$T/said"
openssl dgst -sha256 -sign "$KEY" -out "$T/sig" "$T/said"; openssl pkey -in "$KEY" -pubout -out "$T/pub"; openssl dgst -sha256 -verify "$T/pub" -signature "$T/sig" "$T/said" > /dev/null
json() { printf %s "$1" | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' -e 's/\t/\\t/g' | sed -e ':a;N;$!ba;s/\n/\\n/g'; }
printf '{\n  "version": "%s",\n  "size": %s,\n  "sha256": "%s",\n  "notes": "%s",\n  "signature": "%s"\n}\n' "$V" "$SIZE" "$HASH" "$(json "$NOTES")" "$(openssl base64 -A -in "$T/sig")" > "$OUT/update.json"
echo "Ready in $OUT: FinishbellSetup.exe and update.json, version $V."
case "$(value UpdateUrl)" in https://github.com/*) R=$(value UpdateUrl | cut -d/ -f4,5); echo "To publish it:"; echo "  gh release create v$V $OUT/FinishbellSetup.exe $OUT/update.json --repo $R --title \"Finishbell $V\" --notes \"...\"" ;; https://*) echo "To publish it, upload both files to $(value UpdateUrl)" ;; esac
