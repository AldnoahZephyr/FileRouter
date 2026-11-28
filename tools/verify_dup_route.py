# -*- coding: utf-8 -*-
"""
需求1-c 专项验证：在「修改规则」里新增路由，如果路由名称与同一规则下已有路由重名，
弹窗提醒后**不关闭新增路由窗口**（且保留刚填的内容），用户可以改个名字继续提交。

做法（全部客观断言，不靠人眼看截图）：
  1) 打开【路由规则设置】-> 选中一条规则 -> 打开【修改规则】
  2) 点【路由设置】分组里的「新增」-> 在【新增路由】里填名称 A + 合法路径 -> 保存
     => 断言：无【警告】弹窗、【新增路由】窗口已关闭、修改规则窗口像素发生变化（路由列表多了一行）
  3) 再次点「新增」-> 填**同一个名称 A** + 合法路径 -> 保存
     => 断言：出现【警告】弹窗（说明重名被识别）；关掉弹窗后【新增路由】窗口**仍然存在**
       （说明流程是“提示后重新打开”，不是“直接关掉”）
  4) 额外：把重开后窗口截图，供人工核对该名称/路径是否被保留

实现要点（实测踩坑）：
  · 跨进程 SendMessage(WM_SETTEXT) 不会被 marshal，写不进去；
  · keybd_event 注入的按键到达不了该进程的输入队列（但鼠标点击正常）；
  · **PostMessage(WM_CHAR) 到 EDIT 控件是有效的**（截图可见文字已写入），所以用它来填表；
  · 跨进程 GetWindowText 读 EDIT 内容不可靠，因此判定不依赖“读回文本”，
    而是依赖「警告是否弹出」「窗口是否还在」「窗口像素是否变化」这些硬事实。

用法：python tools/verify_dup_route.py
"""
import ctypes
import hashlib
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import screenshot as ss          # noqa: E402
import ui_auto as ua             # noqa: E402

WM_CHAR = 0x0102
PostMessageW = ctypes.windll.user32.PostMessageW
PostMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.c_void_p]
PostMessageW.restype = ctypes.c_bool

DUP_NAME = "AUTO_DUP_TARGET_1"
TEST_PATH = r"D:\AutoTest\dup_check"


def find_all_by_text(win, text):
    return [(h, ua._rect(h)) for h in ua._children(win) if ss.window_title(h) == text]


