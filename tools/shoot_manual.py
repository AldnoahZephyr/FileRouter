# -*- coding: utf-8 -*-
"""用生产数据自动拍摄《使用手册》里的 22 张截图。

前置条件（脚本不自己启动程序，避免和后台任务抢进程）：
    1. 程序已经在一个**常驻**的后台任务里跑着，工作目录是 exe 所在目录；
    2. 该目录下的 Data 是生产库的副本（见 README / 记忆里的做法）；
    3. 窗口还没被别的程序遮挡（截图走屏幕 BitBlt，遮挡物会一起拍进去）。

用法：
    python tools/shoot_manual.py            # 全部 22 张
    python tools/shoot_manual.py --only 01,03,07
    python tools/shoot_manual.py --list

输出：docs/manual/images/*.png（按手册里的文件名），尺寸统一贴到目标画布（白底居中，不缩放，
避免模糊）；目标尺寸与手册里标注的一致，页面版式才对得上。
"""

from __future__ import print_function

import ctypes
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import ui_auto as u          # noqa: E402
import screenshot as ss      # noqa: E402

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32

OUTDIR = os.path.join(u.ROOT_DIR, "docs", "manual", "images")

SRCCOPY = 0x00CC0020
VK_HOME = 0x24          # ui_auto 里没定义 Home，TreeView 回顶要用
DIB_RGB_COLORS = 0

# 编号 -> (文件名, 目标宽, 目标高, 说明)
SHOTS = {
    "01": (u"01-主界面总览.png", 1440, 900, u"主页：任务树全展开 + 控制台运行日志"),
    "02": (u"02-托盘与系统菜单.png", 900, 640, u"菜单栏【系统】下拉（最小化/退出）"),
    "03": (u"03-规则设置列表.png", 1440, 900, u"规则设置列表"),
    "04": (u"04-规则编辑-基本信息.png", 1100, 760, u"规则编辑窗上半：基本信息与源路径"),
    "05": (u"05-规则编辑-路由与筛选.png", 1100, 760, u"规则编辑窗下半：路由与筛选文件"),
    "06": (u"06-远程服务器.png", 1440, 900, u"远程服务器列表"),
    "07": (u"07-任务设置列表.png", 1440, 900, u"任务设置列表"),
    "08": (u"08-任务编辑.png", 980, 840, u"任务编辑窗"),
    "09": (u"09-选择规则.png", 1100, 760, u"选择规则弹窗"),
    "10": (u"10-只读浏览任务.png", 980, 840, u"双击任务打开的只读窗"),
    "11": (u"11-主页分组视图.png", 1440, 900, u"主页分组视图"),
    "12": (u"12-手动执行确认.png", 900, 640, u"手动执行的确认清单"),
    "13": (u"13-日历设置.png", 1440, 900, u"日历设置页"),
    "14": (u"14-日历仅看差异.png", 1440, 900, u"日历「仅看差异」"),
    "15": (u"15-日志查询-业务日期.png", 1440, 900, u"日志查询 · 业务日期口径"),
    "16": (u"16-日志查询-执行时间.png", 1440, 900, u"日志查询 · 执行时间口径"),
    "17": (u"17-日志明细.png", 1100, 760, u"日志明细弹窗"),
    "18": (u"18-任务汇总.png", 1100, 760, u"按任务汇总弹窗"),
    "19": (u"19-设置-通用.png", 1440, 900, u"参数设置 · 通用"),
    "20": (u"20-设置-日志.png", 1440, 900, u"参数设置 · 日志"),
    "21": (u"21-设置-安全.png", 1440, 900, u"参数设置 · 安全"),
    # 关于窗是固定的 560×286，单独用实际尺寸（手册里这一位的占比也按它来）
    "22": (u"22-帮助与关于.png", 560, 286, u"【关于】弹窗（含【帮助】按钮）"),
}

