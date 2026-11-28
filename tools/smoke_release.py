# -*- coding: utf-8 -*-
"""
Release 冒烟测试：启动 exe -> 等待主窗口 -> 截图 -> 关闭。

用法：
    python tools/smoke_release.py <exe路径> <截图输出>
"""

import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import screenshot as ss
import ui_auto as ui


def main():
    exe = sys.argv[1]
    out = sys.argv[2]

    # 用独立工作目录启动，避免污染仓库
    workdir = os.path.dirname(os.path.abspath(exe))
    p = subprocess.Popen([exe], cwd=workdir)
    print("已启动 PID=%d" % p.pid)

    hwnd = None
    for _ in range(30):
        time.sleep(0.5)
        w = ss.find_windows("文件路由系统", pid=p.pid)   # 按 PID 过滤，别被浏览器里的手册标题骗到
        if w:
            hwnd = w[0][0]
            break
    if not hwnd:
        print("失败：未找到主窗口")
        p.kill()
        return 1

    time.sleep(3.0)  # 等界面稳定 + 自动开始监控
    print("主窗口标题:", ss.window_title(hwnd))
    ok = ss.capture(hwnd)
    if ok:
        ss.write_png(out, ok[0], ok[1], ok[2])
        print("已写出", out)
    else:
        print("截图失败")

    ui.focus(hwnd)
    time.sleep(0.3)

    # 验证「关闭窗口 = 最小化到托盘」。
    # 注意：必须用 Alt+F4（等价于用户点 ×）触发，不能用 PostMessage(WM_CLOSE)——
    # 外部进程投递的 WM_CLOSE 会被 WinForms 判定为 CloseReason.TaskManagerClosing，
    # 从而跳过「最小化到托盘」分支直接退出程序，那验证的就不是用户真实行为。
    ui.combo(ui.VK_MENU, ui.VK_F4)
    time.sleep(2.5)
    hidden = not ss.find_windows("文件路由系统", pid=p.pid)
    alive = p.poll() is None
    print("Alt+F4 后主窗口已隐藏：%s（预期 True）" % hidden)
    print("Alt+F4 后进程仍在运行：%s（预期 True，说明已最小化到托盘）" % alive)

    p.kill()
    try:
        p.wait(timeout=5)
    except subprocess.TimeoutExpired:
        pass
    print("已结束进程，ExitCode =", p.returncode)
    return 0


if __name__ == "__main__":
    sys.exit(main())
