#!/usr/bin/env python3
"""Render all 633 unavoidable configurations into one grouped mosaic image.

Grouping: by the integer prefix of the configuration name (cost), e.g.
"0.7322" -> group 0, "26359322.-7322" -> group 26359322.  Every group gets
one colour; configurations of the same group are placed next to each other.

Drawing: uses the coordinate data embedded in unavoidable.conf.  The RSST
format stores each vertex position as the single integer 1024*x + y with
0 <= x,y < 1024, so we decode x = c // 1024 and y = c % 1024.

Usage:
    python render_mosaic.py [unavoidable.conf] [output.png]
"""
import colorsys
import math
import pathlib
import re
import sys
from PIL import Image, ImageDraw, ImageFont

HERE = pathlib.Path(__file__).resolve().parent
CONF = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else HERE / "unavoidable.conf"
OUT = pathlib.Path(sys.argv[2]) if len(sys.argv) > 2 else HERE / "configurations_mosaic.png"

CJK_FONT = "C:/Windows/Fonts/msyh.ttc"   # Microsoft YaHei: renders both CJK and ASCII
ASCII_FONT = "C:/Windows/Fonts/arial.ttf"
try:
    FONT_TITLE = ImageFont.truetype(CJK_FONT, 30)
    FONT_SUB = ImageFont.truetype(CJK_FONT, 18)
    FONT_NAME = ImageFont.truetype(ASCII_FONT, 13)
    FONT_GROUP = ImageFont.truetype(CJK_FONT, 12)
except OSError:
    FONT_NAME = FONT_GROUP = FONT_TITLE = FONT_SUB = ImageFont.load_default()

# ---- layout constants -------------------------------------------------------
COLS = 25
CELL_W, CELL_H = 152, 134
HEADER_H = 24
TITLE_H = 96
MARGIN = 16
LEGEND_COLS = 6
LEGEND_ROW_H = 22
BOTTOM_PAD = 24

