# -*- coding: utf-8 -*-
"""列出当前所有可见顶层窗口标题（用于排查自动化点击是否命中了子窗口）。"""

import ctypes
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import screenshot as ss  # noqa: E402

user32 = ctypes.windll.user32


def list_titles(prefix=""):
    titles = []

    @ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
    def cb(hwnd, lparam):
        if user32.IsWindowVisible(hwnd):
            n = user32.GetWindowTextLengthW(hwnd)
            if n > 0:
                buf = ctypes.create_unicode_buffer(n + 1)
                user32.GetWindowTextW(hwnd, buf, n + 1)
                titles.append(buf.value)
        return True

    user32.EnumWindows(cb, 0)
    return [t for t in titles if prefix in t]


if __name__ == "__main__":
    print("\n".join(list_titles()))
