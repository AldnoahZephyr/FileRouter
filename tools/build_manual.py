# -*- coding: utf-8 -*-
"""把手册源文件打成一个离线可用的单文件 HTML。

为什么要有这一步：内网分发最怕「图片丢了、样式没了」。单文件把 CSS / JS / 截图
全部内嵌（base64），拷给客户只需要一个 .html，双击就用系统默认浏览器打开。
**发布包里不带 images 目录**，就靠这个文件。

用法：
    python tools/build_manual.py            # 生成仓库根的「使用手册.html」
    python tools/build_manual.py --check    # 只检查缺哪些截图，不生成

它多做一件事：**按每张 PNG 的真实宽高重算占位框的 padding-bottom**。
手册里 `.shot-box` 是 `height:0; padding-bottom:X%` 撑出来的定比盒子，
里面的 `<img>` 是 `object-fit:contain`。比例写错不会破图，但会四周留白难看。
截图是随时可能重拍的，写死的比例早晚会和真图对不上，所以这里读图片头现算，
手册源文件里的数字只当「参考值」。

替换截图的流程：
    1. 把截图按手册里标注的文件名（如 01-主界面总览.png）放进 docs/manual/images/；
    2. 重跑本脚本；
    3. 发布包里带上新的「使用手册.html」（不带 images 目录）。
    —— 没放图的截图位会保留占位框（写着文件名和尺寸），不会出现破图。
"""

from __future__ import print_function

import base64
import io
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
SRC = os.path.join(ROOT, "docs", "manual", "manual.html")
IMAGES_DIR = os.path.join(ROOT, "docs", "manual", "images")
OUT = os.path.join(ROOT, "使用手册.html")

# <img src="images/xxx.png" ...>
IMG_RE = re.compile(r'(<img\s+src=")(images/[^"]+)(")')
# 整个 figure（用来把 padding-bottom 和 img 对上号）
FIG_RE = re.compile(r'<figure class="shot">.*?</figure>', re.S)
# 占位框的比例
BOX_RE = re.compile(r'(<div class="shot-box" style="padding-bottom:)([0-9.]+)(%")')

# 图片超过这个大小就提示一下（单文件整体别太夸张）
WARN_TOTAL_MB = 12.0


def read_text(path):
    with io.open(path, "r", encoding="utf-8") as f:
        return f.read()


def write_text(path, text):
    with io.open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)


def mime_of(name):
    ext = os.path.splitext(name)[1].lower()
    return {
        ".png": "image/png",
        ".jpg": "image/jpeg",
        ".jpeg": "image/jpeg",
        ".gif": "image/gif",
        ".webp": "image/webp",
        ".bmp": "image/bmp",
    }.get(ext, "application/octet-stream")


def image_size(path):
    """只读文件头拿宽高，不依赖 PIL（本机没装）。认 PNG / JPEG / GIF / BMP。"""
    with open(path, "rb") as f:
        head = f.read(32)
    if head[:8] == b"\x89PNG\r\n\x1a\n":
        return struct.unpack(">II", head[16:24])
    if head[:6] in (b"GIF87a", b"GIF89a"):
        return struct.unpack("<HH", head[6:10])
    if head[:2] == b"BM":
        return struct.unpack("<II", head[18:26])
    if head[:2] == b"\xff\xd8":  # JPEG：顺着段往下找 SOFn
        with open(path, "rb") as f:
            f.read(2)
            while True:
                b = f.read(1)
                if not b:
                    break
                if b != b"\xff":
                    continue
                marker = f.read(1)
                while marker == b"\xff":
                    marker = f.read(1)
                if marker and 0xC0 <= ord(marker) <= 0xCF and marker not in (b"\xc4", b"\xc8", b"\xcc"):
                    f.read(3)
                    h, w = struct.unpack(">HH", f.read(4))
                    return w, h
                ln = f.read(2)
                if len(ln) < 2:
                    break
                f.seek(struct.unpack(">H", ln)[0] - 2, 1)
    return None


def collect_slots(html):
    """返回手册里所有引用到的图片相对路径（去重、保持出现顺序）。"""
    seen = []
    for m in IMG_RE.finditer(html):
        rel = m.group(2)
        if rel not in seen:
            seen.append(rel)
    return seen


