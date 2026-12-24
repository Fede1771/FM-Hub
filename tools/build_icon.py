"""Generate FM Hub's vector source and Windows icon resources. Requires Pillow."""
import io
import struct
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
SVG = '''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512">
  <title>FM Hub</title>
  <rect x="24" y="24" width="464" height="464" rx="112" fill="#55DEAD"/>
  <rect x="104" y="112" width="128" height="288" rx="24" fill="#0D202B"/>
  <rect x="280" y="112" width="128" height="288" rx="24" fill="#0D202B"/>
  <rect x="208" y="226" width="96" height="60" rx="12" fill="#FFFFFF"/>
  <g fill="none" stroke="#55DEAD" stroke-width="10">
    <rect x="132" y="146" width="72" height="220" rx="6"/>
    <path d="M132 256h72"/>
    <circle cx="168" cy="256" r="20"/>
  </g>
  <circle cx="344" cy="178" r="18" fill="#55DEAD"/>
  <path d="M306 348l28-42 18 22 18-32 14 52z" fill="#55DEAD"/>
</svg>
'''

ICO_BMP_SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128)
ICO_PNG_SIZES = (256,)


def _encode_dib_entry(im: Image.Image) -> bytes:
    """Encode an RGBA image as a 32-bit bottom-up BMP/DIB + 1bpp AND mask for ICO."""
    rgba = im.convert('RGBA')
    width, height = rgba.size
    raw = rgba.tobytes()

    xor_rows = []
    and_stride = ((width + 31) // 32) * 4
    and_rows = []
    for y in range(height - 1, -1, -1):
        row_start = y * width * 4
        row_px = bytearray(width * 4)
        mask_row = bytearray(and_stride)
        for x in range(width):
            i = row_start + x * 4
            r, g, b, a = raw[i], raw[i + 1], raw[i + 2], raw[i + 3]
            dst = x * 4
            row_px[dst] = b
            row_px[dst + 1] = g
            row_px[dst + 2] = r
            row_px[dst + 3] = a
            if a == 0:
                mask_row[x // 8] |= 1 << (7 - (x % 8))
        xor_rows.append(bytes(row_px))
        and_rows.append(bytes(mask_row))

    pixel_data = b''.join(xor_rows)
    mask_data = b''.join(and_rows)
    header = struct.pack(
        '<IIIHHIIIIII',
        40,  # biSize
        width,
        height * 2,  # XOR + AND
        1,  # biPlanes
        32,  # biBitCount
        0,  # BI_RGB
        len(pixel_data) + len(mask_data),
        0,
        0,
        0,
        0,
    )
    return header + pixel_data + mask_data


def _write_windows_ico(image: Image.Image, target: Path) -> None:
    """Write a standard Windows ICO: 32-bit DIB entries <=128px, PNG for 256px."""
    payloads = []
    for size in ICO_BMP_SIZES:
        frame = image.resize((size, size), Image.Resampling.LANCZOS)
        payloads.append((size, size, _encode_dib_entry(frame)))
    for size in ICO_PNG_SIZES:
        frame = image.resize((size, size), Image.Resampling.LANCZOS).convert('RGBA')
        buf = io.BytesIO()
        frame.save(buf, format='PNG')
        payloads.append((size, size, buf.getvalue()))

    header = struct.pack('<HHH', 0, 1, len(payloads))
    offset = 6 + 16 * len(payloads)
    directory = []
    chunks = []
    for width, height, data in payloads:
        w_byte = 0 if width >= 256 else width
        h_byte = 0 if height >= 256 else height
        directory.append(struct.pack('<BBBBHHII', w_byte, h_byte, 0, 0, 1, 32, len(data), offset))
        chunks.append(data)
        offset += len(data)
    target.write_bytes(header + b''.join(directory) + b''.join(chunks))


def build(root):
    factor = 4
    icon = Image.new('RGBA', (512*factor, 512*factor))
    draw = ImageDraw.Draw(icon)
    def box(coords): return tuple(round(v*factor) for v in coords)
    def rect(coords, radius, fill, outline=None, width=1):
        draw.rounded_rectangle(box(coords), radius*factor, fill=fill, outline=outline, width=width*factor)
    rect((24,24,488,488),112,'#55DEAD')
    rect((104,112,232,400),24,'#0D202B')
    rect((280,112,408,400),24,'#0D202B')
    rect((208,226,304,286),12,'#FFFFFF')
    rect((132,146,204,366),6,None,'#55DEAD',10)
    draw.line(box((132,256,204,256)),fill='#55DEAD',width=10*factor)
    draw.ellipse(box((148,236,188,276)),outline='#55DEAD',width=10*factor)
    draw.ellipse(box((326,160,362,196)),fill='#55DEAD')
    draw.polygon([(x*factor,y*factor) for x,y in [(306,348),(334,306),(352,328),(370,296),(384,348)]],fill='#55DEAD')
    image = icon.resize((512,512),Image.Resampling.LANCZOS)
    (root/'web/recursos/fmhub.svg').write_text(SVG,encoding='utf-8')
    image.save(root/'web/recursos/fmhub.png')
    _write_windows_ico(image, root/'web/recursos/fmhub.ico')
    image.save(root/'desktop/src/Assets/fmhub.png')
    (root/'desktop/src/Assets/fmhub.ico').write_bytes((root/'web/recursos/fmhub.ico').read_bytes())
    (root/'desktop/src/Assets/fmhub.svg').write_text(SVG,encoding='utf-8')
    print('Generated FM Hub SVG, PNG and multi-resolution ICO.')

if __name__ == '__main__': build(ROOT)