# 主窗统一调成这个外框尺寸，正好等于手册里 1440×900 的那批
MAIN_W, MAIN_H = 1440, 900


# ---------------------------------------------------------------- 截图与合成

def grab_rect(left, top, width, height):
    """按屏幕坐标截图（含盖在窗口上的菜单、下拉列表）。"""
    hdc = user32.GetDC(0)
    memdc = gdi32.CreateCompatibleDC(hdc)
    hbmp = gdi32.CreateCompatibleBitmap(hdc, width, height)
    gdi32.SelectObject(memdc, hbmp)
    gdi32.BitBlt(memdc, 0, 0, width, height, hdc, left, top, SRCCOPY)

    bmi = ss.BITMAPINFO()
    bmi.bmiHeader.biSize = ctypes.sizeof(ss.BITMAPINFOHEADER)
    bmi.bmiHeader.biWidth = width
    bmi.bmiHeader.biHeight = -height
    bmi.bmiHeader.biPlanes = 1
    bmi.bmiHeader.biBitCount = 32
    bmi.bmiHeader.biCompression = 0

    buf = ctypes.create_string_buffer(width * height * 4)
    got = gdi32.GetDIBits(memdc, hbmp, 0, height, buf, ctypes.byref(bmi), DIB_RGB_COLORS)

    gdi32.DeleteObject(hbmp)
    gdi32.DeleteDC(memdc)
    user32.ReleaseDC(0, hdc)

    if got == 0:
        raise RuntimeError("GetDIBits 失败")
    return width, height, bytearray(buf)


def paste_on_canvas(sw, sh, bgra, tw, th, bg=(255, 255, 255)):
    """把截图居中贴到目标尺寸的白底画布上（不缩放，保持像素清晰）。

    尺寸一致时是零拷贝路径；差几像素时居中留白，肉眼看不出来；
    弹窗比画布小时四周留白，看起来也干净。
    """
    if sw == tw and sh == th:
        return tw, th, bgra

    out = bytearray(tw * th * 4)
    row = bytes((bg[2], bg[1], bg[0], 255)) * tw
    for y in range(th):
        out[y * tw * 4:(y + 1) * tw * 4] = row

    offx = (tw - sw) // 2
    offy = (th - sh) // 2
    sx = 0 if offx >= 0 else -offx
    sy = 0 if offy >= 0 else -offy
    dx = max(offx, 0)
    dy = max(offy, 0)
    cw = min(sw - sx, tw - dx)
    ch = min(sh - sy, th - dy)
    for y in range(ch):
        s = (sy + y) * sw * 4 + sx * 4
        d = (dy + y) * tw * 4 + dx * 4
        out[d:d + cw * 4] = bgra[s:s + cw * 4]
    return tw, th, out


def save(num, hwnd=None, rect=None, keep=False):
    """rect 统一是 (left, top, width, height)；
    传 hwnd 时自己从 window_rect 换算 —— ⚠ 那个函数返回的是 (l, t, r, b)，
    直接当成 (l, t, w, h) 用会截出一个偏移的怪图（22 号第一版就是这么翻车的）。
    """
    name, tw, th, note = SHOTS[num]

    if keep and hwnd:
        # keep 模式都是「单个弹窗按原尺寸存」：用 PrintWindow 让窗口自己画自己，
        # 免得屏幕 BitBlt 把圆角 / 边框外那圈主界面一起拍进来（22 号第一版四周就有脏边）。
        sw, sh, bgra = ss.capture(hwnd)
        tw, th = sw, sh
    else:
        if rect:
            l, t, w, h = rect
        else:
            l, t, r, b = u.window_rect(hwnd)
            w, h = r - l, b - t
        sw, sh, bgra = grab_rect(l, t, w, h)

    tw, th, out = paste_on_canvas(sw, sh, bgra, tw, th)
    path = os.path.join(OUTDIR, name)
    ss.write_png(path, tw, th, out)
    print(u"  ✓ 截图位 %s  %s  ← 原始 %dx%d  %s" % (num, name, sw, sh, note))
    return path


