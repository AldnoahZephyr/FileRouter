# -*- coding: utf-8 -*-
"""
从编译产物 FileRouter.exe 中提取真实图标并渲染为 PNG（用于确认 exe / 任务栏图标已生效）。

用法：
    python tools/exe_icon_check.py <exe路径> <输出PNG> [尺寸]

原理：ExtractIconExW 取 HICON -> GetIconInfo 取彩色位图 -> GetDIBits 取 BGRA -> 手写 PNG。
"""

import ctypes
import struct
import sys
import zlib
from ctypes import wintypes

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
shell32 = ctypes.windll.shell32

BI_RGB = 0
DIB_RGB_COLORS = 0

shell32.ExtractIconExW.argtypes = [wintypes.LPCWSTR, ctypes.c_int,
                                   ctypes.POINTER(wintypes.HICON), ctypes.POINTER(wintypes.HICON),
                                   wintypes.UINT]
shell32.ExtractIconExW.restype = wintypes.UINT
user32.GetIconInfo.argtypes = [wintypes.HICON, ctypes.c_void_p]
user32.GetIconInfo.restype = wintypes.BOOL
user32.DestroyIcon.argtypes = [wintypes.HICON]
user32.DestroyIcon.restype = wintypes.BOOL
user32.GetDC.argtypes = [wintypes.HWND]
user32.GetDC.restype = wintypes.HDC
user32.ReleaseDC.argtypes = [wintypes.HWND, wintypes.HDC]
user32.ReleaseDC.restype = ctypes.c_int

gdi32.CreateCompatibleDC.argtypes = [wintypes.HDC]
gdi32.CreateCompatibleDC.restype = wintypes.HDC
gdi32.GetDIBits.argtypes = [wintypes.HDC, wintypes.HBITMAP, wintypes.UINT, wintypes.UINT,
                            ctypes.c_void_p, ctypes.c_void_p, wintypes.UINT]
gdi32.GetDIBits.restype = ctypes.c_int
gdi32.DeleteObject.argtypes = [wintypes.HGDIOBJ]
gdi32.DeleteObject.restype = wintypes.BOOL
gdi32.DeleteDC.argtypes = [wintypes.HDC]
gdi32.DeleteDC.restype = wintypes.BOOL


class ICONINFO(ctypes.Structure):
    _fields_ = [("fIcon", wintypes.BOOL),
                ("xHotspot", wintypes.DWORD),
                ("yHotspot", wintypes.DWORD),
                ("hbmMask", wintypes.HBITMAP),
                ("hbmColor", wintypes.HBITMAP)]


class BITMAP(ctypes.Structure):
    _fields_ = [("bmType", wintypes.LONG),
                ("bmWidth", wintypes.LONG),
                ("bmHeight", wintypes.LONG),
                ("bmWidthBytes", wintypes.LONG),
                ("bmPlanes", wintypes.WORD),
                ("bmBitsPixel", wintypes.WORD),
                ("bmBits", ctypes.c_void_p)]


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [("biSize", wintypes.DWORD),
                ("biWidth", wintypes.LONG),
                ("biHeight", wintypes.LONG),
                ("biPlanes", wintypes.WORD),
                ("biBitCount", wintypes.WORD),
                ("biCompression", wintypes.DWORD),
                ("biSizeImage", wintypes.DWORD),
                ("biXPelsPerMeter", wintypes.LONG),
                ("biYPelsPerMeter", wintypes.LONG),
                ("biClrUsed", wintypes.DWORD),
                ("biClrImportant", wintypes.DWORD)]


