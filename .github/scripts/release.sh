#!/usr/bin/env bash
# Veröffentlicht die geprüfte Gameview.exe als Release.
# EXTRA nennt weitere Dateien, getrennt durch Leerzeichen.
# Braucht: TAG (leer beim Start per Knopf), COMMIT, EXE, NOTES und für gh GH_TOKEN und GH_REPO.
set -euo pipefail

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "::error::Keine gültige Version in Directory.Build.props: '$version'"; exit 1; }
wanted="v$version"
tag="${TAG:-$wanted}"
if [[ $tag != "$wanted" ]]; then
  echo "::error::Die Markierung heißt $tag, in Directory.Build.props steht aber $version. Erwartet wird $wanted."
  exit 1
fi
[[ $(basename "$EXE") == Gameview.exe && -s $EXE ]] || { echo "::error::Gameview.exe fehlt"; exit 1; }
files=("$EXE")
for file in ${EXTRA:-}; do
  [[ -s $file ]] || { echo "::error::$file fehlt"; exit 1; }
  files+=("$file")
done

# Alle Releases auflisten, dann ist ein Fehler bei der Abfrage nicht mit "gibt es noch nicht" zu verwechseln
releases=$(gh release list --limit 1000 --json tagName --jq '.[].tagName')
if grep -qxF "$tag" <<<"$releases"; then
  # Auf der Release-Seite angelegt: nur die fehlende Datei ergänzen, nie eine vorhandene ersetzen
  assets=$(gh release view "$tag" --json assets --jq '.assets[].name')
  for file in "${files[@]}"; do
    name=$(basename "$file")
    if grep -qxF "$name" <<<"$assets"; then
      echo "$tag hat schon eine $name, nichts zu tun."
    else
      gh release upload "$tag" "$file"
      echo "$name an $tag angehängt."
    fi
  done
else
  # gh veröffentlicht erst, wenn die Datei vollständig hochgeladen ist
  gh release create "$tag" "${files[@]}" --target "$COMMIT" --title "Gameview $version" --notes-file "$NOTES"
  echo "$tag veröffentlicht."
fi