def check_only(html):
    slots = collect_slots(html)
    missing = []
    present = []
    for rel in slots:
        p = os.path.join(os.path.dirname(SRC), rel.replace("/", os.sep))
        (present if os.path.exists(p) else missing).append(rel)
    print(u"插图共 %d 张：已有 %d 张，缺 %d 张" % (len(slots), len(present), len(missing)))
    for rel in present:
        p = os.path.join(os.path.dirname(SRC), rel.replace("/", os.sep))
        w, hSz = image_size(p) or (0, 0)
        print(u"  %-30s %d × %d" % (os.path.basename(rel), w, hSz))
    if missing:
        print(u"\n还缺这些（按文件名放进 docs/manual/images/ 即可）：")
        for rel in missing:
            print(u"  - " + os.path.basename(rel))
    return 0


def sync_aspect(html):
    """按 PNG 真实宽高重写每个 figure 的 padding-bottom。返回 (新html, 修正数量)。"""
    fixed = [0]

    def fix(m):
        fig = m.group(0)
        msrc = IMG_RE.search(fig)
        if not msrc:
            return fig
        path = os.path.join(os.path.dirname(SRC), msrc.group(2).replace("/", os.sep))
        if not os.path.exists(path):
            return fig
        size = image_size(path)
        if not size or not size[0]:
            return fig
        w, h = size
        want = "%.2f" % (100.0 * h / w)

        def setpct(mm):
            if mm.group(2) != want:
                fixed[0] += 1
            return mm.group(1) + want + mm.group(3)

        return BOX_RE.sub(setpct, fig, count=1)

    return FIG_RE.sub(fix, html), fixed[0]


def build(html):
    html, fixed = sync_aspect(html)
    ctx = {"inlined": 0, "bytes": 0, "missing": []}

    def repl(m):
        prefix, rel, suffix = m.group(1), m.group(2), m.group(3)
        path = os.path.join(os.path.dirname(SRC), rel.replace("/", os.sep))
        if not os.path.exists(path):
            if rel not in ctx["missing"]:
                ctx["missing"].append(rel)
            # 保留相对路径：单文件里这张图加载不出来，onerror 会把 <img> 隐藏，
            # 露出背后的占位框（写着文件名与尺寸），不会变成破图图标。
            return m.group(0)

        with open(path, "rb") as f:
            data = f.read()
        ctx["inlined"] += 1
        ctx["bytes"] += len(data)
        b64 = base64.b64encode(data).decode("ascii")
        return prefix + "data:" + mime_of(path) + ";base64," + b64 + suffix

    out_html = IMG_RE.sub(repl, html)
    # 打上生成时间与「已内联 N 张」，便于判断手上这份是不是最新的
    stamp = u"<!-- built by tools/build_manual.py | images inlined: %d | aspect fixed: %d | %s -->" % (
        ctx["inlined"], fixed, _now())
    out_html = out_html.replace("</head>", stamp + "\n</head>", 1)

    write_text(OUT, out_html)

    size_mb = ctx["bytes"] / 1024.0 / 1024.0
    print(u"已生成：%s" % OUT)
    print(u"  已内联插图 %d 张，合计 %.1f MB" % (ctx["inlined"], size_mb))
    print(u"  按真实宽高修正占位比例 %d 处" % fixed)
    print(u"  输出文件 %.1f KB" % (os.path.getsize(OUT) / 1024.0))
    if ctx["missing"]:
        print(u"  仍有 %d 个占位框没图：%s" % (
            len(ctx["missing"]),
            u"、".join(os.path.basename(x) for x in ctx["missing"])))
    if size_mb > WARN_TOTAL_MB:
        print(u"  ! 图片总量偏大，建议把截图缩到 1680 宽以内再放进来")
    return 0


def _now():
    import datetime
    return datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")


def main(argv):
    if not os.path.exists(SRC):
        print(u"找不到手册源文件：%s" % SRC)
        return 1

    if not os.path.isdir(IMAGES_DIR):
        os.makedirs(IMAGES_DIR)

    html = read_text(SRC)
    if "--check" in argv:
        return check_only(html)
    return build(html)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
