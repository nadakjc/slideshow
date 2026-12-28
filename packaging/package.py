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

with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for folder, dirs, files in os.walk(app):
        dirs.sort()
        for name in sorted(files):
            path = os.path.join(folder, name)
            z.write(path, os.path.join("SlideShow", os.path.relpath(path, app)))
    with open(os.path.join(root, "packaging", "사용설명서.txt"), encoding="utf-8") as f:
        z.writestr("SlideShow/사용설명서.txt", "\ufeff" + f.read().replace("\n", "\r\n"))
    with open(os.path.join(root, "packaging", "THIRD-PARTY.txt"), encoding="utf-8") as f:
        z.writestr("SlideShow/licenses/THIRD-PARTY.txt", "\ufeff" + f.read().replace("\n", "\r\n"))
    for name, path in licences.items():
        z.write(path, f"SlideShow/licenses/{name}")
print(target, os.path.getsize(target))
