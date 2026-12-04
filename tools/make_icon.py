#!/usr/bin/env python3
"""Draws the Pocket Space app icon from the game's own ship art (PocketSpaceGame.ShipSegments + the thrust flame,
colours from GameRenderer) as pixel art, scaled nearest-neighbour. Writes a 1024x1024 PNG.

usage: make_icon.py <out.png>   (needs Pillow)
"""
import sys
from PIL import Image, ImageDraw

GRID = 24  # pixel-art canvas
SHIP = (0xE8, 0xEC, 0xF4)  # GameRenderer.ShipColor
FLAME = (0xE0, 0x7A, 0x3A)  # GameRenderer.FlameColor
BG = (0x0B, 0x0E, 0x1A)
STARS = [((3, 4), (0x6A, 0x74, 0x9A)), ((19, 3), (0xB8, 0xC4, 0xE8)), ((20, 17), (0x6A, 0x74, 0x9A)),
         ((4, 19), (0x9A, 0xA6, 0xCC)), ((20, 10), (0x50, 0x58, 0x78)), ((8, 2), (0x50, 0x58, 0x78))]
CX, CY = 12, 10  # ship origin on the grid


def line(px, x0, y0, x1, y1, colour):
    # Bresenham, as Canvas.Line does
    x0, y0, x1, y1 = round(x0), round(y0), round(x1), round(y1)
    dx, dy = abs(x1 - x0), -abs(y1 - y0)
    sx, sy = (1 if x0 < x1 else -1), (1 if y0 < y1 else -1)
    err = dx + dy
    while True:
        px[x0, y0] = colour
        if x0 == x1 and y0 == y1:
            return
        e2 = 2 * err
        if e2 >= dy:
            err += dy
            x0 += sx
        if e2 <= dx:
            err += dx
            y0 += sy


def main(out):
    art = Image.new("RGBA", (GRID, GRID), BG + (255,))
    px = art.load()
    for (x, y), c in STARS:
        px[x, y] = c + (255,)
    # Right half of the ship and flame, mirrored so the small sprite stays symmetric
    for (ax, ay), (bx, by), c in [((0, -7), (5, 5), SHIP), ((0, 3), (3, 3), SHIP), ((0, 9), (2, 5), FLAME)]:
        for m in (1, -1):
            line(px, CX + m * ax, CY + ay, CX + m * bx, CY + by, c + (255,))

    # macOS icon grid: 824x824 rounded square centred on a transparent 1024 canvas
    body = art.resize((824, 824), Image.NEAREST)
    mask = Image.new("L", (824, 824), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, 823, 823), radius=185, fill=255)
    icon = Image.new("RGBA", (1024, 1024), (0, 0, 0, 0))
    icon.paste(body, (100, 100), mask)
    icon.save(out)


if __name__ == "__main__":
    main(sys.argv[1])
