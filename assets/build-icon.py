"""Generate Screenshot.ico from the cleaned RGBA master (requires Pillow).

To redo the one-time cleanup from the 1254 px supplied artwork, pass --original.
The runtime and normal app builds use the committed ICO and do not need Pillow.
"""
import argparse
from io import BytesIO
from pathlib import Path
import struct

from PIL import Image

ROOT = Path(__file__).resolve().parent
SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)


def clean_artwork(source):
    image = Image.open(source).convert('RGBA')
    if image.size != (1254, 1254):
        raise ValueError('Cleanup is tuned to the supplied 1254 × 1254 image')
    alpha = image.getchannel('A').point(lambda a: max(0, round((a - 16) * 255 / 239)))
    image.putalpha(alpha)
    # Symmetric around the visible artwork, not around the original canvas.
    image = image.crop((99, 98, 1155, 1154))
    cleaned = Image.new('RGBA', image.size)
    cleaned.paste(image, mask=image.getchannel('A').point(lambda a: 255 if a else 0))
    return cleaned


def icon_bytes(master):
    entries, images = [], []
    offset = 6 + 16 * len(SIZES)
    for size in SIZES:
        # Pillow resamples RGBA with premultiplied alpha to avoid colored halos.
        frame = master.resize((size, size), Image.Resampling.LANCZOS)
        if size <= 24:
            # Reduce faint ringing and increase edge coverage at the smallest sizes.
            frame.putalpha(frame.getchannel('A').point(lambda a: min(255, max(0, round((a - 8) * 255 / 229)))))
        output = BytesIO()
        if size == 256:
            frame.save(output, format='PNG', optimize=True)
            payload = output.getvalue()
        else:
            frame.save(output, format='DIB')
            rgb = bytearray(output.getvalue())
            struct.pack_into('<i', rgb, 8, size * 2)  # height includes the AND mask
            stride = ((size + 31) // 32) * 4
            mask = bytearray(stride * size)
            alpha = frame.getchannel('A').load()
            for y in range(size):
                for x in range(size):
                    if alpha[x, size - y - 1] == 0:
                        mask[y * stride + x // 8] |= 0x80 >> (x % 8)
            payload = bytes(rgb + mask)
        entries.append(struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0, 1, 32, len(payload), offset))
        images.append(payload)
        offset += len(payload)
    return struct.pack('<HHH', 0, 1, len(SIZES)) + b''.join(entries + images)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--original', type=Path)
    options = parser.parse_args()
    master_file = ROOT / 'Screenshot-icon.png'
    if options.original:
        clean_artwork(options.original).save(master_file, optimize=True)
    with Image.open(master_file) as artwork:
        (ROOT / 'Screenshot.ico').write_bytes(icon_bytes(artwork.convert('RGBA')))
