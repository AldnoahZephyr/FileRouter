# -*- coding: utf-8 -*-
"""v2.9.14 现场复现：定时重启到托盘后，早上唤回主界面时控制台是否立刻有内容。

复现的正是生产的路径：
    FileRouter.exe --window=hidden      ← 凌晨 2 点定时重启后新进程的启动方式
    （隐藏运行若干秒，期间日志持续产生）
    托盘双击                              ← 早上 8 点用户的操作
    立刻截图，**不点鼠标**

判据两条，缺一不可：
    ① 隐藏期间控制台**一个字都不写**（WM_GETTEXTLENGTH = 0）；
       旧版这时会写满，控件量不准、Trim 失效，整夜累积成巨型缓冲。
    ② 唤回后**不作任何点击**，控制台区域立刻出现文字像素。
       旧版这时是纯色空白，必须点一下、等两秒才刷出来。

用法：python tools/check_hidden_console.py
退出码 0 = 通过，1 = 失败。
"""

import os
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import ui_auto as ua  # noqa: E402

EXE_DIR = os.path.join(os.path.dirname(HERE), "FileRouter", "bin", "Release", "net48")
EXE = os.path.join(EXE_DIR, "FileRouter.exe")
OUT_PNG = os.path.join(HERE, "check_hidden_console.png")

WM_GETTEXTLENGTH = 0x000E
HIDDEN_SECONDS = 20


def find_main_any():
    """按标题找主窗口，**不管可见性**（隐藏启动时 ss.find_windows 会把它筛掉）"""
    pid = ua.pid_of()
    if pid is None:
        return None
    for hwnd, cls, txt, vis in ua.proc_windows(pid):
        if txt.startswith(ua.MW):
            return hwnd
    return None


def find_rich_edit():
    """主窗口里那个 RichEdit（控制台）的句柄"""
    main = find_main_any()
    if not main:
        return None
    found = []

    @ua.ctypes.WINFUNCTYPE(ua.ctypes.c_bool, ua.ctypes.c_void_p, ua.ctypes.c_void_p)
    def cb(hwnd, lp):
        cls = ua.ctypes.create_unicode_buffer(256)
        ua.user32.GetClassNameW(hwnd, cls, 256)
        if "richedit" in cls.value.lower():
            found.append(hwnd)
        return True

    ua.user32.EnumChildWindows(main, cb, None)
    return found[0] if found else None


def text_len(hwnd):
    return ua.user32.SendMessageW(hwnd, WM_GETTEXTLENGTH, 0, 0)


def ink_ratio(w, h, bgra, top_ratio=0.58):
    """控制台区域里「非底色」像素的占比。

    控制台是纯色背景 + 等宽文字，全空时几乎只有一种颜色；
    有内容时会出现大量与底色不同的像素。
    """
    y0 = int(h * top_ratio)
    counts = {}
    total = 0
    for y in range(y0, h):
        row = y * w * 4
        for x in range(0, w, 3):
            i = row + x * 4
            px = bytes(bgra[i:i + 3])
            counts[px] = counts.get(px, 0) + 1
            total += 1
    if not total:
        return 0.0
    dominant = max(counts.values())
    return (total - dominant) / float(total)


def main():
    ok = True

    subprocess.call(["taskkill", "/F", "/IM", "FileRouter.exe"],
                    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    time.sleep(2)

    print("启动：%s --window=hidden" % EXE)
    proc = subprocess.Popen([EXE, "--window=hidden"], cwd=EXE_DIR)
    time.sleep(HIDDEN_SECONDS)

    main_hwnd = find_main_any()
    if not main_hwnd:
        print("✗ 找不到主窗口")
        return 1

    visible = bool(ua.user32.IsWindowVisible(main_hwnd))
    print("隐藏期间主窗口可见：%s（应为 False）" % visible)
    if visible:
        ok = False

    edit = find_rich_edit()
    if edit is None:
        # 这不是坏事，反而是判据①最硬的证据：RichTextBox 的控件窗口都没被创建出来，
        # 说明一次 AppendText 都没发生过（AppendText 内部会强制创建句柄）。
        # 旧版在这里会把整夜日志灌进去，句柄早就建了。
        print("隐藏期间控制台控件尚未创建窗口（= 一个字都没写）✓")
        n_hidden = 0
    else:
        n_hidden = text_len(edit)
        print("隐藏期间控制台字符数：%d（应为 0）" % n_hidden)
        if n_hidden != 0:
            ok = False

    print("模拟托盘双击唤回……")
    ua.send_tray(ua.WM_LBUTTONDBLCLK)

    deadline = time.time() + 8
    while time.time() < deadline and not ua.main_visible():
        time.sleep(0.2)

    if not ua.main_visible():
        print("✗ 托盘双击后主窗口没出来")
        return 1
    print("主窗口已显示，等待 1 秒（不做任何点击）")
    time.sleep(1.0)

    edit = find_rich_edit()
    if edit is None:
        print("✗ 唤回后仍找不到控制台控件")
        return 1

    w, h, bgra = ua.ss.capture(main_hwnd)
    ua.ss.write_png(OUT_PNG, w, h, bgra)

    n_shown = text_len(edit)
    print("唤回后控制台字符数：%d（应 > 0）" % n_shown)
    if n_shown <= 0:
        ok = False

    ratio = ink_ratio(w, h, bgra)
    print("控制台区域非底色像素占比：%.4f%%（应 > 0.10%%）" % (ratio * 100))
    if ratio < 0.001:
        ok = False

    print()
    print("结论：%s" % ("通过 —— 唤回即见内容，无需点击" if ok else "失败 —— 见上方不满足项"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
