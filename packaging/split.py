#!/usr/bin/env python3
"""Splits the release ZIP into parts small enough for upload limits, with a BAT that joins and verifies them."""
import glob, hashlib, os

PART = 6_500_000
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
source = glob.glob(os.path.join(root, "dist", "SlideShow-*.zip"))[0]
name = os.path.basename(source)
out = os.path.join(root, "dist", "split")
os.makedirs(out, exist_ok=True)
data = open(source, "rb").read()
parts = []
for i in range(0, len(data), PART):
    parts.append(f"{name}.{len(parts) + 1:03}")
    with open(os.path.join(out, parts[-1]), "wb") as f:
        f.write(data[i:i + PART])

lines = ["@echo off", "setlocal", 'cd /d "%~dp0"']
# Drive may add .zip to parts it recognises as ZIP data.
lines += [f'if not exist "{p}" if exist "{p}.zip" ren "{p}.zip" "{p}"' for p in parts]
lines += [f'if not exist "{p}" (echo MISSING FILE: {p} & goto fail)' for p in parts]
lines += [
    "echo Joining " + str(len(parts)) + " files...",
    f'copy /b /y "{parts[0]}" "{name}" >nul || goto fail',
]
lines += [f'copy /b /y "{name}"+"{p}" "{name}" >nul || goto fail' for p in parts[1:]]
lines += [
    f'certutil -hashfile "{name}" SHA256 | findstr /i "{hashlib.sha256(data).hexdigest()}" >nul || goto damaged',
    f"echo OK: {name} is ready. Extract it, then run SlideShow.exe",
    'if not "%~1"=="/q" pause',
    "exit /b 0",
    ":damaged",
    f'del "{name}"',
    "echo CHECKSUM ERROR: download the files again.",
    ":fail",
    "echo FAILED.",
    'if not "%~1"=="/q" pause',
    "exit /b 1",
]
with open(os.path.join(out, "합치기.bat"), "w", encoding="ascii", newline="\r\n") as f:
    f.write("\n".join(lines) + "\n")
print(len(parts), "parts")