def write_png(path, w, h, bgra):
    raw = bytearray()
    stride = w * 4
    for y in range(h):
        raw.append(0)
        row = bgra[y * stride:(y + 1) * stride]
        for x in range(w):
            b, g, r, a = row[x * 4], row[x * 4 + 1], row[x * 4 + 2], row[x * 4 + 3]
            raw += bytes((r, g, b, a))

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def main():
    exe = sys.argv[1]
    out = sys.argv[2]
    want = int(sys.argv[3]) if len(sys.argv) > 3 else 0

    large = (wintypes.HICON * 32)()
    small = (wintypes.HICON * 32)()
    # 先取图标总数（nIconIndex = -1）
    total = shell32.ExtractIconExW(exe, -1, None, None, 0)
    print("exe 内图标组数量 =", total)
    # 再实际提取第 0 组
    n = shell32.ExtractIconExW(exe, 0, large, small, 32)
    print("ExtractIconEx 提取数量 =", n)
    handles = [h for h in list(large) + list(small) if h]
    if not handles:
        print("未在 exe 中找到图标！")
        return 1

    # 选最大的（或指定尺寸）
    best = None
    for h in handles:
        ii = ICONINFO()
        if not user32.GetIconInfo(h, ctypes.byref(ii)):
            continue
        bm = BITMAP()
        gdi32.GetObjectW.argtypes = [wintypes.HGDIOBJ, ctypes.c_int, ctypes.c_void_p]
        gdi32.GetObjectW.restype = ctypes.c_int
        gdi32.GetObjectW(ii.hbmColor, ctypes.sizeof(BITMAP), ctypes.byref(bm))
        w, hgt = bm.bmWidth, bm.bmHeight
        if best is None or (w > best[1]):
            best = (h, w, hgt, ii)
    if best is None:
        print("GetIconInfo 失败")
        return 1

    hicon, w, h, ii = best
    if want:
        for hh in handles:
            i2 = ICONINFO()
            user32.GetIconInfo(hh, ctypes.byref(i2))
            b2 = BITMAP()
            gdi32.GetObjectW(i2.hbmColor, ctypes.sizeof(BITMAP), ctypes.byref(b2))
            if b2.bmWidth == want:
                hicon, w, h, ii = hh, b2.bmWidth, b2.bmHeight, i2
                break
    print("选中尺寸 %dx%d" % (w, h))

    hdc = user32.GetDC(None)
    memdc = gdi32.CreateCompatibleDC(hdc)
    bmi = BITMAPINFOHEADER()
    bmi.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bmi.biWidth = w
    bmi.biHeight = h  # 负数=自上而下
    bmi.biPlanes = 1
    bmi.biBitCount = 32
    bmi.biCompression = BI_RGB
    bmi.biSizeImage = w * h * 4
    buf = ctypes.create_string_buffer(w * h * 4)
    # 注意：DIB 高度取负以得到自上而下排列
    bmi.biHeight = -h
    gdi32.GetDIBits(memdc, ii.hbmColor, 0, h, buf, ctypes.byref(bmi), DIB_RGB_COLORS)

    data = bytearray(buf.raw)
    # 图标可能没有 alpha（全 0），此时用掩码位图补
    if all(data[i] == 0 for i in range(3, len(data), 4)):
        print("注意：alpha 全为 0，使用掩码位图补透明度")
        mask = ctypes.create_string_buffer(w * h * 4)
        bmi2 = BITMAPINFOHEADER()
        ctypes.memmove(ctypes.byref(bmi2), ctypes.byref(bmi), ctypes.sizeof(bmi))
        bmi2.biBitCount = 32
        gdi32.GetDIBits(memdc, ii.hbmMask, 0, h, mask, ctypes.byref(bmi2), DIB_RGB_COLORS)
        m = mask.raw
        for y in range(h):
            for x in range(w):
                px = m[y * w * 4:(y + 1) * w * 4]
                bit = (px[x // 8] >> (7 - (x % 8))) & 1 if len(px) > x // 8 else 0
                data[(y * w + x) * 4 + 3] = 0 if bit else 255

    gdi32.DeleteDC(memdc)
    user32.ReleaseDC(None, hdc)
    write_png(out, w, h, bytes(data))
    print("已写出", out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