# ---------------------------------------------------------------- 界面准备

def activate(h):
    """把主窗顶到最前并确认真的在前台。

    ⚠ 截图走的是**屏幕** BitBlt（这样才拍得到下拉菜单），前台窗口不是它就是白拍：
    第一版拍 16 号时，前置窗口是浏览器里的使用手册，截出来整整一张网页。
    """
    user32.SwitchToThisWindow(h, True)
    u.sleep(0.6)
    if user32.GetForegroundWindow() != h:
        user32.SetForegroundWindow(h)
        u.sleep(0.5)
    return user32.GetForegroundWindow() == h


def minimize_manual_browser():
    """把「文件路由系统 · 操作手册」那个浏览器窗口最小化。

    它和主窗同样占着 (0,0,1440,900)，且标题里带程序名，既遮挡截图、
    又会让按标题找窗口的代码认错 —— 只最小化，不关，用户自己的标签页还在。
    """
    for hwnd, title in ss.find_windows(u"操作手册"):
        if u"操作手册" in title:
            user32.ShowWindow(hwnd, 6)      # SW_MINIMIZE
            print(u"  · 已最小化手册浏览器：%s" % title[:40])


def cleanup_dialogs():
    """关掉上一步残留的弹窗（【关于】最常见 —— 它没有模态时会被后面的截图一起拍进去）。"""
    mw = u.main_window()
    for hwnd, title in ss.find_windows(u"关于", pid=u.pid_of()):
        if hwnd == mw:
            continue
        try:
            u.close_form(hwnd)
        except Exception:
            pass
        u.sleep(0.4)


def prep():
    minimize_manual_browser()
    cleanup_dialogs()
    h = ensure_main_size()
    activate(h)
    return h


def ensure_main_size():
    h = u.main_window()
    if not h:
        raise RuntimeError(u"找不到主窗口，程序在跑吗？")
    u.focus(h)
    u.sleep(0.3)
    r = u.window_rect(h)
    if (r[2] - r[0], r[3] - r[1]) != (MAIN_W, MAIN_H):
        user32.MoveWindow(h, 0, 0, MAIN_W, MAIN_H, True)
        u.sleep(0.8)
    return h


def goto_home():
    h = prep()
    # 主页固定在第 0 个标签页
    if u.tab_count(h) > 1:
        u.close_all_pages(expected_home_only=True)
    u.click_main_tab(h, 0)
    u.sleep(0.6)
    return h


def poke_demo_files(n=60, wait=12.0):
    """往演示目录丢一批新文件，让实时触发跑出一段像样的控制台日志。

    为什么不直接用启动那段日志：第一行带着「版本：2.9.6.0」，手册不许出现版本号；
    控制台又只能往下滚，造一批新文件把启动行顶出去，是最省事也最真实的做法。
    顺带把日志库喂饱 —— 后面日志查询 / 明细 / 汇总那几张图也靠它。
    """
    d = os.path.join(r"D:\Demo", u"收件", u"资讯", "20261026")
    if not os.path.isdir(d):
        print(u"  ! 演示目录不存在：%s" % d)
        return
    for i in range(n):
        p = os.path.join(d, u"资讯摘要_20261026_%04d.csv" % i)
        if not os.path.exists(p):
            with open(p, "wb") as f:
                f.write(b"demo\n")
    print(u"  · 已投放 %d 个演示文件，等实时触发跑完…" % n)
    u.sleep(wait)


def expand_tree(h):
    # ⚠ 第一次点「全部展开」很可能只用来把主窗激活（焦点还在控制台 / 别的页上），
    #   所以先 focus 再点，并且点两次兜底 —— 已展开时再点一次没有任何副作用。
    u.focus(h)
    u.sleep(0.5)
    for _ in range(2):
        u.click_child_text(h, u"全部展开")
        u.sleep(1.0)
    tree_scroll_top(h)


