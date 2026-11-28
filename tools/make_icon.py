# -*- coding: utf-8 -*-
"""
文件路由系统 —— 图标生成脚本（完全自绘，无第三方素材，无版权风险）

设计说明：
  主体 = 圆角方形徽标（蓝 -> 青 渐变色）
  图形 = 左侧一个"源节点"圆点，向右延伸出主干，再分叉为上下两条箭头
        语义：一份源文件 -> 分流到多个下游目录（本软件的核心功能）
  该图形为几何自绘，不复制任何现成图标。

输出：
  FileRouter/Assets/FileRouter.ico     多尺寸图标（16/24/32/48/64/128 BMP + 256 PNG）
  tools/icon_preview.png               预览图（用于人工核对）

依赖：仅 Python 标准库（math/struct/zlib），无需 Pillow。
"""

import math
import os
import struct
import zlib

MASTER = 512                                   # 主画布分辨率
SIZES = [16, 24, 32, 48, 64, 128, 256]         # 需生成的尺寸
PNG_SIZES = {256}                              # 该尺寸用 PNG 压缩存储（其余用 BMP）
ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "FileRouter", "Assets")

# ---------------- 配色（与软件主题一致） ----------------
C_GRAD_A = (27, 106, 232)      # 渐变起点 #1B6AE8
C_GRAD_B = (11, 158, 166)      # 渐变终点 #0B9EA6
C_GLYPH = (255, 255, 255)      # 前景图形：白


# ================= 基础画布（RGBA float，source-over 混合） =================
class Canvas(object):
    def __init__(self, n):
        self.n = n
        self.r = [0.0] * (n * n)
        self.g = [0.0] * (n * n)
        self.b = [0.0] * (n * n)
        self.a = [0.0] * (n * n)

    def blit(self, x0, y0, x1, y1, shader):
        """把 shader(x, y) -> (r, g, b, cov) 画到画布上，cov 为 0..1 覆盖率"""
        n = self.n
        x0 = max(0, int(math.floor(x0)))
        y0 = max(0, int(math.floor(y0)))
        x1 = min(n - 1, int(math.ceil(x1)))
        y1 = min(n - 1, int(math.ceil(y1)))
        if x1 < x0 or y1 < y0:
            return
        R, G, B, A = self.r, self.g, self.b, self.a
        for y in range(y0, y1 + 1):
            base = y * n
            fy = y + 0.5
            for x in range(x0, x1 + 1):
                fx = x + 0.5
                sr, sg, sb, cov = shader(fx, fy)
                if cov <= 0.0:
                    continue
                i = base + x
                da = A[i]
                sa = cov
                oa = sa + da * (1.0 - sa)
                if oa <= 0.0:
                    continue
                k = da * (1.0 - sa)
                R[i] = (sr * sa + R[i] * k) / oa
                G[i] = (sg * sa + G[i] * k) / oa
                B[i] = (sb * sa + B[i] * k) / oa
                A[i] = oa


# ================= 距离场 =================
def sdf_round_rect(px, py, cx, cy, hw, hh, r):
    qx = abs(px - cx) - (hw - r)
    qy = abs(py - cy) - (hh - r)
    ax = qx if qx > 0.0 else 0.0
    ay = qy if qy > 0.0 else 0.0
    m = qx if qx > qy else qy
    if m > 0.0:
        m = 0.0
    return math.hypot(ax, ay) + m - r


def sdf_segment(px, py, ax, ay, bx, by):
    vx = bx - ax
    vy = by - ay
    wx = px - ax
    wy = py - ay
    L2 = vx * vx + vy * vy
    t = 0.0 if L2 <= 0.0 else (wx * vx + wy * vy) / L2
    t = 0.0 if t < 0.0 else (1.0 if t > 1.0 else t)
    return math.hypot(wx - vx * t, wy - vy * t)


def cov_from_sdf(d):
    """距离 -> 覆盖率（1px 抗锯齿）"""
    c = 0.5 - d
    if c <= 0.0:
        return 0.0
    return 1.0 if c >= 1.0 else c


def point_in_tri(px, py, p0, p1, p2):
    def sign(a, b, c):
        return (a[0] - c[0]) * (b[1] - c[1]) - (b[0] - c[0]) * (a[1] - c[1])
    d1 = sign((px, py), p0, p1)
    d2 = sign((px, py), p1, p2)
    d3 = sign((px, py), p2, p0)
    neg = (d1 < 0) or (d2 < 0) or (d3 < 0)
    pos = (d1 > 0) or (d2 > 0) or (d3 > 0)
    return not (neg and pos)


