#!/usr/bin/env python3
"""Builds every platform's app icon from art/logo.png (1024x1024: the ship cut from a captured frame with the CRT and
bloom on). Writes the Android launcher mipmaps (legacy + adaptive foreground) and the iOS 1024 icon; tools/package.sh
builds the macOS .icns from art/logo.png itself. Re-run after changing the logo and commit the outputs.

usage: tools/make_icons.py   (needs Pillow)
"""
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
logo = Image.open(ROOT / "art/logo.png").convert("RGB")
res = ROOT / "src/PocketSpace.Android/Resources"

# legacy launcher icon (48 dp) and the adaptive foreground (108 dp, full bleed on a black background; the ship sits
# well inside the 66 dp safe zone, so any launcher mask keeps it whole)
for name, scale in [("mdpi", 1), ("hdpi", 1.5), ("xhdpi", 2), ("xxhdpi", 3), ("xxxhdpi", 4)]:
    d = res / f"mipmap-{name}"
    d.mkdir(parents=True, exist_ok=True)
    size = round(48 * scale)
    logo.resize((size, size), Image.LANCZOS).save(d / "ic_launcher.png")
    fg = round(108 * scale)
    logo.resize((fg, fg), Image.LANCZOS).save(d / "ic_launcher_foreground.png")

anydpi = res / "mipmap-anydpi-v26"
anydpi.mkdir(parents=True, exist_ok=True)
(anydpi / "ic_launcher.xml").write_text(
    '<?xml version="1.0" encoding="utf-8"?>\n'
    '<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">\n'
    '  <background android:drawable="@android:color/black" />\n'
    '  <foreground android:drawable="@mipmap/ic_launcher_foreground" />\n'
    '</adaptive-icon>\n')

logo.save(ROOT / "src/PocketSpace.iOS/Assets.xcassets/AppIcon.appiconset/Icon-1024.png")
print("icons written")