def collapse_tree(h):
    """把树收成只剩任务行（每条任务一行）。

    要点任务 / 点复选框时用：展开状态下任务和规则混在一起，行号会随展开状态漂
    （双击一个节点还会收起它的父任务），收起来之后第 0 行必然是任务。
    ⚠ 第一次点很可能只用来激活窗口，所以要连点两次兜底。
    """
    u.focus(h)
    u.sleep(0.4)
    for _ in range(2):
        u.click_child_text(h, u"全部收缩")
        u.sleep(0.8)
    u.sleep(0.4)


def tree_scroll_top(h):
    """展开后树会停在原来选中的那一项上（经常已经滚到中下部），滚回第一项。

    Ctrl+Home 要树有焦点才管用，而点树又会改选中项 —— 改成直接给 TreeView 发
    WM_VSCROLL/SB_TOP，不依赖焦点、也不会动选中项。
    """
    tv, r = u.find_child_by_class(h, "WindowsForms10.SysTreeView32")
    if not tv:
        return
    user32.SendMessageW(tv, 0x0115, 6, 0)          # WM_VSCROLL, SB_TOP
    u.sleep(0.6)
    # 把鼠标挪开：停在树上的行会弹路径 tooltip，会被一起拍进截图
    user32.SetCursorPos(20, 880)
    u.sleep(0.4)


def open_page(key, keyword):
    h, t = u.open_page(key, keyword)
    u.sleep(1.0)
    return h, t


# ---------------------------------------------------------------- 各张截图

def shoot_01():
    h = goto_home()
    expand_tree(h)
    save("01", h)


def shoot_02():
    h = goto_home()
    u.dismiss_any_modal()
    u.focus(h)
    u.sleep(0.3)
    u.combo(u.VK_MENU, ord("Y"))       # 展开【系统】下拉
    u.sleep(0.9)
    # 只截左上角这一块：菜单栏 + 下拉菜单 + 一部分主界面。
    # ⚠ 不能整窗截再塞进 900×640 的画布 —— paste_on_canvas 会居中**裁掉**边上那块，
    #   第一版就是这么截出一张「主界面正中间」的怪图。
    save("02", rect=(0, 0, 900, 640))
    u.key(u.VK_ESCAPE)
    u.sleep(0.4)


def shoot_03():
    h = goto_home()
    open_page("R", u"规则设置")
    save("03", h)


def shoot_07():
    h = goto_home()
    open_page("T", u"任务设置")
    save("07", h)


def shoot_13():
    h = goto_home()
    u.open_calendar_page()
    u.sleep(1.2)
    save("13", h)


def shoot_06():
    h = goto_home()
    open_page("M", u"远程服务器")
    save("06", h)


def shoot_14():
    h = goto_home()
    page, _t = u.open_calendar_page()
    u.sleep(1.2)
    if page:
        u.click_child_text(page, u"仅看差异")
        u.sleep(1.2)
    save("14", h)


def shoot_15():
    h = goto_home()
    open_page("L", u"日志查询")
    save("15", h)