# ================= 图形绘制（归一化坐标 0..1 -> 像素） =================
def draw_background(c, n):
    x0, y0, x1, y1 = 0.030 * n, 0.030 * n, 0.970 * n, 0.970 * n
    r = 0.235 * n
    cx, cy = (x0 + x1) / 2.0, (y0 + y1) / 2.0
    hw, hh = (x1 - x0) / 2.0, (y1 - y0) / 2.0
    span = (x1 - x0) + (y1 - y0)

    def shader(px, py):
        d = sdf_round_rect(px, py, cx, cy, hw, hh, r)
        cov = cov_from_sdf(d)
        if cov <= 0.0:
            return (0.0, 0.0, 0.0, 0.0)
        t = ((px - x0) + (py - y0)) / span
        t = 0.0 if t < 0.0 else (1.0 if t > 1.0 else t)
        return (C_GRAD_A[0] + (C_GRAD_B[0] - C_GRAD_A[0]) * t,
                C_GRAD_A[1] + (C_GRAD_B[1] - C_GRAD_A[1]) * t,
                C_GRAD_A[2] + (C_GRAD_B[2] - C_GRAD_A[2]) * t,
                cov)

    c.blit(x0 - 2, y0 - 2, x1 + 2, y1 + 2, shader)


def draw_inner_gloss(c, n):
    """顶部柔和高光 + 内描边，提升质感"""
    x0, y0, x1, y1 = 0.030 * n, 0.030 * n, 0.970 * n, 0.970 * n
    r = 0.235 * n
    cx, cy = (x0 + x1) / 2.0, (y0 + y1) / 2.0
    hw, hh = (x1 - x0) / 2.0, (y1 - y0) / 2.0

    def shader(px, py):
        d = sdf_round_rect(px, py, cx, cy, hw, hh, r)
        if d > 0.0:
            return (0.0, 0.0, 0.0, 0.0)
        # 越靠上越亮
        t = 1.0 - (py - y0) / (y1 - y0)
        if t < 0.0:
            t = 0.0
        alpha = 0.20 * t * t
        if alpha <= 0.0:
            return (0.0, 0.0, 0.0, 0.0)
        return (255.0, 255.0, 255.0, alpha)

    c.blit(x0 - 2, y0 - 2, x1 + 2, y1 + 2, shader)


def capsule(c, ax, ay, bx, by, w):
    ax, ay, bx, by = ax * c.n, ay * c.n, bx * c.n, by * c.n
    half = w * c.n / 2.0

    def shader(px, py):
        d = sdf_segment(px, py, ax, ay, bx, by) - half
        return (C_GLYPH[0], C_GLYPH[1], C_GLYPH[2], cov_from_sdf(d))

    c.blit(min(ax, bx) - half - 2, min(ay, by) - half - 2,
           max(ax, bx) + half + 2, max(ay, by) + half + 2, shader)


def circle(c, cx, cy, rad):
    cx, cy, rad = cx * c.n, cy * c.n, rad * c.n

    def shader(px, py):
        d = math.hypot(px - cx, py - cy) - rad
        return (C_GLYPH[0], C_GLYPH[1], C_GLYPH[2], cov_from_sdf(d))

    c.blit(cx - rad - 2, cy - rad - 2, cx + rad + 2, cy + rad + 2, shader)


def triangle(c, p0, p1, p2):
    """三角形：4x4 超采样求覆盖率"""
    pts = [(p[0] * c.n, p[1] * c.n) for p in (p0, p1, p2)]
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    x0, x1 = min(xs) - 1, max(xs) + 1
    y0, y1 = min(ys) - 1, max(ys) + 1
    SS = 4
    offs = [(sx + 0.5) / SS for sx in range(SS)]

    def shader(px, py):
        hit = 0
        for oy in offs:
            for ox in offs:
                if point_in_tri(px - 0.5 + ox, py - 0.5 + oy, pts[0], pts[1], pts[2]):
                    hit += 1
        if hit == 0:
            return (0.0, 0.0, 0.0, 0.0)
        return (C_GLYPH[0], C_GLYPH[1], C_GLYPH[2], hit / float(SS * SS))

    c.blit(x0, y0, x1, y1, shader)


