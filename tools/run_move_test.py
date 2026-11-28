# -*- coding: utf-8 -*-
"""「不保留原文件 = 直接移动」专项端到端回归驱动。

流程：启动 exe -> 等主窗口 -> 全选 -> 手动执行 -> 确认 -> 等执行完 -> 关闭。
执行完后再跑 verify_move.py 校验文件系统与 RouteLog。

用法：
    python tools/run_move_test.py [exe路径]
"""

import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ui_auto as ui

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_EXE = os.path.abspath(os.path.join(
    HERE, "..", "FileRouter", "bin", "Release", "net48", "FileRouter.exe"))


def main():
    exe = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_EXE
    if not os.path.exists(exe):
        print("找不到 exe：", exe)
        return 1

    workdir = os.path.dirname(exe)
    p = subprocess.Popen([exe], cwd=workdir)
    print("已启动 PID=%d  (%s)" % (p.pid, exe))

    hwnd = ui.wait_window(ui.MW, 20.0)[0]
    if not hwnd:
        print("失败：未找到主窗口")
        p.kill()
        return 1
    print("主窗口 =", hex(hwnd))

    time.sleep(3.5)  # 等监控启动、业务日期初始化

    ui.focus(hwnd)
    ui.click_child_text(hwnd, "全选")
    time.sleep(0.8)

    ui.click_child_text(hwnd, "手动执行")
    ok = ui.wait_window("手动执行确认", 5.0)[0]
    print("出现「手动执行确认」对话框：", bool(ok))
    if not ok:
        ui.dismiss_error_dialogs()
        p.kill()
        return 1

    time.sleep(0.6)
    ui.key(ord("Y"))
    print("已确认执行，等待 6 秒 …")
    time.sleep(6.0)

    ui.dismiss_error_dialogs()
    ui.shot(ui.MW, "35_move_test_after_exec.png")

    p.kill()
    try:
        p.wait(timeout=5)
    except subprocess.TimeoutExpired:
        pass
    print("已关闭进程，ExitCode =", p.returncode)
    return 0


if __name__ == "__main__":
    sys.exit(main())
