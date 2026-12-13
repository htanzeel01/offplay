"""Draws the OffPlay icon: src/OffPlay.Shell/Assets/offplay.ico, the Android launcher icons
(src/OffPlay.Android/Resources/mipmap-*/ic_launcher.png) and a 512 px PNG for the docs.

    python tools/make-icon.py

The mark is "play, then the next one": a play triangle followed by a bar, white on a
violet-to-teal tile. Sizes of 32 px and under use a bolder drawing with no shadow so the
shape survives in the taskbar and the title bar. Needs Pillow.
"""
import io
import struct
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "OffPlay.Shell" / "Assets"
ANDROID = ROOT / "src" / "OffPlay.Android" / "Resources"
CANVAS = 1024
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
LAUNCHER = {"mdpi": 48, "hdpi": 72, "xhdpi": 96, "xxhdpi": 144, "xxxhdpi": 192}

# Violet (#8B5CF6) into teal (#17958C), meeting in a clear blue rather than the grey a
# straight blend of the two would give.
VIOLET, BLUE, TEAL = (139, 92, 246), (59, 120, 222), (23, 149, 140)
DEEP = (16, 24, 72)   # the tint of the shading and the mark's shadow


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def gradient(size):
    """Diagonal, corner to corner: violet (top left) through blue to teal (bottom right)."""
    small = Image.new("RGB", (128, 128))
    for y in range(128):
        for x in range(128):
            # The rounded tile cuts off the corners, so the pure colours start a little inside them.
            t = min(1.0, max(0.0, ((x + y) / 254 - 0.18) / 0.64))
            small.putpixel((x, y), lerp(VIOLET, BLUE, t / 0.5) if t < 0.5 else lerp(BLUE, TEAL, (t - 0.5) / 0.5))
    return small.resize((size, size), Image.BICUBIC)


def rounded(mask_points, blur):
    """A polygon with softly rounded corners: blur a hard mask, then cut it at half."""
    mask = Image.new("L", (CANVAS, CANVAS), 0)
    ImageDraw.Draw(mask).polygon(mask_points, fill=255)
    return mask.filter(ImageFilter.GaussianBlur(blur)).point(lambda v: 255 if v >= 128 else 0).filter(ImageFilter.GaussianBlur(2))


def draw(bold):
    margin = 24 if bold else 56
    radius = 210 if bold else 228
    tile = Image.new("L", (CANVAS, CANVAS), 0)
    ImageDraw.Draw(tile).rounded_rectangle((margin, margin, CANVAS - margin, CANVAS - margin), radius, fill=255)
    tile = tile.filter(ImageFilter.GaussianBlur(1.5))

    art = gradient(CANVAS).convert("RGBA")

    # A soft light from the top left and a little weight at the bottom give the tile some depth.
    glow = Image.new("L", (CANVAS, CANVAS), 0)
    ImageDraw.Draw(glow).ellipse((-380, -520, 900, 520), fill=34)
    art = Image.composite(Image.new("RGBA", art.size, (255, 255, 255, 255)), art, glow.filter(ImageFilter.GaussianBlur(160)))
    shade = Image.new("L", (CANVAS, CANVAS), 0)
    ImageDraw.Draw(shade).rectangle((0, 760, CANVAS, CANVAS), fill=30)
    art = Image.composite(Image.new("RGBA", art.size, DEEP + (255,)), art, shade.filter(ImageFilter.GaussianBlur(140)))

    # The mark: play triangle, then the "next" bar.
    if bold:
        triangle, bar, blur = [(250, 236), (250, 788), (668, 512)], (708, 236, 808, 788), 26
    else:
        triangle, bar, blur = [(292, 290), (292, 734), (640, 512)], (682, 290, 760, 734), 30
    mark = rounded(triangle, blur)
    ImageDraw.Draw(mark).rounded_rectangle(bar, (bar[2] - bar[0]) // 2 - 4, fill=255)

    if not bold:
        shadow = ImageChops.offset(mark, 0, 16).filter(ImageFilter.GaussianBlur(26)).point(lambda v: v * 0.30)
        art = Image.composite(Image.new("RGBA", art.size, DEEP + (255,)), art, shadow)

    art = Image.composite(Image.new("RGBA", art.size, (255, 255, 255, 255)), art, mark)
    art.putalpha(tile)
    return art


def bmp_frame(image):
    """An icon frame as a classic 32-bit bitmap: header, BGRA rows bottom-up, then the 1-bit mask."""
    width, height = image.size
    pixels = image.convert("RGBA").load()
    header = struct.pack("<IiiHHIIiiII", 40, width, height * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    colour, mask = bytearray(), bytearray()
    mask_stride = ((width + 31) // 32) * 4
    for y in range(height - 1, -1, -1):
        row = bytearray(mask_stride)
        for x in range(width):
            r, g, b, a = pixels[x, y]
            colour += bytes((b, g, r, a))
            if a == 0:
                row[x // 8] |= 0x80 >> (x % 8)
        mask += row
    return header + colour + mask


def write_ico(path, frames):
    """Writes the .ico by hand. Pillow stores every size as PNG. Windows wants classic bitmaps
    below 256 px, and some icon readers, such as Chrome's sandboxed one for its downloads list,
    cannot decode a PNG frame and show the generic program icon instead. So: bitmaps for the
    small sizes, PNG for 256 px only."""
    blobs = []
    for size, image in frames:
        if size >= 256:
            buffer = io.BytesIO()
            image.save(buffer, "PNG")
            blobs.append(buffer.getvalue())
        else:
            blobs.append(bmp_frame(image))
    out = bytearray(struct.pack("<HHH", 0, 1, len(frames)))
    offset = 6 + 16 * len(frames)
    for (size, _), blob in zip(frames, blobs):
        side = 0 if size >= 256 else size
        out += struct.pack("<BBBBHHII", side, side, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
    for blob in blobs:
        out += blob
    Path(path).write_bytes(out)


def main():
    ASSETS.mkdir(parents=True, exist_ok=True)
    fine, bold = draw(bold=False), draw(bold=True)
    frames = {size: (bold if size <= 32 else fine).resize((size, size), Image.LANCZOS) for size in SIZES}

    write_ico(ASSETS / "offplay.ico", [(s, frames[s]) for s in SIZES])
    fine.resize((512, 512), Image.LANCZOS).save(ROOT / "docs" / "offplay-icon.png")
    for density, size in LAUNCHER.items():
        folder = ANDROID / f"mipmap-{density}"
        folder.mkdir(parents=True, exist_ok=True)
        fine.resize((size, size), Image.LANCZOS).save(folder / "ic_launcher.png")
    print("wrote", ASSETS / "offplay.ico", "docs/offplay-icon.png and the Android launcher icons")


if __name__ == "__main__":
    main()
