#!/usr/bin/env python3
"""Zips dist/SlideShow (output of `dotnet publish`) with the manual and licences."""
import glob, os, sys, zipfile

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
app = os.path.join(root, "dist", "SlideShow")
nuget = os.path.expanduser("~/.nuget/packages")
target = os.path.join(root, "dist", "SlideShow-1.0.0-win-x64.zip")

def one(pattern):
    found = sorted(glob.glob(pattern))
    if not found:
        sys.exit(f"missing: {pattern}")
    return found[-1]

licences = {
    "LibVLC-LGPL-2.1.txt": "/usr/share/common-licenses/LGPL-2.1",
    "Magick.NET-Notice.txt": one(f"{nuget}/magick.net-q8-x64/15.1.2/[Nn]otice*"),
    "dotnet-LICENSE.txt": one(f"{nuget}/microsoft.netcore.app.runtime.win-x64/*/LICENSE.TXT"),
    "dotnet-THIRD-PARTY-NOTICES.txt": one(f"{nuget}/microsoft.netcore.app.runtime.win-x64/*/THIRD-PARTY-NOTICES.TXT"),
}

def add(z, name, data):
    """Fixed timestamps, so the same input always gives the same ZIP."""
    info = zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0))
    info.compress_type = zipfile.ZIP_DEFLATED
    info.external_attr = 0o644 << 16
    z.writestr(info, data)

def read(path):
    with open(path, "rb") as f:
        return f.read()

def text(name):
    return b"\xef\xbb\xbf" + read(os.path.join(root, "packaging", name)).replace(b"\r\n", b"\n").replace(b"\n", b"\r\n")

with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for folder, dirs, files in os.walk(app):
        dirs.sort()
        for name in sorted(files):
            path = os.path.join(folder, name)
            add(z, os.path.join("SlideShow", os.path.relpath(path, app)), read(path))
    add(z, "SlideShow/사용설명서.txt", text("사용설명서.txt"))
    add(z, "SlideShow/licenses/THIRD-PARTY.txt", text("THIRD-PARTY.txt"))
    for name, path in licences.items():
        add(z, f"SlideShow/licenses/{name}", read(path))
print(target, os.path.getsize(target))
