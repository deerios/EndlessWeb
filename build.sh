#!/usr/bin/env bash
# Builds the page into site/, ready for GitHub Pages or any other host of plain files.
#
#   ./build.sh                       with the relay below
#   RELAY=ws://localhost:8080 ./build.sh
#   ./build.sh -p:RunAOTCompilation=false   much faster to build, but slow to play
#
# Needs .NET 10 with `dotnet workload install wasm-tools`, python3 with numpy and Pillow, and flac. EndlessCore and Endless.Designer lie beside
# this folder. What is made from large files is kept in assets/; delete that to make it again.
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
relay=${RELAY:-wss://endlessrelay-production.up.railway.app}
game=${GAME:-$HOME/Downloads/EOzipped028}
instruments=${INSTRUMENTS:-/usr/share/soundfonts/FluidR3_GM.sf2}
fonts=${FONTS:-$HOME/Projects/EndlessClient-core/EndlessClient/ContentPipeline/BitmapFonts}
smooth=${SMOOTH_FONT:-/usr/share/fonts/liberation/LiberationSans-Regular.ttf}
core=${ENDLESSCORE:-../EndlessCore}

if [ ! -f assets/instruments/instruments.flac ]; then
    mkdir -p assets
    python3 tools/instruments.py "$instruments" "$game" assets/instruments.sf2
    python3 tools/split_instruments.py assets/instruments.sf2 assets/instruments
fi
# In Merienda, which is free. The letters that Endless.Designer has for itself are those of Forte.
if [ ! -f assets/letters/letters.json ]; then
    mkdir -p assets/letters
    (letters=$PWD/assets/letters; cd ../Endless.Designer && ENDLESS_FONT=fonts/Merienda.ttf DESIGNER_LETTERS=$letters python3 scripts/sheets.py)
fi

# What is compiled ahead of time loses its code, and a build without that would take over the empty shells and crash.
rm -rf out src/obj src/bin
dotnet publish src -c Release -o out -nologo -v q -clp:NoSummary "$@"
new=out/wwwroot
cp "$core/src/EndlessCore.Client.Browser/wwwroot/audio.js" LICENSES.txt "$new"
mkdir "$new/fonts" "$new/letters" "$new/instruments"
cp "$fonts"/sans_{09,11,13}px{.fnt,_0.png} "$new/fonts"
cp "$smooth" "$new/fonts/smooth.ttf"
cp assets/letters/{letters.json,dialog.png,screws.png} "$new/letters"
cp assets/instruments/instruments.{head,flac,tail} "$new/instruments"
python3 - "$relay" "$new" <<'PY'
import json, sys
from pathlib import Path
relay, site = sys.argv[1], Path(sys.argv[2])
files = [{"at": f"/{one.parent.name}/{one.name}", "url": f"{one.parent.name}/{one.name}"} for folder in ("fonts", "letters") for one in sorted((site / folder).iterdir())]
# Where the client looks for a smooth font first.
for one in files:
    if one["url"] == "fonts/smooth.ttf":
        one["at"] = "/usr/share/fonts/liberation/LiberationSans-Regular.ttf"
(site / "site.json").write_text(json.dumps({"relay": relay, "files": files}, indent=1))
PY
# Otherwise GitHub leaves out what begins with _.
touch "$new/.nojekyll"
# None of the original may ever get in.
if find "$new" -iregex '.*\.\(egf\|edf\|emf\|eif\|enf\|ehf\|mid\|wav\)' | grep .; then
    echo "These belong to the original and may not be given away." >&2
    exit 1
fi
rm -rf site
mv "$new" site
du -sh site