# ---- configuration parser ---------------------------------------------------
def parse_conf(path):
    blocks = [b for b in re.split(r"\n\s*\n", path.read_text(encoding="utf-8")) if b.strip()]
    configs = []
    for order, block in enumerate(blocks):
        lines = block.splitlines()
        name = lines[0].strip()
        header = [int(x) for x in lines[1].split()]
        n, r = header[0], header[1]
        cvals = [int(x) for x in lines[2].split()]
        contract = [(cvals[1 + 2 * i], cvals[2 + 2 * i]) for i in range(cvals[0])] if cvals else []
        adj = []
        for i in range(n):
            nums = [int(x) for x in lines[3 + i].split()]
            adj.append(nums[2:])
        coords = []
        for row in lines[3 + n:]:
            coords += [int(x) for x in row.split() if re.fullmatch(r"-?\d+", x)]
        pts = [(c // 1024, c % 1024) for c in coords[:n]]
        configs.append({
            "name": name, "n": n, "r": r, "adj": adj,
            "contract": contract, "pts": pts, "order": order,
        })
    return configs

def group_key(name):
    m = re.match(r"(\d+)", name)
    return int(m.group(1)) if m else 0

def natural_key(s):
    return tuple(int(t) if t.isdigit() else t for t in re.split(r"(\d+)", s))

def group_color(index):
    # Golden-ratio hue spacing keeps neighbouring groups visually distinct.
    h = (index * 0.618033988749895) % 1.0
    r, g, b = colorsys.hsv_to_rgb(h, 0.72, 0.88)
    return (int(r * 255), int(g * 255), int(b * 255))

def darken(c, f=0.65):
    return tuple(max(0, int(v * f)) for v in c)

def draw_dashed(draw, p0, p1, fill, width=1, dash=4, gap=3):
    x0, y0 = p0; x1, y1 = p1
    dist = math.hypot(x1 - x0, y1 - y0)
    if dist == 0:
        return
    ux, uy = (x1 - x0) / dist, (y1 - y0) / dist
    pos = 0.0
    while pos < dist:
        end = min(pos + dash, dist)
        draw.line([(x0 + ux * pos, y0 + uy * pos),
                   (x0 + ux * end, y0 + uy * end)], fill=fill, width=width)
        pos += dash + gap

def draw_config(draw, cfg, ox, oy, color):
    """Draw one configuration inside cell whose top-left is (ox, oy)."""
    # coloured header bar + left stripe make the group visible at a glance
    draw.rectangle([ox, oy, ox + CELL_W - 1, oy + CELL_H - 1],
                   fill=(250, 250, 252), outline=(214, 218, 226), width=1)
    draw.rectangle([ox, oy, ox + CELL_W - 1, oy + HEADER_H - 1], fill=color)
    draw.rectangle([ox, oy, ox + 3, oy + CELL_H - 1], fill=color)

    label = cfg["name"]
    try:
        bbox = draw.textbbox((0, 0), label, font=FONT_NAME)
        tw = bbox[2] - bbox[0]
        draw.text((ox + (CELL_W - tw) // 2, oy + 3), label,
                  font=FONT_NAME, fill=(255, 255, 255))
    except Exception:
        draw.text((ox + 8, oy + 3), label, fill=(255, 255, 255))

    n, r, pts, adj = cfg["n"], cfg["r"], cfg["pts"], cfg["adj"]
    gx0, gy0 = ox + 10, oy + HEADER_H + 8
    gw, gh = CELL_W - 20, CELL_H - HEADER_H - 16
    if n == 0 or not pts:
        return
    xs = [p[0] for p in pts]; ys = [p[1] for p in pts]
    minx, maxx, miny, maxy = min(xs), max(xs), min(ys), max(ys)
    sx = (gw - 6) / max(1, maxx - minx)
    sy = (gh - 6) / max(1, maxy - miny)
    s = min(sx, sy)
    # centre the drawing inside the graph area; flip y so high-y is at top
    draw_w = (maxx - minx) * s; draw_h = (maxy - miny) * s
    base_x = gx0 + (gw - draw_w) / 2
    base_y = gy0 + (gh - draw_h) / 2
    screen = [(base_x + (x - minx) * s, base_y + (maxy - y) * s) for x, y in pts]

    def is_ring_edge(u, v):
        return u <= r and v <= r and (abs(u - v) == 1 or {u, v} == {1, r})

    seen = set()
    for i in range(n):
        for j in adj[i]:
            if not (1 <= j <= n):
                continue
            a, b = i + 1, j
            key = (min(a, b), max(a, b))
            if key in seen:
                continue
            seen.add(key)
            u, v = key
            draw.line([screen[u - 1], screen[v - 1]],
                      fill=darken(color) if is_ring_edge(u, v) else (158, 166, 180),
                      width=2 if is_ring_edge(u, v) else 1)

    for u, v in cfg["contract"]:
        if 1 <= u <= n and 1 <= v <= n:
            draw_dashed(draw, screen[u - 1], screen[v - 1], (214, 55, 55), width=2)

    for i in range(n):
        x, y = screen[i]
        if i + 1 <= r:
            draw.ellipse([x - 3.2, y - 3.2, x + 3.2, y + 3.2],
                         fill=darken(color), outline=(255, 255, 255), width=1)
        else:
            draw.ellipse([x - 2.6, y - 2.6, x + 2.6, y + 2.6],
                         fill=(255, 255, 255), outline=(90, 96, 110), width=1)

def main():
    configs = parse_conf(CONF)
    configs.sort(key=lambda c: (group_key(c["name"]), natural_key(c["name"]), c["order"]))
    groups = {}
    for c in configs:
        groups.setdefault(group_key(c["name"]), []).append(c)
    ordered_groups = sorted(groups)
    color_of = {g: group_color(i) for i, g in enumerate(ordered_groups)}

    rows = math.ceil(len(configs) / COLS)
    legend_rows = math.ceil(len(ordered_groups) / LEGEND_COLS)
    width = MARGIN * 2 + COLS * CELL_W
    legend_h = legend_rows * LEGEND_ROW_H
    height = TITLE_H + rows * CELL_H + 28 + legend_h + BOTTOM_PAD

    img = Image.new("RGB", (width, height), (246, 247, 250))
    draw = ImageDraw.Draw(img)
    draw.rectangle([0, 0, width, TITLE_H - 1], fill=(28, 38, 60))
    draw.text((MARGIN, 16), "四色定理：633 个不可约构型 — 按 name/cost 前缀分组",
              font=FONT_TITLE, fill=(255, 255, 255))
    draw.text((MARGIN, 56),
              "同组同色；顶点位置取自 unavoidable.conf 的坐标数据 (c = 1024*x + y)；环顶点实心、内部顶点空心、红色虚线为收缩对",
              font=FONT_SUB, fill=(190, 205, 230))

    for idx, cfg in enumerate(configs):
        col, row = idx % COLS, idx // COLS
        ox = MARGIN + col * CELL_W
        oy = TITLE_H + row * CELL_H
        draw_config(draw, cfg, ox, oy, color_of[group_key(cfg["name"])])

    ly = TITLE_H + rows * CELL_H + 20
    draw.text((MARGIN, ly - 2), "图例（cost 前缀 → 颜色 / 构型数）", font=FONT_GROUP, fill=(50, 58, 74))
    ly += 24
    for i, g in enumerate(ordered_groups):
        col, row = i % LEGEND_COLS, i // LEGEND_COLS
        x = MARGIN + col * ((width - 2 * MARGIN) // LEGEND_COLS)
        y = ly + row * LEGEND_ROW_H
        c = color_of[g]
        draw.rectangle([x, y + 2, x + 14, y + 14], fill=c, outline=(120, 126, 140))
        draw.text((x + 20, y), f"{g}  ({len(groups[g])})", font=FONT_GROUP, fill=(45, 52, 66))

    img.save(OUT, "PNG")
    print(f"saved {OUT}  size={img.size}  configs={len(configs)}  groups={len(groups)}")

if __name__ == "__main__":
    main()