def draw_glyph(c, compact=False):
    """源节点 + 主干 + 上下分叉箭头（一份源文件 -> 多个下游）

    compact=True 用于 16/24 小尺寸：整体放大、加粗，保证小图标可辨识（光学补偿）
    """
    if compact:
        STROKE = 0.118
        HUB = (0.470, 0.500)
        NODE = (0.262, 0.500)
        NODE_R = 0.140
        END_X, END_DY = 0.640, 0.180
        ARROW_BW = 0.125
        ARROW_LEN = 0.215
    else:
        STROKE = 0.082
        HUB = (0.500, 0.500)
        NODE = (0.238, 0.500)
        NODE_R = 0.112
        END_X, END_DY = 0.672, 0.176
        ARROW_BW = 0.100
        ARROW_LEN = 0.175

    # 源节点
    circle(c, NODE[0], NODE[1], NODE_R)
    # 主干
    capsule(c, NODE[0], NODE[1], HUB[0], HUB[1], STROKE)

    for sy in (-1.0, 1.0):
        ex, ey = END_X, HUB[1] + sy * END_DY
        capsule(c, HUB[0], HUB[1], ex, ey, STROKE)
        # 箭头方向
        dx, dy = ex - HUB[0], ey - HUB[1]
        L = math.hypot(dx, dy)
        ux, uy = dx / L, dy / L
        px_, py_ = -uy, ux
        tip = (ex + ux * ARROW_LEN * 0.72, ey + uy * ARROW_LEN * 0.72)
        b1 = (ex + px_ * ARROW_BW, ey + py_ * ARROW_BW)
        b2 = (ex - px_ * ARROW_BW, ey - py_ * ARROW_BW)
        triangle(c, tip, b1, b2)


def build_master(compact=False):
    n = MASTER
    c = Canvas(n)
    draw_background(c, n)
    draw_inner_gloss(c, n)
    draw_glyph(c, compact)
    # 画布内部 alpha 为 0..1 覆盖率，统一换算为 0..255，后续缩放/导出统一按 0..255 处理
    c.a = [v * 255.0 for v in c.a]
    return c


# ================= 缩放 =================
def resample(c, T):
    """从主画布面积平均缩放到 T x T，返回 4 个通道（0..255 byte 列表）"""
    S = c.n
    scale = float(S) / T
    # 预计算每列权重
    cols = []
    for i in range(T):
        a = i * scale
        b = (i + 1) * scale
        ia, ib = int(math.floor(a)), int(math.ceil(b))
        ws = []
        for k in range(ia, min(ib, S)):
            w = min(b, k + 1.0) - max(a, float(k))
            if w > 0.0:
                ws.append((k, w))
        cols.append(ws)
    inv = 1.0 / scale

    out = []
    for ch in (c.r, c.g, c.b, c.a):
        # 水平
        tmp = [0.0] * (S * T)
        for j in range(S):
            row = j * S
            base = j * T
            for i in range(T):
                s = 0.0
                for k, w in cols[i]:
                    s += w * ch[row + k]
                tmp[base + i] = s * inv if len(cols[i]) > 1 else s
        # 垂直
        res = [0.0] * (T * T)
        for j in range(T):
            spec = cols[j]
            base_out = j * T
            for i in range(T):
                s = 0.0
                for k, w in spec:
                    s += w * tmp[k * T + i]
                v = s * inv if len(spec) > 1 else s
                v = 0.0 if v < 0.0 else (255.0 if v > 255.0 else v)
                res[base_out + i] = v
        out.append([int(round(v)) for v in res])
    return out  # r, g, b, a （每行 T 个，自上而下）


def box_half(r, g, b, a, n):
    """2x2 盒式降采样，n 为偶数"""
    m = n // 2
    R, G, B, A = [0] * (m * m), [0] * (m * m), [0] * (m * m), [0] * (m * m)
    for y in range(m):
        for x in range(m):
            i00 = (2 * y) * n + 2 * x
            i01 = i00 + 1
            i10 = i00 + n
            i11 = i10 + 1
            o = y * m + x
            R[o] = (r[i00] + r[i01] + r[i10] + r[i11]) // 4
            G[o] = (g[i00] + g[i01] + g[i10] + g[i11]) // 4
            B[o] = (b[i00] + b[i01] + b[i10] + b[i11]) // 4
            A[o] = (a[i00] + a[i01] + a[i10] + a[i11]) // 4
    return R, G, B, A, m


