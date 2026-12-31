#!/usr/bin/env python3
"""
Takes the sounds out of a file of instruments and packs them without loss. main.js puts them back.

    python3 tools/split_instruments.py <instruments.sf2> <folder>
"""
import subprocess
import sys
from pathlib import Path

file, folder = Path(sys.argv[1]).read_bytes(), Path(sys.argv[2])
folder.mkdir(parents=True, exist_ok=True)
start = file.index(b"sdtasmpl") + 12
end = start + int.from_bytes(file[start - 4:start], "little")
(folder / "instruments.head").write_bytes(file[:start])
(folder / "instruments.tail").write_bytes(file[end:])
subprocess.run(["flac", "--silent", "--force", "--best", "--force-raw-format", "--endian=little", "--sign=signed", "--channels=1", "--bps=16",
                "--sample-rate=44100", "-o", folder / "instruments.flac", "-"], input=file[start:end], check=True)
