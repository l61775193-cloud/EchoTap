"""EchoTap's waveform mark and per-pixel Windows orb."""
import ctypes as c
from ctypes import wintypes as w
from functools import lru_cache
import os
import struct

from PIL import Image, ImageDraw, ImageFont, ImageFilter, ImageColor


@lru_cache(maxsize=32)
def mark(size, color="#6251eb", kind="idle", level=0, icon=False):
    n = size * 4
    radius = int(n * (.473 if icon else .381))
    center = n // 2
    mask = Image.new("L", (n, n))
    box = (center-radius, center-radius, center+radius-1, center+radius-1)
    ImageDraw.Draw(mask).ellipse(box, fill=255)
    rgb = ImageColor.getrgb(color)
    hi = tuple(round(v * .69 + 79) for v in rgb)
    lo = tuple(round(v * .77) for v in rgb)
    grad = Image.linear_gradient("L").resize((n, n))
    grad = Image.blend(grad, grad.transpose(Image.Transpose.TRANSPOSE), .34)
    face = Image.composite(Image.new("RGB", (n, n), lo), Image.new("RGB", (n, n), hi), grad)
    face.putalpha(mask)
    result = Image.new("RGBA", (n, n))
    if not icon:
        shadow = mask.filter(ImageFilter.GaussianBlur(n * .034)).point(lambda x: int(x * .27))
        result.paste((12, 10, 45, 255), (0, int(n * .02)), shadow)
        if kind == "recording":
            r = radius + int(n * (.03 + .073 * level))
            ImageDraw.Draw(result).ellipse((center-r, center-r, center+r-1, center+r-1),
                                           fill=(*rgb, int(65 + level*72)))
    result.alpha_composite(face)
    draw = ImageDraw.Draw(result)
    if kind in ("idle", "done"):
        heights = (.21, .45, .63, .35, .19)
        for i, height in enumerate(heights):
            x = center + round((i-2) * .259 * radius)
            half = round(.085 * radius)
            h = round(height * radius)
            draw.rounded_rectangle((x-half, center-h, x+half-1, center+h-1),
                                   radius=half, fill="white")
    return result.resize((size, size), Image.Resampling.LANCZOS)


def frame(size, color, kind, bucket, label):
    base = mark(size, color, kind, bucket / 10)
    if not label:
        return base
    image = base.copy()
    font_path = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts", "segoeuib.ttf")
    try:
        font = ImageFont.truetype(font_path, min(19, 73 // len(label)))
    except OSError:
        font = ImageFont.load_default()
    ImageDraw.Draw(image).text((size/2, size/2-1), label, font=font, fill="white", anchor="mm")
    return image


# Tk's transparentcolor is a binary mask. Use the native window for the
# composited surface and leave the child canvas in charge of input.
user = c.WinDLL("user32", use_last_error=True)
gdi = c.WinDLL("gdi32", use_last_error=True)
for fn in (user.GetAncestor, gdi.CreateCompatibleDC, gdi.CreateDIBSection, gdi.SelectObject):
    fn.restype = w.HANDLE
LAYERED = 0x80000
EXSTYLE = -20


def set_layer(root, enabled):
    hwnd = w.HWND(user.GetAncestor(w.HWND(root.winfo_id()), 2))
    style = user.GetWindowLongW(hwnd, EXSTYLE)
    new = style | LAYERED if enabled else style & ~LAYERED
    if new != style:
        user.SetWindowLongW(hwnd, EXSTYLE, new)
    return hwnd


def present(root, image):
    width, height = image.size
    # Top-down, premultiplied BGRA. All handles below are pointer-sized.
    raw = image.convert("RGBa").tobytes("raw", "BGRa")
    header = struct.pack("<IiiHHIIiiII", 40, width, -height, 1, 32, 0, len(raw), 0, 0, 0, 0)
    dc = w.HDC(gdi.CreateCompatibleDC(None))
    bits = c.c_void_p()
    bitmap = w.HBITMAP(gdi.CreateDIBSection(dc, header, 0, c.byref(bits), None, 0))
    old = None
    try:
        if not bitmap or not bits.value:
            raise c.WinError(c.get_last_error())
        c.memmove(bits, raw, len(raw))
        old = w.HANDLE(gdi.SelectObject(dc, bitmap))
        blend = (c.c_ubyte * 4)(0, 0, 255, 1)
        hwnd = set_layer(root, True)
        if not user.UpdateLayeredWindow(hwnd, None, None, c.byref(w.SIZE(width, height)),
                                        dc, c.byref(w.POINT()), 0, blend, 2):
            raise c.WinError(c.get_last_error())
    finally:
        if old:
            gdi.SelectObject(dc, old)
        if bitmap:
            gdi.DeleteObject(bitmap)
        gdi.DeleteDC(dc)


if __name__ == "__main__":
    icon = mark(256, icon=True)
    icon.save("echotap.ico", sizes=[(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)])
    icon.save("echotap.png")
