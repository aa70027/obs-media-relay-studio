"""Generate the Studio application icon using only the Python standard library."""
from pathlib import Path
import math
import struct


def dib(size):
    # Framework Icon.ToBitmap uses the BMP decoder for cloned icons. PNG-only
    # ICO frames can crash it before the installer window is even displayed.
    rows = bytearray()
    mask = bytearray()
    mask_stride = ((size + 31) // 32) * 4
    for y in reversed(range(size)):
        mask_row = bytearray(mask_stride)
        for x in range(size):
            total = [0, 0, 0, 0]
            for dy in (0.25, 0.75):
                for dx in (0.25, 0.75):
                    px, py = (x + dx) * 256 / size, (y + dy) * 256 / size
                    cx, cy = min(194, max(62, px)), min(194, max(62, py))
                    inside = (px - cx) ** 2 + (py - cy) ** 2 <= 52 ** 2
                    color = (0, 0, 0, 0)
                    if inside:
                        shade = (px + py) / 512
                        color = (int(16 + 10 * shade), int(38 + 36 * shade), int(58 + 33 * shade), 255)
                        if 100 <= px <= 192 and abs(py - 128) <= (px - 100) * -0.59 + 54:
                            color = (235, 255, 250, 255)
                        for bx, height in ((51, 32), (68, 66), (85, 96)):
                            if bx <= px <= bx + 9 and abs(py - 128) <= height / 2:
                                color = (80, 230, 189, 255)
                        radius = math.hypot(px - 128, py - 128)
                        if 99 <= radius <= 103 and py < 99:
                            color = (67, 210, 187, 255)
                    for index, component in enumerate(color):
                        total[index] += component
            red, green, blue, alpha = (round(value / 4) for value in total)
            rows.extend((blue, green, red, alpha))
            if alpha == 0:
                mask_row[x // 8] |= 128 >> (x % 8)
        mask.extend(mask_row)
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0,
                         len(rows) + len(mask), 0, 0, 0, 0)
    return header + rows + mask


images = [(size, dib(size)) for size in (16, 24, 32, 48, 64, 128, 256)]
offset = 6 + len(images) * 16
header = bytearray(struct.pack("<HHH", 0, 1, len(images)))
for size, data in images:
    header.extend(struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset))
    offset += len(data)
Path(__file__).with_name("studio.ico").write_bytes(header + b"".join(data for _, data in images))