def visible_edits(win):
    """窗口内所有可见的 EDIT 控件，按 (上->下, 左->右) 排序"""
    out = [(h, ua._rect(h)) for h in ua._children(win)
           if "EDIT" in ua.class_of(h) and ua.is_visible(h)]
    out.sort(key=lambda t: (t[1][1] // 20, t[1][0]))
    return out


def win_hash(hwnd):
    w, h, bgra = ss.capture(hwnd)
    return hashlib.md5(bytes(bgra)).hexdigest()


def post_text(hwnd, text):
    for ch in text:
        PostMessageW(hwnd, WM_CHAR, ord(ch), 1)
    time.sleep(0.4)


def fill_target_dialog(dlg, name, path):
    """给【新增路由】窗口填 路由名称 / 目标路径（PostMessage WM_CHAR）"""
    eds = visible_edits(dlg)
    if len(eds) < 2:
        print("  ! 新增路由窗口里没找到两个输入框，实际 %d 个" % len(eds))
        return False
    print("  输入框：%s" % [(hex(h), r) for h, r in eds[:3]])
    ua.focus(dlg)
    time.sleep(0.3)
    post_text(eds[0][0], name)
    post_text(eds[1][0], path)
    return True


def open_add_target(edit_win):
    """点【路由设置】分组里的「新增」按钮（同名按钮取 y 最大的那个）"""
    hits = find_all_by_text(edit_win, "新增")
    if not hits:
        print("  ! 找不到「新增」按钮")
        return None, None
    hits.sort(key=lambda t: t[1][1])
    h, r = hits[-1]
    ua.focus(edit_win)
    time.sleep(0.3)
    ua.click(r[0] + r[2] // 2, r[1] + r[3] // 2)
    time.sleep(1.0)
    return ua.wait_window("新增路由", 5.0)


def cleanup():
    for _ in range(4):
        wins = ss.find_windows("新增路由") + ss.find_windows("警告") + ss.find_windows("修改规则")
        if not wins:
            break
        for h, t in wins:
            ua.focus(h)
            time.sleep(0.2)
            ua.user32.PostMessageW(h, 0x0010, 0, 0)   # WM_CLOSE
            time.sleep(0.4)


def main():
    if not ua.ensure_main_visible():
        print("找不到主窗口")
        return 2
    main_hwnd = ua.main_window()
    ua.focus(main_hwnd)
    time.sleep(0.5)

    win, _t = ua.open_menu("R", "路由规则设置")
    if not win:
        print("打不开【路由规则设置】")
        return 2

    ua.focus(win)
    time.sleep(0.4)
    ua.click_grid_row(win, 1)          # 第 2 行：一条「文件夹」类型的规则
    time.sleep(0.5)
    ua.click_child_text(win, "修改规则")
    edit, _t = ua.wait_window("修改规则", 5.0)
    if not edit:
        print("打不开【修改规则】")
        return 2
    time.sleep(1.0)

    print("路由设置分组 =", ua.group_rect(edit, "路由设置"))

    # ---------- 第 1 次：加一条正常路由 ----------
    dlg, _t = open_add_target(edit)
    if not dlg:
        print("打不开【新增路由】")
        cleanup()
        return 2
    time.sleep(0.8)
    if not fill_target_dialog(dlg, DUP_NAME, TEST_PATH):
        cleanup()
        return 2

    before = win_hash(edit)
    ua.click_child_text(dlg, "保存")
    time.sleep(1.5)

    warn1 = ss.find_windows("警告")
    if warn1:
        w, h, bgra = ss.capture(warn1[0][0])
        ss.write_png(os.path.join(ua.OUT, "32a_unexpected_warning.png"), w, h, bgra)
        print("  ! 第一次保存就弹了警告，说明表单没填对（看看 32a_unexpected_warning.png）")
    ua.check("第一次（不重名）保存没有弹警告", not warn1)
    ua.check("第一次保存后【新增路由】窗口已关闭",
             ua.wait_window("新增路由", 1.5)[0] is None)
    time.sleep(0.6)
    after = win_hash(edit)
    ua.check("规则里的路由列表已增加一行（窗口像素变化）", before != after and before is not None)
    ua.shot("修改规则", "32_dup_route_added.png")

    # ---------- 第 2 次：故意重名 ----------
    dlg2, _t = open_add_target(edit)
    if not dlg2:
        print("打不开【新增路由】（第二次）")
        cleanup()
        return 2
    time.sleep(0.8)
    if not fill_target_dialog(dlg2, DUP_NAME, TEST_PATH):
        cleanup()
        return 2

    ua.click_child_text(dlg2, "保存")
    time.sleep(1.8)

    warn = ss.find_windows("警告")
    ua.check("重名时弹出【警告】提示", bool(warn))
    if warn:
        w, h, bgra = ss.capture(warn[0][0])
        ss.write_png(os.path.join(ua.OUT, "33_dup_route_warning.png"), w, h, bgra)
        print("  截图 33_dup_route_warning.png (%dx%d) 弹窗" % (w, h))
        ua.focus(warn[0][0])
        time.sleep(0.3)
        ua.user32.PostMessageW(warn[0][0], 0x0010, 0, 0)   # WM_CLOSE 关掉提示
        time.sleep(1.2)

    reopened, t2 = ua.wait_window("新增路由", 3.5)
    ua.check("关掉提示后【新增路由】窗口仍在（没有被直接关掉）", reopened is not None,
             "新窗口 = %s" % (hex(reopened) if reopened else "无"))
    if reopened:
        ua.shot("新增路由", "34_dup_route_window_kept.png")
        ua.check("重开的是一个全新的窗口（旧窗口已被销毁）", reopened != dlg2)

    print()
    print("  （收尾：取消不落库）")
    cleanup()
    ua.focus(win)
    time.sleep(0.3)
    ua.key(0x1B)
    time.sleep(0.6)
    cleanup()

    print()
    if ua.FAILURES:
        print("==== 需求1-c 验证：%d 项未通过 ====" % len(ua.FAILURES))
        for f in ua.FAILURES:
            print("   ✗ " + f)
        return 1
    print("==== 需求1-c 验证：全部通过 ====")
    return 0


if __name__ == "__main__":
    sys.exit(main())
