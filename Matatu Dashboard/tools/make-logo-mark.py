"""Turn the white-backed CityHoppa logo into a transparent mark.

The artwork is green + orange on a baked-in white square, which reads as a white
chip on the dashboard's dark bar. This keeps every brand colour exactly as drawn
and only removes the white plate behind it, so the mark can sit on any surface.
"""

from PIL import Image

SRC = r"d:\Projects\Matatu Dashboard\wwwroot\img\cityhoppa.png"
DST = r"d:\Projects\Matatu Dashboard\wwwroot\img\cityhoppa-mark.png"

img = Image.open(SRC).convert("RGB")
w, h = img.size
out = Image.new("RGBA", (w, h), (0, 0, 0, 0))
src_px = img.load()
dst_px = out.load()

for y in range(h):
    for x in range(w):
        r, g, b = src_px[x, y]
        # Alpha from how far the pixel is from pure white: white -> 0, ink -> 1.
        a = 255 - min(r, g, b)
        if a == 0:
            continue
        if a == 255:
            dst_px[x, y] = (r, g, b, 255)
            continue
        # Un-blend the white backdrop so the remaining edge pixels keep their hue.
        f = a / 255.0
        nr = max(0, min(255, round((r - 255 * (1 - f)) / f)))
        ng = max(0, min(255, round((g - 255 * (1 - f)) / f)))
        nb = max(0, min(255, round((b - 255 * (1 - f)) / f)))
        dst_px[x, y] = (nr, ng, nb, a)

out.save(DST, "PNG")
print(f"wrote {DST} ({w}x{h})")
