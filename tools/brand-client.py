
"""Puts this site's name and logos on a client: logo textures, translated text and (Mac) the app icon.

usage: brand-client.py <Ryzon.app or a Windows client folder> <backup folder>

Originals are copied to the backup folder once, so the script can be run again. A Mac app is signed again (ad hoc,
keeping its entitlements). Needs Pillow."""
import csv, io, pathlib, re, shutil, subprocess, sys, tempfile
from PIL import Image

BRAND = pathlib.Path(__file__).resolve().parent.parent / "server" / "src" / "Rbx.Api" / "Site" / "brand"

LOGOS = [
    (r"textures/loading/robloxlogo[^/]*\.png$", "icon.png"),
    (r"textures/ui/topbar/coloredlogo[^/]*\.png$", "icon.png"),
    (r"textures/ui/ingamemenu/roblox_logo[^/]*\.png$", "mark.png"),
    (r"textures/ui/shell/icons/platformlogo[^/]*\.png$", "mark.png"),
    (r"textures/ui/screenshothud/robloxlogo[^/]*\.png$", "wordmark.png"),
    (r"textures/ui/luaapp/graphic/auth/logo_white_[0-9]x\.png$", "wordmark.png"),
]


def main(root, backup):
    app = root.suffix == ".app"
    content = root / "Contents" / "Resources" if app else root

    def keep(path):
        saved = backup / path.relative_to(root)
        if not saved.exists():
            saved.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(path, saved)
        return saved

    logos = 0
    for path in content.rglob("*.png"):
        name = path.relative_to(content).as_posix().lower()
        for pattern, logo in LOGOS:
            if re.search(pattern, name):
                original = Image.open(keep(path))
                art = Image.open(BRAND / logo).convert("RGBA")
                art.thumbnail(original.size, Image.LANCZOS)
                canvas = Image.new("RGBA", original.size, (0, 0, 0, 0))
                canvas.alpha_composite(art, ((original.width - art.width) // 2, (original.height - art.height) // 2))
                canvas.save(path)
                logos += 1
                break

    texts = 0
    for path in content.rglob("*Localization*.csv"):
        rows = list(csv.reader(io.StringIO(keep(path).read_text(encoding="utf-8-sig"), newline="")))
        first = rows[0].index("Source")  
        for row in rows[1:]:
            for i in range(first, len(row)):
                renamed = re.sub(r"Roblox(?![A-Za-z0-9_.])", "Ryzon", row[i])
                texts += renamed != row[i]
                row[i] = renamed
        out = io.StringIO(newline="")
        csv.writer(out, lineterminator="\r\n").writerows(rows)
        with open(path, "w", encoding="utf-8-sig", newline="") as f:
            f.write(out.getvalue())

    if app:
        icon = content / "AppIcon.icns"
        keep(icon)
        source = Image.open(BRAND / "icon.png").convert("RGBA").resize((1024, 1024), Image.LANCZOS)
        with tempfile.TemporaryDirectory() as d:
            iconset = pathlib.Path(d) / "AppIcon.iconset"
            iconset.mkdir()
            for size in (16, 32, 128, 256, 512):
                source.resize((size, size), Image.LANCZOS).save(iconset / f"icon_{size}x{size}.png")
                source.resize((size * 2, size * 2), Image.LANCZOS).save(iconset / f"icon_{size}x{size}@2x.png")
            subprocess.run(["iconutil", "-c", "icns", str(iconset), "-o", str(icon)], check=True)
        
        subprocess.run(["plutil", "-remove", "CFBundleIconName", str(root / "Contents" / "Info.plist")], check=False, capture_output=True)
        entitlements = subprocess.run(["codesign", "-d", "--entitlements", "-", "--xml", str(root)], check=True, capture_output=True).stdout
        with tempfile.NamedTemporaryFile(suffix=".plist") as f:
            f.write(entitlements)
            f.flush()
            subprocess.run(["codesign", "--force", "--sign", "-", "--entitlements", f.name, str(root)], check=True)
        subprocess.run(["codesign", "--verify", "--deep", "--strict", str(root)], check=True)
    print(f"{logos} logo textures, {texts} translated strings")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve())