def switch_log_date_field(index, expect):
    """把日志查询的「业务日期 / 执行时间」下拉切到第 index 项。

    下拉是 ComboBox，直接发 CB_SETCURSEL 不会触发 SelectedIndexChanged，
    所以走键盘：点开下拉 → Home 回第一项 → Down 到目标项 → 回车。
    """
    page = u.find_child_window(u"日志查询", u.main_window())[0]
    if not page:
        print(u"  ! 找不到日志查询页")
        return False
    for _ in range(3):
        cb = None
        for h in u._children(page):
            if "COMBOBOX" in u.class_of(h).upper():
                cb = h
                break
        if not cb:
            print(u"  ! 找不到日期口径下拉框")
            return False
        r = u._rect(cb)
        u.click(r[0] + r[2] // 2, r[1] + r[3] // 2)     # 展开
        u.sleep(0.6)
        u.key(VK_HOME)                                   # 回到第一项
        u.sleep(0.3)
        for _i in range(index):
            u.key(u.VK_DOWN)
            u.sleep(0.2)
        u.key(u.VK_RETURN)
        u.sleep(1.2)
        if expect in u._all_texts_visible(page):
            return True
    return False


def shoot_16():
    h = goto_home()
    open_page("L", u"日志查询")
    switch_log_date_field(1, u"执行时间")
    save("16", h)


def shoot_19():
    h = goto_home()
    page, _t = open_page("P", u"参数设置")
    if page:
        u.click_tab(page, 0, expect_text=u"主页展示控制台")
        u.sleep(1.0)
    save("19", h)


def shoot_20():
    h = goto_home()
    page, _t = open_page("P", u"参数设置")
    if page:
        u.click_tab(page, 1, expect_text=u"保留天数")
        u.sleep(1.0)
    save("20", h)


def shoot_21():
    h = goto_home()
    page, _t = open_page("P", u"参数设置")
    if page:
        u.click_tab(page, 2, expect_text=u"文件删除与移动策略")
        u.sleep(1.0)
    save("21", h)


def shoot_22():
    h = goto_home()
    u.focus(h)
    u.sleep(0.3)
    dlg, title = u.open_menu("A", u"关于")     # Alt+A → 【关于】弹窗
    if not dlg:
        print(u"  ! 没能打开【关于】弹窗")
        return
    u.sleep(0.8)
    save("22", dlg, keep=True)          # 关于窗尺寸固定（576×325 实际），按原样存
    u.close_form(dlg)
    u.sleep(0.5)


# ---------------------------------------------------------------- 弹窗类

def dblclick_grid_row(page, row=0, x_off=90):
    """双击列表第 row 行（打开编辑窗 / 明细窗）。"""
    gh, gr = u.find_grid(page)          # ⚠ 返回的是 (hwnd, (x,y,w,h)) 两个值
    if not gh:
        print(u"  ! 找不到列表")
        return False
    x, y, w, h = gr
    cy = y + 34 + 30 * row + 15        # 34≈表头，30≈行高
    u.click(x + x_off, cy, double=True)
    return True


def crop_top(w, h, bgra, ratio):
    """取上部 ratio（0~1）—— 一个窗要拆成「上半 / 下半」两张图时用。"""
    return crop_band(w, h, bgra, 0, int(h * ratio))


def crop_bottom(w, h, bgra, ratio):
    """取下部 ratio（0~1）。"""
    return crop_band(w, h, bgra, int(h * (1 - ratio)), h)


def crop_band(w, h, bgra, y0, y1):
    """按纵向像素区间裁一条（上下两张图用固定坐标，别用百分比 ——
    百分比会把「文件列表」这类标题正好切在文字中间，第一版就是）。"""
    y0 = max(0, min(y0, h - 1))
    y1 = max(y0 + 1, min(y1, h))
    ch = y1 - y0
    out = bytearray(w * ch * 4)
    for y in range(ch):
        out[y * w * 4:(y + 1) * w * 4] = bgra[(y0 + y) * w * 4:(y0 + y + 1) * w * 4]
    return w, ch, out


def open_rule_edit(row=0):
    """打开列表第 row 行的规则编辑窗。

    默认第 0 行 —— 演示数据里排第一的是「估值数据转发」，它带着 *.xml 与 *.xml.ok
    两条筛选项，正好能拍到手册里讲的「筛选文件」。
    """
    h = goto_home()
    page, _t = open_page("R", u"规则设置")
    u.sleep(1.0)
    if not page:
        page = u.find_child_window(u"路由规则设置", h)[0]
    if not dblclick_grid_row(page, row):
        return None
    dlg, _t2 = u.wait_window(u"修改规则", timeout=6)
    u.sleep(1.0)
    return dlg


def shoot_04():
    dlg = open_rule_edit()
    if not dlg:
        print(u"  ! 没打开规则编辑窗")
        return
    tw, th, bgra = ss.capture(dlg)
    # 上半：0 ~ 500（正好到「文件列表」表头下方，不切断任何控件）
    sw, sh, top = crop_band(tw, th, bgra, 0, 305)
    name, gtw, gth, note = SHOTS["04"]
    ss.write_png(os.path.join(OUTDIR, name), sw, sh, top)
    print(u"  ✓ 截图位 04  %s  原始 %dx%d（纵向 0~305）" % (name, tw, th))
    u.close_form(dlg)
    u.sleep(0.6)


def shoot_05():
    dlg = open_rule_edit()
    if not dlg:
        print(u"  ! 没打开规则编辑窗")
        return
    tw, th, bgra = ss.capture(dlg)
    # 下半：从「文件列表」标题上方开始，一直到保存/取消
    sw, sh, bot = crop_band(tw, th, bgra, 296, th)
    name, gtw, gth, note = SHOTS["05"]
    ss.write_png(os.path.join(OUTDIR, name), sw, sh, bot)
    print(u"  ✓ 截图位 05  %s  原始 %dx%d（纵向 296~底）" % (name, tw, th))
    u.close_form(dlg)
    u.sleep(0.6)


def shoot_08():
    h = goto_home()
    page, _t = open_page("T", u"任务设置")
    u.sleep(1.0)
    if not page:
        page = u.find_child_window(u"监控任务设置", h)[0]
    if not dblclick_grid_row(page, 0):
        return
    dlg, _t2 = u.wait_window(u"修改监控任务", timeout=6)
    u.sleep(1.0)
    if dlg:
        save("08", dlg, keep=True)
        u.close_form(dlg)
        u.sleep(0.6)


def shoot_10():
    # 先把树收起来：任务行固定在最上面，不会因为展开状态不同而错位
    h = goto_home()
    collapse_tree(h)
    tv, tr = u.find_child_by_class(h, "WindowsForms10.SysTreeView32")
    if not tv:
        print(u"  ! 找不到任务树")
        return
    x, y, w, hh = tr
    for dy in (12, 36, 60):
        u.click(x + 70, y + dy, double=True)
        dlg, _t = u.wait_window(u"浏览监控任务", timeout=3.0)
        if dlg:
            u.sleep(1.0)
            save("10", dlg, keep=True)
            u.close_form(dlg)
            u.sleep(0.5)
            return
    print(u"  ! 没能打开只读浏览窗")


def shoot_09():
    h = goto_home()
    page, _t = open_page("T", u"任务设置")
    u.sleep(1.0)
    if not page:
        page = u.find_child_window(u"监控任务设置", h)[0]
    if not dblclick_grid_row(page, 0):
        return
    dlg, _t2 = u.wait_window(u"修改监控任务", timeout=6)
    u.sleep(1.0)
    if not dlg:
        print(u"  ! 没打开任务编辑窗")
        return
    if not u.click_child_text(dlg, u"选择规则"):
        u.close_form(dlg)
        return
    u.sleep(1.2)
    picker, _t3 = u.wait_window(u"选择规则", timeout=6)
    u.sleep(1.0)
    if picker:
        save("09", picker, keep=True)
        u.close_form(picker)
        u.sleep(0.5)
    u.close_form(dlg)
    u.sleep(0.5)


def shoot_11():
    """分组视图。

    ⚠ 01（平铺）和 11（分组）拍的是同一个主页，区别只在设置项 `Home.GroupTasks`。
    脚本**不会自己改设置**（改库要重启程序才生效），所以拍这两张前手工切一下：
        数据库 Data\\FileRouter.db 的 AppSetting 表：
        Home.GroupTasks = 0 → 拍 01；= 1 → 拍 11。
    """
    h = goto_home()
    expand_tree(h)
    save("11", h)


def shoot_12():
    h = goto_home()
    collapse_tree(h)
    tv, tr = u.find_child_by_class(h, "WindowsForms10.SysTreeView32")
    if not tv:
        print(u"  ! 找不到任务树")
        return
    x, y, w, hh = tr
    # 勾选第一行的任务。复选框不在 x+12 —— 那里是展开/收起的 [+/-] 小方块，
    # 点了只会把节点展开；实测复选框在 x+24、行内 y+10（树收起后第 0 行必是任务）。
    u.click(x + 24, y + 10, double=False)
    u.sleep(0.8)
    u.focus(h)                 # 勾完先把主窗顶回前台，否则这次点击只用来激活窗口
    u.sleep(0.4)
    if not u.click_child_text(h, u"执行"):
        return
    u.sleep(1.5)
    dlg, _t = u.wait_window(u"手动执行确认", timeout=6)
    u.sleep(0.8)
    if dlg:
        save("12", dlg, keep=True)
        # 只截图不执行：点【否】关掉，免得又跑一轮路由把日志刷花
        # 这是系统 MessageBox，按钮文本读不到（本地化成了「是(Y)/否(N)」但控件标题不是这个），
        # 直接按 N 键选「否」；仍关不掉再走力关闭。
        u.key(ord("N"))
        u.sleep(0.8)
        if u.is_visible(dlg):
            u.close_form(dlg)
        u.sleep(0.6)
    else:
        print(u"  ! 没等到【手动执行确认】窗")


def shoot_17():
    h = goto_home()
    page, _t = open_page("L", u"日志查询")
    u.sleep(1.2)
    if not page:
        page = u.find_child_window(u"日志查询", h)[0]
    if not dblclick_grid_row(page, 3):
        return
    dlg, _t2 = u.wait_window(u"执行内容明细", timeout=6)
    u.sleep(1.0)
    if dlg:
        save("17", dlg, keep=True)
        u.close_form(dlg)
        u.sleep(0.5)


def shoot_18():
    h = goto_home()
    page, _t = open_page("L", u"日志查询")
    u.sleep(1.2)
    if not page:
        print(u"  ! 找不到日志查询页")
        return
    if not u.click_child_text(page, u"按任务汇总"):
        return
    u.sleep(1.5)
    dlg, _t2 = u.wait_window(u"按任务汇总", timeout=6)
    u.sleep(1.0)
    if dlg:
        save("18", dlg, keep=True)
        u.close_form(dlg)
        u.sleep(0.5)


def main(argv):
    if not os.path.isdir(OUTDIR):
        os.makedirs(OUTDIR)

    if "--list" in argv:
        for k in sorted(SHOTS):
            print("%s  %-30s %dx%d  %s" % (k, SHOTS[k][0], SHOTS[k][1], SHOTS[k][2], SHOTS[k][3]))
        return 0

    only = None
    for i, a in enumerate(argv):
        if a == "--only" and i + 1 < len(argv):
            only = set(x.strip() for x in argv[i + 1].split(",") if x.strip())

    keys = [k for k in sorted(SHOTS) if (only is None or k in only)]

    print(u"主窗口 pid = %s" % u.pid_of())
    if not u.main_visible():
        print(u"! 主窗口不可见，先启动程序")
        return 2

    if "--no-poke" not in argv:
        poke_demo_files()

    for k in keys:
        fn = globals().get("shoot_" + k)
        if not fn:
            print(u"  - 截图位 %s 还没有实现，跳过" % k)
            continue
        print(u"---- 截图位 %s：%s" % (k, SHOTS[k][3]))
        try:
            fn()
        except Exception as ex:
            print(u"  ! 失败：%s" % ex)
            u.key(u.VK_ESCAPE)
    print(u"完成，输出目录：%s" % OUTDIR)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
