# -*- coding: utf-8 -*-
"""
裁剪并放大 PNG 局部（用于人工核对细节）。

仅支持本仓库 screenshot.py 生成的 PNG（8bit RGBA、无隔行、每行 filter=0），
以及本脚本自身输出的 PNG。

用法：
    python tools/crop_zoom.py <输入PNG> <输出PNG> <x> <y> <w> <h> [放大倍数]
"""

import struct
import sys
import zlib


def read_png(path):
    with open(path, "rb") as f:
        d = f.read()
    assert d[:8] == b"\x89PNG\r\n\x1a\n", "不是 PNG"
    pos = 8
    idat = b""
    w = h = None
    bitdepth = colortype = None
    while pos < len(d):
        ln = struct.unpack(">I", d[pos:pos + 4])[0]
        tag = d[pos + 4:pos + 8]
        body = d[pos + 8:pos + 8 + ln]
        pos += 12 + ln
        if tag == b"IHDR":
            w, h, bitdepth, colortype = struct.unpack(">IIBB", body[:10])
        elif tag == b"IDAT":
            idat += body
        elif tag == b"IEND":
            break
    assert bitdepth == 8, "仅支持 8bit"
    assert colortype in (6, 2), "仅支持 RGBA/RGB"
    bpp = 4 if colortype == 6 else 3
    raw = zlib.decompress(idat)
    stride = w * bpp
    rows = []
    prev = bytearray(stride)
    p = 0
    for _ in range(h):
        ft = raw[p]
        p += 1
        line = bytearray(raw[p:p + stride])
        p += stride
        if ft == 0:
            pass
        elif ft == 1:  # Sub
            for i in range(bpp, stride):
                line[i] = (line[i] + line[i - bpp]) & 0xFF
        elif ft == 2:  # Up
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 0xFF
        elif ft == 3:  # Average
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                line[i] = (line[i] + ((a + prev[i]) >> 1)) & 0xFF
        elif ft == 4:  # Paeth
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                b = prev[i]
                c = prev[i - bpp] if i >= bpp else 0
                pa, pb, pc = abs(b - c), abs(a - c), abs(a + b - 2 * c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                line[i] = (line[i] + pr) & 0xFF
        rows.append(line)
        prev = line
    return w, h, bpp, rows


def write_png_rgb(path, w, h, rgb):
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        raw += rgb[y * w * 3:(y + 1) * w * 3]

    def chunk(tag, data):
        c = tag + data
        return struct.pack(">I", len(data)) + c + struct.pack(">I", zlib.crc32(c) & 0xFFFFFFFF)

    out = b"\x89PNG\r\n\x1a\n"
    out += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
    out += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    out += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(out)


def main():
    src, dst, x, y, cw, ch = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4]), \
        int(sys.argv[5]), int(sys.argv[6])
    z = int(sys.argv[7]) if len(sys.argv) > 7 else 3

    w, h, bpp, rows = read_png(src)
    x = max(0, min(x, w - 1))
    y = max(0, min(y, h - 1))
    cw = min(cw, w - x)
    ch = min(ch, h - y)

    ow, oh = cw * z, ch * z
    rgb = bytearray(ow * oh * 3)
    for oy in range(oh):
        sy = y + oy // z
        row = rows[sy]
        base = oy * ow * 3
        for ox in range(ow):
            sx = x + ox // z
            i = sx * bpp
            o = base + ox * 3
            rgb[o] = row[i]
            rgb[o + 1] = row[i + 1]
            rgb[o + 2] = row[i + 2]
    write_png_rgb(dst, ow, oh, rgb)
    print("已写出 %s (%dx%d, 源区域 %d,%d %dx%d, 放大 %dx)" % (dst, ow, oh, x, y, cw, ch, z))


if __name__ == "__main__":
    main()
