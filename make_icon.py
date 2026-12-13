"""Regenerates miniclaude.ico (16/24/32/48/64/128/256) from the mascot block layout. Stdlib only."""
import struct
import sys
import zlib
from pathlib import Path

BODY = (0xD7, 0x77, 0x57, 255)
INK = (0x06, 0x01, 0x0B, 255)

# Mascot in original blocks: 17 wide (13 body + 2 arms each side) x 10 tall (8 body + 2 legs).
GRID = [
    "..BBBBBBBBBBBBB..",
    "..BBBBBBBBBBBBB..",
    "..BBEBBBBBBBEBB..",
    "..BBEBBBBBBBEBB..",
    "BBBBBBBBBBBBBBBBB",
    "BBBBBBBBBBBBBBBBB",
    "..BBBBBBBBBBBBB..",
    "..BBBBBBBBBBBBB..",
    "..B.B.......B.B..",
    "..B.B.......B.B..",
]


def render(size: int) -> bytes:
    gw, gh = len(GRID[0]), len(GRID)
    cell = size / gw
    top = (size - gh * cell) / 2
    rows = []
    for y in range(size):
        row = bytearray([0])  # PNG filter: none
        for x in range(size):
            gx = int(x / cell)
            gy = int((y - top) / cell) if y >= top else -1
            px = (0, 0, 0, 0)
            if 0 <= gy < gh and 0 <= gx < gw:
                ch = GRID[gy][gx]
                px = BODY if ch == "B" else INK if ch == "E" else (0, 0, 0, 0)
            row += bytes(px)
        rows.append(bytes(row))
    raw = b"".join(rows)

    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")


def main(out: Path) -> None:
    sizes = [16, 24, 32, 48, 64, 128, 256]
    images = [render(s) for s in sizes]
    header = struct.pack("<HHH", 0, 1, len(sizes))
    offset = 6 + 16 * len(sizes)
    entries = b""
    for s, img in zip(sizes, images):
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(img), offset)
        offset += len(img)
    out.write_bytes(header + entries + b"".join(images))
    (out.parent / "icon-preview.png").write_bytes(images[-1])
    print("wrote", out)


if __name__ == "__main__":
    main(Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).with_name("miniclaude.ico"))