# ================= 写出 ICO / PNG =================
def bmp_entry(w, h, r, g, b, a):
    """32bpp BMP(DIB) 图标数据：BITMAPINFOHEADER + BGRA(自下而上) + AND 掩码"""
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, w * h * 4, 0, 0, 0, 0)
    pix = bytearray()
    for y in range(h - 1, -1, -1):
        base = y * w
        for x in range(w):
            i = base + x
            pix += bytes((int(b[i]), int(g[i]), int(r[i]), int(a[i])))
    # AND 掩码：alpha < 128 记为透明(1)
    rowb = ((w + 31) // 32) * 4
    mask = bytearray()
    for y in range(h - 1, -1, -1):
        base = y * w
        row = bytearray(rowb)
        for x in range(w):
            if a[base + x] < 128:
                row[x >> 3] |= (0x80 >> (x & 7))
        mask += row
    return header + bytes(pix) + bytes(mask)


def png_bytes(w, h, r, g, b, a):
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        base = y * w
        for x in range(w):
            i = base + x
            raw += bytes((int(r[i]), int(g[i]), int(b[i]), int(a[i])))

    def chunk(t, d):
        c = t + d
        return struct.pack(">I", len(d)) + c + struct.pack(">I", zlib.crc32(c) & 0xFFFFFFFF)

    out = b"\x89PNG\r\n\x1a\n"
    out += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
    out += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    out += chunk(b"IEND", b"")
    return out


def write_ico(path, images):
    """images: [(size, bytes)]"""
    n = len(images)
    header = struct.pack("<HHH", 0, 1, n)
    offset = 6 + 16 * n
    entries = b""
    data = b""
    for size, blob in images:
        w = 0 if size >= 256 else size
        h = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
        data += blob
    with open(path, "wb") as f:
        f.write(header + entries + data)


def pyramid(c):
    """按 2 的幂次逐级盒式降采样，返回 {尺寸: (r, g, b, a)}"""
    py = {}
    r, g, b, a, n = c.r, c.g, c.b, c.a, c.n
    while n >= 16:
        py[n] = (r, g, b, a)
        if n == 16:
            break
        r, g, b, a, n = box_half(r, g, b, a, n)
    return py


COMPACT_SIZES = {16, 24}     # 小尺寸使用加粗版本


def render_all():
    print("渲染主画布 %dx%d ..." % (MASTER, MASTER))
    normal = pyramid(build_master(False))
    compact = pyramid(build_master(True))

    result = {}
    for s in SIZES:
        src_py = compact if s in COMPACT_SIZES else normal
        if s in src_py:
            result[s] = src_py[s]
        else:
            result[s] = resample(build_master(s in COMPACT_SIZES), s)
    return result


def main():
    result = render_all()

    images = []
    for s in SIZES:
        R, G, B, A = result[s]
        if s in PNG_SIZES:
            blob = png_bytes(s, s, R, G, B, A)
        else:
            blob = bmp_entry(s, s, R, G, B, A)
        images.append((s, blob))
        print("  %3d x %3d  %6d bytes  %s" % (s, s, len(blob), "PNG" if s in PNG_SIZES else "BMP"))

    if not os.path.isdir(ASSETS):
        os.makedirs(ASSETS)
    ico = os.path.join(ASSETS, "FileRouter.ico")
    write_ico(ico, images)
    print("已生成：" + os.path.abspath(ico) + "  (%d bytes)" % os.path.getsize(ico))

    make_preview(result)


def make_preview(result):
    """预览图：真实尺寸 + 4 倍放大 + 8 倍放大（灰底，便于观察透明边缘）"""
    pad = 12
    row1 = [256, 128, 64, 48, 32]
    row2 = [64, 48, 32, 24, 16]
    row3 = [32, 24, 16]

    W1 = sum(row1) + pad * (len(row1) + 1)
    W2 = sum(s * 4 for s in row2) + pad * (len(row2) + 1)
    W3 = sum(s * 8 for s in row3) + pad * (len(row3) + 1)
    W = max(W1, W2, W3)
    H = (256 + pad) + (64 * 4 + pad) + (32 * 8 + pad) + pad

    buf = [[(232, 234, 237) for _ in range(W)] for _ in range(H)]

    def paste(size, dst_x, dst_y, scale):
        R, G, B, A = result[size]
        for y in range(size * scale):
            for x in range(size * scale):
                sx = x // scale
                sy = y // scale
                i = sy * size + sx
                alpha = A[i] / 255.0
                px = dst_x + x
                py = dst_y + y
                if px >= W or py >= H:
                    continue
                bg = buf[py][px]
                buf[py][px] = (int(R[i] * alpha + bg[0] * (1 - alpha)),
                               int(G[i] * alpha + bg[1] * (1 - alpha)),
                               int(B[i] * alpha + bg[2] * (1 - alpha)))

    y = pad
    x = pad
    for s in row1:
        paste(s, x, y, 1)
        x += s + pad
    y += 256 + pad
    x = pad
    for s in row2:
        paste(s, x, y, 4)
        x += s * 4 + pad
    y += 64 * 4 + pad
    x = pad
    for s in row3:
        paste(s, x, y, 8)
        x += s * 8 + pad

    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "icon_preview.png")
    png = png_bytes(W, H, [p[0] for row in buf for p in row], [p[1] for row in buf for p in row],
                    [p[2] for row in buf for p in row], [255] * (W * H))
    with open(path, "wb") as f:
        f.write(png)
    print("预览图：" + path)


if __name__ == "__main__":
    main()
