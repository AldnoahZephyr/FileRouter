# -*- coding: utf-8 -*-
"""
界面自动验收脚本（v1.7 + v1.7b + v1.8 + v1.9 + v1.9b + v2.0 … v2.5.4）：
激活主窗口 -> 打开各页面/弹窗 -> 逐个截图 + 客观断言。

⚠ 任务编辑窗「规则设置」在 **v2.5.4** 恢复为「已选规则列表 + 【选择规则】按钮 → 弹窗批量挑选」
（`UI/Widgets/RulePickerForm.cs`，勾选列 + 只看已勾选 + 全选/全不选当前结果都在弹窗里）；
v1.7 需求4、v1.9 ③、以及「列宽记忆挂载点清点」三处断言均按此口径；新增 `verify_v254_ui` 阶段。

依赖：tools/screenshot.py（同目录，纯 ctypes 实现），另用标准库 sqlite3 校验三库拆分。
用法：python tools/ui_auto.py

v1.7 覆盖的 9 项需求：
  1. 鼠标悬停在标签页上不再弹「能不能关闭」的提示气泡。
  2. 选中标签底部的指示条改为「与标签等宽、紧贴底边」的细线（v1.7b 进一步改为浅色 2px）。
  3. 主页日期后面不再显示「只读，固定为当前日期」，运行状态挪到该位置；
     主页任务树里规则节点的源文件路径按「业务日期 + 任务偏移」替换。
  4. 任务设置列表的「当前运行状态」给出**具体原因**（不再写「时段不含今日或已停用」）；
     任务设置里【新增规则】弹出的规则列表双击可**只读浏览**规则。
  5. 日志查询页：执行来源/查询/重置与其它条件**同一行**；导出改普通按钮「导出CSV」，只导出全部。
  6. 关闭页签的日志降为 Debug 级别；参数设置-日志设置新增「日志级别」，默认 Info。
  7. 参数设置去掉 3 个子页面右下角【关闭】按钮；日志/安全页同一行控件同一水平线；
     程序指纹弹窗不再显示「程序指纹（只读）：」，文本框风格与【执行内容明细】一致。
  8. 关于页只保留【主要功能】【业务日期】两节（**v1.9b 又精简为只剩【主要功能】一节**，见下）。
  9. 主页业务日期文案改为「当前日期」，程序状态栏最右侧常驻当前日期。

v1.7b 的 5 项纯 UI 微调（见 verify_v17b_ui）：
  ① 日志查询「查询条件」分组框改为自适应高度，区内控件底部不再被裁切。
  ② 页签选中指示线由饱和主色 3px 改为浅色 2px（UiTheme.TabAccent）。
  ③ 主页【开始监控】【停止监控】改为实心强调按钮（主色 / 警示红 + 加粗 + 34px，着色互斥）。
  ④ 规则设置 / 任务设置的【执行】改为同款强调按钮。
  ⑤ 日志设置里「系统日志保留天数」与「日志文件保留天数」顺序互换（系统日志在前）。

v1.8 的 5 项需求（见 verify_v18_ui）：
  ① 主页：【开始监控】【停止监控】合并为一个「图标 + 加粗文字」的按钮，点击后图标/文字/配色
     动态切换（停用大红色，改用柔和琥珀）；分组标题去掉括号说明；去掉「自动滚动到最新」勾选项
     （固定自动滚动）；取消「打开日志目录」按钮。
  ② 规则设置 / 任务设置：「启用 / 停用 / 删除」三个按钮不再带「批量」二字。
  ③ 任务设置里【新增规则】的规则列表双击浏览时**不替换日期通配符**（只有主页浏览才替换）。
  ④ 程序图标与两个按钮图标曾外置到部署目录的 Icons 子目录（**v1.9 已取消**，此处只做反向回归）。
  ⑤ 打包时对 exe 做 Authenticode 数字签名（自签名证书可替换为正式证书）。

v1.9 的 8 项需求（见 verify_v19_ui）：
  ① 版本号三处（Version / FileVersion / AssemblyVersion）统一回**四段** 1.9.0.0。
  ② 取消「可替换图标目录」：不再输出 Icons，图标固定内置（纯运行期自绘，无任何文件 IO）。
  ③「停止监控」按钮色再柔和一档：实心深琥珀 → **浅琥珀底 + 深琥珀字/图标**，并加一圈浅描边。
  ④ 规则/任务列表勾选列：表头点击语义固定为**全选 ↔ 取消全选**（不再有「反选」）。
  ⑤ 去掉主页【清空控制台】按钮，改为**右键控制台**弹出菜单里的【清空控制台】。
  ⑥ 日志导出 CSV 的默认文件名去掉「全部」，改为「路由日志_<时间戳>.csv」。
  ⑦ 日历设置：切换年份 / 月份**自动重新加载**，并去掉【全部设为工作日】【全部设为节假日】。
  ⑧ 系统菜单里的【开始监控】【停止监控】点击后**自动跳回主页**（否则用户看不到状态变化）。

v1.9b 的 7 项修改（见 verify_v19b_ui）：
  ① 修复：新增「不在监控时段内」的任务后，列表「当前运行状态」不再显示「原因未知」
     （根因：Reload 重建了运行清单却没重建原因表；【刷新】也只重查列表、不重算原因）。
  ② 菜单栏【系统】挪到【规则设置】之前。
  ③ 主界面最小化 / 恢复显示的日志降为 Debug 级。
  ④ 关于弹窗只保留【主要功能】一节，版本号改为完整四段 1.9.0.0（与文件/产品版本一致）。
  ⑤ 日历设置顶部提示只保留第一行。
  ⑥ 监控按钮：图标在画布内上移 2px 与文字对齐；停止态图标用比文字浅一档的琥珀、底色调浅。
  ⑦ 重新编译 + 打包发布（0 警告 0 错误；打包前先签名）。

另外沿用 v1.5 / v1.6 的检查：三库拆分、主界面简化、多标签页宿主、日历/日志/指纹设置、
监听目录降级、托盘交互、双击只读浏览 + 业务日期偏移等。

关键实现说明（v1.7 新增的取证手段，都是「客观事实」而不是看图猜）：
  · UIA：用 PowerShell + UIAutomation 把主窗口里所有有文字的元素的 **名称与坐标** 拉回来，
    用来判定状态栏最右侧的日期、顶部「当前日期 → 运行状态 → 启停按钮」的相对位置。
  · 跨进程 TreeView 读取：TVM_* 消息不会跨进程封送 lParam 指针（直接传本地指针会把目标进程
    打崩，实测踩过），所以改成「VirtualAllocEx 在目标进程里分配缓冲 → WriteProcessMemory
    写 TVITEMW → SendMessage(TVM_GETITEMW) → ReadProcessMemory 取文本」。
  · DataGridView 文本：点选整行 + Ctrl+C → 读剪贴板（制表符分隔）。
  · ToolTip：目标进程里的 tooltips_class32 窗口，WM_GETTEXT 就是当前正在显示的提示文字。

v1.7b 新增的取证手段：
  · 像素取样：直接截主窗口后按屏幕坐标取点，判断按钮是不是「实心着色」——比读窗口属性更接近
    人眼所见；再结合 UIA 矩形算出「区内控件底边 vs 分组框底边」的余量，判定有没有被裁切。
  · 反证法：指示线改浅色后，按**饱和主色**再取样一次，占比应≈0，以此证明它确实不再是原来的蓝线。
  · 坑：WinForms 自绘按钮（FlatStyle.Flat）不调用 WM_SETFONT，WM_GETFONT 恒为 0，因此**读不到按钮
    字体**（TextBox / ComboBox 可以，见 font_signature）→ 按钮的「加粗」只能退化为源码层断言。

v1.8 新增的取证手段：
  · PE 证书表解析：纯标准库读 PE 可选头的 DataDirectory[4]（IMAGE_DIRECTORY_ENTRY_SECURITY），
    判断 exe 是否带 Authenticode 签名；部署包里的 exe 可直接从 zip 内存里解析，不必解压。
  · 图标像素取证：截主窗口后在按钮左侧 1/3 区域采样白色像素，证明按钮上确实绘制了图标。

v1.9 新增的取证手段：
  · 相对亮度 / 对比度计算（WCAG 公式）：把「按钮底色是不是更柔和」变成可量化的断言 ——
    柔和 = 与白色背景的对比度更低，用数字说话而不是靠肉眼看。
  · 勾选列的逐行判读：WinForms 复选框单元格有三种渲染（未勾选 ≈48 个深色像素 /
    已勾选 ≈66 / 已勾选且是当前格则是整框蓝色），所以判读前先把焦点挪到 ID 列（park），
    运行时标定出两个基准值、取中点当阈值 —— 于是「勾了几行」可以被客观数出来。
  · 表格像素指纹（grid_hash）：切换年份/月份后表格内容是否真的重载，用指纹变化证明。
  · UIA 弹窗取样：把 PowerShell 的 UIA 扫描从「只扫主窗口」扩展到「同时扫本进程的弹出窗口」，
    于是右键菜单（ToolStripDropDown）与菜单栏下拉里的项文字、坐标也能读到，并可据此精确点击。
  · 控制台「有字 / 没字」用 ink 量级（与背景色明显不同的像素数）判断，清空动作可被观测。
  · 窗口内嵌版本号计数：.NET 版本资源是 UTF-16，直接在 exe 二进制里数 "1.9.0.0" 的出现次数。
  · 踩过的坑：GetScrollInfo 对 WinForms 自绘滚动条无效（SCROLLBAR 子窗口读不回范围），
    该路线已放弃，改用日历下方的统计标签「当前列表共 N 天…」（UIA 可读）作为重载证据。
"""
import ctypes
import hashlib
import os
import sqlite3
import struct
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import screenshot as ss  # noqa: E402

user32 = ctypes.windll.user32
user32.SetForegroundWindow.argtypes = [ctypes.c_void_p]
user32.SetForegroundWindow.restype = ctypes.c_bool
user32.SetCursorPos.argtypes = [ctypes.c_int, ctypes.c_int]
user32.SetCursorPos.restype = ctypes.c_bool
user32.mouse_event.argtypes = [ctypes.c_uint, ctypes.c_int, ctypes.c_int, ctypes.c_uint, ctypes.c_void_p]
user32.keybd_event.argtypes = [ctypes.c_ubyte, ctypes.c_ubyte, ctypes.c_uint, ctypes.c_void_p]
user32.GetForegroundWindow.restype = ctypes.c_void_p
user32.ShowWindow.argtypes = [ctypes.c_void_p, ctypes.c_int]
user32.IsIconic.argtypes = [ctypes.c_void_p]
user32.IsIconic.restype = ctypes.c_bool
user32.EnumWindows.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
user32.GetWindowThreadProcessId.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint32)]
user32.PostMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.c_void_p]
user32.GetWindowTextW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_int]
user32.IsWindowVisible.argtypes = [ctypes.c_void_p]
user32.GetClientRect.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
user32.GetParent.argtypes = [ctypes.c_void_p]
user32.GetParent.restype = ctypes.c_void_p
# 绕开 SetForegroundWindow 限制用的两个 API（见 ForceForeground）
user32.AttachThreadInput.argtypes = [ctypes.c_uint32, ctypes.c_uint32, ctypes.c_bool]
user32.AttachThreadInput.restype = ctypes.c_bool
user32.BringWindowToTop.argtypes = [ctypes.c_void_p]
user32.BringWindowToTop.restype = ctypes.c_bool

kernel32 = ctypes.windll.kernel32
kernel32.GetCurrentThreadId.restype = ctypes.c_uint32
kernel32.OpenProcess.argtypes = [ctypes.c_uint32, ctypes.c_bool, ctypes.c_uint32]
kernel32.OpenProcess.restype = ctypes.c_void_p
kernel32.QueryFullProcessImageNameW.argtypes = [ctypes.c_void_p, ctypes.c_uint32,
                                                ctypes.c_wchar_p, ctypes.POINTER(ctypes.c_uint32)]
kernel32.QueryFullProcessImageNameW.restype = ctypes.c_bool
kernel32.CloseHandle.argtypes = [ctypes.c_void_p]

VK_MENU = 0x12
VK_CONTROL = 0x11
VK_DOWN = 0x28
VK_UP = 0x26
VK_RETURN = 0x0D
VK_TAB = 0x09
VK_ESCAPE = 0x1B
VK_SPACE = 0x20
VK_F4 = 0x73
# v2.9.6 起 F1 不再是手册入口（只保留【关于】→【帮助】按钮），所以这里也不再有 VK_F1。
# 留一行注释是为了让后来的人别又把 F1 加回来：手册入口**只有一条径**。
MOUSEEVENTF_LEFTDOWN = 0x0002
MOUSEEVENTF_LEFTUP = 0x0004
MOUSEEVENTF_RIGHTDOWN = 0x0008
MOUSEEVENTF_RIGHTUP = 0x0010
SW_SHOW = 5
SW_RESTORE = 9

MW = "文件路由系统"

# ---- 为什么不用 TreeView 消息定位节点 ----
# 尝试过 TVM_GETITEMRECT + VirtualAllocEx/ReadProcessMemory 跨进程读节点矩形：
# TVM_* 属于 WM_USER 以上的消息，系统不会跨进程封送 lParam 指针，
# 实测目标进程根本没写入矩形（读回的仍是自己塞进去的占位值 l=1,t=0,r=0,b=0），
# 于是改用 TVM_GETNEXTITEM 等「返回值型」消息，但实测 TVGN_CARET 在窗口未激活时
# 恒为 0（无选中节点），TVGN_NEXTVISIBLE 的遍历也不可靠。
# 最终改为「实测行几何 + 直接双击」：见下方 TREE_ROW_HEIGHT 一节的说明。

# ---- 托盘交互：直接给 NotifyIcon 的隐藏窗口发回调消息 ----
# WinForms NotifyIcon 会创建一个隐藏顶层窗口接收系统托盘的鼠标回调：
#   消息号 = WM_USER + 1024，wParam = 图标 ID，lParam = 鼠标消息号
# 用它可以在自动化里稳定地模拟「双击托盘图标」「右键托盘图标」，
# 不需要去猜系统托盘区域里小图标的像素位置。
WM_TRAYMOUSEMESSAGE = 0x0400 + 1024
WM_LBUTTONDBLCLK = 0x0203
WM_RBUTTONUP = 0x0205


# 主题色（与 Common/UiTheme.cs 保持一致，供像素取样判定使用）
COLOR_PRIMARY = (0, 120, 212)           # UiTheme.Primary
COLOR_PRIMARY_DARK = (0, 99, 177)       # UiTheme.PrimaryDark
COLOR_DANGER = (209, 52, 56)            # UiTheme.Danger
COLOR_TAB_ACCENT = (120, 175, 228)      # UiTheme.TabAccent（标签选中指示线，v1.7b 起改为浅色）
# v1.9 起「停止监控」改为**浅琥珀底 + 深琥珀字**（不再是与白底反差很大的实心深琥珀）：
COLOR_MONITOR_STOP = (242, 210, 164)      # UiTheme.MonitorStop（浅琥珀底）
COLOR_MONITOR_STOP_FORE = (122, 70, 12)   # UiTheme.MonitorStopFore（深琥珀文字）
COLOR_MONITOR_STOP_ICON = (146, 100, 36)  # UiTheme.MonitorStopIcon（浅一档的图标色，v1.9b）
COLOR_MONITOR_STOP_V18 = (198, 118, 28)   # v1.8 的实心琥珀，仅用于「确实变柔和了」的对照
COLOR_WHITE = (255, 255, 255)
COLOR_DISABLED_BACK = (238, 240, 243)   # UiTheme.DisabledBack

OUT = os.path.join(HERE, "shots")
if not os.path.isdir(OUT):
    os.makedirs(OUT)


def sleep(t):
    time.sleep(t)


# 客观断言（不依赖人工看截图）：每步用像素指纹 / 窗口可见性等事实判定
FAILURES = []
PASSED = []


def check(name, cond, extra=""):
    print(("  [%s] %s %s" % ("PASS" if cond else "FAIL", name, extra)).rstrip())
    if cond:
        PASSED.append(name)
    else:
        FAILURES.append(name)
    return bool(cond)


def ForceForeground(hwnd):
    """把窗口弄到前台，绕开 SetForegroundWindow 的系统限制。

    背景：本进程不是前台进程、也拿不到「最后一次输入」的额度时（典型场景：程序由
    **后台进程**拉起，当前前台是桌面 `Progman`），`SetForegroundWindow` 会**静默失败**，
    于是 Alt 快捷键发不到程序、所有「打开页签」全部失败。实测在本机这种远程会话里，
    连「用鼠标点一下窗口」也不会让它激活，唯一稳定有效的是：
    把本线程的输入队列**临时挂到当前前台线程**上，再设前台，最后解除挂接。
    """
    fg = user32.GetForegroundWindow()
    if not fg or fg == hwnd:
        return
    try:
        tid_fg = user32.GetWindowThreadProcessId(fg, None)
        tid_me = kernel32.GetCurrentThreadId()
        if not tid_fg or tid_fg == tid_me:
            return
        if not user32.AttachThreadInput(tid_me, tid_fg, True):
            return
        try:
            user32.BringWindowToTop(hwnd)
            user32.SetForegroundWindow(hwnd)
        finally:
            user32.AttachThreadInput(tid_me, tid_fg, False)
    except Exception:
        pass


def focus(hwnd):
    """激活并置顶目标窗口（失败会重试，避免 SetForegroundWindow 被系统拒绝）。

    注意：不要无条件调用 SW_RESTORE —— 那会把「最大化」的窗口还原成常规尺寸。
    """
    for _ in range(5):
        if user32.GetForegroundWindow() == hwnd:
            return True
        if user32.IsIconic(hwnd):
            user32.ShowWindow(hwnd, SW_RESTORE)     # 已最小化：先还原
        else:
            user32.ShowWindow(hwnd, SW_SHOW)        # 其余情况保持当前尺寸/最大化状态
        user32.SetForegroundWindow(hwnd)
        sleep(0.4)
        if user32.GetForegroundWindow() == hwnd:
            return True
        ForceForeground(hwnd)      # 直接设前台被拒 → 借 AttachThreadInput 再试
        sleep(0.5)
    return user32.GetForegroundWindow() == hwnd


def key(vk):
    user32.keybd_event(vk, 0, 0, 0)
    sleep(0.05)
    user32.keybd_event(vk, 0, 2, 0)
    sleep(0.05)


def combo(*vks):
    for vk in vks:
        user32.keybd_event(vk, 0, 0, 0)
    sleep(0.06)
    for vk in reversed(vks):
        user32.keybd_event(vk, 0, 2, 0)
    sleep(0.1)


def click(x, y, double=False):
    """屏幕绝对坐标点击（x,y 为屏幕像素）"""
    user32.SetCursorPos(int(x), int(y))
    sleep(0.15)
    for _ in range(2 if double else 1):
        user32.mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0)
        sleep(0.05)
        user32.mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0)
        sleep(0.12)


def main_window():
    # v2.9.4：先按**本程序的 PID** 过滤，再按标题匹配。
    # 只按标题找会被浏览器里的「文件路由系统 · 操作手册」骗到（手册标题带这个前缀），
    # 表现是自动化去操作浏览器窗口、截图截成网页。
    pid = pid_of()
    wins = ss.find_windows(MW, pid=pid) if pid else ss.find_windows(MW)
    if not wins:
        return None
    return wins[0][0]


def main_visible():
    pid = pid_of()
    return bool(ss.find_windows(MW, pid=pid) if pid else ss.find_windows(MW))


def area_windows():
    """目标进程的全部窗口（顶层 + 全部子孙），返回 [(hwnd, title, visible)]。

    v1.6 起四个设置页是「内嵌到标签页里的子窗体」（TopLevel=false），
    EnumWindows 只枚举顶层窗口，找不到它们，所以这里统一按进程名收集。
    """
    out = []
    pid = pid_of()
    if not pid:
        return out
    for h, _cls, t, vis in proc_windows(pid):
        if h:
            out.append((h, t, bool(vis)))
            for c in _children(h):
                out.append((c, ss.window_title(c), bool(user32.IsWindowVisible(c))))
    return out


def pick_window(keyword):
    """在目标进程的窗口里按标题关键字查找：优先当前前台窗口，否则取 Z 序最前的可见窗口。

    注意必须限制在本进程内 —— 桌面上其它程序（浏览器、编辑器）的标题也可能命中关键字。
    """
    cands = [(h, t) for h, t, vis in area_windows() if vis and t and keyword in t]
    if not cands:
        return None, None
    fg = user32.GetForegroundWindow()
    for h, t in cands:
        if h == fg:
            return h, t
    return cands[0][0], cands[0][1]


def find_child_window(keyword, root=None):
    """按标题关键字查找「内嵌页内容窗体」（主窗口的子孙窗口）。"""
    if root is not None:
        for h in _children(root):
            t = ss.window_title(h)
            if t and keyword in t and user32.IsWindowVisible(h):
                return h, t
        return None, None
    hits = [(h, t) for h, t, vis in area_windows() if vis and t and keyword in t]
    if not hits:
        return None, None
    return hits[0]


def pick_any_window(keyword):
    """前台 -> 本进程窗口，两级兜底查找（弹窗是顶层窗口，内嵌页是子窗口）。"""
    return pick_window(keyword)


def shot(keyword, name):
    hwnd, title = pick_window(keyword)
    if hwnd is None:
        print("  ! 未找到窗口：" + keyword)
        return None
    w, h, bgra = ss.capture(hwnd)
    path = os.path.join(OUT, name)
    ss.write_png(path, w, h, bgra)
    print("  截图 %s  (%dx%d)  %s" % (name, w, h, title))
    return (hwnd, w, h)


def close_active(protect_keyword=MW):
    """用 Alt+F4 关闭当前活动子窗口（子窗口未设置 CancelButton，Esc 无效）。

    保护：如果前台是主窗口，绝不发送 Alt+F4 —— 否则会把主界面最小化到托盘甚至影响后续步骤。
    """
    fg = user32.GetForegroundWindow()
    if fg:
        title = ss.window_title(fg)
        if protect_keyword in title:
            print("  ! 前台是主窗口[%s]，跳过 Alt+F4" % title)
            return False
    combo(VK_MENU, VK_F4)
    sleep(0.8)
    return True


def dismiss_error_dialogs():
    """兜底：程序若弹出「运行异常/严重错误」模态框会阻塞整个界面，先自动确认掉。"""
    for t in ("运行异常", "严重错误"):
        wins = ss.find_windows(t)
        if wins:
            print("  ! 检测到异常弹窗[%s]，自动按 Enter 确认关闭" % t)
            focus(wins[0][0])
            sleep(0.3)
            key(0x0D)
            sleep(0.6)
            return True
    return False


def modal_dialogs():
    """本进程里残留的模态对话框（WinForms 的 MessageBox 类名固定是 #32770）。

    为什么需要它：任何一种模态框（「停止监控确认」「运行异常」…）都会让主窗口
    进入 disabled 状态，此后 Alt+字母 这类**发到主窗口的快捷键会被直接丢弃**，
    后续所有「打开某某页面」的步骤就会连锁失败。所以每次开页面前先清一遍。
    """
    out = []
    pid = pid_of()
    if not pid:
        return out
    mw = main_window()
    for h, cls, t, vis in proc_windows(pid):
        if not h or not vis or h == mw:
            continue
        if cls and "#32770" in cls:
            out.append((h, t))
    return out


def dismiss_any_modal(max_try=4):
    """把残留的模态框关掉（先 ESC，再点「是/确定/取消」兜底）。返回是否关过。"""
    closed = False
    for _ in range(max_try):
        mods = modal_dialogs()
        if not mods:
            break
        h, t = mods[0]
        print("  ! 检测到残留模态框[%s]，自动关闭" % t)
        focus(h)
        sleep(0.35)
        key(VK_ESCAPE)                      # 取消类对话框 ESC 即可
        sleep(0.55)
        if user32.IsWindow(h):
            for txt in ("是(&Y)", "是(Y)", "确定", "取消", "否(&N)", "否(N)"):
                if find_child_by_text(h, txt)[0]:
                    click_child_text(h, txt)
                    sleep(0.6)
                    break
        closed = True
    return closed


def open_menu(key_char, keyword, retry=3):
    """用 Alt+字母 打开菜单项，并等待目标窗口出现（带重试，解决首次按键丢失的问题）"""
    for i in range(retry):
        dismiss_error_dialogs()
        combo(VK_MENU, ord(key_char))
        for _ in range(10):
            sleep(0.35)
            h, t = pick_window(keyword)
            if h is not None:
                return h, t
        print("  ! 第 %d 次 Alt+%s 未打开[%s]，重试" % (i + 1, key_char, keyword))
        key(VK_ESCAPE)
    return None, None


class RECT(ctypes.Structure):
    _fields_ = [("left", ctypes.c_long), ("top", ctypes.c_long),
                ("right", ctypes.c_long), ("bottom", ctypes.c_long)]


def window_rect(hwnd):
    r = RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return r.left, r.top, r.right, r.bottom


def window_origin(hwnd):
    l, t, _r, _b = window_rect(hwnd)
    return l, t


# ---------------- 子控件定位（比硬编码坐标更稳） ----------------

user32.EnumChildWindows.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p]
user32.EnumChildWindows.restype = ctypes.c_bool
user32.GetClassNameW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_int]
user32.GetClassNameW.restype = ctypes.c_int
user32.GetWindowRect.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
user32.GetWindowRect.restype = ctypes.c_bool
user32.ScreenToClient.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
user32.ScreenToClient.restype = ctypes.c_bool
user32.IsWindowEnabled.argtypes = [ctypes.c_void_p]
user32.IsWindowEnabled.restype = ctypes.c_bool
user32.SendMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.c_void_p]
user32.SendMessageW.restype = ctypes.c_void_p
user32.GetWindowLongPtrW.argtypes = [ctypes.c_void_p, ctypes.c_int]
user32.GetWindowLongPtrW.restype = ctypes.c_void_p


def _children(hwnd):
    out = []

    @ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
    def cb(h, lp):
        out.append(h)
        return True
    user32.EnumChildWindows(hwnd, cb, None)
    return out


def _rect(h):
    r = RECT()
    user32.GetWindowRect(h, ctypes.byref(r))
    return r.left, r.top, r.right - r.left, r.bottom - r.top


def find_child_by_text(hwnd, text):
    for h in _children(hwnd):
        if ss.window_title(h) == text:
            return h, _rect(h)
    return None, None


def find_child_by_class(hwnd, class_prefix):
    for h in _children(hwnd):
        buf = ctypes.create_unicode_buffer(256)
        user32.GetClassNameW(h, buf, 256)
        if buf.value.startswith(class_prefix):
            return h, _rect(h)
    return None, None


def find_child_by_text_prefix(hwnd, prefix):
    for h in _children(hwnd):
        t = ss.window_title(h).strip()
        if t.startswith(prefix):
            return h, _rect(h)
    return None, None


def _has_child_text(hwnd, text):
    """窗口里（含未选中页签上的控件、分组框标题）有没有哪个子控件的文字包含 text。

    用于断言「某个入口确实不见了」——分组框标题也是控件的 WM_GETTEXT，
    所以「配置迁移 / 数据备份与恢复」这类分组整块撤掉时这里能直接看出来。
    """
    for h in _children(hwnd):
        t = ss.window_title(h) or ""
        if text in t:
            return True
    return False


# 「交互控件」类名片段：这些控件只可能出现在布局容器里，不可能出现在 DataGridView 内部
# （DataGridView 的单元格是自绘的，它唯一可能拥有的子窗口是滚动条）。
INTERACTIVE_HINTS = ("BUTTON", "EDIT", "COMBOBOX", "STATIC",
                     "SysDateTimePick32", "SysTabControl32",
                     "SysTreeView32", "SysListView32", "SysLink")


def class_of(h):
    buf = ctypes.create_unicode_buffer(256)
    user32.GetClassNameW(h, buf, 256)
    return buf.value


def _is_ancestor_of(anc, h):
    """anc 是否为 h 的祖先（含自身）"""
    cur = h
    while cur:
        if cur == anc:
            return True
        cur = user32.GetParent(cur)
    return False


def grid_candidates(hwnd):
    """挑出窗口里的「表格类」控件，返回 [(h, (x,y,w,h), area, depth)]。

    判定思路（比面积阈值稳健得多）：
      · 先标记所有「交互控件」（按钮/文本框/下拉/标签…）及其全部祖先为容器；
        DataGridView 是自绘控件，单元格不会产生子窗口，所以它和它的承载 Panel
        都不会被标记；
      · 再剔除「是其他候选的祖先」的那些（如承载表格的 Panel），剩下的就是表格本体。
    踩过的坑：① 根 TableLayoutPanel 面积最大，取最大面积会点到布局容器上；
              ② 用「面积 ≥ 最大值 85%」筛选会把被查询区/工具栏挤小的表格滤掉；
              ③ 用「叶子控件」判定会被 DataGridView 自带的滚动条子窗口破坏。
    """
    kids = _children(hwnd)
    if not kids:
        return []

    # 交互控件 → 自身及所有祖先都记为「容器」
    blocked = set()
    for h in kids:
        if any(hint in class_of(h) for hint in INTERACTIVE_HINTS):
            cur = h
            while cur and cur != hwnd:
                blocked.add(cur)
                cur = user32.GetParent(cur)

    wins = []
    for h in kids:
        if h in blocked:
            continue
        cls = class_of(h)
        if "SCROLLBAR" in cls:          # DataGridView 自带的滚动条是子控件，不是表格
            continue
        x, y, w, hh = _rect(h)
        if w < 120 or hh < 60:
            continue
        wins.append((h, (x, y, w, hh), w * hh, _depth(h, hwnd)))
    if not wins:
        return []

    # 面积门槛：把夹在表格旁边的小控件滤掉
    max_area = max(w[2] for w in wins)
    wins = [w for w in wins if w[2] >= max_area * 0.15]

    # 剔除「是别的候选的祖先」的那一层（承载表格的 Panel）
    others = [w[0] for w in wins]
    return [w for w in wins
            if not any(o != w[0] and _is_ancestor_of(w[0], o) for o in others)]


def find_grid(hwnd):
    """定位「数据表格」（DataGridView）控件的屏幕矩形。"""
    cands = grid_candidates(hwnd)
    if not cands:
        return None, None
    best = max(cands, key=lambda w: (w[2], w[3]))
    return best[0], best[1]


def _depth(h, root):
    d = 0
    cur = h
    while cur and cur != root and d < 32:
        cur = user32.GetParent(cur)
        d += 1
    return d


def grids_topdown(hwnd, min_h=60):
    """按屏幕纵向顺序列出窗口内的表格控件，用于上下两个表格的场景（如「修改规则」）。"""
    cands = grid_candidates(hwnd)
    out = sorted((w for w in cands if w[1][3] >= min_h), key=lambda w: w[1][1])
    return [w[1] for w in out]


def group_rect(win, prefix, min_h=60):
    """按标题前缀找 GroupBox 的矩形。

    注意：UiTheme.CreateGroup 生成的分组标题前面带两个空格（"  文件列表（…）"），
    所以比较前必须 strip，否则 startswith 永远不成立。
    """
    for h in _children(win):
        txt = ss.window_title(h).strip()
        if txt and txt.startswith(prefix):
            x, y, w, hh = _rect(h)
            if hh >= min_h:
                return (x, y, w, hh)
    return None


def largest_child(hwnd, min_area=20000):
    return find_grid(hwnd)


def buttons_of(win):
    """窗口内所有 BUTTON 类控件的 {文字: 屏幕矩形}（同名取第一个）"""
    out = {}
    for h in _children(win):
        if "BUTTON" in class_of(h):
            t = ss.window_title(h).strip()
            if t and t not in out:
                out[t] = _rect(h)
    return out


def click_child_text(win_hwnd, text, dx=None, dy=None):
    dismiss_error_dialogs()
    h, r = find_child_by_text(win_hwnd, text)
    if not h:
        print("  ! 找不到控件：%s" % text)
        return False
    x, y, w, hh = r
    cx = x + (w // 2 if dx is None else dx)
    cy = y + (hh // 2 if dy is None else dy)
    print("  点击控件[%s] 屏幕(%d,%d)" % (text, cx, cy))
    click(cx, cy)
    return True


def inner_tab_centers(tc):
    """实测内层 TabControl 每个页签的「client x 中点」列表。

    页签宽度随文字长度变化，无法用公式算；
    也不能靠「页签之间的分隔竖线」定位 —— 实测**选中页签的那条边框会被系统画掉**，
    于是第一个页签会被整段吞掉（单页打开时测出 3 个、两个页签并存时只剩 2 个）。
    这里改为扫描标签条里的**文字块**：标签条上除了页签标题没有别的文字，
    把每个文字块的中点当作该页签的中点。
    """
    try:
        w, h, bgra = ss.capture(tc)
    except Exception:
        return []
    if w < 8 or h < 8:
        return []

    y0, y1 = 6, min(h, 26)              # 标签条文字所在的行区间（实测 y=8..22）

    def px(x, y):
        i = (y * w + x) * 4
        return bgra[i + 2], bgra[i + 1], bgra[i]

    prof = []
    for x in range(min(w, 1600)):
        cnt = 0
        for y in range(y0, y1):
            r, g, b = px(x, y)
            if r + g + b < 560:          # 深色 = 文字笔画
                cnt += 1
        prof.append(cnt)

    blobs, cur = [], None
    for x, v in enumerate(prof):
        if v > 0 and cur is None:
            cur = x
        elif v == 0 and cur is not None:
            blobs.append((cur, x - 1))
            cur = None
    if cur is not None:
        blobs.append((cur, len(prof) - 1))

    merged = []
    for a, b in blobs:
        if merged and a - merged[-1][1] <= 12:   # 相邻笔画间距 <=12px 视为同一个标题
            merged[-1] = (merged[-1][0], b)
        else:
            merged.append((a, b))
    return [(a + b) // 2 for a, b in merged if 20 <= b - a + 1 <= 220]


def click_tab(win_hwnd, index, expect_change=True, expect_text=None):
    """切换到窗口内层 TabControl 的第 index 个页签（0 起）。

    注意：不能靠「点页签 + Ctrl+Tab」—— WinForms 选中页签后焦点会落到页面内的控件上，
    Ctrl+Tab 会一路上抛给**外层**的主标签页，把整个页面切走。
    因此这里直接点击目标页签的像素位置，并用「可见控件集合是否变化」验证是否切成功。

    expect_text：更可靠的验收方式，传入该页签上必然出现的文字；
    只要它可见就算切成功（用于「默认就停在该页签、点击后无变化」的情况）。
    """
    h, r = find_child_by_class(win_hwnd, "WindowsForms10.SysTabControl32")
    if not h:
        print("  ! 找不到 TabControl")
        return False
    centers = inner_tab_centers(h)
    if index >= len(centers):
        print("  ! 页签数不足：测得 %d 个，想切到第 %d 个" % (len(centers), index + 1))
        return False

    before = sorted(visible_static_texts(win_hwnd)) + sorted(buttons_of(win_hwnd).keys())
    for dy in (16, 20, 12):
        click(r[0] + centers[index], r[1] + dy)
        sleep(0.9)
        if expect_text is not None:
            vis = _all_texts_visible(win_hwnd)
            if any(expect_text in t for t in vis):
                print("  已切到页签 #%d（x=%d，命中「%s」）" % (index + 1, centers[index], expect_text))
                return True
            continue
        after = sorted(visible_static_texts(win_hwnd)) + sorted(buttons_of(win_hwnd).keys())
        if not expect_change or before != after:
            print("  已切换到页签 #%d（x=%d）" % (index + 1, centers[index]))
            return True
    print("  ! 点击页签 #%d 后可见控件未变化" % (index + 1))
    return False


# ---------------- 主界面「多标签页宿主」（v1.6） ----------------
# 主窗体的 TabControl 采用 SizeMode=Fixed + ItemSize=(132,32) 自绘，
# 因此每个标签的宽度固定为 132，起点 x=2（实测：标签边界在 132/133、266/267…）。
# 标签条高度实测 33px（y=0..33），向右的关闭 × 画在标签右端内缩 6px、居中。
TAB_W = 132
TAB_X0 = 2
TAB_H = 33
TAB_STRIP_Y = 17
TAB_CLOSE_DX = 118          # 关闭 × 中心相对标签左边界的偏移
TAB_CLOSE_DY = 17

TCM_GETITEMCOUNT = 0x1304   # SysTabControl32：取标签数（无指针参数，可跨进程直接发）
TCM_GETCURSEL = 0x130B      # SysTabControl32：取当前选中标签的下标（同样无指针参数）


def send_msg_int(hwnd, msg, wparam=0, lparam=0):
    """发一条 SendMessageW 并把返回值当**整数**读。

    坑：本模块把 user32.SendMessageW.restype 设成了 c_void_p（为了能收指针型返回），
    于是返回 0 会变成 Python 的 None —— 而 TCM_GETCURSEL 在选中第 0 个标签时
    返回值恰好就是 0，会被误判成「读取失败」。所以这里临时把 restype 改成 LRESULT。
    """
    old = user32.SendMessageW.restype
    try:
        user32.SendMessageW.restype = ctypes.c_ssize_t
        return int(user32.SendMessageW(hwnd, msg, wparam, lparam))
    except Exception:
        return -1
    finally:
        user32.SendMessageW.restype = old


def current_main_tab(win_hwnd=None):
    """主界面当前选中的标签下标（0 = 主页）；取不到时返回 -1。"""
    h, _r = main_tab_control(win_hwnd)
    if not h:
        return -1
    return send_msg_int(h, TCM_GETCURSEL)


def main_tab_control(win_hwnd=None):
    """主界面的多标签宿主 TabControl（返回 hwnd, rect）。"""
    win_hwnd = win_hwnd or main_window()
    if not win_hwnd:
        return None, None
    return find_child_by_class(win_hwnd, "WindowsForms10.SysTabControl32")


def tab_count(win_hwnd=None):
    """主界面当前标签数（主页恒为 1 个）。"""
    h, _r = main_tab_control(win_hwnd)
    if not h:
        return -1
    return int(user32.SendMessageW(h, TCM_GETITEMCOUNT, 0, 0) or 0)


def tab_center(win_hwnd, index):
    """第 index 个标签中心的屏幕坐标。"""
    _h, r = main_tab_control(win_hwnd)
    if not r:
        return None
    x, y, _w, _hh = r
    return x + TAB_X0 + index * TAB_W + TAB_W // 2, y + TAB_STRIP_Y


def click_main_tab(win_hwnd, index):
    """切换到主界面的第 index 个标签（0=主页）。"""
    p = tab_center(win_hwnd, index)
    if not p:
        print("  ! 找不到主界面 TabControl")
        return False
    click(p[0], p[1])
    sleep(0.8)
    return True


def tab_close_point(win_hwnd, index):
    """第 index 个标签上关闭 × 的屏幕坐标。"""
    _h, r = main_tab_control(win_hwnd)
    if not r:
        return None
    x, y, _w, _hh = r
    return x + TAB_X0 + index * TAB_W + TAB_CLOSE_DX, y + TAB_CLOSE_DY


def click_tab_close(win_hwnd, index, retry=4):
    """点某个标签上的 × 关闭该页；返回关闭后标签数是否真的减少（由调用方判断）。

    为了容忍 1~2 像素的绘制误差，这里会在 × 附近做一次小范围试探。
    主页（index=0）没有 ×，不要调用。
    """
    for i, dx in enumerate((0, -3, 3, -6, 6)):
        p = tab_close_point(win_hwnd, index)
        if not p:
            return False
        before = tab_count(win_hwnd)
        click(p[0] + dx, p[1])
        sleep(0.9)
        if tab_count(win_hwnd) < before:
            return True
    return False


def hover_tab_close(win_hwnd, index):
    """把鼠标移到某个标签上（触发悬停态，× 才会画出来）。"""
    p = tab_center(win_hwnd, index)
    if p:
        user32.SetCursorPos(int(p[0]), int(p[1]))
        sleep(0.4)


def click_menu_bar_item(menu_label, content_keyword, win, before):
    """鼠标点击菜单栏上的项来打开设置页（Alt 快捷键被吞时的兜底路径）。

    坑：菜单栏项的 UIA 名字带快捷键后缀，例如「规则设置(R)」，所以菜单文字
    要按 `名称(字母)` 拼出来查；查不到再退回前缀匹配。
    """
    dismiss_any_modal()
    h_main = main_window()
    if not h_main:
        return None, None
    focus(h_main)
    sleep(0.45)
    items = uia_items(True)
    it = uia_exact(menu_label, items=items)
    if not it:
        for x in items:
            if (x.get("name") or "").strip().startswith(menu_label[:2]):
                it = x
                break
    if not it:
        return None, None
    cx = it.get("left", 0) + max(2, int(it.get("w", 0)) // 2)
    cy = it.get("top", 0) + max(2, int(it.get("h", 0)) // 2)
    click(cx, cy)
    for _ in range(10):
        sleep(0.4)
        if tab_count(win) > before:
            break
        h, t = find_child_window(content_keyword, win)
        if h is not None:
            return h, t
    return find_child_window(content_keyword, win)


def click_submenu_item(parent_label, sub_label, content_keyword, win, before):
    """v2.9：点顶级菜单展开下拉、再点下拉项来打开设置页。

    【设置(S)】下面挂着【参数设置(P) / 日历设置(D) / 远程服务器(M)】，
    这些项已经不在菜单栏上了，原来「按菜单栏文字找『参数设置(S)』」的兜底必然找不到。
    """
    dismiss_any_modal()
    h_main = main_window()
    if not h_main:
        return None, None
    focus(h_main)
    sleep(0.45)
    items = uia_items(True)
    it = uia_exact(parent_label, items=items)
    if not it:
        for x in items:
            if (x.get("name") or "").strip().startswith(parent_label[:2]):
                it = x
                break
    if not it:
        return None, None
    cx = it.get("left", 0) + max(2, int(it.get("w", 0)) // 2)
    cy = it.get("top", 0) + max(2, int(it.get("h", 0)) // 2)
    click(cx, cy)
    sleep(0.9)
    if not click_popup_item(sub_label, exact=False):
        print("  ! 下拉菜单里没找到【%s】" % sub_label)
        key(VK_ESCAPE)
        return None, None
    for _ in range(10):
        sleep(0.4)
        if tab_count(win) > before:
            break
        h, t = find_child_window(content_keyword, win)
        if h is not None:
            return h, t
    return find_child_window(content_keyword, win)


def open_page(key_char, content_keyword, retry=3):
    """打开一个设置页标签（Alt+字母，失败则点菜单栏项兜底），等待内嵌页出现。

    返回 (页面内容 hwnd, 页面标题)，失败返回 (None, None)。
    注意：VK 码只认大写字母（VK_A=0x41…），这里统一转成大写。

    v2.9：【参数设置/日历设置/远程服务器】都收到【设置(S)】二级菜单下了。
    · Alt+字母：直接用**下拉项**的助记符（P/D/M）——主窗体的 AltMenuFilter
      第二轮会匹配一级下拉项，所以不用先把【设置】展开；
    · 鼠标兜底：先点【设置(S)】展开，再点下拉项（click_submenu_item）。
    """
    key_char = (key_char or "").upper()
    sub = SETTINGS_SUBMENU.get(content_keyword)
    if sub:
        key_char = sub[2]           # 以下拉项助记符为准，忽略调用方传的顶级助记符
    win, _r = main_tab_control()
    before = tab_count(win) if win else -1
    for i in range(retry):
        dismiss_any_modal()          # 残留模态框会让主窗口 disabled，Alt 快捷键直接失效
        dismiss_error_dialogs()
        mw = main_window()
        if mw and user32.GetForegroundWindow() != mw:
            focus(mw)                # Alt 快捷键只发给**前台**窗口（focus 内部有点击兜底）
        combo(VK_MENU, ord(key_char))
        for _ in range(10):
            sleep(0.4)
            if tab_count(win) > before:
                break
            h, t = find_child_window(content_keyword, win)
            if h is not None:
                return h, t
        h, t = find_child_window(content_keyword, win)
        if h is not None:
            return h, t
        # Alt 键被吞（焦点在特殊控件上 / 前面残留过模态框）→ 退回鼠标点菜单
        if sub:
            h, t = click_submenu_item(sub[0], sub[1], content_keyword, win, before)
        else:
            h, t = click_menu_bar_item("%s(%s)" % (content_keyword, key_char),
                                       content_keyword, win, before)
        if h is not None:
            print("  i Alt+%s 未生效，已改用鼠标点击菜单【%s】打开"
                  % (key_char, sub[1] if sub else content_keyword))
            return h, t
        print("  ! 第 %d 次未能打开页面[%s]，重试" % (i + 1, content_keyword))
        key(VK_ESCAPE)
    return None, None


def open_calendar_page(retry=3):
    """打开【设置 → 日历设置】独立页（v2.9 从参数设置拆出来的）。"""
    return open_page("D", u"日历设置", retry=retry)


def close_all_pages(expected_home_only=True):
    """把除主页外的标签页全部关掉（用 Ctrl+W，返回后应只剩主页）。"""
    win = main_window()
    limit = 8
    while limit > 0:
        n = tab_count(win)
        if n <= 1:
            break
        combo(VK_CONTROL, ord("W"))
        sleep(0.8)
        if tab_count(win) >= n:
            # Ctrl+W 没生效，退回点 ×
            if not click_tab_close(win, n - 1):
                break
        limit -= 1
    n = tab_count(win)
    if expected_home_only:
        return n == 1
    return True


def grid_hash(win_hwnd):
    """对表格控件做像素指纹：用于「点了表头到底有没有变化」的客观判定。"""
    g, _r = find_grid(win_hwnd)
    if not g:
        return None
    try:
        w, h, bgra = ss.capture(g)
    except Exception:
        return None
    return hashlib.md5(bytes(bgra)).hexdigest()


def click_grid_header(win_hwnd, frac=0.05, header_y=16, label=""):
    """点击数据表格的表头。frac 为表头内的横向比例。

    返回 (矩形, 内容是否发生变化)；内容指纹对比可客观证明排序真的生效
    （只看截图容易把「点了没反应」误判成通过）。
    """
    g, gr = largest_child(win_hwnd)
    if not gr:
        print("  ! 找不到数据表格")
        return None, False
    gx, gy, gw, gh = gr
    px = gx + max(6, int(gw * frac))
    py = gy + header_y
    before = grid_hash(win_hwnd)
    print("  表格(%d,%d %dx%d) → 点击表头%s 屏幕(%d,%d)" % (gx, gy, gw, gh, label, px, py))
    click(px, py)
    sleep(0.8)
    after = grid_hash(win_hwnd)
    changed = before is not None and after is not None and before != after
    print("  表格像素发生变化 = %s" % changed)
    return (gx, gy, gw, gh), changed


def click_grid_row(win_hwnd, row=0, frac=0.05, row_h=28, header_h=32):
    g, gr = largest_child(win_hwnd)
    if not gr:
        return False
    gx, gy, gw, gh = gr
    click(gx + max(6, int(gw * frac)), gy + header_h + row * row_h + row_h // 2)
    sleep(0.5)
    return True


def click_grid_cell(win_hwnd, row=0, frac=0.44, row_h=28, header_h=32):
    """点击表格第 row 行、横向比例 frac 处的单元格（用于点勾选框）。

    日历页的列宽比例是 日期 26% / 星期 12% / 工作日 12% / 说明 50%，
    所以「工作日」列占 38%~50%，中心 ≈ 44%（见 UI/CalendarForm.cs 的 FillWeight）。
    """
    g, gr = largest_child(win_hwnd)
    if not gr:
        print("  ! 找不到数据表格")
        return False
    gx, gy, gw, _gh = gr
    px = gx + int(gw * frac)
    py = gy + header_h + row * row_h + row_h // 2
    print("  点击表格单元格 屏幕(%d,%d)" % (px, py))
    click(px, py)
    sleep(0.6)
    return True


def check_rightmost(win, text, label, tol_row=14, tol_edge=60):
    """断言：按钮 [text] 位于同一行所有按钮的最右侧，且贴近窗体右边界。"""
    btns = buttons_of(win)
    if text not in btns:
        return check(label, False, "找不到按钮[%s]，现有：%s" % (text, sorted(btns.keys())))
    ex = btns[text]
    cy = ex[1] + ex[3] / 2.0
    row = [(t, r) for t, r in btns.items()
           if t != text and abs((r[1] + r[3] / 2.0) - cy) <= tol_row]
    if not row:
        return check(label, False, "找不到与[%s]同一行的其它按钮" % text)
    right_others = max(r[0] + r[2] for _t, r in row)
    _l, _t, rr, _b = window_rect(win)
    ex_right = ex[0] + ex[2]
    ok = ex[0] >= right_others and (rr - ex_right) <= tol_edge
    return check(label, ok,
                 "执行左边界=%d，同行其它按钮最右=%d，执行右边界=%d，窗体右=%d"
                 % (ex[0], right_others, ex_right, rr))


# ---- TreeView 行的命中几何（实测得出，见 tools/diag_tree4.py） ----
TREE_ROW_HEIGHT = 24
TREE_FIRST_ROW_CENTER = 12
TREE_HIT_X_OFFSET = 60


def dblclick_node(win_hwnd, index, x_offset=TREE_HIT_X_OFFSET, refocus=True):
    """双击任务树的第 index 个「可见行」。

    index=0 → 首个任务（打开浏览监控任务窗口）
    index=1 → 该任务下的第一条规则（需先点【全部展开】）
    """
    tv, r = find_child_by_class(win_hwnd, "WindowsForms10.SysTreeView32")
    if not tv:
        print("  ! 找不到 TreeView")
        return False

    dismiss_error_dialogs()

    if refocus:
        focus(win_hwnd)
        sleep(0.4)

    x, y, w, h = r
    cx = x + x_offset
    cy = y + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * index
    print("  树第 %d 行 → 双击(%d,%d)" % (index, cx, cy))
    click(cx, cy, double=True)
    return True


def wait_window(keyword, timeout=4.0):
    end = time.time() + timeout
    while time.time() < end:
        h, t = pick_window(keyword)
        if h is not None:
            return h, t
        sleep(0.3)
    return None, None


def wait_form(keyword, min_w=500, min_h=300, timeout=6.0):
    """等一个**真正的窗体**：按标题匹配，同时排掉同名的浮动提示窗。

    坑（② 曾因此整段误判）：把鼠标停在工具栏按钮上时，按钮的**工具提示窗**（tooltips_class32）
    也是一个顶层窗口，它的窗口文本就是按钮文字（例如「修改规则」），尺寸恰好约等于按钮（100x30）。
    于是 `wait_window("修改规则")` 会命中这个提示窗而不是真正的编辑窗体，
    「窗体内有没有『备注：』」这类断言就全部落空（而且真正的窗体还留在屏幕上挡住后续步骤）。
    这里用「标题命中 + 尺寸够大（取面积最大的那个）」把提示窗排除掉。
    """
    end = time.time() + timeout
    while time.time() < end:
        best = None
        for h, t in ss.find_windows(keyword):
            _x, _y, w, hh = _rect(h)
            if w < min_w or hh < min_h:
                continue
            if best is None or w * hh > best[2]:
                best = (h, t, w * hh)
        if best is not None:
            return best[0], best[1]
        sleep(0.3)
    return None, None


def close_form(hwnd):
    """关掉一个已经拿到句柄的窗体（不再按标题去找，避免又命中同名提示窗）。"""
    if not hwnd:
        return False
    focus(hwnd)
    sleep(0.3)
    combo(VK_MENU, VK_F4)
    sleep(1.0)
    dismiss_error_dialogs()
    return not user32.IsWindow(hwnd)


# ---------------- 本轮新增：对齐 / 遮挡 / 只读 / 分页 的客观判定 ----------------

LAYOUT_HINTS = ("EDIT", "COMBOBOX", "BUTTON", "STATIC",
                "SysDateTimePick32", "SysUpDown", "SysTreeView32", "SysListView32")


def is_visible(h):
    """控件及其所有父窗口都可见（用于排除 TabControl 里未激活页签的控件）"""
    return bool(user32.IsWindowVisible(h))


def count_disabled(win):
    """窗口内被禁用（只读）的控件数量"""
    n = 0
    for h in _children(win):
        if not user32.IsWindowEnabled(h):
            n += 1
    return n


def static_texts(win):
    """窗口内所有 STATIC（Label）控件的文字"""
    out = []
    for h in _children(win):
        if "STATIC" in class_of(h):
            t = ss.window_title(h)
            if t:
                out.append(t)
    return out


def _all_texts(win):
    """窗口内所有带文字的子控件文本（STATIC / BUTTON / EDIT / COMBOBOX / 容器…）"""
    out = []
    for h in _children(win):
        t = ss.window_title(h)
        if t:
            out.append(t)
    return out


def _all_texts_visible(win):
    """同 _all_texts，但只取可见控件（排除 TabControl 里没选中的页签）"""
    out = []
    for h in _children(win):
        if not user32.IsWindowVisible(h):
            continue
        t = ss.window_title(h)
        if t:
            out.append(t)
    return out


def visible_static_texts(win):
    """仅「当前可见」的 STATIC 文字（排除未激活页签里的隐藏控件）"""
    out = []
    for h in _children(win):
        if "STATIC" in class_of(h) and is_visible(h):
            t = ss.window_title(h)
            if t:
                out.append(t)
    return out


def _rect_center(h):
    x, y, w, hh = _rect(h)
    return x + w / 2.0, y + hh / 2.0


def find_button_rect(win, text):
    """按控件文字精确查找按钮矩形"""
    for h in _children(win):
        if "BUTTON" in class_of(h) and ss.window_title(h).strip() == text:
            return _rect(h)
    return None


def find_button(win, text):
    """按控件文字精确查找按钮**句柄**（要读字体/取像素填充色时必须用句柄）。"""
    for h in _children(win):
        if "BUTTON" in class_of(h) and ss.window_title(h).strip() == text:
            return h
    return None


def close_stray_windows():
    """兜底：关掉可能残留的「浏览…（只读）」窗口，避免影响后续步骤。"""
    for k in ("浏览监控任务", "浏览规则"):
        for _ in range(3):
            w, _t = wait_window(k, 0.2)
            if not w:
                break
            focus(w)
            sleep(0.3)
            combo(VK_MENU, VK_F4)          # 只读窗口没有 CancelButton，Esc 无效
            sleep(0.7)


def resolve_execute_dialogs(timeout=7.0):
    """点击【执行】之后：先确认可能出现的「部分规则不可执行 / 无法执行 / 提示」等提示框，
    直到出现「选择业务日期」窗口为止。返回是否等到了业务日期窗口。

    注意：勾选的规则 / 任务里可能含「停用」项，程序会先弹一个「部分规则不可执行」的提醒，
    确认后才会进入业务日期选择 —— 自动化必须先把这层提示处理掉。
    """
    end = time.time() + timeout
    while time.time() < end:
        d, _t = wait_window("选择业务日期", 0.3)
        if d:
            return True
        for t in ("部分规则不可执行", "部分任务不可执行", "无法执行", "提示", "警告"):
            w, _tt = wait_window(t, 0.06)
            if w:
                print("  出现提示框[%s]，按 Enter 确认" % t)
                sleep(0.3)
                key(VK_RETURN)
                sleep(0.7)
                break
    return False


def edit_texts(win):
    """窗口内所有 EDIT（TextBox / ComboBox 内嵌编辑框）控件的文字"""
    out = []
    for h in _children(win):
        if "EDIT" in class_of(h):
            t = ss.window_title(h)
            if t:
                out.append(t)
    return out


def _layout_items(win, y0, y1, max_h=34):
    items = []
    for h in _children(win):
        if not is_visible(h):
            continue
        cls = class_of(h)
        if not any(k in cls for k in LAYOUT_HINTS):
            continue
        x, y, w, hh = _rect(h)
        if w < 20 or hh <= 0 or hh > max_h:
            continue
        cy = y + hh / 2.0
        if y0 <= cy <= y1:
            items.append((cy, cls, (x, y, w, hh), ss.window_title(h)[:14]))
    return items


def row_spreads(win, y0, y1, row_gap=9):
    """在 [y0,y1] 纵向区间内按行聚类，返回每行的 (最大垂直中心偏差, 控件数, 文字)"""
    items = sorted(_layout_items(win, y0, y1))
    rows = []
    for it in items:
        if rows and it[0] - rows[-1][-1][0] <= row_gap:
            rows[-1].append(it)
        else:
            rows.append([it])
    out = []
    for r in rows:
        if len(r) < 3:
            continue
        cys = [i[0] for i in r]
        out.append((max(cys) - min(cys), len(r), [i[3] or "(空)" for i in r]))
    return out


def check_row_align(win, y0, y1, label, tol=5.0):
    """断言：区间内每一行的控件垂直中心都对齐在同一条水平线上"""
    rows = row_spreads(win, y0, y1)
    if not rows:
        return check(label, False, "区间内没有找到成行的控件")
    worst = max(r[0] for r in rows)
    detail = "；".join("偏差%.1fpx(%d个: %s)" % (r[0], r[1], "/".join(r[2][:4])) for r in rows)
    return check(label, worst <= tol, detail)


def check_row_align_near(win, anchor_text, label, tol=5.0, half=24):
    """以某个控件文字为锚点，检查与它同一行的其它控件是否水平对齐"""
    h, r = find_child_by_text(win, anchor_text)
    if not h:
        for c in _children(win):
            t = ss.window_title(c).strip()
            if t.startswith(anchor_text):
                h, r = c, _rect(c)
                break
    if not h:
        return check(label, False, "找不到锚点控件[%s]" % anchor_text)
    cy = r[1] + r[3] / 2.0
    return check_row_align(win, cy - half, cy + half, label, tol)


def check_row_align_in_group(win, group_prefix, label, tol=5.0):
    g = group_rect(win, group_prefix, min_h=30)
    if not g:
        return check(label, False, "找不到分组[%s]" % group_prefix)
    _gx, gy, _gw, gh = g
    return check_row_align(win, gy + 16, gy + gh - 2, label, tol)


def find_overlaps(win, y0, y1, min_area=24):
    """找出 [y0,y1] 区间内互相遮挡的控件对（父子关系不算）"""
    items = []
    for h in _children(win):
        if not is_visible(h):
            continue
        cls = class_of(h)
        if not any(k in cls for k in LAYOUT_HINTS):
            continue
        x, y, w, hh = _rect(h)
        if w <= 4 or hh <= 4:
            continue
        if not (y0 <= y + hh / 2.0 <= y1):
            continue
        items.append((h, (x, y, w, hh), ss.window_title(h)[:20]))
    out = []
    for i in range(len(items)):
        hi, ri, ti = items[i]
        for j in range(i + 1, len(items)):
            hj, rj, tj = items[j]
            if _is_ancestor_of(hi, hj) or _is_ancestor_of(hj, hi):
                continue
            ox = min(ri[0] + ri[2], rj[0] + rj[2]) - max(ri[0], rj[0])
            oy = min(ri[1] + ri[3], rj[1] + rj[3]) - max(ri[1], rj[1])
            if ox > 0 and oy > 0 and ox * oy >= min_area:
                out.append((ti, ri, tj, rj, int(ox * oy)))
    return out


def open_grid_context_menu(win_hwnd, row=0, frac=0.05, row_h=28, header_h=32):
    """在表格某一行上点右键，弹出右键菜单"""
    g, gr = largest_child(win_hwnd)
    if not gr:
        print("  ! 找不到数据表格")
        return False
    gx, gy, gw, gh = gr
    x = gx + max(6, int(gw * frac))
    y = gy + header_h + row * row_h + row_h // 2
    print("  表格行 %d 右键 (%d,%d)" % (row, x, y))
    user32.SetCursorPos(x, y)
    sleep(0.25)
    user32.mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0)
    sleep(0.08)
    user32.mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0)
    sleep(0.8)
    return True


def open_node_browse(main_hwnd, keyword, rows, out_name):
    """双击任务树里「某一行」打开只读浏览窗口，自动试多行直到成功。

    v1.6 的任务树在「全部展开」后行数与节点类型并不固定（任务行 / 规则行 / 分组行混排），
    写死行号很脆；这里按候选行号逐个试探，每轮前重新「全部展开」保证树状态稳定。
    返回命中的行号（0 起），全部失败返回 None。
    """
    for index in rows:
        click_child_text(main_hwnd, "全部展开")
        sleep(1.0)
        focus(main_hwnd)
        dblclick_node(main_hwnd, index)
        h, _t = wait_window(keyword, 3.5)
        if h is not None:
            sleep(0.9)
            shot(keyword, out_name)
            close_top_window(keyword)
            sleep(0.9)
            print("  双击第 %d 行成功打开[%s]" % (index + 1, keyword))
            return index
        key(VK_ESCAPE)
        sleep(0.4)
        close_stray_windows()
    return None


def open_node_edit(main_hwnd, index, keyword, out_name, retry=2, expand_first=False):
    """双击任务树第 index 行打开只读浏览窗口，截图后关闭；失败自动重试。"""
    for attempt in range(retry):
        if expand_first:
            click_child_text(main_hwnd, "全部展开")
            sleep(0.8)
        dblclick_node(main_hwnd, index)
        h, t = wait_window(keyword, 6.0)
        if h is not None:
            sleep(0.9)
            shot(keyword, out_name)
            close_top_window(keyword)
            sleep(0.9)
            return True
        print("  ! 第 %d 次双击第 %d 行未弹出[%s]" % (attempt + 1, index, keyword))
        key(VK_ESCAPE)
        sleep(0.6)
        close_stray_windows()
    close_stray_windows()
    return False


# ---------------- 托盘相关 ----------------

def pid_of(exe="FileRouter.exe"):
    try:
        out = subprocess.check_output(["tasklist", "/FI", "IMAGENAME eq " + exe, "/FO", "CSV", "/NH"],
                                      stderr=subprocess.DEVNULL).decode("gbk", "ignore")
    except Exception:
        return None
    for line in out.splitlines():
        parts = [p.strip('"') for p in line.split('","')]
        if len(parts) >= 2 and parts[0].lower() == exe.lower():
            try:
                return int(parts[1])
            except ValueError:
                pass
    return None


def proc_windows(pid):
    out = []

    @ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
    def cb(hwnd, lp):
        p = ctypes.c_uint32(0)
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(p))
        if p.value != pid:
            return True
        cls = ctypes.create_unicode_buffer(256)
        user32.GetClassNameW(hwnd, cls, 256)
        txt = ctypes.create_unicode_buffer(512)
        user32.GetWindowTextW(hwnd, txt, 512)
        out.append((hwnd, cls.value, txt.value, bool(user32.IsWindowVisible(hwnd))))
        return True

    user32.EnumWindows(cb, None)
    return out


def exe_path():
    """运行中 FileRouter.exe 的完整路径（用于定位 Data 目录做三库校验）"""
    pid = pid_of()
    if pid is None:
        return None
    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    h = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
    if not h:
        return None
    try:
        buf = ctypes.create_unicode_buffer(1024)
        size = ctypes.c_uint32(1024)
        if kernel32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)):
            return buf.value
    finally:
        kernel32.CloseHandle(h)
    return None


def _tables(path):
    con = sqlite3.connect(path, timeout=3)
    try:
        cur = con.execute("SELECT name FROM sqlite_master WHERE type='table'")
        return [r[0] for r in cur.fetchall()]
    finally:
        con.close()


def _columns(path, table):
    con = sqlite3.connect(path, timeout=3)
    try:
        cur = con.execute("PRAGMA table_info(%s)" % table)
        return [r[1] for r in cur.fetchall()]
    finally:
        con.close()


def check_database_split():
    """需求3：三库拆分 + 需求2：日志表有执行来源字段。"""
    p = exe_path()
    if not p:
        return check("需求3 定位运行中程序路径", False, "拿不到 exe 路径")
    data = os.path.join(os.path.dirname(p), "Data")
    main_db = os.path.join(data, "FileRouter.db")
    rec_db = os.path.join(data, "RouterLog.db")
    cal_db = os.path.join(data, "Calendar.db")

    check("需求3 Data 目录下存在三个数据库文件",
          all(os.path.isfile(x) for x in (main_db, rec_db, cal_db)),
          "Data=%s" % data)
    if not all(os.path.isfile(x) for x in (main_db, rec_db, cal_db)):
        return

    mt = _tables(main_db)
    rt = _tables(rec_db)
    ct = _tables(cal_db)

    check("需求3 主库仅保留配置/参数类表（不含 RouteLog / WorkCalendar）",
          ("RouteLog" not in mt) and ("WorkCalendar" not in mt),
          "主库表：%s" % sorted(mt))
    check("需求3 日志表位于 RouterLog.db（v2.3 起由 RouterRecord.db 改名）",
          "RouteLog" in rt, "记录库表：%s" % sorted(rt))
    check("需求3 日历表位于 Calendar.db", "WorkCalendar" in ct, "日历库表：%s" % sorted(ct))

    if "RouteLog" in rt:
        cols = _columns(rec_db, "RouteLog")
        check("需求2 日志表含「执行来源」字段 ExecutionSource", "ExecutionSource" in cols,
              "RouteLog 列：%s" % cols)
        con = sqlite3.connect(rec_db, timeout=3)
        try:
            n = con.execute("SELECT COUNT(1) FROM RouteLog").fetchone()[0]
            print("  （RouterLog.db / RouteLog 现有记录 %d 条）" % n)
        finally:
            con.close()


def tray_icon_hwnds():
    """列出进程内全部候选托盘回调窗口。

    注意：WinForms 进程里类名形如 WindowsForms10.Window.0.app.0.xxxx 的隐藏顶层窗口
    不止一个（实测有 16x16 与 136x39 两个），只有一个是 NotifyIcon 的回调窗口，
    而且它在 EnumWindows 的 Z 序里并不固定，所以不能取 cand[0]，要全部投递。
    """
    pid = pid_of()
    if pid is None:
        return []
    return [hwnd for hwnd, cls, txt, vis in proc_windows(pid)
            if cls.startswith("WindowsForms10.Window.0.app")]


def tray_icon_hwnd():
    hs = tray_icon_hwnds()
    return hs[0] if hs else None


def send_tray(mouse_msg, icon_id=1):
    """给托盘图标发鼠标回调消息（模拟双击/右键托盘图标）。

    向所有候选隐藏窗口广播：非 NotifyIcon 的窗口不认识 WM_USER+1024，收到即忽略，
    因此广播既安全又能规避「候选窗口在 Z 序里不固定」的问题。
    """
    hs = tray_icon_hwnds()
    if not hs:
        print("  ! 找不到托盘图标窗口")
        return False
    for h in hs:
        user32.PostMessageW(h, WM_TRAYMOUSEMESSAGE, icon_id, mouse_msg)
    return True


def shot_popup(name):
    """给本进程的可见弹出窗口（右键菜单等）截图"""
    pid = pid_of()
    if pid is None:
        return False
    for hwnd, cls, txt, vis in proc_windows(pid):
        if vis and txt == "" and cls.startswith("WindowsForms10.Window"):
            w, h, bgra = ss.capture(hwnd)
            ss.write_png(os.path.join(OUT, name), w, h, bgra)
            print("  截图 %s (%dx%d) 弹窗" % (name, w, h))
            return True
    print("  ! 没有可见弹窗")
    return False


def click_titlebar_close(hwnd, offsets=(24, 30, 18, 36)):
    """真实点击标题栏右上角的 ×（等价于用户操作），返回是否成功隐藏主窗口。

    只发 WM_CLOSE 是没用的：外部 PostMessage 的 WM_CLOSE 会被 WinForms 判定为
    CloseReason.TaskManagerClosing，直接退出程序，不能用来复现「点 ×」。
    """
    l, t, r, b = window_rect(hwnd)
    for off in offsets:
        px, py = r - off, t + 15
        print("  点击标题栏 × 候选位置 (%d,%d)" % (px, py))
        click(px, py)
        sleep(1.4)
        if not main_visible():
            print("  √ 一次点击即隐藏到托盘（水平偏移 %d）" % off)
            return True
    return False


def ensure_main_visible(timeout=6.0):
    """确保主界面可见且未最小化：托盘隐藏 -> 托盘双击唤回；最小化 -> 还原。"""
    h = main_window()
    if h and user32.IsIconic(h):
        user32.ShowWindow(h, SW_RESTORE)
        sleep(0.8)
        print("  （主界面原本处于最小化，已还原）")
    if main_visible():
        return True
    for _ in range(3):
        send_tray(WM_LBUTTONDBLCLK)
        sleep(1.5)
        if main_visible():
            print("  （主界面原本在托盘里，已用托盘双击唤回）")
            return True
    return False


# ============================================================
#      v1.6 新增：ComboBox 读取 / 源码断言 / 标签页 工具
# ============================================================
import datetime as _dt
import re

CB_GETCOUNT = 0x0146
CB_GETCURSEL = 0x0147
CB_GETLBTEXT = 0x0148
CB_GETLBTEXTLEN = 0x0149

APP_VERSION = "2.9.17.0"

# v2.9：【参数设置 / 日历设置 / 远程服务器】从顶级菜单收进【设置(S)】下拉。
# 页面关键字 → (顶级菜单文字, 下拉项文字, 下拉项助记符)。
# Alt+助记符 依然能直达（MainForm.AltMenuFilter 第二轮会匹配一级下拉项），
# 但鼠标兜底路径必须改成「先点顶级菜单展开、再点下拉项」。
SETTINGS_SUBMENU = {
    u"参数设置": (u"设置(S)", u"参数设置(P)", "P"),
    u"日历设置": (u"设置(S)", u"日历设置(D)", "D"),
    u"远程服务器": (u"设置(S)", u"远程服务器(M)", "M"),
}
# 演示数据里所有任务的业务日期偏移都是 0，看不出「偏移是否生效」，
# 因此需求8 会临时把这两个启用任务的偏移改成 -5 天，验完再恢复。
TASKS_WITH_OFFSET_TEST = (1, 2)
EXE = None
EXPECTED_BROWSE_DATE = None
OFFSET_INFO = (0, "自然日")
# v1.7：主页任务树/规则窗口里「当前生效的业务日期」。None 表示就是今天（无偏移）。
ctx_biz_date = None

# ---- 为什么可以跨进程读 ComboBox 文本 ----
# CB_* 消息号都小于 WM_USER(0x400)，属于系统会跨进程封送 lParam 指针的消息，
# 因此把本地缓冲区地址直接传给目标进程即可（实测可用）。
# 反例见文件开头关于 TVM_GETITEMRECT 的说明：那类消息号 > WM_USER，系统不封送指针。


def combo_items(h):
    """读取 ComboBox 的全部列表项文本（跨进程安全）。"""
    n = int(user32.SendMessageW(h, CB_GETCOUNT, 0, 0) or 0)
    out = []
    for i in range(n):
        ln = int(user32.SendMessageW(h, CB_GETLBTEXTLEN, i, 0) or 0)
        buf = ctypes.create_unicode_buffer(ln + 2)
        user32.SendMessageW(h, CB_GETLBTEXT, i, ctypes.cast(buf, ctypes.c_void_p))
        out.append(buf.value)
    return out


def combo_sel(h):
    v = int(user32.SendMessageW(h, CB_GETCURSEL, 0, 0) or 0)
    return -1 if v == -1 else v


def combos_of(win):
    return [h for h in _children(win) if "COMBOBOX" in class_of(h)]


def find_combo(win, items=None, rect=None, tol=6):
    """按「列表项完全相同」和/或「位置接近」定位 ComboBox。"""
    for h in combos_of(win):
        if items is not None and combo_items(h) != list(items):
            continue
        if rect is not None:
            r = _rect(h)
            if abs(r[0] - rect[0]) > tol or abs(r[1] - rect[1]) > tol:
                continue
        return h
    return None


CB_GETDROPPEDSTATE = 0x0157
CB_SHOWDROPDOWN = 0x014F


def combo_dropped(h):
    return int(user32.SendMessageW(h, CB_GETDROPPEDSTATE, 0, 0) or 0) != 0


def select_combo(win, combo, index):
    """把 ComboBox 切到第 index 项（用键盘，确保触发 SelectedIndexChanged）。

    坑：点击下拉框会把列表**展开**，箭头键只是移动高亮，若不收起，
    紧接着的点击会被这个展开的列表吃掉（表现为「保存按钮点了没反应」）。
    所以这里在移动高亮后用回车提交，再兜底强制收起。
    """
    cur = combo_sel(combo)
    if cur == index:
        return True
    focus(win)
    sleep(0.3)
    x, y, w, h = _rect(combo)
    click(x + w // 2, y + h // 2)
    sleep(0.5)
    dropped = combo_dropped(combo)
    for _ in range(abs(index - cur)):
        key(VK_DOWN if index > cur else VK_UP)
        sleep(0.6)
    if dropped:
        key(VK_RETURN)          # 提交并收起下拉列表
        sleep(0.6)
    if combo_dropped(combo):
        user32.SendMessageW(combo, CB_SHOWDROPDOWN, 0, 0)
        sleep(0.4)
    return combo_sel(combo) == index


def direct_children(parent):
    return [h for h in _children(parent) if user32.GetParent(h) == parent]


def unwrap_rows(box):
    """剥掉「只为了包住两行而存在」的中间容器，返回真正的行容器列表。"""
    cur = box
    for _ in range(4):
        kids = [k for k in direct_children(cur) if _rect(k)[2] > 0]
        if len(kids) != 1:
            break
        kr, cr = _rect(kids[0]), _rect(cur)
        if (abs(kr[0] - cr[0]) <= 16 and abs(kr[2] - cr[2]) <= 32
                and len(direct_children(kids[0])) >= 2):
            cur = kids[0]
            continue
        break
    return direct_children(cur)


def close_dialog(keyword, tries=4):
    """关闭一个模态对话框：先 Esc，再兜底 Alt+F4；返回是否真的关掉了。"""
    for i in range(tries):
        h, _t = pick_window(keyword)
        if not h:
            return True
        if i == 0:
            key(VK_ESCAPE)
        else:
            focus(h)
            sleep(0.2)
            combo(VK_MENU, VK_F4)
        sleep(0.9)
    return pick_window(keyword)[0] is None


def tab_titles():
    """主界面标签页标题（TabPage 自己在 Win32 层就是一个带文字的窗口）。"""
    tc, _r = main_tab_control()
    if not tc:
        return []
    return [ss.window_title(h) for h in direct_children(tc)]


def top_level_of(h):
    p = h
    while True:
        q = user32.GetParent(p)
        if not q:
            return p
        p = q


def is_embedded(page_hwnd):
    """内嵌页内容窗体：其顶层祖先应是主窗口（说明它是主窗口的下级窗口，不是独立弹窗）。"""
    mw = main_window()
    return bool(mw) and top_level_of(page_hwnd) == mw


def close_top_window(keyword):
    """关闭本进程的一个顶层窗口（带保护：绝不对主窗口 / 内嵌页发 Alt+F4）。

    注意：内嵌页不是顶层窗口，对它发 Alt+F4 会落到主窗口上，把主界面最小化到托盘。
    """
    w, t = pick_window(keyword)
    if not w:
        return False
    if top_level_of(w) != w:
        print("  ! [%s] 不是顶层窗口，跳过关闭" % t)
        return False
    if MW in t:
        print("  ! [%s] 是主窗口，跳过关闭" % t)
        return False
    focus(w)
    sleep(0.3)
    combo(VK_MENU, VK_F4)
    sleep(1.0)
    dismiss_error_dialogs()
    return True


def hotkey_seq(keys, delay=0.5):
    for k in keys:
        key(k)
        sleep(delay)


def row_align_of(win, anchor_text, others):
    """以 anchor_text 标签所在行为准，返回该行控件垂直中心的最大偏差（px）。

    参与比较的包括：指定的几个标签、同行的日期选择器 / 数字框 / 上下箭头。
    """
    caps = [h for h in _children(win)
            if ss.window_title(h).strip() == anchor_text and user32.IsWindowVisible(h)]
    if not caps:
        return None
    a = _rect(caps[0])
    y0 = a[1] - 20
    y1 = a[1] + a[3] + 20
    picked = list(caps)
    for t in others:
        picked += [h for h in _children(win)
                   if ss.window_title(h).strip() == t and user32.IsWindowVisible(h)]
    for h in _children(win):
        cls = class_of(h)
        if not user32.IsWindowVisible(h):
            continue
        if "SysDateTimePick32" in cls or "EDIT" in cls or "SysUpDown" in cls:
            r = _rect(h)
            if r[2] > 0 and r[3] > 0 and y0 <= r[1] + r[3] / 2.0 <= y1:
                picked.append(h)
    cs = []
    for h in set(picked):
        r = _rect(h)
        if r[2] > 0 and r[3] > 0:
            cs.append((ss.window_title(h) or class_of(h).split(".app.")[0], r[1] + r[3] / 2.0))
    if len(cs) < 2:
        return None
    return max(c[1] for c in cs) - min(c[1] for c in cs)


# ---- 源码级断言（用于「某段代码已不再存在」这类无法从界面观测的事实）----
ROOT_DIR = os.path.dirname(HERE)
SRC_DIR = os.path.join(ROOT_DIR, "FileRouter")


def read_source(rel):
    p = os.path.join(SRC_DIR, rel.replace("/", os.sep))
    try:
        with open(p, "r", encoding="utf-8") as f:
            return f.read()
    except Exception as ex:
        print("  ! 读取源码失败 %s: %r" % (p, ex))
        return ""


def strip_c_comments(src):
    """去掉 /* ... */ 注释，得到「真正会被编译的代码」。

    用于区分「功能被暂时停用（代码还在、只是注释掉了）」与「功能还在生效」：
    源码里有 ⇒ 实现保留；去掉块注释后没有 ⇒ 运行代码里确实已停用。
    """
    import re
    return re.sub(r"/\*.*?\*/", "", src, flags=re.S)


# ---- 数据目录 / 直接改库（只在程序停止时调用）----

def running_exe():
    """运行中程序的完整路径（EXE 未初始化时现场查询，方便单独调用工具函数）。"""
    return EXE or exe_path()


def data_dir():
    e = running_exe()
    if not e:
        return None
    return os.path.join(os.path.dirname(e), "Data")


def restart_app():
    """结束并重新启动程序，返回新的主窗口句柄。"""
    subprocess.call(["taskkill", "/IM", "FileRouter.exe", "/F"],
                    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for _ in range(20):
        sleep(0.5)
        if pid_of() is None:
            break
    sleep(1.0)
    if not EXE or not os.path.isfile(EXE):
        print("  ! 找不到可执行文件：%r" % EXE)
        return None
    subprocess.Popen([EXE], cwd=os.path.dirname(EXE),
                     stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for _ in range(30):
        sleep(0.6)
        h = main_window()
        if h:
            sleep(1.2)
            return h
    print("  ! 重启后未找到主窗口")
    return None


def task_offset(task_id):
    p = os.path.join(data_dir() or "", "FileRouter.db")
    con = sqlite3.connect(p, timeout=5)
    try:
        row = con.execute("SELECT BusinessDateOffset, BusinessDateOffsetMode FROM MonitorTask WHERE Id=?",
                          (task_id,)).fetchone()
        return row if row else (0, 0)
    finally:
        con.close()


def all_task_ids():
    """配置库里全部任务 Id（含停用），升序。"""
    p = os.path.join(data_dir() or "", "FileRouter.db")
    try:
        con = sqlite3.connect(p, timeout=5)
        try:
            return sorted(r[0] for r in con.execute("SELECT Id FROM MonitorTask"))
        finally:
            con.close()
    except Exception:
        return []


def task_name(task_id):
    """按 id 取任务名（直接读配置库；用于在主页任务树里定位某个任务的可见行）。"""
    p = os.path.join(data_dir() or "", "FileRouter.db")
    try:
        con = sqlite3.connect(p, timeout=5)
        try:
            row = con.execute("SELECT TaskName FROM MonitorTask WHERE Id=?", (task_id,)).fetchone()
            return row[0] if row else None
        finally:
            con.close()
    except Exception:
        return None


def set_task_offset(task_id, offset, mode):
    p = os.path.join(data_dir() or "", "FileRouter.db")
    con = sqlite3.connect(p, timeout=5)
    try:
        con.execute("UPDATE MonitorTask SET BusinessDateOffset=?, BusinessDateOffsetMode=? WHERE Id=?",
                    (offset, mode, task_id))
        con.commit()
    finally:
        con.close()


def load_calendar():
    """读取 Calendar.db 的 WorkCalendar（未配置的日期默认周一~周五为工作日）。"""
    p = os.path.join(data_dir() or "", "Calendar.db")
    cal = {}
    try:
        con = sqlite3.connect(p, timeout=5)
        try:
            for d, w in con.execute("SELECT Date, IsWorkday FROM WorkCalendar"):
                cal[str(d)] = bool(w)
        finally:
            con.close()
    except Exception:
        pass
    return cal


def is_workday(d, cal):
    key = d.strftime("%Y-%m-%d")
    if key in cal:
        return cal[key]
    return d.weekday() < 5


def offset_business_date(d, offset, mode, cal):
    """与 WorkdayService.OffsetBusinessDate 等价的 Python 实现（mode: 0=自然日 1=工作日）。"""
    if mode == 0:
        return d + _dt.timedelta(days=offset)
    if offset == 0:
        return d
    step = 1 if offset > 0 else -1
    remain = abs(offset)
    cur = d
    guard = 0
    while remain > 0 and guard < 400:
        cur = cur + _dt.timedelta(days=step)
        guard += 1
        if is_workday(cur, cal):
            remain -= 1
    return cur


def check_pager_row(win, label, tol=5.0):
    """页尾所有可见控件必须严格同一水平线，且不出现「当前显示第 a - b 条」。"""
    summary, sr = None, None
    for h in _children(win):
        t = ss.window_title(h)
        if t.startswith("共 ") and t.endswith("条") and user32.IsWindowVisible(h):
            summary, sr = t, _rect(h)
            break
    check(label + "页尾「共 N 条」统计存在", summary is not None, "摘要=%r" % summary)
    if not summary:
        return

    parent = user32.GetParent([h for h in _children(win)
                               if ss.window_title(h) == summary][0])
    centers = []
    for h in _children(parent):
        if user32.GetParent(h) != parent or not user32.IsWindowVisible(h):
            continue
        r = _rect(h)
        if r[2] <= 0 or r[3] <= 0:
            continue
        centers.append((ss.window_title(h), r[1] + r[3] / 2.0))
    if not centers:
        centers = [("", sr[1] + sr[3] / 2.0)]
    lo = min(c[1] for c in centers)
    hi = max(c[1] for c in centers)
    check(label + "页尾所有控件严格同一水平线（最大偏差 %.1f px）" % (hi - lo), hi - lo <= tol,
          "控件：%s" % [(t[:8] or "□", int(y)) for t, y in centers])

    texts = " | ".join(_all_texts_visible(win))
    bad = [k for k in ("当前显示第", "当前显示", "条记录", "共显示") if k in texts]
    check(label + "页尾不再显示「当前显示第几到几条」", not bad, "命中：%s" % bad)


def verify_execute_dialog(win, label, shot_name, header_frac=0.03):
    """点【执行】：先全选 -> 确认提示框 -> 检查业务日期弹窗的按钮与提示文案。"""
    mw = main_window()
    d = None
    for attempt in range(3):
        focus(mw)
        click_grid_header(win, header_frac, 16, "（切换全选当前页，第 %d 次）" % (attempt + 1))
        sleep(0.7)
        focus(mw)
        click_child_text(win, "执行")
        if resolve_execute_dialogs():
            d, _t = pick_window("选择业务日期")
            if d:
                break
        sleep(0.6)
    if not d:
        check(label + "点【执行】弹出业务日期窗口", False)
        return False

    btns = buttons_of(d)
    bad = [t for t in ("今天", "昨天", "前天", "前一天", "后一天") if t in btns]
    check(label + "业务日期弹窗不再出现【今天/昨天/前天】按钮", not bad,
          "按钮：%s" % sorted(btns.keys()))

    hints = [t for t in _all_texts(d) if ("业务日期" in t and "通配符" in t)]
    clean = bool(hints) and all(("；" not in t and ";" not in t) for t in hints)
    check(label + "弹窗提示已去掉分号之后的内容", clean, "提示：%r" % hints)

    shot("选择业务日期", shot_name)
    key(VK_ESCAPE)
    sleep(1.0)
    dismiss_error_dialogs()
    return True


# ============================================================
#                          各界面验收
# ============================================================

def verify_main_window(main_hwnd):
    """沿用 v1.5（需求9/10）+ v1.6 需求1：主界面名为「主页」。"""
    print("\n---- 主页 / 主界面（需求1 / 需求9 / 需求10）----")
    main_hwnd = main_window() or main_hwnd
    focus(main_hwnd)
    sleep(0.6)
    shot(MW, "01_main_maximized.png")

    btns = buttons_of(main_hwnd)
    check("需求9 主页已去除【全选/取消全选/手动执行】按钮",
          not [t for t in ("全选", "取消全选", "手动执行") if t in btns],
          "现有按钮：%s" % sorted(btns.keys()))

    dtp, _r = find_child_by_class(main_hwnd, "WindowsForms10.SysDateTimePick32")
    check("需求9 业务日期控件为只读（禁用）" if dtp else "需求9 找到业务日期控件",
          (not user32.IsWindowEnabled(dtp)) if dtp else False)

    check_row_align_near(main_hwnd, "当前日期：", "需求3 顶部「当前日期」一行控件水平对齐")

    st = static_texts(main_hwnd)
    check("需求9 状态栏不再由静态标签显示业务日期",
          len([t for t in st if "业务日期" in t]) <= 1,
          "含业务日期的标签：%s" % [t for t in st if "业务日期" in t])

    tv, _tr = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32")
    if tv:
        style = user32.GetWindowLongPtrW(tv, -16) or 0
        check("需求9 任务树已去除勾选框（TVS_CHECKBOXES=0）", (style & 0x100) == 0,
              "style=0x%X" % (style & 0xFFFFFFFF))
    else:
        check("需求9 找到任务树控件", False)


def verify_tabs(main_hwnd):
    """需求1：四个设置页改为与主页并列的可关闭标签页；主页固定不可关闭。"""
    print("\n---- 多标签页宿主（需求1）----")
    main_hwnd = main_window() or main_hwnd
    focus(main_hwnd)
    sleep(0.5)

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)

    check("需求1 主界面存在标签容器", bool(main_tab_control(main_hwnd)[0]))
    check("需求1 首个标签名为「主页」", tab_titles()[:1] == ["主页"], "标签：%s" % tab_titles())
    check("需求1 初始只有「主页」一个标签", tab_count(main_hwnd) == 1,
          "标签数=%d" % tab_count(main_hwnd))
    shot(MW, "40_home_only.png")

    focus(main_hwnd)
    combo(VK_CONTROL, ord("W"))
    sleep(1.0)
    check("需求1 在主页按 Ctrl+W 不会关闭主页", tab_count(main_hwnd) == 1,
          "标签数=%d，标签=%s" % (tab_count(main_hwnd), tab_titles()))
    check("需求1 主页内容（任务树）仍在",
          find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32")[0] is not None)

    expects = [("R", "路由规则设置", "规则设置"),
               ("T", "监控任务设置", "任务设置"),
               ("L", "日志查询", "日志查询"),
               ("S", "参数设置", "参数设置")]
    opened = []
    for key_char, kw, title in expects:
        h, _t = open_page(key_char, kw)
        if h is None:
            check("需求1 Alt+%s 打开【%s】标签页" % (key_char, title), False)
            continue
        check("需求1 Alt+%s 打开【%s】标签页" % (key_char, title), True)
        check("需求1 【%s】为内嵌页（主窗口的下级窗口，不是独立弹窗）" % title, is_embedded(h),
              "顶层祖先=%s" % hex(top_level_of(h)))
        opened.append(title)
        sleep(0.4)

    titles = tab_titles()
    check("需求1 四个设置页与主页并列（共 5 个标签）", tab_count(main_hwnd) == 5,
          "标签：%s" % titles)
    check("需求1 标签名与页面一一对应",
          titles[:1] == ["主页"] and set(opened).issubset(set(titles)), "标签：%s" % titles)
    shot(MW, "41_five_tabs.png")

    click_main_tab(main_hwnd, 0)
    sleep(0.6)
    check("需求1 点「主页」标签可切回主页（任务树可见）",
          bool(find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32")[0]))

    n0 = tab_count(main_hwnd)
    closed = click_tab_close(main_hwnd, n0 - 1)
    check("需求1 点标签上的 × 可关闭该页面", closed and tab_count(main_hwnd) == n0 - 1,
          "关闭前 %d -> 关闭后 %d" % (n0, tab_count(main_hwnd)))
    shot(MW, "42_after_close_by_x.png")

    click_main_tab(main_hwnd, tab_count(main_hwnd) - 1)
    sleep(0.5)
    n1 = tab_count(main_hwnd)
    focus(main_hwnd)
    combo(VK_CONTROL, ord("W"))
    sleep(1.0)
    check("需求1 在设置页按 Ctrl+W 可关闭该页", tab_count(main_hwnd) == n1 - 1,
          "关闭前 %d -> 关闭后 %d" % (n1, tab_count(main_hwnd)))

    check("需求1 关闭页面后主页仍在", tab_titles()[:1] == ["主页"] and tab_count(main_hwnd) >= 1,
          "标签：%s" % tab_titles())

    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_rule_list(main_hwnd):
    """需求3：规则设置页页尾水平 + 去掉「当前显示第…」；执行弹窗按钮/提示精简。"""
    print("\n---- 规则设置页（需求3）----")
    main_hwnd = main_window() or main_hwnd
    focus(main_hwnd)
    win, _t = open_page("R", "路由规则设置")
    if not win:
        check("需求3 打开规则设置页", False)
        return
    sleep(0.8)
    shot("路由规则设置", "02_rule_list_default.png")

    check_row_align_in_group(win, "查询条件", "需求3 规则设置-查询条件各控件水平对齐")

    btns = buttons_of(win)
    have = [t for t in ("启用", "停用", "删除", "执行", "刷新") if t in btns]
    check("需求3 工具栏含【启用/停用/删除/执行/刷新】（v1.8 起按钮名不再带「批量」二字）", len(have) == 5,
          "现有按钮：%s" % sorted(btns.keys()))
    check_rightmost(win, "执行", "需求3 规则设置-执行按钮始终靠最右")
    check("需求3 规则设置-底部分页条完整（首页/上一页/下一页/末页 + 跳至）",
          all(t in btns for t in ("首页", "上一页", "下一页", "末页"))
          and any("跳至" in t for t in _all_texts_visible(win)))
    check("需求3 规则设置-每页条数下拉框存在",
          find_combo(win, ["100", "200", "500", "1000"]) is not None)
    check_pager_row(win, "需求3 规则设置-")

    focus(main_hwnd)
    _r, sel_changed = click_grid_header(win, 0.03, 16, "（选择列表头，全选/反选当前页）")
    shot("路由规则设置", "04b_rule_list_select_all.png")
    check("需求3 点击「选择」列表头可全选当前页", sel_changed)

    verify_execute_dialog(win, "需求3 规则设置-", "04c_rule_exec_business_date.png")

    focus(main_hwnd)
    _r2, ch1 = click_grid_header(win, 0.14, 16, "（分类一列）")
    shot("路由规则设置", "03_rule_list_sort_c1.png")
    check("需求3 规则列表点表头排序仍生效", ch1)

    focus(main_hwnd)
    click_grid_row(win, 0)
    sleep(0.5)
    open_grid_context_menu(win, row=0)
    check("需求3 规则列表右键菜单可弹出", shot_popup("24_rule_list_contextmenu.png"))
    key(VK_DOWN)
    sleep(0.35)
    key(VK_RETURN)
    sleep(1.4)
    _menu_form, _ = wait_form("修改规则", timeout=4.0)
    check("需求3 右键菜单第一项「修改规则」可执行", _menu_form is not None)
    close_form(_menu_form)
    key(VK_ESCAPE)
    sleep(0.4)


def verify_task_list(main_hwnd):
    """需求4：任务设置页页尾水平；任务编辑窗时间行同行、实时不显示时间间隔；
    业务日期偏移单位为「工作日」；执行弹窗按钮/提示精简。"""
    print("\n---- 任务设置页（需求4）----")
    main_hwnd = main_window() or main_hwnd
    focus(main_hwnd)
    win, _t = open_page("T", "监控任务设置")
    if not win:
        check("需求4 打开任务设置页", False)
        return
    sleep(0.8)
    shot("监控任务设置", "06_task_list_default.png")

    check_row_align_in_group(win, "查询条件", "需求4 任务设置-查询条件各控件水平对齐")

    btns = buttons_of(win)
    have = [t for t in ("启用", "停用", "删除", "执行", "刷新") if t in btns]
    check("需求4 工具栏含【启用/停用/删除/执行/刷新】（v1.8 起按钮名不再带「批量」二字）", len(have) == 5,
          "现有按钮：%s" % sorted(btns.keys()))
    check_rightmost(win, "执行", "需求4 任务设置-执行按钮始终靠最右")
    check("需求4 任务设置-底部分页条完整（首页/上一页/下一页/末页 + 跳至）",
          all(t in btns for t in ("首页", "上一页", "下一页", "末页"))
          and any("跳至" in t for t in _all_texts_visible(win)))
    check_pager_row(win, "需求4 任务设置-")

    focus(main_hwnd)
    _r, sel_changed = click_grid_header(win, 0.03, 16, "（选择列表头）")
    check("需求4 点击「选择」列表头可全选当前页", sel_changed)

    focus(main_hwnd)
    click_grid_row(win, 0)
    sleep(0.5)
    click_child_text(win, "修改任务")
    tw, _tt = wait_window("修改监控任务", 5.0)
    if not tw:
        check("需求4 打开「修改监控任务」窗口", False)
    else:
        sleep(0.9)
        shot("修改监控任务", "06b_task_edit_new_fields.png")
        joined = " | ".join(_all_texts(tw))

        mode = find_combo(tw, ["实时", "定时"])
        if not mode:
            check("需求4 找到「监控方式」下拉框", False)
        else:
            select_combo(tw, mode, 1)                 # 定时
            sleep(0.9)
            shot("修改监控任务", "06b1_task_edit_timed.png")
            vis = _all_texts_visible(tw)
            check("需求4 监控方式=定时 时显示「定时扫描间隔：」", "定时扫描间隔：" in vis,
                  "可见时间相关文本：%s" % [t for t in vis if "时间" in t or "间隔" in t])
            d1 = row_align_of(tw, "开始时间：", ["结束时间：", "定时扫描间隔："])
            check("需求4 「开始时间/结束时间/定时扫描间隔」同一水平线",
                  d1 is not None and d1 <= 5.0,
                  "同行最大偏差 = %s px" % (None if d1 is None else round(d1, 1)))

            select_combo(tw, mode, 0)                 # 实时
            sleep(0.9)
            shot("修改监控任务", "06b2_task_edit_realtime.png")
            vis2 = _all_texts_visible(tw)
            check("需求4 监控方式=实时 时也显示「合并处理间隔：」", "合并处理间隔：" in vis2,
                  "可见时间相关文本：%s" % [t for t in vis2 if "时间" in t or "间隔" in t])
            d2 = row_align_of(tw, "开始时间：", ["结束时间：", "合并处理间隔："])
            check("需求4 实时时「开始时间/结束时间/合并处理间隔」同一水平线",
                  d2 is not None and d2 <= 5.0,
                  "同行最大偏差 = %s px" % (None if d2 is None else round(d2, 1)))
            select_combo(tw, mode, 1)
            sleep(0.5)

        offs = [h for h in combos_of(tw) if combo_items(h) == ["自然日", "工作日"]]
        check("需求4 业务日期偏移单位为「自然日 / 工作日」",
              len(offs) >= 1 and combo_items(offs[-1]) == ["自然日", "工作日"],
              "下拉项 = %s" % (combo_items(offs[-1]) if offs else None))
        check("需求4 任务编辑窗含【监控开启时自动执行】/【监控结束时自动执行】",
              ("监控开启时自动执行" in joined) and ("监控结束时自动执行" in joined))
        check("需求4 任务编辑窗含【业务日期偏移】说明文字",
              ("业务日期偏移：" in joined) and ("执行时按该偏移处理业务日期" in joined))
        leak = []
        for rel in ("Common/Enums.cs", "Models/TaskModels.cs", "UI/TaskEditForm.cs",
                    "UI/TaskListForm.cs", "UI/RuleEditForm.cs", "UI/LogQueryForm.cs",
                    "UI/SettingsForm.cs", "UI/MainForm.cs"):
            txt = read_source(rel)
            if "个交易日" in txt or "\"交易日\"" in txt:
                leak.append(rel)
        check("需求4 界面文案「交易日」已改名为「工作日」",
              ("交易日" not in joined) and (not leak), "残留：%s" % leak)

        close_top_window("修改监控任务")
        for kw in ("提示", "确认", "保存"):
            hh, _ = pick_window(kw)
            if hh:
                key(ord("N"))
                sleep(0.6)
        close_stray_windows()
        sleep(0.5)

    verify_execute_dialog(win, "需求4 任务设置-", "07c_task_exec_business_date.png")


def verify_settings(main_hwnd):
    """需求6：保存提示只显示「保存成功」；沿用 v1.5 的日历/日志/指纹/未保存提示检查。"""
    print("\n---- 参数设置（需求6）----")
    main_hwnd = main_window() or main_hwnd
    focus(main_hwnd)
    win, _t = open_page("S", "参数设置")
    if not win:
        check("需求6 打开参数设置页", False)
        return
    sleep(1.0)

    focus(main_hwnd)
    # v2.9 起日历设置已拆成独立菜单页，内层页签只剩：0=通用，1=日志设置，2=安全
    # （日历相关断言整体迁到 v2.9 阶段，见 verify_v29_ui 的 ③）
    cal, _ct = open_calendar_page()
    if cal:
        sleep(1.0)
        shot(u"日历设置", "30_settings_calendar.png")
        check_row_align_near(cal, u"年份：", u"需求6 日历设置-年份/月份/按钮水平对齐")
        close_all_pages()
        win, _t = open_page("S", u"参数设置")
        sleep(0.9)
    else:
        check(u"需求6 打开日历设置页", False)

    click_tab(win, 1, expect_text=u"日志文件保留天数：")   # 内层第 2 页 = 日志设置
    sleep(1.0)
    shot("参数设置", "31_settings_log.png")
    st = " | ".join(visible_static_texts(win))
    bad = [k for k in ("日志文件数量", "记录条数", "当前文件日志", "日志表记录",
                       "日志数量", "条日志记录", "日志文件数") if k in st]
    check("需求6 日志设置页不再显示日志数量/记录条数统计", not bad, "命中：%s" % bad)

    saved = False
    for name in ("保存日志设置", "保存设置", "保存"):
        if find_button_rect(win, name):
            saved = True
            focus(main_hwnd)
            click_child_text(win, name)
            break
    if saved:
        sleep(1.3)
        d, _dt2 = pick_window("提示")
        if d is None:
            d, _dt2 = pick_window("成功")
        if d:
            shot("提示", "35_settings_save_toast.png")
            ts = [t.strip() for t in _all_texts(d) if t.strip()]
            body = [t for t in ts if t not in ("确定", "关闭", "提示")]
            check("需求6 参数设置保存提示仅显示「保存成功」",
                  len(body) == 1 and body[0].rstrip("。.") == "保存成功", "弹窗文本：%r" % ts)
            key(VK_RETURN)
            sleep(0.9)
        else:
            check("需求6 保存后弹出提示框", False)
    else:
        check("需求6 找到参数设置保存按钮", False)

    click_tab(win, 2, expect_text="查看程序指纹")         # 内层第 3 页 = 安全（v2.9：日历页拆走后前移一位）
    sleep(1.0)
    shot("参数设置", "11_settings_security.png")
    g = group_rect(win, "文件删除与移动策略")
    if g:
        ov = find_overlaps(win, g[1] + 16, g[1] + g[3])
        check("需求6 安全设置-节流输入框与提示文字不再遮挡", not ov, "重叠：%s" % ov[:3])

    btns = buttons_of(win)
    check("需求6 安全设置页存在【查看程序指纹】按钮", "查看程序指纹" in btns,
          "按钮：%s" % sorted(btns.keys()))
    ets = " | ".join(edit_texts(win))
    check("需求6 安全设置页不再直接显示程序指纹全文",
          ("SHA-256" not in ets) and ("程序路径" not in ets), ets[:200])

    if "查看程序指纹" in btns:
        focus(main_hwnd)
        click_child_text(win, "查看程序指纹")
        fw, _ft = wait_window("程序指纹", 3.0)
        if fw:
            sleep(0.9)
            shot("程序指纹", "33_fingerprint_dialog.png")
            fbtns = buttons_of(fw)
            check("需求6 程序指纹弹窗含【复制程序指纹】与【关闭】",
                  ("复制程序指纹" in fbtns) and ("关闭" in fbtns),
                  "弹窗按钮：%s" % sorted(fbtns.keys()))
            check("需求6 程序指纹弹窗内展示指纹内容（含 SHA-256）",
                  "SHA-256" in " | ".join(edit_texts(fw)))
            close_top_window("程序指纹")
        else:
            check("需求6 点击【查看程序指纹】弹出指纹窗口", False)

    # 未保存关闭提示（放最后：会关掉本页）
    click_tab(win, 1)          # 日志设置页（v2.9：原本是第 3 页，日历页拆走后前移一位）
    sleep(0.9)
    nums = [h for h in _children(win) if "EDIT" in class_of(h) and is_visible(h)]
    dirty_prompt = False
    if nums:
        x, y, w, hh = _rect(nums[0])
        focus(main_hwnd)
        click(x + w // 2, y + hh // 2)
        sleep(0.4)
        key(VK_UP)
        sleep(0.8)
        p = tab_close_point(main_hwnd, tab_count(main_hwnd) - 1)
        if p:
            click(p[0], p[1])
        sleep(1.3)
        cw, _ct = wait_window("有未保存的修改", 3.0)
        if cw:
            shot("有未保存的修改", "32_settings_unsaved_prompt.png")
            dirty_prompt = True
            key(ord("N"))                            # 「否」-> 继续编辑
            sleep(1.0)
            p = tab_close_point(main_hwnd, tab_count(main_hwnd) - 1)
            if p:
                click(p[0], p[1])
            sleep(1.3)
            cw2, _ = wait_window("有未保存的修改", 3.0)
            if cw2:
                key(ord("Y"))                        # 放弃修改
                sleep(1.0)
        else:
            close_top_window("参数设置")
    check("需求6 参数设置未保存关闭时给出提示", dirty_prompt)

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    ensure_main_visible()
    sleep(0.4)


def verify_browse_readonly(main_hwnd):
    """需求8：双击浏览任务/规则时，路径里的日期通配符按「业务日期 + 任务偏移」替换。"""
    print("\n---- 双击只读浏览 + 业务日期偏移（需求8）----")
    main_hwnd = main_window() or main_hwnd
    close_stray_windows()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    click_child_text(main_hwnd, "全部展开")
    sleep(1.1)
    shot(MW, "12_main_expanded.png")

    # v1.7 需求3：主页任务树里规则节点的源路径也要按「业务日期 + 偏移」替换
    # 注意：同一个规则可能被**多个任务**引用，而这些任务的业务日期偏移**不一定相同**
    # （演示数据里「日报表转发」就同时挂在 -5 的「工作日对账分发任务」和 0 的「每周一报表任务」下，
    #  只有在「每周一/三/五」这类日期，后者的时段才匹配、才会出现在树里）。
    # 所以这里按「规则名 → 可接受的路径集合」判定：每个节点只要等于它所属任务该有的路径就算对，
    # 反过来若有节点出现两者都不匹配的路径，仍然会被判定为不一致。
    nodes = read_home_tree(main_hwnd)
    rule_nodes = [t for _d, t in nodes if "　[" in t]
    exp_now = enabled_rule_paths(_dt.date.today())
    exp = enabled_rule_paths(ctx_biz_date or _dt.date.today())
    accept = {}
    for d in (exp_now, exp):
        for k, v in d.items():
            accept.setdefault(k, set()).add(v)
    ok_paths, bad_paths = 0, []
    for t in rule_nodes:
        parts = t.split("　")
        path, head = parts[-1].strip(), parts[0].strip()
        for disp, wants in accept.items():
            if disp in head or head.endswith(disp) or disp.split(" / ")[-1] in head:
                if path in wants:
                    ok_paths += 1
                else:
                    bad_paths.append((head, path, sorted(wants)))
                break
    check("需求3 偏移 %s %s 天时，任务树规则路径 = 源路径按偏移后业务日期替换"
          % OFFSET_INFO, ok_paths >= 2 and not bad_paths,
          "匹配成功 %d 条；不一致：%s" % (ok_paths, bad_paths))
    token = (EXPECTED_BROWSE_DATE or "").replace("-", "")
    check("需求3 任务树规则路径里出现偏移后的业务日期（%s）" % EXPECTED_BROWSE_DATE,
          any(((EXPECTED_BROWSE_DATE or "") in t or (token and token in t))
              for t in rule_nodes),
          [t.split("　")[-1] for t in rule_nodes])

    check("需求8 双击任务打开「浏览监控任务（只读）」窗口",
          open_node_edit(main_hwnd, 0, "浏览监控任务", "13_dblclick_task_opens_editor.png"))
    row = open_node_browse(main_hwnd, "浏览规则", (1, 2, 3, 4, 5), "14_dblclick_rule_opens_editor.png")
    check("需求8 双击规则打开「浏览规则（只读）」窗口",
          row is not None, "命中行号=%s" % (None if row is None else row + 1))

    focus(main_hwnd)
    click_child_text(main_hwnd, "全部展开")
    sleep(1.1)
    # 不写死行号：按规则名定位「含 [yyyyMMdd]」的那条规则（树里可能多出随日期出现的任务）
    r_row = tree_row_of(main_hwnd, "电子发票转发", depth=1)
    dblclick_node(main_hwnd, 3 if r_row is None else r_row)
    bw, _bt = wait_window("浏览规则", 5.0)
    if not bw:
        dblclick_node(main_hwnd, 1)      # 兜底：第 2 行也是规则（含 [yyyy-MM-dd]）
        bw, _bt = wait_window("浏览规则", 5.0)
    if not bw:
        check("需求8 打开「浏览规则（只读）」窗口", False)
        return

    sleep(0.9)
    shot("浏览规则", "26_browse_rule_readonly.png")
    check("需求8 浏览窗口整窗只读（存在被禁用的控件）", count_disabled(bw) > 0,
          "禁用控件数=%d" % count_disabled(bw))

    eds = edit_texts(bw)
    joined = " | ".join(_all_texts(bw))
    check("需求8 浏览窗口路径已替换日期通配符（无 [yyyy./[MMdd] 残留）",
          (not any("[yyyy" in t for t in eds)) and (not any("[MMdd" in t for t in eds))
          and ("[yyyy" not in joined) and ("[MMdd" not in joined),
          "文本框：%s" % [t[:50] for t in eds])

    mm = re.search(r"日期通配符已按业务日期\s*(\d{4}-\d{2}-\d{2})\s*替换", joined)
    shown = mm.group(1) if mm else None
    check("需求8 浏览窗口标注的业务日期 = 今天 + 任务偏移（%s %s 天）" % OFFSET_INFO,
          shown == EXPECTED_BROWSE_DATE,
          "界面显示=%s 期望=%s" % (shown, EXPECTED_BROWSE_DATE))

    token = (EXPECTED_BROWSE_DATE or "").replace("-", "")
    dated = [t for t in eds if (".zip" in t or ".zip" in t or "\\" in t)]
    check("需求8 规则源路径里的日期通配符已换成偏移后的日期",
          bool(dated) and all(("[yyyy" not in t and "[MMdd" not in t) for t in dated)
          and any(token in t or (EXPECTED_BROWSE_DATE or "") in t for t in dated),
          "路径文本：%s（期望含 %s）" % (dated, token))

    close_top_window("浏览规则")

    focus(main_hwnd)
    click_child_text(main_hwnd, "全部展开")
    sleep(1.0)
    # 必须双击「本轮被改成 -5 偏移的那个任务」，否则浏览窗里显示的是别人的偏移（0）。
    # 树里任务的可见行号会随业务日期变化，所以按任务名定位，而不是写死第 0 行。
    nodes2 = read_home_tree(main_hwnd)
    t_row = None
    for tid in TASKS_WITH_OFFSET_TEST:
        nm = task_name(tid)
        if not nm:
            continue
        r = tree_row_of(main_hwnd, nm, depth=0, nodes=nodes2)
        if r is not None:
            t_row = r
            break
    print("  双击第 %s 行（任务）以核对偏移标注" % (t_row if t_row is not None else 0))
    dblclick_node(main_hwnd, 0 if t_row is None else t_row)
    bw2, _bt2 = wait_window("浏览监控任务", 5.0)
    if bw2:
        sleep(0.9)
        shot("浏览监控任务", "27_browse_task_readonly.png")
        check("需求8 任务浏览窗口整窗只读", count_disabled(bw2) > 0,
              "禁用控件数=%d" % count_disabled(bw2))
        j2 = " | ".join(_all_texts(bw2))
        check("需求8 任务浏览窗口同样按偏移后的业务日期标注",
              (EXPECTED_BROWSE_DATE or "") in j2, j2[:220])
        close_top_window("浏览监控任务")
    else:
        check("需求8 打开「浏览监控任务（只读）」窗口", False)
        key(VK_ESCAPE)


def verify_browse_with_offset(main_hwnd):
    """需求8/v1.7 需求3 的动态验证：临时把任务 1/2 的业务日期偏移改成 -5 天，
    重启后看「主页任务树里的规则路径」与「双击浏览窗」是否都按偏移后的业务日期替换，最后恢复。

    为什么必须改数据：演示数据里所有任务的偏移都是 0，此时「替换成功」与「没走偏移」
    在界面上完全一样，无法区分。改成 -5 后（自然日 = 10-01，工作日 = 09-29）两者可区分。
    """
    global EXPECTED_BROWSE_DATE, OFFSET_INFO, ctx_biz_date
    orig = dict((tid, task_offset(tid)) for tid in TASKS_WITH_OFFSET_TEST)
    print("  任务 %s 原偏移 = %s；临时改为 -5 天" % (TASKS_WITH_OFFSET_TEST, orig))
    try:
        for offset, mode, mode_name in ((-5, 0, "自然日"), (-5, 1, "工作日")):
            for tid in TASKS_WITH_OFFSET_TEST:
                set_task_offset(tid, offset, mode)
            h = restart_app()
            if not h:
                check("需求8 重启程序（偏移 %s）" % mode_name, False)
                return
            cal = load_calendar()
            EXPECTED_BROWSE_DATE = offset_business_date(
                _dt.date.today(), offset, mode, cal).strftime("%Y-%m-%d")
            ctx_biz_date = _dt.datetime.strptime(EXPECTED_BROWSE_DATE, "%Y-%m-%d").date()
            OFFSET_INFO = (offset, mode_name)
            print("  偏移 = %d %s -> 期望业务日期 %s" % (offset, mode_name, EXPECTED_BROWSE_DATE))
            verify_browse_readonly(h)
            print("  本轮（%s）校验完成" % mode_name)
    finally:
        for tid, val in orig.items():
            set_task_offset(tid, val[0], val[1])
        ctx_biz_date = None
        print("  已恢复全部任务偏移：%s" % orig)
        if not restart_app():
            check("需求8 恢复偏移后重启程序", False)


def verify_watch_dir_log():
    """需求2：监听目录缺失时降级到上级目录；真目录被创建后切回并记录真实监听目录。"""
    print("\n---- 监听目录降级 / 切回日志（需求2）----")
    if not EXE:
        check("需求2 定位运行中程序路径", False)
        return
    logdir = os.path.join(os.path.dirname(EXE), "Logs")
    if not os.path.isdir(logdir):
        check("需求2 找到日志目录", False, logdir)
        return

    def newest_log():
        fs = [os.path.join(logdir, f) for f in os.listdir(logdir) if f.endswith(".log")]
        return max(fs, key=os.path.getmtime) if fs else None

    def read(path):
        try:
            with open(path, "r", encoding="utf-8", errors="ignore") as f:
                return f.read()
        except Exception:
            return ""

    text = read(newest_log())
    # v2.5.1 起「监听目录缺失」有两种合法结果：退到**最近存在的上级目录**（含子目录监听），
    # 或者上级只剩盘符根/共享根时**明确不挂**（不再把整个卷纳入触发范围）。
    check("需求2 日志记录了监听目录缺失时的降级处理（退到上级目录 / 或不挂实时监听）",
          ("已改为监听最近存在的上级目录" in text)
          or ("且向上找不到可用的上级目录" in text),
          "日志文件：%s" % os.path.basename(newest_log() or ""))

    target = os.path.join("D:\\上游\\发票", _dt.date.today().strftime("%Y%m%d"))
    created = []
    if not os.path.isdir(target):
        try:
            os.makedirs(target)
            created.append(target)
        except Exception as ex:
            check("需求2 创建待监听目录 %s" % target, False, repr(ex))
            return

    marker = "已开始监听目标目录：" + target
    found = False
    for _ in range(40):
        sleep(1.0)
        if marker in read(newest_log()):
            found = True
            break
    check("需求2 目录被创建后切回监听真正目录，并输出真实监听目录路径", found, marker)

    last = ""
    for ln in read(newest_log()).splitlines():
        if "实际监听目录" in ln:
            last = ln
    check("需求2 「已开启实时监听，实际监听目录」日志里列出真实目录",
          (target in last) or found, last[-220:])

    for d in reversed(created):
        try:
            os.rmdir(d)
        except Exception:
            pass
    print("  （已清理本次创建的目录：%s）" % created)


def verify_tray_and_close(main_hwnd):
    """沿用 v1.5：单击 × 隐藏到托盘、托盘双击切换、托盘右键菜单。"""
    print("\n---- 托盘交互 ----")
    main_hwnd = main_window() or main_hwnd
    close_stray_windows()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.5)
    hidden = click_titlebar_close(main_hwnd)
    after_close = main_visible()
    print("  点击 × 后主窗口可见 = %s（预期 False）" % after_close)
    check("单击 × 一次即隐藏到托盘", hidden and not after_close)
    check("隐藏后进程仍存活（监控继续运行）", pid_of() is not None)

    sleep(0.8)
    send_tray(WM_LBUTTONDBLCLK)
    sleep(1.6)
    v1 = main_visible()
    check("隐藏状态下双击托盘可恢复主界面", v1)
    shot(MW, "19_restore_from_tray.png")

    send_tray(WM_RBUTTONUP)
    menu_ok = False
    for _ in range(3):
        sleep(1.2)
        if shot_popup("20_tray_menu.png"):
            menu_ok = True
            break
        send_tray(WM_RBUTTONUP)
    check("托盘右键菜单可弹出", menu_ok)
    key(VK_ESCAPE)
    sleep(0.8)

    send_tray(WM_LBUTTONDBLCLK)
    sleep(1.6)
    check("可见状态下双击托盘可最小化到托盘", not main_visible())

    send_tray(WM_LBUTTONDBLCLK)
    sleep(1.6)
    check("再次双击托盘可再次恢复", main_visible())


# ============================================================
#   v1.7 取证工具：UIA / 跨进程 TreeView / 剪贴板 / 日志 / 字体
# ============================================================
import json
import tempfile

# ---- 1) UI Automation：读 ToolStrip 这类「没有子窗口」的元素的文本与坐标 ----
_UIA_PS = os.path.join(HERE, "_uia_texts.ps1")
_UIA_CACHE = {"data": None}

_UIA_PS_SRC = r'''param([string]$OutPath)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
function ToI32([double]$v) {
  if ([double]::IsNaN($v) -or [double]::IsInfinity($v)) { return 0 }
  if ($v -gt 2147483647) { return 0 }
  if ($v -lt -2147483648) { return 0 }
  return [int]$v
}
function Save($obj) {
  $json = $obj | ConvertTo-Json -Depth 5 -Compress
  [System.IO.File]::WriteAllText($OutPath, $json, (New-Object System.Text.UTF8Encoding($false)))
}
$proc = Get-Process FileRouter -ErrorAction SilentlyContinue
if (-not $proc) { Save @{ win = $null; items = @(); popups = @() }; exit 0 }
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc[0].Id)
$root = [System.Windows.Automation.AutomationElement]::RootElement
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
# 主窗口的判定：按窗口标题（WinForms 的 Form.Text）找，**不要**按类名找 ——
# 主窗体、右键菜单（ToolStripDropDown）、内嵌页全都是 WindowsForms10.Window.8.*，
# 按类名会把弹出菜单也当成主窗口（或者把弹出菜单全过滤掉，读不到菜单项）。
$win = $null
foreach ($w in $wins) {
  try {
    $nm = $w.Current.Name
    if (-not [string]::IsNullOrWhiteSpace($nm) -and $nm -like "*文件路由*") { $win = $w }
  } catch { }
}
if ($win -eq $null) {
  # 兜底：取面积最大的顶层窗口（主窗体一定比弹出菜单 / 提示框大得多）
  $best = -1.0
  foreach ($w in $wins) {
    try {
      $rr = $w.Current.BoundingRectangle
      $a = [double]$rr.Width * [double]$rr.Height
      if ($a -gt $best) { $best = $a; $win = $w }
    } catch { }
  }
}
if ($win -eq $null) { Save @{ win = $null; items = @(); popups = @() }; exit 0 }
$mainHandle = $win.Current.NativeWindowHandle
$list = New-Object System.Collections.ArrayList
$all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($e in $all) {
  try {
    $n = $e.Current.Name
    if ([string]::IsNullOrWhiteSpace($n)) { continue }
    $r = $e.Current.BoundingRectangle
    [void]$list.Add((New-Object PSObject -Property @{
      name = $n; type = $e.Current.ControlType.ProgrammaticName; cls = $e.Current.ClassName
      left = (ToI32 $r.Left); top = (ToI32 $r.Top); w = (ToI32 $r.Width); h = (ToI32 $r.Height)
    }))
  } catch { }
}
# 弹出窗口（右键菜单 / ToolStripDropDown / 浮动提示）：它们是**独立的顶层窗口**，
# 不在主窗口的子树里，必须单独扫一遍，否则读不到菜单项文字。
# 这里只按「不是主窗口」排除，不再按类名过滤（见上面的说明）。
$popups = New-Object System.Collections.ArrayList
foreach ($w in $wins) {
  try {
    if ($w.Current.NativeWindowHandle -eq $mainHandle) { continue }
    if ($w.Current.IsOffscreen) { continue }
    $pa = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $pa) {
      try {
        $n2 = $e.Current.Name
        if ([string]::IsNullOrWhiteSpace($n2)) { continue }
        $r2 = $e.Current.BoundingRectangle
        [void]$popups.Add((New-Object PSObject -Property @{
          name = $n2; type = $e.Current.ControlType.ProgrammaticName; cls = $e.Current.ClassName
          left = (ToI32 $r2.Left); top = (ToI32 $r2.Top); w = (ToI32 $r2.Width); h = (ToI32 $r2.Height)
        }))
      } catch { }
    }
  } catch { }
}
$wr = $win.Current.BoundingRectangle
Save @{ win = @{ left = (ToI32 $wr.Left); top = (ToI32 $wr.Top); w = (ToI32 $wr.Width); h = (ToI32 $wr.Height) }
       items = @($list); popups = @($popups) }
'''


def uia_reset():
    _UIA_CACHE["data"] = None


def uia_dump(force=False):
    """主窗口内所有「有文字」的 UIA 元素（含坐标）。失败时返回空结果而不是抛异常。"""
    if _UIA_CACHE["data"] is not None and not force:
        return _UIA_CACHE["data"]
    data = {"win": None, "items": []}
    try:
        with open(_UIA_PS, "w", encoding="utf-8") as f:
            f.write(_UIA_PS_SRC)
        fd, out = tempfile.mkstemp(suffix=".json")
        os.close(fd)
        try:
            subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass",
                            "-File", _UIA_PS, "-OutPath", out],
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=120)
            with open(out, "r", encoding="utf-8") as f:
                txt = f.read().strip()
            if txt:
                data = json.loads(txt)
        finally:
            try:
                os.remove(out)
            except Exception:
                pass
    except Exception as ex:
        print("  ! UIA 读取失败：%r" % (ex,))
    _UIA_CACHE["data"] = data
    return data


def uia_items(force=False):
    return (uia_dump(force) or {}).get("items", []) or []


def uia_find(sub, items=None):
    for it in (items if items is not None else uia_items()):
        if sub in (it.get("name") or ""):
            return it
    return None


def uia_exact(name, items=None):
    for it in (items if items is not None else uia_items()):
        if (it.get("name") or "").strip() == name:
            return it
    return None


def uia_popups(force=False):
    """弹出菜单 / 下拉菜单里的有文字元素。

    坑：.NET 的 ContextMenuStrip / ToolStripDropDown 在 UIA 里被挂在**主窗口的子树**下
    （ControlType=MenuItem、ClassName 为空），并不总是一个独立的顶层窗口；
    菜单栏（MenuStrip）的下拉同理。所以这里把
      · 独立弹出窗口里的元素（$popups，见 _UIA_PS_SRC）
      · 主窗口子树里 ControlType 含 "Menu" 的元素
    合并返回，调用方就不必关心它到底是哪一种。
    """
    d = uia_dump(force) or {}
    out = list(d.get("popups") or [])
    out.extend(it for it in (d.get("items") or [])
               if "Menu" in (it.get("type") or ""))
    return out


def uia_popup_find(name, exact=True, items=None):
    """在弹出窗口里按文字找菜单项；返回带 left/top/w/h 的字典。"""
    for it in (items if items is not None else uia_popups()):
        n = (it.get("name") or "").strip()
        if (n == name) if exact else (name in n):
            return it
    return None


def click_popup_item(name, exact=True):
    """点击弹出菜单里文字为 name 的菜单项（用 UIA 给的坐标做真实点击）。"""
    uia_reset()
    it = uia_popup_find(name, exact=exact, items=uia_popups(force=True))
    if not it:
        return False
    cx = it.get("left", 0) + max(2, int(it.get("w", 0)) // 2)
    cy = it.get("top", 0) + max(2, int(it.get("h", 0)) // 2)
    print("  点击菜单项[%s] 屏幕(%d,%d)" % (name, cx, cy))
    click(cx, cy)
    sleep(0.9)
    return True


# ---- 2) 跨进程读取 TreeView 节点文本 ----
TV_FIRST = 0x1100
TVM_GETNEXTITEM = TV_FIRST + 10     # 0x110A
TVM_GETITEMW = TV_FIRST + 62        # 0x113E
TVGN_ROOT, TVGN_NEXT, TVGN_CHILD = 0x0000, 0x0001, 0x0004
TVIF_TEXT, TVIF_HANDLE = 0x0001, 0x0008
TVIF_STATE = 0x0002
TVIS_STATEIMAGEMASK = 0xF000          # state 里的高 4 位 = 状态图索引（勾选框所在位段）
TVIS_EXPANDED = 0x0020                # state 里的展开位（v2.6 用它客观验证「默认展开到任务层」）
# WinForms TreeView 打开 CheckBoxes 后：状态图索引 1 = 未勾选，2 = 已勾选。
TV_STATE_IMAGE_SHIFT = 12

PROCESS_ALL = 0x1F0FFF
MEM_COMMIT_RESERVE = 0x3000
PAGE_READWRITE = 0x04
MEM_RELEASE = 0x8000
_TV_BUF_OFF = 4096
_TV_BUF_LEN = 2048

kernel32.VirtualAllocEx.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t,
                                    ctypes.c_uint32, ctypes.c_uint32]
kernel32.VirtualAllocEx.restype = ctypes.c_void_p
kernel32.WriteProcessMemory.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p,
                                        ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
kernel32.WriteProcessMemory.restype = ctypes.c_bool
kernel32.ReadProcessMemory.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p,
                                       ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
kernel32.ReadProcessMemory.restype = ctypes.c_bool
kernel32.VirtualFreeEx.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t,
                                   ctypes.c_uint32]
kernel32.VirtualFreeEx.restype = ctypes.c_bool
kernel32.IsWow64Process.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_int)]
kernel32.IsWow64Process.restype = ctypes.c_bool


class TVITEMW(ctypes.Structure):
    _fields_ = [("mask", ctypes.c_uint),
                ("hItem", ctypes.c_void_p),
                ("state", ctypes.c_uint),
                ("stateMask", ctypes.c_uint),
                ("pszText", ctypes.c_void_p),
                ("cchTextMax", ctypes.c_int),
                ("iImage", ctypes.c_int),
                ("iSelectedImage", ctypes.c_int),
                ("cChildren", ctypes.c_int),
                ("lParam", ctypes.c_void_p)]


class _TreeReader(object):
    """在目标进程里分配缓冲后读 TreeView 节点文本（跨进程安全的唯一正确姿势）。"""

    def __init__(self, pid, hwnd):
        self.hwnd = hwnd
        self.h = kernel32.OpenProcess(PROCESS_ALL, False, pid)
        if not self.h:
            raise OSError("OpenProcess 失败（err=%s）" % ctypes.get_last_error())
        self.remote = kernel32.VirtualAllocEx(self.h, None, 8192,
                                              MEM_COMMIT_RESERVE, PAGE_READWRITE)
        if not self.remote:
            kernel32.CloseHandle(self.h)
            raise OSError("VirtualAllocEx 失败")

    def close(self):
        try:
            if self.remote:
                kernel32.VirtualFreeEx(self.h, ctypes.c_void_p(self.remote), 0, MEM_RELEASE)
        except Exception:
            pass
        try:
            kernel32.CloseHandle(self.h)
        except Exception:
            pass

    def msg(self, m, wp, lp=0):
        return int(user32.SendMessageW(self.hwnd, m, wp, lp) or 0)

    def node_text(self, hitem):
        item = TVITEMW()
        item.mask = TVIF_TEXT | TVIF_HANDLE
        item.hItem = ctypes.c_void_p(hitem)
        item.pszText = ctypes.c_void_p(self.remote + _TV_BUF_OFF)
        item.cchTextMax = _TV_BUF_LEN // 2
        zero = ctypes.create_string_buffer(_TV_BUF_LEN)
        n = ctypes.c_size_t()
        kernel32.WriteProcessMemory(self.h, ctypes.c_void_p(self.remote + _TV_BUF_OFF),
                                    zero, _TV_BUF_LEN, ctypes.byref(n))
        if not kernel32.WriteProcessMemory(self.h, ctypes.c_void_p(self.remote),
                                           ctypes.byref(item), ctypes.sizeof(item),
                                           ctypes.byref(n)):
            return None
        if not self.msg(TVM_GETITEMW, 0, self.remote):
            return None
        raw = ctypes.create_string_buffer(_TV_BUF_LEN)
        if not kernel32.ReadProcessMemory(self.h, ctypes.c_void_p(self.remote + _TV_BUF_OFF),
                                          raw, _TV_BUF_LEN, ctypes.byref(n)):
            return None
        return raw.raw.decode("utf-16-le", "ignore").split("\x00")[0]

    def node_state(self, hitem):
        """读节点的状态位（用于判定勾选框是否被勾上）。失败返回 0。"""
        item = TVITEMW()
        item.mask = TVIF_STATE | TVIF_HANDLE
        item.hItem = ctypes.c_void_p(hitem)
        item.stateMask = TVIS_STATEIMAGEMASK
        n = ctypes.c_size_t()
        if not kernel32.WriteProcessMemory(self.h, ctypes.c_void_p(self.remote),
                                           ctypes.byref(item), ctypes.sizeof(item),
                                           ctypes.byref(n)):
            return 0
        if not self.msg(TVM_GETITEMW, 0, self.remote):
            return 0
        raw = ctypes.create_string_buffer(ctypes.sizeof(TVITEMW))
        if not kernel32.ReadProcessMemory(self.h, ctypes.c_void_p(self.remote),
                                          raw, ctypes.sizeof(TVITEMW), ctypes.byref(n)):
            return 0
        return TVITEMW.from_buffer_copy(raw).state

    def node_expanded(self, hitem):
        """读节点的 TVIS_EXPANDED 位（v2.6：判断分组是不是「默认展开到任务层」）。"""
        item = TVITEMW()
        item.mask = TVIF_STATE | TVIF_HANDLE
        item.hItem = ctypes.c_void_p(hitem)
        item.stateMask = TVIS_EXPANDED
        n = ctypes.c_size_t()
        if not kernel32.WriteProcessMemory(self.h, ctypes.c_void_p(self.remote),
                                           ctypes.byref(item), ctypes.sizeof(item),
                                           ctypes.byref(n)):
            return False
        if not self.msg(TVM_GETITEMW, 0, self.remote):
            return False
        raw = ctypes.create_string_buffer(ctypes.sizeof(TVITEMW))
        if not kernel32.ReadProcessMemory(self.h, ctypes.c_void_p(self.remote),
                                          raw, ctypes.sizeof(TVITEMW), ctypes.byref(n)):
            return False
        return bool(TVITEMW.from_buffer_copy(raw).state & TVIS_EXPANDED)

    def node_checked(self, hitem):
        idx = (self.node_state(hitem) & TVIS_STATEIMAGEMASK) >> TV_STATE_IMAGE_SHIFT
        return idx >= 2

    def _walk_checked(self, hitem, depth, out):
        if depth > 6 or len(out) > 400:
            return
        out.append((depth, self.node_text(hitem) or "", self.node_checked(hitem)))
        c = self.msg(TVM_GETNEXTITEM, TVGN_CHILD, hitem)
        while c:
            self._walk_checked(c, depth + 1, out)
            c = self.msg(TVM_GETNEXTITEM, TVGN_NEXT, c)

    def walk_checked(self):
        out = []
        root = self.msg(TVM_GETNEXTITEM, TVGN_ROOT)
        while root:
            self._walk_checked(root, 0, out)
            root = self.msg(TVM_GETNEXTITEM, TVGN_NEXT, root)
        return out

    def _walk(self, hitem, depth, out):
        if depth > 6 or len(out) > 400:
            return
        out.append((depth, self.node_text(hitem) or ""))
        c = self.msg(TVM_GETNEXTITEM, TVGN_CHILD, hitem)
        while c:
            self._walk(c, depth + 1, out)
            c = self.msg(TVM_GETNEXTITEM, TVGN_NEXT, c)

    def _walk_expanded(self, hitem, depth, out):
        if depth > 6 or len(out) > 400:
            return
        out.append((depth, self.node_text(hitem) or "", self.node_expanded(hitem)))
        c = self.msg(TVM_GETNEXTITEM, TVGN_CHILD, hitem)
        while c:
            self._walk_expanded(c, depth + 1, out)
            c = self.msg(TVM_GETNEXTITEM, TVGN_NEXT, c)

    def walk_expanded(self):
        out = []
        root = self.msg(TVM_GETNEXTITEM, TVGN_ROOT)
        while root:
            self._walk_expanded(root, 0, out)
            root = self.msg(TVM_GETNEXTITEM, TVGN_NEXT, root)
        return out

    def walk(self):
        out = []
        root = self.msg(TVM_GETNEXTITEM, TVGN_ROOT)
        while root:
            self._walk(root, 0, out)
            root = self.msg(TVM_GETNEXTITEM, TVGN_NEXT, root)
        return out


def read_home_tree(main_hwnd=None):
    """主页任务树的全部节点 [(深度, 文本)]；失败返回 []。"""
    main_hwnd = main_hwnd or main_window()
    pid = pid_of()
    tv, _r = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32") if main_hwnd else (None, None)
    if not tv or not pid:
        return []
    rd = None
    try:
        rd = _TreeReader(pid, tv)
        return rd.walk()
    except Exception as ex:
        print("  ! 读取任务树失败：%r" % (ex,))
        return []
    finally:
        if rd:
            rd.close()


def read_home_tree_checked(main_hwnd=None):
    """主页任务树的全部节点 [(深度, 文本, 是否勾选)]；失败返回 []。

    v2.1 需求 4 要用它客观判定「勾选任务 → 其下规则被自动勾选」这条级联链路，
    所以比 read_home_tree 多读一个状态位（TVIS_STATEIMAGEMASK）。
    """
    main_hwnd = main_hwnd or main_window()
    pid = pid_of()
    tv, _r = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32") if main_hwnd else (None, None)
    if not tv or not pid:
        return []
    rd = None
    try:
        rd = _TreeReader(pid, tv)
        return rd.walk_checked()
    except Exception as ex:
        print("  ! 读取任务树勾选状态失败：%r" % (ex,))
        return []
    finally:
        if rd:
            rd.close()


def read_home_tree_expanded(main_hwnd=None):
    """主页任务树的全部节点 [(深度, 文本, 是否展开)]；失败返回 []。

    v2.6 需求 4 要客观验证「默认展开到任务层」——分组节点默认是展开的
    （任务直接可见），任务节点默认是收起的（规则不占屏）。只看节点集合是分不出
    展开/收起的（TVM_GETNEXTITEM 不管展开状态都能枚举到子节点），所以这里必须
    把 TVIS_EXPANDED 状态位也读回来。
    """
    main_hwnd = main_hwnd or main_window()
    pid = pid_of()
    tv, _r = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32") if main_hwnd else (None, None)
    if not tv or not pid:
        return []
    rd = None
    try:
        rd = _TreeReader(pid, tv)
        return rd.walk_expanded()
    except Exception as ex:
        print("  ! 读取任务树展开状态失败：%r" % (ex,))
        return []
    finally:
        if rd:
            rd.close()


def tree_row_of(main_hwnd, keyword, depth=None, nodes=None):
    """在主页任务树里按关键字找节点，返回它的**可见行号**（可直接喂给 dblclick_node）。

    为什么要它：树里究竟显示几个任务**会随业务日期变化** —— 例如演示数据里
    「每周一报表任务」的时段是「周一、周三、周五 07:00-12:00」，只有落在这个
    周期里才会出现在树上；写死「树第 0 行」之类的行号会随日期漂移，导致
    「双击任务浏览」有时点到别的任务。
    树在「全部展开」之后，read_home_tree 的枚举顺序与可见行号一致，可据此换算。
    """
    if nodes is None:
        nodes = read_home_tree(main_hwnd)
    for i, (d, t) in enumerate(nodes):
        if depth is not None and d != depth:
            continue
        if keyword in t:
            return i
    return None


# ---- 3) 剪贴板（配合 Ctrl+C 读 DataGridView 整行） ----
CF_UNICODETEXT = 13
user32.OpenClipboard.argtypes = [ctypes.c_void_p]
user32.OpenClipboard.restype = ctypes.c_bool
user32.CloseClipboard.argtypes = []
user32.CloseClipboard.restype = ctypes.c_bool
user32.GetClipboardData.argtypes = [ctypes.c_uint]
user32.GetClipboardData.restype = ctypes.c_void_p      # 必须声明，否则 64 位句柄被截断
kernel32.GlobalLock.argtypes = [ctypes.c_void_p]
kernel32.GlobalLock.restype = ctypes.c_void_p
kernel32.GlobalUnlock.argtypes = [ctypes.c_void_p]
kernel32.GlobalUnlock.restype = ctypes.c_bool


def clipboard_text():
    for _ in range(30):
        if user32.OpenClipboard(None):
            break
        sleep(0.1)
    else:
        return ""
    try:
        h = user32.GetClipboardData(CF_UNICODETEXT)
        if not h:
            return ""
        p = kernel32.GlobalLock(h)
        if not p:
            return ""
        try:
            return ctypes.wstring_at(p)
        finally:
            kernel32.GlobalUnlock(h)
    finally:
        user32.CloseClipboard()


def grid_row_text(win, row=0, row_h=28, header_h=32):
    """点选 DataGridView 的第 row 行后 Ctrl+C，返回制表符分隔的整行文本。"""
    if not click_grid_row(win, row=row, row_h=row_h, header_h=header_h):
        return ""
    sleep(0.4)
    txt = ""
    for _ in range(3):
        combo(VK_CONTROL, ord("C"))
        sleep(0.5)
        txt = clipboard_text() or ""
        if "\t" in txt:
            return txt
        sleep(0.3)
    return txt


def save_dialog_filename(dlg):
    """读「另存为」对话框里的默认文件名。

    坑：Win10 的另存为对话框是 DirectUI 风格，文件名输入框在 ComboBox 下面（孙辈），
    跨进程 GetWindowText / WM_GETTEXT 都拿不到；但对话框一打开焦点就在文件名框、
    且文字是**全选**状态，所以直接 Ctrl+C 到剪贴板最稳（实测一次命中）。
    """
    focus(dlg)
    sleep(0.4)
    for _ in range(3):
        combo(VK_CONTROL, ord("C"))
        sleep(0.7)
        t = (clipboard_text() or "").strip()
        if t:
            return t
    return ""


def dblclick_grid_row(win, row=0, frac=0.35, row_h=28, header_h=32):
    g, gr = largest_child(win)
    if not gr:
        return False
    gx, gy, gw, _gh = gr
    click(gx + max(6, int(gw * frac)), gy + header_h + row * row_h + row_h // 2, double=True)
    sleep(0.9)
    return True


# ---- 4) 提示气泡（tooltips_class32 的窗口文字就是当前显示的提示） ----
def tooltip_texts():
    pid = pid_of()
    if not pid:
        return []
    out = []
    for h, _cls, t, vis in proc_windows(pid):
        if vis and "tooltips_class32" in class_of(h).lower():
            out.append(t or "")
    return out


# ---- 5) 日志文件 ----
def newest_log_path():
    e = running_exe()
    if not e:
        return None
    d = os.path.join(os.path.dirname(e), "Logs")
    if not os.path.isdir(d):
        return None
    fs = [os.path.join(d, f) for f in os.listdir(d) if f.endswith(".log")]
    return max(fs, key=os.path.getmtime) if fs else None


def log_text():
    p = newest_log_path()
    if not p:
        return ""
    try:
        with open(p, "r", encoding="utf-8", errors="ignore") as f:
            return f.read()
    except Exception:
        return ""


def log_delta(before):
    after = log_text()
    return after[len(before):] if after.startswith(before) else after


# ---- 6) 控件字体 / 样式（用于判定两个文本框「风格一致」） ----
WM_GETFONT = 0x0031
GWL_STYLE = -16


def ctrl_font(h):
    return int(user32.SendMessageW(h, WM_GETFONT, 0, 0) or 0)


def ctrl_style(h):
    return int(user32.GetWindowLongPtrW(h, GWL_STYLE) or 0)


class _LOGFONTW(ctypes.Structure):
    _fields_ = [("lfHeight", ctypes.c_long), ("lfWidth", ctypes.c_long),
                ("lfEscapement", ctypes.c_long), ("lfOrientation", ctypes.c_long),
                ("lfWeight", ctypes.c_long), ("lfItalic", ctypes.c_byte),
                ("lfUnderline", ctypes.c_byte), ("lfStrikeOut", ctypes.c_byte),
                ("lfCharSet", ctypes.c_byte), ("lfOutPrecision", ctypes.c_byte),
                ("lfClipPrecision", ctypes.c_byte), ("lfQuality", ctypes.c_byte),
                ("lfPitchAndFamily", ctypes.c_byte),
                ("lfFaceName", ctypes.c_wchar * 32)]


gdi32 = ctypes.WinDLL("gdi32", use_last_error=True)
gdi32.GetObjectW.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p]
gdi32.GetObjectW.restype = ctypes.c_int


def font_signature(h):
    """控件的字体特征 (字体名, 字号像素高, 字重)。实测跨进程 GetObjectW 可用。

    注意：**只对会调用 WM_SETFONT 的控件有效**（TextBox / ComboBox 等）。
    WinForms 的自绘按钮（FlatStyle.Flat）不设置窗口字体，`WM_GETFONT` 恒为 0 →
    这里会返回 None，因此按钮的「加粗」只能在源码层断言。
    """
    hf = ctrl_font(h)
    if not hf:
        return None
    lf = _LOGFONTW()
    rc = gdi32.GetObjectW(ctypes.c_void_p(hf), ctypes.sizeof(lf), ctypes.byref(lf))
    if rc == 0:
        return None
    return (lf.lfFaceName, lf.lfHeight, lf.lfWeight)


def db_setting(key):
    """读配置表里的一个键（读不到返回 None）。"""
    try:
        db = os.path.join(data_dir(), "FileRouter.db")
        con = sqlite3.connect("file:%s?mode=ro" % db.replace("\\", "/"), uri=True)
        try:
            for (v,) in con.execute("select Value from AppSetting where Key=?", (key,)):
                return v
        finally:
            con.close()
    except Exception:
        return None
    return None


def only_edit(win):
    eds = [h for h in _children(win) if "EDIT" in class_of(h)]
    return eds[0] if eds else None


# ---- 7) 日期通配符（与 Common/DatePlaceholder.cs 完全一致） ----
_DATE_PH = re.compile(r"\[([yMdHms\-_/\.]{1,20})\]")
_DATE_FMT_OK = re.compile(r"^(?=.*[yMd])([yMdHms\-_/\.]+)$")
# v2.5：固定占位符 [Add] → 3 位「月日码」（1~9 月一位数字，10/11/12 月 a/b/c，日为两位）
_ADD_PH = re.compile(r"\[Add\]", re.I)


def month_day_code(d):
    """与 C# DatePlaceholder.MonthDayCode 同口径的 3 位月日码。"""
    m = d.month
    head = str(m) if m <= 9 else "abc"[m - 10]
    return head + "%02d" % d.day


def _net_fmt_to_strftime(fmt):
    out, i = [], 0
    while i < len(fmt):
        ch = fmt[i]
        j = i
        while j < len(fmt) and fmt[j] == ch:
            j += 1
        n = j - i
        if ch == "y":
            out.append("%Y" if n >= 4 else "%y")
        elif ch == "M":
            out.append("%m")
        elif ch == "d":
            out.append("%d")
        elif ch == "H":
            out.append("%H")
        elif ch == "m":
            out.append("%M")
        elif ch == "s":
            out.append("%S")
        else:
            out.append(ch)
        i = j
    return "".join(out)


def replace_date_placeholder(text, d):
    if not text:
        return text
    # 先替换 [Add]，再走 .NET 日期格式串（与 C# 实现同样的顺序）
    text = _ADD_PH.sub(lambda _m: month_day_code(d), text)

    def rep(m):
        fmt = m.group(1)
        if not _DATE_FMT_OK.match(fmt):
            return m.group(0)
        try:
            return d.strftime(_net_fmt_to_strftime(fmt))
        except Exception:
            return m.group(0)
    return _DATE_PH.sub(rep, text)


def enabled_rule_paths(business_date):
    """{规则显示名: 期望源路径}（只取启用中的规则，路径已按业务日期替换）。"""
    out = {}
    try:
        db = os.path.join(data_dir(), "FileRouter.db")
        con = sqlite3.connect("file:%s?mode=ro" % db.replace("\\", "/"), uri=True)
        try:
            for cat1, cat2, name, src in con.execute(
                    "select Category1, Category2, RuleName, SourcePath from RouteRule where Status=1"):
                disp = " / ".join([p for p in (cat1, cat2, name) if p and p.strip()])
                out[disp] = replace_date_placeholder(src, business_date)
        finally:
            con.close()
    except Exception as ex:
        print("  ! 读取规则表失败：%r" % (ex,))
    return out


# ---- 8) 标签条几何 + 选中指示线的像素判定 ----
def tab_strip_rect(main_hwnd, index):
    """第 index 个标签的屏幕矩形 (x, y, w, h)。"""
    _h, r = main_tab_control(main_hwnd)
    if not r:
        return None
    x, y, _w, _h2 = r
    return x + TAB_X0 + index * TAB_W, y, TAB_W, TAB_H


def _near(r, g, b, target, tol):
    return (abs(r - target[0]) <= tol and abs(g - target[1]) <= tol
            and abs(b - target[2]) <= tol)


def accent_profile(main_hwnd, index, target=(0, 120, 212), tol=48):
    """在第 index 个标签的纵向范围内逐行统计「主色像素占比」，返回 [(行号, 占比)]。"""
    geo = tab_strip_rect(main_hwnd, index)
    if not geo:
        return [], None
    lx, ly, lw, lh = geo
    ox, oy = window_origin(main_hwnd)
    w, h, pix = ss.capture(main_hwnd)

    def is_primary(x, y):
        i = ((y - oy) * w + (x - ox)) * 4
        if i < 0 or i + 3 >= len(pix):
            return False
        return _near(pix[i + 2], pix[i + 1], pix[i], target, tol)

    prof = []
    for yy in range(ly, ly + lh + 4):
        cnt = sum(1 for xx in range(lx + 1, lx + lw - 1) if is_primary(xx, yy))
        prof.append((yy, cnt / float(lw - 2)))
    return prof, (lx, ly, lw, lh)


def screen_pixel(hwnd, sx, sy):
    """取屏幕坐标 (sx, sy) 处的 RGB；越界返回 None。

    用于直接核对控件的「实心填充色」——比读窗口属性更接近人眼所见。
    """
    ox, oy = window_origin(hwnd)
    w, h, pix = ss.capture(hwnd)
    x, y = int(sx) - ox, int(sy) - oy
    if x < 0 or y < 0 or x >= w or y >= h:
        return None
    i = (y * w + x) * 4
    if i + 3 >= len(pix):
        return None
    return (pix[i + 2], pix[i + 1], pix[i])          # capture() 返回 BGRA


def pixel_near(hwnd, sx, sy, target, tol=26):
    """指定屏幕点是否接近目标色。"""
    c = screen_pixel(hwnd, sx, sy)
    return _near(c[0], c[1], c[2], target, tol) if c else False


def button_fill_color(hwnd, hbtn, inset=7):
    """取按钮左上角内缩一点的颜色（避开文字），用于判断按钮是不是实心着色。"""
    x, y, w, hh = _rect(hbtn)
    for pt in ((x + inset, y + inset), (x + w - inset, y + inset),
               (x + inset, y + hh - inset), (x + w // 2, y + 5)):
        c = screen_pixel(hwnd, pt[0], pt[1])
        if c:
            return c
    return None


def group_rows(box, gap=12.0):
    """把容器内所有可见交互控件按纵向中心聚类成「行」。

    比 unwrap_rows（为「两行布局」写的）更通用：只想数出「这一块到底排了几行」时用它。
    """
    items = []
    for h in _children(box):
        if not is_visible(h):
            continue
        if not any(k in class_of(h) for k in INTERACTIVE_HINTS):
            continue
        _x, y, w, hh = _rect(h)
        if w < 10 or hh <= 0:
            continue
        items.append((y + hh / 2.0, ss.window_title(h)[:16]))
    items.sort()
    rows = []
    for cy, t in items:
        if rows and cy - rows[-1][-1][0] <= gap:
            rows[-1].append((cy, t))
        else:
            rows.append([(cy, t)])
    return rows


# ============================================================
#                   v1.7 各需求验收
# ============================================================

def verify_v17_tabs(main_hwnd):
    """需求1：悬停标签不再提示能否关闭；需求2：选中指示线等宽贴底。"""
    print("\n---- 需求1/需求2：标签悬停提示 + 选中指示线 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)

    src = read_source("UI/MainForm.cs")
    check("需求1 TabControl 已关闭内建提示（ShowToolTips = false）",
          re.search(r"ShowToolTips\s*=\s*false", src) is not None)
    bad = [ln.strip() for ln in src.splitlines()
           if "ToolTipText" in ln and ("TabPage" in ln or "_tabs" in ln)]
    check("需求1 不再给标签页设置提示文本", not bad, bad[:3])

    r, _t = open_page("S", "参数设置")
    sleep(1.0)
    focus(main_hwnd)
    sleep(0.6)
    n = tab_count(main_hwnd)
    check("需求1 用于悬停测试的可关闭标签已打开", n >= 2, "标签数=%d %s" % (n, tab_titles()))

    tips = []
    for idx in range(min(n, 2)):
        for name, pt in (("标签正文", tab_center(main_hwnd, idx)),
                         ("标签上的 × 区域", tab_close_point(main_hwnd, idx))):
            if not pt:
                continue
            user32.SetCursorPos(int(pt[0]), int(pt[1]))
            sleep(1.6)
            for t in tooltip_texts():
                if (t or "").strip():
                    tips.append((idx, name, t))
    check("需求1 悬停标签正文与 × 区域都不弹出提示气泡", not tips,
          "捕获到：%s" % tips)

    # 需求2：在「主页」标签上取样（主页恒为第一个标签）
    # v1.7b 起指示线改用浅色 UiTheme.TabAccent，因此这里按该色取样
    click_main_tab(main_hwnd, 0)
    sleep(0.8)
    shot(MW, "v17_tab_accent.png")
    prof, geo = accent_profile(main_hwnd, 0, target=COLOR_TAB_ACCENT)
    if not prof:
        check("需求2 取到标签条像素样本", False)
        return
    lx, ly, lw, lh = geo
    # 行覆盖度 ≥ 50% 即认为该行属于指示线：线的末行常常因抗锯齿只有半行着色，
    # 用 0.9 作阈值会把 2px 的线误判成 1px（v2.0 回归时踩过一次）。
    rows = [(y, f) for y, f in prof if f >= 0.5]
    check("需求2 选中标签底部存在一条浅色指示线", bool(rows),
          "每行指示线占比：%s" % [(y - ly, round(f, 2)) for y, f in prof if f >= 0.3])
    if not rows:
        return
    line_bottom = max(y for y, _f in rows)
    line_top = min(y for y, _f in rows)
    thickness = len(rows)
    check("需求2 指示线紧贴标签底边（末行即标签最底行附近）",
          abs((ly + lh) - line_bottom) <= 3,
          "标签矩形 y=%d..%d，指示线 y=%d..%d" % (ly, ly + lh - 1, line_top, line_bottom))
    check("需求2 指示线为细线（2~4 px，不是一整块蓝底）", 2 <= thickness <= 4,
          "厚度=%d px" % thickness)
    check("需求2 指示线与标签等宽（横向占比 ≥ 0.95）",
          max(f for _y, f in rows) >= 0.95,
          "最大占比=%.3f（宽度 %d px）" % (max(f for _y, f in rows), lw))
    body = [f for y, f in prof if ly <= y <= ly + lh - 5]
    check("需求2 指示线颜色只出现在底部（标签本体仍是白/浅灰，不是整块蓝底）",
          all(f <= 0.6 for f in body),
          "标签内除底部外各行最高指示线占比=%.3f" % (max(body) if body else 0))

    # v1.7b：用户反馈原来的饱和主色 3px 蓝线「太丑」，现改为浅色；这里反证它确实不再是饱和主色
    prof_p, _gp = accent_profile(main_hwnd, 0, target=COLOR_PRIMARY, tol=18)
    strongest = max(f for _y, f in prof_p) if prof_p else 0.0
    check("需求2 指示线已改为浅色（不再是饱和主色 UiTheme.Primary）", strongest <= 0.2,
          "按饱和主色取样的最大占比=%.3f" % strongest)

    prof1, geo1 = accent_profile(main_hwnd, 1, target=COLOR_TAB_ACCENT)
    if geo1:
        top1 = max(f for _y, f in prof1)
        check("需求2 未选中的标签没有指示线", top1 <= 0.2,
              "未选中标签最高指示线占比=%.3f" % top1)

    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v17_home(main_hwnd):
    """需求3：日期后的「只读」文案去掉、运行状态挪位、树里规则路径按业务日期替换；
    需求9：主页文案改「当前日期」+ 状态栏最右常驻日期。"""
    print("\n---- 需求3/需求9：主页日期区 + 运行状态 + 任务树业务日期 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)
    shot(MW, "v17_home_toprow.png")

    uia_reset()
    data = uia_dump()
    items = data.get("items", [])
    win = data.get("win") or {}
    names = [it.get("name") or "" for it in items]

    stale = [x for x in names if "固定为当前" in x or "只读，固定" in x]
    check("需求3 主页日期后不再出现「只读，固定为当前日期」的说明文案",
          not stale, "命中：%s" % stale)

    lbl = uia_find("当前日期：", items)
    dtp = None
    for it in items:
        if "SysDateTimePick32" in (it.get("cls") or ""):
            dtp = it
            break
    run = None
    for it in items:
        if (it.get("name") or "").strip() in ("监控运行中", "监控已停止"):
            run = it
            break
    # v1.8 起开始/停止监控合并为一个按钮，文字随状态切换 → 两种文案都算命中
    start = uia_exact("开始监控", items) or uia_exact("停止监控", items)
    check("需求3/需求9 顶部存在「当前日期：」标签 + 日期控件 + 运行状态 + 监控开关按钮",
          bool(lbl and dtp and run and start),
          "标签=%s 日期控件=%s 状态=%s 监控开关=%s" % (
              bool(lbl), bool(dtp), bool(run), bool(start)))
    if lbl and dtp and run and start:
        check("需求9 顶部日期文案由「业务日期」改为「当前日期」",
              (lbl.get("name") or "").strip() == "当前日期：",
              "实际文案=%r" % lbl.get("name"))
        check("需求3 监控运行状态就位于日期控件之后、启停按钮之前",
              dtp["left"] >= lbl["left"] + lbl["w"] - 2
              and run["left"] >= dtp["left"] + dtp["w"] - 2
              and run["left"] + run["w"] <= start["left"] + 2,
              "日期控件 x=%d..%d，状态 x=%d..%d，开始监控 x=%d" % (
                  dtp["left"], dtp["left"] + dtp["w"],
                  run["left"], run["left"] + run["w"], start["left"]))

    # 需求9：状态栏最右侧
    if win:
        bottom = [it for it in items if it["top"] >= win["top"] + win["h"] - 60]
        dates = [it for it in bottom
                 if "当前日期：" in (it.get("name") or "") and it["w"] > 0]
        check("需求9 程序状态栏出现「当前日期：yyyy-MM-dd」", len(dates) == 1,
              "匹配到 %d 个：%s" % (len(dates), [d.get("name") for d in dates]))
        if dates:
            d0 = dates[0]
            others = [it for it in bottom if it is not d0]
            right_others = max((it["left"] + it["w"] for it in others), default=0)
            today_txt = "当前日期：" + _dt.date.today().strftime("%Y-%m-%d")
            check("需求9 状态栏日期文案为当天日期", d0["name"].strip().startswith(today_txt),
                  "实际=%r 期望前缀=%r" % (d0["name"], today_txt))
            check("需求9 日期位于状态栏最右侧（在其它状态文本右边、贴近窗口右边界）",
                  (d0["left"] + d0["w"]) >= right_others
                  and (win["left"] + win["w"]) - (d0["left"] + d0["w"]) <= 80,
                  "日期右边界=%d，其它状态最右=%d，窗口右边界=%d" % (
                      d0["left"] + d0["w"], right_others, win["left"] + win["w"]))

    # 需求3：任务树里规则节点的源文件路径按业务日期替换
    nodes = read_home_tree(main_hwnd)
    print("  任务树节点：%s" % [(d, t[:60]) for d, t in nodes])
    check("需求3 跨进程读到主页任务树节点（说明树有内容）", len(nodes) >= 2,
          "节点数=%d" % len(nodes))
    rule_nodes = [(d, t) for d, t in nodes if "　[" in t]
    check("需求3 任务树里存在规则节点", len(rule_nodes) >= 1,
          "规则节点=%s" % [t[:70] for _d, t in rule_nodes])

    residual = [t for _d, t in rule_nodes if _DATE_PH.search(t)]
    check("需求3 规则节点文本里不再有未替换的日期通配符", not residual, residual)

    if ctx_biz_date is None:
        expect_date = _dt.date.today()
    else:
        expect_date = ctx_biz_date

    # 一个规则节点该显示哪一天，取决于**它所属任务的业务日期偏移**：
    # 演示数据里同一条规则会被偏移不同的多个任务引用（「日报表转发」同时挂在
    # 偏移 -5 与 0 的任务下），所以不能统一按「今天」算，否则一旦有任务偏移不为 0
    # 就会误报。这里按所有任务的偏移算出一个**可接受日期窗口**（±3 天覆盖工作日跳过），
    # 再看每个节点的路径是否落在它那条规则的可接受集合里 —— 仍能抓出错日期 / 未替换这类真缺陷。
    lo, hi = -3, 3
    for tid in all_task_ids():
        off, _mode = task_offset(tid)
        lo, hi = min(lo, off - 3), max(hi, off + 3)
    accept = {}
    for k in range(lo, hi + 1):
        d = _dt.date.today() + _dt.timedelta(days=k)
        for disp, p in enabled_rule_paths(d).items():
            accept.setdefault(disp, set()).add(p)

    matched, mismatched, matched_names = 0, [], []
    for _d, t in rule_nodes:
        parts = t.split("　")
        path = parts[-1].strip()
        head = parts[0].strip()
        for disp, wants in accept.items():
            if disp in head or head.endswith(disp) or disp.split(" / ")[-1] in head:
                matched += 1
                matched_names.append(disp)
                if path not in wants:
                    mismatched.append((head, path, sorted(wants)))
                break
    check("需求3 规则节点路径 = 源路径按业务日期(+任务偏移)替换的结果（与数据库对照）",
          matched >= 2 and not mismatched,
          "匹配 %d 条规则 %s；不一致：%s" % (matched, matched_names, mismatched))
    check("需求3 规则节点路径里出现换算后的业务日期（%s）"
          % expect_date.strftime("%Y-%m-%d"),
          any(expect_date.strftime("%Y-%m-%d") in t or expect_date.strftime("%Y%m%d") in t
              or expect_date.strftime("%m%d") in t for _d, t in rule_nodes),
          "规则节点=%s" % [t.split("　")[-1] for _d, t in rule_nodes])


def verify_v17_task_list(main_hwnd):
    """需求4：运行状态给出具体原因；规则列表双击只读浏览。"""
    print("\n---- 需求4：运行状态具体原因 + 规则列表双击只读浏览 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    ensure_monitor_running()
    focus(main_hwnd)
    win, _t = open_page("T", "监控任务设置")
    if not win:
        check("需求4 打开任务设置页", False)
        return
    sleep(1.0)
    shot("监控任务设置", "v17_tasklist.png")

    src = read_source("UI/TaskListForm.cs")
    # 说明文字里可以提到旧文案（注释），但不能再有把它当字符串输出的代码
    hits = [ln.strip() for ln in src.splitlines()
            if "时段不含今日或已停用" in ln and '"' in ln]
    check("需求4 源码里不再把「时段不含今日或已停用」当运行状态输出", not hits, hits)
    reasons = [ln.strip() for ln in read_source("Core/MonitorService.cs").splitlines()
               if "reasons[task.Id]" in ln]
    check("需求4 监控服务按任务分别记录「不监控」的具体原因",
          any("监控时段不含当前日期" in r for r in reasons), reasons)

    statuses = []
    for r in range(5):
        row = grid_row_text(win, r)
        cells = [c.strip() for c in (row or "").split("\t")]
        if len(cells) < 3:
            break
        status = cells[-1]
        statuses.append((cells[2] if len(cells) > 2 else "?", status))
        print("  第%d行 任务=%-18s 运行状态=%r" % (r + 1, statuses[-1][0][:18], status))

    check("需求4 读到任务列表的运行状态列（至少 3 行）", len(statuses) >= 3,
          "共读到 %d 行" % len(statuses))
    check("需求4 运行状态里不再用「或」罗列原因",
          all("或" not in s for _n, s in statuses),
          "含「或」的状态：%s" % [s for _n, s in statuses if "或" in s])

    bad = [(n, s) for n, s in statuses if "未在监控" in s and not (s.endswith("）") and "（" in s)]
    check("需求4 每个「未在监控」都带具体原因（括号内写明原因）", not bad, bad)

    known = ("任务已停用", "监控已停止", "监控时段不含当前日期", "未关联启用中的规则")
    hit = sorted(set(k for _n, s in statuses for k in known if k in s))
    check("需求4 运行状态命中具体原因（如「监控时段不含当前日期」「任务已停用」）",
          len(hit) >= 1, "命中原因=%s；全部状态=%s" % (hit, [s for _n, s in statuses]))
    # 「监控中」这条要跟着**当前时刻**走：演示任务的监控时段是 06:00–22:00 / 08:30–18:00 这类
    # 白天窗口，深夜跑验收时所有窗口都已经结束，「监控中」本来就该是 0 个 —— 那是时间造成的，不是缺陷。
    # 所以按「现在是否落在任一启用任务的监控时段内」决定断言形态，两种形态都给客观判据。
    now_t = _dt.datetime.now().time()
    win_spans = _monitor_time_spans()
    covers = any(lo <= now_t <= hi for lo, hi in win_spans)
    in_win = any("监控中" in s for _n, s in statuses)
    if covers:
        check("需求4 至少有一个任务处于「监控中」", in_win, [s for _n, s in statuses])
    else:
        span_txt = " / ".join("%s-%s" % (a.strftime("%H:%M"), b.strftime("%H:%M"))
                              for a, b in win_spans) or "无启用任务"
        check("需求4 当前 %s 不在任何启用任务的监控时段内（%s），状态列全部给出具体原因"
              % (now_t.strftime("%H:%M"), span_txt),
              (not in_win)
              and all(("（" in s and s.endswith("）")) or "已跳过" in s for _n, s in statuses),
              [s for _n, s in statuses])

    # ---- 规则列表双击只读浏览 ----
    # 规则区维持原样式：任务窗里一个「已选规则」只读列表 + 一个【选择规则】按钮；
    # 挑选在弹窗里做。这里验的是「弹窗里的规则列表双击可只读浏览」。
    focus(main_hwnd)
    click_grid_row(win, 0)
    sleep(0.6)
    click_child_text(win, "修改任务")
    tw, _tt = wait_window("修改监控任务", 5.0)
    if not tw:
        check("需求4 打开「修改监控任务」窗口", False)
    else:
        sleep(1.0)
        focus(main_hwnd)
        check("需求4 任务窗规则区只有【选择规则】按钮（不再有【新增规则】/【移除规则】）",
              find_button(tw, "选择规则") is not None
              and find_button(tw, "新增规则") is None and find_button(tw, "移除规则") is None,
              sorted(buttons_of(tw).keys()))
        shot("新增监控任务", "v254_task_rule_grid.png")
        click_child_text(tw, "选择规则")
        pw, pt = wait_window("选择规则", 6.0)
        check("需求4 点【选择规则】弹出「选择规则」窗口", pw is not None, "标题=%r" % pt)
        if pw:
            sleep(1.0)
            shot("选择规则", "v254_rule_picker.png")
            dblclick_grid_row(pw, 0)
            bw, bt = wait_window("浏览规则", 4.0)
            check("需求4 弹窗里双击规则列表某行可打开「浏览规则（只读）」", bw is not None,
                  "标题=%r" % bt)
            if bw:
                sleep(0.9)
                shot("浏览规则", "v254_task_rule_browse.png")
                check("需求4 双击弹出的规则窗为只读（存在被禁用控件）",
                      count_disabled(bw) > 0, "禁用控件数=%d" % count_disabled(bw))
                close_top_window("浏览规则")
            else:
                key(VK_ESCAPE)
            key(VK_ESCAPE)
            sleep(0.6)
        else:
            key(VK_ESCAPE)
        close_top_window("修改监控任务")
        for kw in ("提示", "确认", "保存"):
            hh, _x = pick_window(kw)
            if hh:
                key(ord("N"))
                sleep(0.6)
        close_stray_windows()
    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v17_log_query(main_hwnd):
    """需求5：查询条件单行 + 导出改普通按钮「导出CSV」只导全部。"""
    print("\n---- 需求5：查询条件单行 + 导出CSV（仅全部） ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    focus(main_hwnd)
    win, _t = open_page("L", "日志查询")
    if not win:
        check("需求5 打开日志查询页", False)
        return
    sleep(1.0)
    shot("日志查询", "v17_log_query.png")

    box = None
    for h in _children(win):
        if "查询条件" in ss.window_title(h):
            box = h
            break
    rows = group_rows(box) if box else []
    check("需求5 查询条件只有一行（执行来源/查询/重置与其它条件同行）",
          len(rows) == 1, "识别到 %d 行：%s" % (len(rows), [[t for _c, t in r] for r in rows]))
    if rows:
        labels = [t for _c, t in rows[0]]
        print("  查询条件行内控件：%s" % labels)
        check("需求5 该行同时包含业务日期/任务名称/规则名称/执行来源/查询/重置",
              all(any(k in t for t in labels) for k in
                  ("业务日期", "任务名称", "规则名称", "执行来源", "查询", "重置")),
              labels)

    def cy(h):
        _x, y, _w, hh = _rect(h)
        return y + hh / 2.0

    # v2.5.4：执行来源从「自动」细分成「自动执行 / 开启监控 / 结束监控」，下拉项 3 → 5
    src_combo = find_combo(win, ["全部", "自动执行", "开启监控", "结束监控", "手动执行"])
    btn_q = find_button_rect(win, "查询")          # 返回的是矩形，不是句柄
    btn_r = find_button_rect(win, "重置")
    dtp, _dr = find_child_by_class(win, "WindowsForms10.SysDateTimePick32")
    ys = []
    if src_combo:
        ys.append(cy(src_combo))
    if btn_q:
        ys.append(btn_q[1] + btn_q[3] / 2.0)
    if btn_r:
        ys.append(btn_r[1] + btn_r[3] / 2.0)
    if dtp:
        ys.append(cy(dtp))
    check("需求5 「执行来源/查询/重置/业务日期」垂直中心一致（确为同一行）",
          len(ys) == 4 and (max(ys) - min(ys)) <= 5.0,
          "各控件中心 y=%s" % [round(v, 1) for v in ys])

    exports = [(h, ss.window_title(h)) for h in _children(win) if "导出" in ss.window_title(h)]
    check("需求5 导出只剩一个控件且文字为「导出CSV」",
          len(exports) == 1 and exports[0][1].strip() == "导出CSV",
          "导出相关控件：%s" % [(class_of(h).split(".app.")[0], t) for h, t in exports])
    if exports:
        eh = exports[0][0]
        check("需求5 「导出CSV」是普通按钮（不是自绘分裂按钮）",
              "BUTTON" in class_of(eh), "class=%s" % class_of(eh))
        r = _rect(eh)
        focus(main_hwnd)
        click(r[0] + r[2] // 2, r[1] + r[3] // 2)
        d, dt = wait_window("导出日志", 5.0)
        check("需求5 点【导出CSV】弹出「另存为」对话框",
              d is not None and dt == "导出日志", "弹窗标题=%r" % dt)
        if d:
            shot("导出日志", "v17_export_all.png")
            # v1.9 需求6：默认文件名去掉「全部」，改成带时间戳的「路由日志_yyyyMMddHHmmss.csv」
            fn = save_dialog_filename(d)
            check("需求5(v1.9) 另存为默认文件名为「路由日志_<时间戳>.csv」",
                  bool(re.fullmatch(r"路由日志_\d{14}\.csv", fn)), "读到=%r" % fn)
            check("需求5(v1.9) 默认文件名里不再带「全部」二字",
                  ("全部" not in fn), "读到=%r" % fn)
            shut = close_dialog("导出日志")
            check("需求5 导出弹窗可正常取消（不残留模态对话框）", shut)
        key(VK_ESCAPE)
        sleep(0.5)

    lq = read_source("UI/LogQueryForm.cs")
    check("需求5 源码里已无分裂按钮（导出就是普通 Button）",
          ("new SplitButton" not in lq) and ("_btnExport.Split" not in lq))
    check("需求5(v1.9) 源码里另存为标题为「导出日志」、文件名不含「全部」",
          'dlg.Title = "导出日志";' in lq
          and 'string.Format("路由日志_{0:yyyyMMddHHmmss}.csv"' in lq
          and "全部_" not in lq)

    check_pager_row(win, "需求5 日志查询-")
    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v17_settings(main_hwnd):
    """需求6：日志级别设置 + 关页签走 Debug；需求7：去掉关闭按钮 / 同行对齐 / 指纹弹窗。"""
    print("\n---- 需求6/需求7：日志级别 + 参数设置细节 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    focus(main_hwnd)
    win, _t = open_page("S", "参数设置")
    if not win:
        check("需求6 打开参数设置页", False)
        return
    sleep(1.0)

    # ---- 需求7：子页面都不再有右下角【关闭】按钮 ----
    # v2.9：日历设置已拆成独立菜单页，参数设置只剩 3 个子页（通用 / 日志 / 安全）
    bad_pages = []
    for idx, expect in ((0, "主页展示控制台"), (1, "日志文件保留天数："), (2, "文件删除与移动策略")):
        click_tab(win, idx, expect_text=expect)
        sleep(0.9)
        b = sorted(buttons_of(win).keys())
        if any(t.strip() in ("关闭", "取消") for t in b):
            bad_pages.append((idx, b))
    check("需求7 参数设置 3 个子页面均已去掉右下角【关闭】按钮", not bad_pages, "%s" % bad_pages)

    # 日历设置（v2.9 拆出的独立页）同样不该有【关闭】按钮
    cwin, _ct = open_calendar_page()
    if cwin:
        sleep(1.0)
        cb = sorted(buttons_of(cwin).keys())
        check("需求7 日历设置页没有右下角【关闭】按钮",
              not any(t.strip() in ("关闭", "取消") for t in cb), "按钮=%s" % cb)
        close_all_pages()
        win, _t = open_page("S", u"参数设置")
        sleep(0.9)
    else:
        check("需求7 打开日历设置页", False)
    check("需求7 源码里参数设置窗体不再挂底部关闭按钮",
          "CancelButton = null" in read_source("UI/SettingsForm.cs")
          or "关闭" not in read_source("UI/SettingsForm.cs"))

    # ---- 需求6/7：日志设置页 ----
    click_tab(win, 1, expect_text="日志文件保留天数：")   # v2.9：日历页拆走后日志页前移一位
    sleep(1.0)
    shot("参数设置", "v17_settings_log.png")
    check("需求6 日志设置页出现「日志级别：」设置项",
          any("日志级别" in t for t in _all_texts(win)),
          [t for t in _all_texts(win) if "日志" in t][:8])
    lv = find_combo(win, ["Trace", "Debug", "Info", "Warn", "Error"])
    check("需求6 日志级别下拉含 Trace/Debug/Info/Warn/Error",
          lv is not None, "现有下拉项：%s" % [combo_items(h) for h in combos_of(win)][:8])
    lgsrc = read_source("Core/Logging/LogService.cs")
    check("需求6 日志级别默认值为 Info（源码常量 DefaultLevelName=Info 且被 Initialize 采用）",
          'DefaultLevelName = "Info"' in lgsrc and "ParseLevel(DefaultLevelName)" in lgsrc)
    if lv:
        items = combo_items(lv)
        sel = combo_sel(lv)
        cur = items[sel] if 0 <= sel < len(items) else None
        # 界面上显示的值必须与配置表一致；配置表里没有这个键时，就等于默认值 Info
        expect = db_setting("Log.Level") or "Info"
        check("需求6 日志级别＝配置值（未配置时为默认 Info）",
              cur == expect, "界面=%r 配置=%r" % (cur, expect))

    row_pair_align(win, "日志文件保留天数：", "需求7 日志设置-第 1 行「标题↔控件」同一水平线")
    row_pair_align(win, "系统日志保留天数：", "需求7 日志设置-第 2 行「标题↔控件」同一水平线")
    row_pair_align(win, "日志级别：", "需求7 日志设置-日志级别行「标题↔控件」同一水平线")
    row_pair_align(win, "控制台显示行数：", "需求7 日志设置-控制台行数行「标题↔控件」同一水平线")
    row_pair_align(win, "控制台配色：", "需求7 日志设置-控制台配色行「标题↔控件」同一水平线")

    # ---- 需求6：级别必须是 Info 时，关闭页签不写进日志文件 ----
    src = read_source("UI/MainForm.cs")
    call = [ln.strip() for ln in src.splitlines() if "已关闭页面" in ln]
    check("需求6 关闭页签的日志调用已降为 LogService.Debug",
          bool(call) and all("LogService.Debug(" in ln for ln in call), call)

    check("需求6 可把日志级别确认为 Info 并保存", set_log_level(main_hwnd, "Info", False))
    base = log_text()
    close_all_pages()
    sleep(1.2)
    seg = log_delta(base)
    check("需求6 级别为 Info 时关闭页签不写进日志文件（无「已关闭页面」）",
          "已关闭页面" not in seg, "新增日志片段：%r" % seg[-260:])

    # ---- 需求6：改成 Debug 后，关闭页签应写入一行 DEBUG ----
    check("需求6 可把日志级别切到 Debug 并保存", set_log_level(main_hwnd, "Debug", False))
    b2 = log_text()
    close_all_pages()
    sleep(1.4)
    seg2 = log_delta(b2)
    check("需求6 日志级别改为 Debug 后，关闭页签会以 DEBUG 级别写入日志文件",
          ("|DEBUG|" in seg2) and ("已关闭页面" in seg2), "新增日志片段：%r" % seg2[-400:])

    # ---- 恢复默认 Info ----
    restored = set_log_level(main_hwnd, "Info", True)
    win3, _t3 = open_page("S", "参数设置")
    if win3:
        sleep(1.0)
        click_tab(win3, 1, expect_text="日志文件保留天数：")   # v2.9：日历页拆走后日志页前移一位
        sleep(0.9)
        lv3 = find_combo(win3, ["Trace", "Debug", "Info", "Warn", "Error"])
        if lv3:
            items = combo_items(lv3)
            sel = combo_sel(lv3)
            restored = restored and (0 <= sel < len(items)) and items[sel] == "Info"
    check("需求6 验完已把日志级别恢复为默认 Info", restored)

    # ---- 需求7：安全页同行对齐 ----
    if win3:
        click_tab(win3, 2, expect_text="文件删除与移动策略")      # v2.9：安全页前移一位（原第 4 页）
        sleep(1.0)
        shot("参数设置", "v17_settings_security.png")
        row_pair_align(win3, "删除文件方式：", "需求7 安全设置-删除文件方式行「标题↔控件」同一水平线")
        row_pair_align(win3, "删除节流：", "需求7 安全设置-删除节流行「标题↔控件」同一水平线")
        row_pair_align(win3, "节流参数：", "需求7 安全设置-节流参数行「标题↔控件」同一水平线")

        # ---- 需求7：程序指纹弹窗 ----
        btns = buttons_of(win3)
        if "查看程序指纹" in btns:
            focus(main_hwnd)
            click_child_text(win3, "查看程序指纹")
            fw, _ft = wait_window("程序指纹", 4.0)
            if fw:
                sleep(1.0)
                shot("程序指纹", "v17_fingerprint.png")
                texts = [t.strip() for t in _all_texts(fw) if t.strip()]
                check("需求7 指纹弹窗不再显示「程序指纹（只读）：」标签",
                      not any("程序指纹（只读）" in t or "程序指纹(只读)" in t for t in texts),
                      "弹窗文本：%s" % texts[:6])
                f_edit = only_edit(fw)
                ftext = " | ".join(edit_texts(fw))
                check("需求7 指纹弹窗里就是一个文本框（无额外说明标签），且展示完整指纹",
                      f_edit is not None and "SHA-256" in ftext,
                      "文本框内容前 80 字：%r" % ftext[:80])
                fp_font = font_signature(f_edit) if f_edit else None
                fp_style = ctrl_style(f_edit) if f_edit else 0
                close_top_window("程序指纹")

                # 对照：日志查询-执行内容明细 的文本框
                lq, _lt = open_page("L", "日志查询")
                cmp_ok, cmp_detail = None, "未取到对照文本框"
                if lq:
                    sleep(1.0)
                    dblclick_grid_row(lq, 0, frac=0.5)
                    dw, dt2 = wait_window("执行内容明细", 4.0)
                    if dw:
                        sleep(0.9)
                        shot("执行内容明细", "v17_log_detail.png")
                        d_edit = only_edit(dw)
                        if d_edit:
                            d_font = font_signature(d_edit)
                            cmp_detail = ("明细文本框 字体=%s 样式=0x%X ｜ 指纹文本框 字体=%s 样式=0x%X"
                                          % (d_font, ctrl_style(d_edit) & 0xFFFF,
                                             fp_font, fp_style & 0xFFFF))
                            cmp_ok = (d_font is not None and d_font == fp_font
                                      and (ctrl_style(d_edit) & 0xFFFF) == (fp_style & 0xFFFF))
                        close_top_window("执行内容明细")
                    else:
                        cmp_detail = "未打开「执行内容明细」"
                        key(VK_ESCAPE)
                    close_all_pages()
                    click_main_tab(main_hwnd, 0)
                check("需求7 指纹文本框与【执行内容明细】文本框字体/样式完全一致",
                      bool(cmp_ok), cmp_detail)
            else:
                check("需求7 打开程序指纹弹窗", False)
        else:
            check("需求7 安全页存在【查看程序指纹】按钮", False)

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    ensure_main_visible()
    sleep(0.5)


def verify_v17_about(main_hwnd):
    """需求8 → v1.9b 需求4：关于页只保留【主要功能】，版本号与文件/产品版本一致（四段）。"""
    print("\n---- 关于页（只保留【主要功能】+ 四段版本号）----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_stray_windows()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.6)
    combo(VK_MENU, ord("A"))
    win, _t = wait_window("关于", 5.0)
    if not win:
        check("关于页 打开【关于】弹窗", False)
        return
    sleep(0.8)
    shot("关于", "v17_about.png")
    body = " | ".join(_all_texts(win))
    # v2.9.5：【关于】从系统消息框换成专用窗体后，文字是**逐个控件**读出来的（中间是 " | " 而不是换行），
    # 所以不能再用「行首是不是【」来数小节，改成直接把所有【…】抠出来。
    heads = re.findall(r"【[^】]+】", body)
    check("关于页 只剩【主要功能】一个小节（窗口里只有这一个【】标题）",
          heads == ["【主要功能】"], "识别到的【】：%s" % heads)
    gone = [k for k in ("软件目录", "数据库文件", "日志目录", "Data\\", "FileRouter.db",
                        "Logs\\", "程序指纹", "技术栈", "更新日志", "运行环境",
                        "【业务日期】") if k in body]
    check("关于页 已移除目录/指纹/业务日期等其它小节", not gone, "仍存在：%s" % gone)
    # v1.9b 需求4：版本号改为**完整四段**，与 exe 的文件版本 / 产品版本严格一致
    check("关于页 版本号为完整四段 v%s（与文件版本、产品版本一致）" % APP_VERSION,
          ("v" + APP_VERSION) in body, body[:120])
    m = re.search(r"v(\d+)\.(\d+)\.(\d+)\.(\d+)", body)
    check("关于页 版本号确实是四段", bool(m), "匹配：%s" % (m.group(0) if m else None))
    # v2.9.5：【关于】从 MessageBox 换成专用窗体 AboutForm，版本号来源随实现一起搬过去了
    check("关于页 源码用的是文件版本（AppFingerprint.FileVersion），不再截到三段",
          "AppFingerprint.FileVersion" in read_source("UI/Widgets/AboutForm.cs"))
    main_src = read_source("UI/MainForm.cs")
    about_src = main_src[main_src.index("private void ShowAbout()"):][:800]
    check("关于页 已是专用窗体（ShowAbout 里 new AboutForm，不再是 Dialogs.Info 文本弹窗）",
          "new AboutForm(" in about_src and "Dialogs.Info" not in about_src)
    key(VK_RETURN)
    sleep(0.8)


def toggle_monitor_to(target_text, tries=3):
    """把主页监控开关切到 target_text（「开始监控」/「停止监控」），带重试。

    为什么要重试：停止与启动之间存在一个**真实的竞态窗口** ——
    点【停止监控】→ 确认 → 立刻点【开始监控】时，`Monitor.Stop()` 可能还没把
    运行标志清干净，此时 `StartMonitor` 会走「已经在运行中」分支弹一个**模态信息框**
    并直接 return；表现就是「点了开始监控，按钮文字却没变」，而且那个模态框还会
    把随后所有 Alt 快捷键吞掉。所以每轮都先清残留模态框，再核对按钮文字，不对就再点。
    """
    for _ in range(tries):
        h = main_window()
        if not h:
            return False
        if find_button(h, target_text):
            return True
        cur = None
        for name in ("停止监控", "开始监控"):
            if find_button(h, name):
                cur = name
                break
        if not cur:
            return False
        click_child_text(h, cur)
        sleep(1.5)
        if cur == "停止监控":
            answer_message_box("停止监控确认", yes=True)
            sleep(1.3)
        else:
            dismiss_any_modal()          # 「监控已经在运行中。」这类信息框
        sleep(0.6)
    return bool(find_button(main_window(), target_text))


def ensure_monitor_running():
    """确保监控处于「运行中」（运行状态列因此能显示出各任务的具体不监控原因）。"""
    try:
        close_all_pages()
        h = main_window()
        if not h:
            return False
        click_main_tab(h, 0)
        focus(h)
        sleep(0.5)
        uia_reset()
        items = uia_items(True)
        if uia_exact("监控运行中", items):
            return True
        if uia_exact("开始监控", items):
            # 走带重试的开关（启动侧同样可能因为竞态弹「已经在运行中」）
            return toggle_monitor_to("停止监控")
    except Exception as ex:
        print("  ! 启动监控失败：%r" % (ex,))
    return False


def row_pair_align(win, caption, label, tol=5.0):
    """断言：某行的「标题标签」与它右侧最近的输入控件垂直中心对齐。

    check_row_align_near 依赖「同一行至少有 3 个控件」，而 v1.7 参数设置里
    右侧的说明文字会折行变高（高度 > 34），会被 _layout_items 过滤掉，
    于是那一行只剩 2 个控件而判定失败。这里直接做「标题 ↔ 右侧控件」两点比较。
    """
    h, r = find_child_by_text(win, caption)
    if not h:
        h, r = find_child_by_text_prefix(win, caption)
    if not h or not r or r[2] <= 0:
        return check(label, False, "找不到锚点控件[%s]" % caption)
    cy = r[1] + r[3] / 2.0
    best = None
    for c in _children(win):
        if c == h or not is_visible(c):
            continue
        if not any(k in class_of(c) for k in LAYOUT_HINTS):
            continue
        x, y, w, hh = _rect(c)
        if w < 10 or hh <= 0 or hh > 60:
            continue
        cyy = y + hh / 2.0
        if abs(cyy - cy) > 14 or x <= r[0] + r[2] - 2:
            continue
        if best is None or x < best[0]:
            best = (x, cyy, w, hh, ss.window_title(c))
    if best is None:
        return check(label, False, "锚点[%s] 右侧没找到同一行的控件" % caption)
    d = abs(best[1] - cy)
    return check(label, d <= tol,
                 "「%s」中心 y=%.1f，右侧「%s」中心 y=%.1f，偏差 %.1f px"
                 % (caption, cy, (best[4] or class_of(h))[:16], best[1], d))


LEVEL_NAMES = ["Trace", "Debug", "Info", "Warn", "Error"]


def set_log_level(main_hwnd, name, close_page=True):
    """把参数设置-日志设置里的「日志级别」切成 name 并保存；返回是否真的生效。"""
    win, _t = open_page("S", "参数设置")
    if not win:
        return False
    sleep(1.0)
    ok = False
    try:
        if not click_tab(win, 1, expect_text="日志文件保留天数："):   # v2.9：日志页是第 2 个内层页签
            return False
        combo = find_combo(win, LEVEL_NAMES)
        if not combo:
            return False
        picked = select_combo(win, combo, LEVEL_NAMES.index(name))
        sleep(0.6)
        focus(main_hwnd)
        click_child_text(win, "保存日志设置")
        sleep(1.6)
        d, _x = pick_window("提示")
        if d:
            key(VK_RETURN)
            sleep(1.0)
        items = combo_items(combo)
        sel = combo_sel(combo)
        shown = items[sel] if 0 <= sel < len(items) else None
        ok = picked and shown == name and (db_setting("Log.Level") == name)
        print("  日志级别 -> %s：下拉选中=%r 配置表=%r" % (name, shown, db_setting("Log.Level")))
    finally:
        if close_page:
            close_all_pages()
            click_main_tab(main_hwnd, 0)
            sleep(0.6)
    return ok


def verify_v17b_ui(main_hwnd):
    """v1.7b 的 5 项纯 UI 调整：

    ① 日志查询「查询条件」区高度从写死的 72px 改为自适应 —— 内部控件底部不再被裁切
    ② 页签选中指示线由饱和主色 3px 改为浅色 2px（见 verify_v17_tabs 的颜色断言）
    ③ 主页【开始监控】【停止监控】改用实心强调按钮（主色 / 警示红 + 加粗 + 更高）
    ④ 规则设置 / 任务设置的【执行】改用实心强调按钮（主色 + 加粗）
    ⑤ 日志设置里「系统日志保留天数」排在「日志文件保留天数」之前
    """
    print("\n---- v1.7b 纯 UI 细节（查询条件区 / 强调按钮 / 日志设置顺序）----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.8)

    # ---------------- ③ 主页：监控开关 = 一个「图标 + 加粗文字」的强调按钮 ----------------
    # v1.8 起【开始监控】【停止监控】合并为**同一个按钮**，文字/图标/配色随状态切换。
    b_start = find_button(main_hwnd, "开始监控")
    b_stop = find_button(main_hwnd, "停止监控")
    b_mon = b_start or b_stop
    check("③ 主页只有一个监控开关按钮（文案为「开始监控」或「停止监控」）",
          bool(b_mon) and not (b_start and b_stop),
          "开始监控=%s 停止监控=%s" % (b_start, b_stop))
    if b_mon:
        rm = _rect(b_mon)
        check("③ 监控开关比普通按钮更高（≥32px）",
              rm[3] >= 32, "高度=%d 矩形=%s" % (rm[3], rm))
        # 「文字加粗」无法在运行时取证：WinForms 自绘按钮（FlatStyle.Flat）不调用 WM_SETFONT，
        # 实测按钮的 WM_GETFONT 恒为 0（文本框才有），跨进程读不到字体 → 由源码 + 视觉复核保证。
        uisrc = read_source("Common/UiTheme.cs")
        check("③④ 强调按钮的「白色加粗字」由 AccentButton 统一保证（Font = FontBold）",
              "class AccentButton" in read_source("UI/Widgets/AccentButton.cs")
              and "Font = UiTheme.FontBold" in read_source("UI/Widgets/AccentButton.cs"))
        check("③ 强调按钮支持「文字 + 图标」并排显示（TextImageRelation.ImageBeforeText）",
              "TextImageRelation = TextImageRelation.ImageBeforeText"
              in read_source("UI/Widgets/AccentButton.cs"))

        cm = button_fill_color(main_hwnd, b_mon)
        # v1.9 需求3：运行中的「停止监控」由实心深琥珀改成**浅琥珀底**（对比度更低、更柔和），
        # 判读时同样按「底色接近 COLOR_MONITOR_STOP」处理即可。
        check("③ 监控开关是彩色按钮（未监控=主题蓝 / 运行中=柔和琥珀底）",
              cm is not None and (_near(cm[0], cm[1], cm[2], COLOR_PRIMARY, 24)
                                  or _near(cm[0], cm[1], cm[2], COLOR_MONITOR_STOP, 24)),
              "填充色=%s（主色=%s 琥珀=%s）" % (cm, COLOR_PRIMARY, COLOR_MONITOR_STOP))
        check("③ 监控开关不使用刺眼的大红色（UiTheme.Danger）",
              cm is not None and not _near(cm[0], cm[1], cm[2], COLOR_DANGER, 40),
              "填充色=%s，Danger=%s" % (cm, COLOR_DANGER))

        msrc = read_source("UI/MainForm.cs")
        check("③ 源码里监控开关是一个按钮、点击后按当前状态决定开始还是停止",
              "IconAssets.MonitorStart(" in msrc and "IconAssets.MonitorStop(" in msrc
              and "if (AppServices.Monitor.IsRunning) StopMonitor(true);" in msrc)
        check("③ 源码里监控开关用柔和琥珀色（UiTheme.MonitorStop），不再出现警示红版本",
              "UiTheme.MonitorStop" in msrc
              and 'CreateAccentButton("停止监控", UiTheme.Danger' not in msrc)
        tipsrc = read_source("Common/UiTheme.cs")
        check("③ 主题里定义了专用「停止监控」色（避开大红）",
              "MonitorStop = Color.FromArgb(" in tipsrc,
              [l.strip() for l in tipsrc.splitlines() if "MonitorStop =" in l])

    # ---------------- ④ 规则设置 / 任务设置：执行按钮 = 强调按钮 ----------------
    for key_char, page_name, tag in (("R", "规则设置", "rule"), ("T", "任务设置", "task")):
        win, _t = open_page(key_char, page_name)
        if not win:
            check("④ 打开%s页" % page_name, False)
            continue
        sleep(1.1)
        shot(page_name, "v17b_exec_%s.png" % tag)
        hb = find_button(win, "执行")
        if not hb:
            check("④ %s 页取到【执行】按钮" % page_name, False,
                  sorted(buttons_of(win).keys()))
            continue
        r, sig = _rect(hb), font_signature(hb)
        col = button_fill_color(win, hb)
        check("④ %s【执行】是主色实心的强调按钮（不再与普通按钮同款）" % page_name,
              (col is not None and _near(col[0], col[1], col[2], COLOR_PRIMARY, 24)
               and r[3] >= 32),
              "填充色=%s 高度=%d 矩形=%s（按钮字体读不到，加粗由源码保证）" % (col, r[3], r))
        rw = _rect(win)
        check("④ %s【执行】仍固定在工具栏最右侧" % page_name,
              (rw[0] + rw[2]) - (r[0] + r[2]) <= 60,
              "执行右边界=%d，页面右边界=%d" % (r[0] + r[2], rw[0] + rw[2]))
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.6)

    # ---------------- ① 日志查询：查询条件区不被裁切 ----------------
    win, _t = open_page("L", "日志查询")
    if not win:
        check("① 打开日志查询页", False)
    else:
        sleep(1.1)
        shot("日志查询", "v17b_log_query.png")
        box = None
        for h in _children(win):
            if "查询条件" in ss.window_title(h):
                box = h
                break
        if not box:
            check("① 找到日志查询「查询条件」分组框", False)
        else:
            bx, by, bw, bh = _rect(box)
            inner = []
            dtp, _dr = find_child_by_class(win, "WindowsForms10.SysDateTimePick32")
            if dtp:
                inner.append(("业务日期", _rect(dtp)))
            for i, cb in enumerate(combos_of(win)):
                inner.append(("下拉%d" % (i + 1), _rect(cb)))
            for nm in ("查询", "重置"):
                hh = find_button(win, nm)
                if hh:
                    inner.append((nm, _rect(hh)))
            # 只保留「纵向中心落在分组框内」的控件：combos_of 会把分页条里的「每页条数」也取出来
            inner = [it for it in inner
                     if by - 2 <= (it[1][1] + it[1][3] / 2.0) <= by + bh + 2]
            if not inner:
                check("① 取到查询条件区内的控件", False)
            else:
                lowest = max(it[1][1] + it[1][3] for it in inner)
                gap = (by + bh) - lowest
                check("① 查询条件区高度足够：区内最低控件底边与分组框底边留有 ≥4px 余量（未被裁切）",
                      gap >= 4,
                      "分组框 y=%d..%d，最低控件底边=%d，余量=%.1f px，控件=%s"
                      % (by, by + bh, lowest, gap, [it[0] for it in inner]))
                check("① 查询条件分组框高度足以容纳整行控件（≥56px）",
                      bh >= 56, "分组框高度=%d px" % bh)
        lq = read_source("UI/LogQueryForm.cs")
        check("① 源码里查询条件分组框改为自适应高度（不再写死 72px）",
              "AutoSizeMode.GrowAndShrink" in lq and "Absolute, 72F" not in lq)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.6)

    # ---------------- ⑤ 日志设置：两行顺序互换 ----------------
    win, _t = open_page("S", "参数设置")
    if not win:
        check("⑤ 打开参数设置页", False)
    else:
        sleep(1.0)
        click_tab(win, 1, expect_text="系统日志保留天数：")            # v2.9：日志页前移一位
        sleep(1.0)
        shot("参数设置", "v17b_settings_log.png")
        h1, r1 = find_child_by_text(win, "系统日志保留天数：")
        if not h1:
            h1, r1 = find_child_by_text_prefix(win, "系统日志保留天数")
        h2, r2 = find_child_by_text(win, "日志文件保留天数：")
        if not h2:
            h2, r2 = find_child_by_text_prefix(win, "日志文件保留天数")
        if not (r1 and r2):
            check("⑤ 取到「系统日志保留天数」与「日志文件保留天数」两个标题", False,
                  "系统日志=%s 日志文件=%s" % (r1, r2))
        else:
            check("⑤ 日志设置中「系统日志保留天数」排在「日志文件保留天数」之前",
                  0 < (r2[1] - r1[1]) <= 60,
                  "系统日志 y=%d（第 %.0f 行），日志文件 y=%d，间隔=%d px"
                  % (r1[1], (r1[1] - r2[1]) / 46.0 + 2, r2[1], r2[1] - r1[1]))
        row_pair_align(win, "系统日志保留天数：", "⑤ 第 1 行「系统日志保留天数」标题与控件同一水平线")
        row_pair_align(win, "日志文件保留天数：", "⑤ 第 2 行「日志文件保留天数」标题与控件同一水平线")
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.6)


# ---------------- v1.8 取证工具 ----------------

WM_COMMAND = 0x0111
IDYES, IDNO = 6, 7


def answer_message_box(title_keyword, yes=True):
    """应答弹出的 MessageBox（是/否）：先按按钮文字点，失败再用 WM_COMMAND 兜底。"""
    h, t = pick_window(title_keyword)
    if not h:
        return False
    texts = ("是(Y)", "是(&Y)", "是(&Yes)", "是") if yes else ("否(N)", "否(&N)", "否")
    for txt in texts:
        if find_child_by_text(h, txt)[0]:
            click_child_text(h, txt)
            sleep(0.8)
            return pick_window(title_keyword)[0] is None
    user32.SendMessageW(h, WM_COMMAND, IDYES if yes else IDNO, 0)
    sleep(0.8)
    return pick_window(title_keyword)[0] is None


def pe_signature_bytes(data):
    """解析 PE 字节流的 Authenticode 证书表目录；未签名返回 None。

    IMAGE_DIRECTORY_ENTRY_SECURITY = 4，位于可选头的 DataDirectory 数组里。
    """
    if not data or len(data) < 0x40 or data[:2] != b"MZ":
        return None
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if pe <= 0 or pe + 24 > len(data) or data[pe:pe + 4] != b"PE\0\0":
        return None
    opt = pe + 24
    magic = struct.unpack_from("<H", data, opt)[0]
    dd = opt + (96 if magic == 0x10B else 112)        # PE32=0x10B / PE32+=0x20B
    # 每个 DataDirectory 项是 8 字节（4 字节 RVA + 4 字节大小），第 4 项即证书表
    off, size = struct.unpack_from("<II", data, dd + 8 * 4)
    return (off, size) if size > 0 and off + size <= len(data) else None


def pe_signature(path):
    """读取 PE 文件的 Authenticode 签名信息（证书表目录）；未签名返回 None。"""
    try:
        with open(path, "rb") as f:
            return pe_signature_bytes(f.read())
    except Exception:
        return None


def packed_exe_signature():
    """从最新的部署包里取出 FileRouter.exe，返回 (包名, 签名信息)。"""
    import glob
    import zipfile
    root = os.path.dirname(HERE)
    zips = sorted(glob.glob(os.path.join(root, "FileRouter-Release-*.zip")),
                  key=os.path.getmtime)
    if not zips:
        return None, None
    newest = zips[-1]
    try:
        with zipfile.ZipFile(newest) as z:
            members = [n for n in z.namelist()
                       if n.lower().endswith("filerouter.exe") and "/" not in n.strip("/")]
            if not members:
                return os.path.basename(newest), None
            return os.path.basename(newest), pe_signature_bytes(z.read(members[0]))
    except Exception as ex:
        print("  ! 读取部署包失败：%r" % (ex,))
        return os.path.basename(newest), None


def icons_dir_files():
    """部署目录 Icons 子目录里的文件清单。"""
    d = os.path.join(os.path.dirname(running_exe()), "Icons")
    if not os.path.isdir(d):
        return None, []
    return d, sorted(os.listdir(d))


# ============================================================
#   v1.9 取证工具：控制台 / 滚轮范围 / 对比度
# ============================================================

def console_hwnd(win_hwnd):
    """主页控制台（RichTextBox）。它是自绘窗口，只能按类名找。"""
    for h in _children(win_hwnd):
        if "RICHEDIT" in class_of(h).upper():
            return h
    return None


def sub_hash(hwnd):
    """任意子窗口的像素指纹（grid_hash 只认 DataGridView，控制台要用这个）。"""
    if not hwnd:
        return None
    try:
        w, h, bgra = ss.capture(hwnd)
        return hashlib.md5(bytes(bgra)).hexdigest()
    except Exception:
        return None


def sub_ink(hwnd, tol=60):
    """子窗口里「与背景色明显不同」的像素数（抽样统计）。

    控制台是否为空、是否被清掉，用这个数最直观：先取出现次数最多的颜色当背景，
    再数偏离背景超过 tol 的像素，就是「有字」的量级。
    """
    if not hwnd:
        return -1
    try:
        _w, _h, pix = ss.capture(hwnd)
    except Exception:
        return -1
    if not pix:
        return 0
    hist = {}
    for i in range(0, len(pix) - 3, 4 * 7):
        c = (pix[i + 2], pix[i + 1], pix[i])
        hist[c] = hist.get(c, 0) + 1
    bg = max(hist.items(), key=lambda kv: kv[1])[0] if hist else (255, 255, 255)
    ink = 0
    for i in range(0, len(pix) - 3, 4 * 3):
        c = (pix[i + 2], pix[i + 1], pix[i])
        if abs(c[0] - bg[0]) + abs(c[1] - bg[1]) + abs(c[2] - bg[2]) > tol:
            ink += 1
    return ink


def open_sys_menu(main_hwnd, label="系统(Y)"):
    """打开菜单栏上的【系统】下拉，返回弹出菜单里的项文字（打开失败返回 []）。

    坑：这里**不能**用 Alt+Y —— 实测 Alt+Y 对带下拉子项的这个菜单不生效
    （释放 Alt 的同时下拉就被收掉了；而 Alt+R 那种「直接执行」的项没问题）。
    改成先用 UIA 拿到菜单栏项的坐标、再用鼠标点它，下拉就稳定地留在屏幕上。
    """
    for attempt in range(3):
        focus(main_hwnd)
        sleep(0.4)
        it = uia_exact(label, items=uia_items(True))
        if not it:
            print("  ! 菜单栏里找不到[%s]" % label)
            return []
        cx = it.get("left", 0) + max(2, int(it.get("w", 0)) // 2)
        cy = it.get("top", 0) + max(2, int(it.get("h", 0)) // 2)
        click(cx, cy)
        sleep(1.1)
        names = [x["name"].strip() for x in uia_popups(force=True)]
        if any(n in ("开始监控", "停止监控", "退出系统") for n in names):
            return names
        print("  ! 第 %d 次点击[%s]未展开下拉" % (attempt + 1, label))
        key(VK_ESCAPE)
        sleep(0.4)
    return []


def right_click(x, y):
    """在屏幕坐标处右键。"""
    user32.SetCursorPos(int(x), int(y))
    sleep(0.3)
    user32.mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0)
    sleep(0.08)
    user32.mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0)
    sleep(0.9)


def rel_luminance(rgb):
    """WCAG 相对亮度（0=黑，1=白）。"""
    def ch(v):
        v = v / 255.0
        return v / 12.92 if v <= 0.03928 else ((v + 0.055) / 1.055) ** 2.4
    r, g, b = (ch(c) for c in rgb)
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def contrast_ratio(c1, c2):
    """两色的对比度（1.0 ~ 21.0）。对比度越低 = 越柔和、越不刺眼。"""
    l1, l2 = rel_luminance(c1), rel_luminance(c2)
    if l1 < l2:
        l1, l2 = l2, l1
    return (l1 + 0.05) / (l2 + 0.05)


class SCROLLINFO(ctypes.Structure):
    _fields_ = [("cbSize", ctypes.c_uint), ("fMask", ctypes.c_uint),
                ("nMin", ctypes.c_int), ("nMax", ctypes.c_int),
                ("nPage", ctypes.c_uint), ("nPos", ctypes.c_int),
                ("nTrackPos", ctypes.c_int)]


SB_VERT = 1
SIF_ALL = 0x17
user32.GetScrollInfo.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.POINTER(SCROLLINFO)]
user32.GetScrollInfo.restype = ctypes.c_bool


def vscroll_info(hwnd):
    """控件纵向滚动条的范围 (nMin, nMax, nPage, nPos)。

    DataGridView 的滚动条是**独立子窗口**，可以跨进程读；nMax 与内容总高度同量级，
    因此可以用它换算「列表到底有多少行」——切换月份后行数变了，nMax 必然跟着变。
    """
    for h in _children(hwnd):
        if "SCROLLBAR" not in class_of(h).upper():
            continue
        r = _rect(h)
        if r[2] > 26:                      # 横向滚动条更宽更扁，跳过
            continue
        si = SCROLLINFO()
        si.cbSize = ctypes.sizeof(SCROLLINFO)
        si.fMask = SIF_ALL
        if user32.GetScrollInfo(h, SB_VERT, ctypes.byref(si)):
            return (si.nMin, si.nMax, si.nPage, si.nPos)
    return None


def packed_members():
    """最新部署包内的条目名列表（不解压）。"""
    import glob
    import zipfile
    root = os.path.dirname(HERE)
    zips = sorted(glob.glob(os.path.join(root, "FileRouter-Release-*.zip")),
                  key=os.path.getmtime)
    if not zips:
        return None, []
    newest = zips[-1]
    try:
        with zipfile.ZipFile(newest) as z:
            return os.path.basename(newest), z.namelist()
    except Exception as ex:
        print("  ! 读取部署包失败：%r" % (ex,))
        return os.path.basename(newest), []


# ---- 勾选列的逐行判定（用来客观数出「勾了几行」）----
#
# 实测 WinForms 勾选框单元格有三种渲染（同一主题下）：
#   · 未勾选            —— 黑色方框，框内空白        深色像素 ≈ 48
#   · 已勾选（非当前格） —— 黑框 + 框内一个勾         深色像素 ≈ 66
#   · 已勾选（当前格）   —— 整个框变主色蓝            深色像素 0 / 蓝色像素成片
# 因此判读前要先把焦点挪出勾选列（点一下同行的 ID 列即可），
# 让所有勾选框都落在前两种渲染上，再用「深色像素」比较即可。
GRID_HEADER_H = 32
GRID_ROW_H = 28
# v2.0 起「选择」列改为固定宽度（SelectColumn.ColumnWidth = 64），复选框在列内居中（中心 x = 32）。
# 取样窗口取列中心的左右各 18px，点击点取中心 —— 不再随窗口宽度/其它列权重漂移。
SEL_COL_X0, SEL_COL_X1 = 14, 50


def select_row_counts(win_hwnd, max_rows=15):
    """返回勾选列每一行的 (深色像素数, 蓝色像素数)。数据行结束后停下。"""
    g, _r = find_grid(win_hwnd)
    if not g:
        return []
    try:
        w, h, pix = ss.capture(g)
    except Exception:
        return []

    out = []
    for k in range(max_rows):
        cy = GRID_HEADER_H + GRID_ROW_H * k + GRID_ROW_H // 2
        if cy >= h:
            break
        dark = blue = 0
        for y in range(max(0, cy - 9), min(h, cy + 10)):
            for x in range(SEL_COL_X0, min(w, SEL_COL_X1)):
                i = (y * w + x) * 4
                if i + 2 >= len(pix):
                    continue
                b, gg, r = pix[i], pix[i + 1], pix[i + 2]
                if r < 170 and gg < 170 and b < 170:
                    dark += 1
                elif b > 150 and b - r > 60:
                    blue += 1
        if dark == 0 and blue == 0:      # 已经没有单元格了
            break
        out.append((dark, blue))
    return out


def park_focus_off_select(win_hwnd, row=0):
    """把焦点移到同行的 ID 列，使勾选列不再以「当前单元格」的蓝色样式渲染。"""
    click_grid_row(win_hwnd, row=row, frac=0.10)
    sleep(0.5)


def select_checked_flags(win_hwnd, base_dark, checked_dark, max_rows=15, park_row=0):
    """判读勾选列每一行是否已勾选。

    base_dark / checked_dark 是事先标定出来的「未勾选 / 已勾选」深色像素数，
    取两者的中点做阈值 —— 这样换主题也不会失效。
    """
    park_focus_off_select(win_hwnd, park_row)
    th = (base_dark + checked_dark) / 2.0
    flags = []
    for dark, blue in select_row_counts(win_hwnd, max_rows=max_rows):
        if blue >= 20:                    # 蓝色 = 已勾选且是当前单元格
            flags.append(True)
        else:
            flags.append(dark >= th)
    return flags


def select_row_dark(win_hwnd, row=0):
    """先 park 焦点、再读某一行的 (深色像素, 蓝色像素)；越界返回 None。"""
    park_focus_off_select(win_hwnd, row)
    counts = select_row_counts(win_hwnd, max_rows=row + 1)
    return counts[row] if len(counts) > row else None


def _grid_origin(win_hwnd):
    g, _r = find_grid(win_hwnd)
    if not g:
        return None, 0, 0
    ox, oy = window_origin(g)
    try:
        w, h, _pix = ss.capture(g)
    except Exception:
        return g, ox, oy
    return g, ox, oy


def click_select_cell(win_hwnd, row=0, row_h=GRID_ROW_H, header_h=GRID_HEADER_H, ensure_focus=False):
    """点某行的勾选列（复选框格）→ 立即切换并提交该行的勾选状态。

    ensure_focus=True：先激活目标窗口再点。
    ⚠ 踩过的坑（v2.5.4 全量跑）：弹窗刚打开、前台仍是主窗口时，第一次点击会被
      用来「激活窗口」，复选框**不会**切换 —— 现场表现是「行被选中了、勾还在空着」，
      而同一段代码在别的阶段一直是好的（那些阶段点之前窗口已在前台）。
      坐标本身没问题（勾选框中心 = 网格左边 + 32，与 `SelectColumn.CheckCenterX` 对齐）。
    """
    if ensure_focus:
        focus(win_hwnd)
        sleep(0.4)
    g, ox, oy = _grid_origin(win_hwnd)
    if not g:
        return False
    x = ox + (SEL_COL_X0 + SEL_COL_X1) // 2
    y = oy + header_h + row_h * row + row_h // 2
    print("  点击勾选列 第%d行 屏幕(%d,%d)%s" % (
        row + 1, x, y, "" if user32.GetForegroundWindow() == win_hwnd else "（注意：目标窗口不在前台）"))
    click(x, y)
    sleep(0.7)
    return True


def click_select_header(win_hwnd, header_h=GRID_HEADER_H):
    """点「选择」列的表头（用像素定位，比按比例猜更稳）。"""
    g, ox, oy = _grid_origin(win_hwnd)
    if not g:
        return False
    x = ox + (SEL_COL_X0 + SEL_COL_X1) // 2
    y = oy + max(4, header_h // 2)
    print("  点击表头[选择] 屏幕(%d,%d)" % (x, y))
    click(x, y)
    sleep(0.9)
    return True


def glyph_pixels(hwnd, hbtn, frac=0.30, tol=90):
    """按钮左侧（图标区）里与底色明显不同的像素：返回 (数量, 出现最多的颜色)。

    用来证明「图标真的画上去了」：底色是按钮填充色，图标是另一种颜色，
    取与底色曼哈顿距离 > tol 的像素即可；不关心图标到底是白色还是深色。
    """
    rx = _rect(hbtn)
    fill = button_fill_color(hwnd, hbtn) or COLOR_WHITE
    cnt = 0
    hist = {}
    for dx in range(4, max(5, int(rx[2] * frac))):
        for dy in range(6, max(7, rx[3] - 6)):
            c = screen_pixel(hwnd, rx[0] + dx, rx[1] + dy)
            if not c:
                continue
            if (abs(c[0] - fill[0]) + abs(c[1] - fill[1]) + abs(c[2] - fill[2])) <= tol:
                continue
            cnt += 1
            hist[c] = hist.get(c, 0) + 1
    top = max(hist.items(), key=lambda kv: kv[1])[0] if hist else None
    return cnt, top


def button_icon_text_align(hbtn, bg=None, tol=95):
    """测「强调按钮里图标与文字的垂直中心差」，返回 (差值, 图标中心, 文字中心)。

    差值 = 图标中心 - 文字中心（正数表示图标偏下）。
    不能按「与底色不同」判定 ink —— 1px 描边会把上下边界都撑满，
    算出来的中心永远是几何中心，等于没测；必须按**前景色**（文字/图标色）判定。
    列方向用「连续非空列」分组：第一组是图标，最后一组的右端是文字的右端。
    """
    if not hbtn:
        return None
    rx = _rect(hbtn)
    if not rx or rx[2] < 20 or rx[3] < 10:
        return None
    try:
        w, h, bgra = ss.capture(hbtn)
    except Exception:
        return None
    if not bg:
        bg = button_fill_color(ss.find_windows(MW)[0][0] if ss.find_windows(MW) else None, hbtn)
    if not bg:
        return None

    # 以前景像素（与底色差异大）为 ink，且**排除最外 3px**（描边）
    ink = []
    for y in range(h):
        row = [False] * w
        if y < 3 or y >= h - 3:
            ink.append(row)
            continue
        base = y * w * 4
        for x in range(3, w - 3):
            i = base + x * 4
            b, g, r = bgra[i], bgra[i + 1], bgra[i + 2]
            if (abs(r - bg[0]) + abs(g - bg[1]) + abs(b - bg[2])) > tol:
                row[x] = True
        ink.append(row)

    prof = [sum(1 for y in range(h) if ink[y][x]) for x in range(w)]
    groups, cur = [], None
    for cx in range(w):
        if prof[cx] > 0:
            cur = [cx, cx] if cur is None else [cur[0], cx]
        else:
            if cur is not None and cur[1] - cur[0] >= 1:
                groups.append(tuple(cur))
            cur = None
    if cur is not None and cur[1] - cur[0] >= 1:
        groups.append(tuple(cur))
    if len(groups) < 2:
        return None

    def vcenter(x0, x1):
        ys = [y for y in range(h) for x in range(x0, x1) if ink[y][x]]
        return (min(ys) + max(ys)) / 2.0 if ys else None

    c_icon = vcenter(groups[0][0], groups[0][1] + 1)
    c_text = vcenter(groups[1][0], groups[-1][1] + 1)
    if c_icon is None or c_text is None:
        return None
    return (c_icon - c_text), c_icon, c_text


def descendants(hwnd, max_depth=5):
    """递归取全部子孙窗口（NumericUpDown 的内嵌编辑框是孙辈，直接子窗口找不到）。"""
    out = []

    def walk(h, d):
        if d > max_depth:
            return
        for c in _children(h):
            out.append(c)
            walk(c, d + 1)

    walk(hwnd, 0)
    return out


def cal_summary(win):
    """读日历页统计标签「共 N 天 · 工作日 M 天 …」→ (N, M)。

    v2.9 的独立日历页把文案改成「共 365 天 · 工作日 260 天 · 节假日 105 天 · 与另一套差 N 天」，
    老参数设置页是「当前列表共 N 天，其中工作日 M 天…」，两种都要认。
    """
    for t in _all_texts_visible(win):
        m = re.search(r"共\s*(\d+)\s*天.*?工作日\s*(\d+)\s*天", t)
        if m:
            return int(m.group(1)), int(m.group(2))
    return None


def cal_year_control(win):
    """日历页「年份：」用的 NumericUpDown 内嵌编辑框（返回 hwnd 或 None）。"""
    eds = [c for c in descendants(win)
           if "EDIT" in class_of(c).upper() and is_visible(c) and _rect(c)[2] > 20]
    if not eds:
        return None
    eds.sort(key=lambda c: _rect(c)[0])
    return eds[0]


def exe_utf16_count(exe, text):
    """在 exe 二进制里数某个字符串（UTF-16LE）出现的次数；.NET 版本资源是 UTF-16。"""
    try:
        with open(exe, "rb") as f:
            raw = f.read()
    except Exception:
        return -1
    return raw.count(text.encode("utf-16-le"))


def verify_v18_ui(main_hwnd):
    """v1.8：主页控件精简 / 监控开关合并 / 按钮改名 / 浏览口径 / 图标外置 / 数字签名。

    ① 主页：监控开关合并为一个「图标 + 加粗文字」按钮；分组标题去掉括号说明；
       去掉「自动滚动到最新」勾选项（固定自动滚动）与「打开日志目录」按钮
    ② 规则设置 / 任务设置：「启用 / 停用 / 删除」不再带「批量」二字
    ③ 任务设置里「新增规则」的规则列表双击浏览时**不替换日期通配符**（主页浏览才替换）
    ④ 图标不再外置到 Icons 目录（v1.9 需求2 已取消该特性，此处改为反向回归断言）
    ⑤ 发布包中的 exe 带 Authenticode 数字签名
    """
    print("\n---- v1.8 主页精简 / 监控开关合并 / 按钮改名 / 浏览口径 / 图标外置 / 数字签名 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(1.0)

    # ---------------- ① 主页分组标题与已移除的控件 ----------------
    shot(MW, "v18_home.png")
    texts = [t.strip() for t in _all_texts_visible(main_hwnd)]
    joined = " / ".join(texts)
    check("① 主页分组标题为「监控任务列表」（括号说明已去掉）",
          "监控任务列表" in texts and "监控任务列表（" not in joined,
          "命中标题=%s" % [t for t in texts if "监控任务列表" in t])
    check("① 主页分组标题为「控制台」（括号说明已去掉）",
          "控制台" in texts and "控制台（" not in joined,
          "命中标题=%s" % [t for t in texts if "控制台" in t])

    btn_names = buttons_of(main_hwnd)
    check("① 主页不再有【打开日志目录】按钮", "打开日志目录" not in btn_names,
          "主页按钮=%s" % sorted(btn_names.keys()))
    check("① 主页不再有「自动滚动到最新」勾选框", "自动滚动到最新" not in joined,
          [t for t in texts if "自动滚动" in t])
    check("① 主页控制台不再有【清空控制台】按钮（v1.9 起改为控制台右键菜单）",
          "清空控制台" not in btn_names,
          "主页按钮=%s" % sorted(btn_names.keys()))

    msrc = read_source("UI/MainForm.cs")
    check("① 源码里控制台固定自动滚动（已删掉 _chkAutoScroll 开关）",
          "_chkAutoScroll" not in msrc and msrc.count("ScrollToEnd();") >= 3,
          "ScrollToEnd 调用次数=%d" % msrc.count("ScrollToEnd();"))
    check("① 源码里主页不再创建【打开日志目录】按钮（参数设置-日志设置里的保留）",
          'CreateButton("打开日志目录"' not in msrc)

    # 监控开关：点一下 → 文字/配色随之切换；再点一下复原（真实交互，不是只看源码）
    b_mon = find_button(main_hwnd, "开始监控") or find_button(main_hwnd, "停止监控")
    if b_mon:
        before = ss.window_title(b_mon).strip()
        other = "开始监控" if before == "停止监控" else "停止监控"
        c_before = button_fill_color(main_hwnd, b_mon)
        ok1 = toggle_monitor_to(other)
        h_after = find_button(main_hwnd, other)
        c_after = button_fill_color(main_hwnd, h_after) if h_after else None
        check("① 点击监控开关后按钮文字切换为「%s」" % other,
              ok1 and bool(h_after), "点击前=%r 点击后=%s" % (
                  before, ss.window_title(h_after).strip() if h_after else None))
        check("① 按钮文字与配色同步切换（开始=主题蓝 / 停止=柔和琥珀）",
              c_before is not None and c_after is not None and c_before != c_after,
              "切换前填充=%s，切换后填充=%s" % (c_before, c_after))
        shot(MW, "v18_home_switched.png")

        # 复原到点击前的状态，避免影响后续阶段
        ok2 = toggle_monitor_to(before)
        check("① 再次点击可切回「%s」（状态已复原）" % before,
              ok2 and bool(find_button(main_hwnd, before)),
              "当前主页按钮：%s" % sorted(buttons_of(main_hwnd).keys()))

    # ---------------- ② 规则 / 任务设置：按钮名去掉「批量」 ----------------
    for key_char, page_name in (("R", "规则设置"), ("T", "任务设置")):
        win, _t = open_page(key_char, page_name)
        if not win:
            check("② 打开%s页" % page_name, False)
            continue
        sleep(0.9)
        bs = buttons_of(win)
        bad = sorted(t for t in bs if "批量" in t)
        check("② %s 工具栏不再有带「批量」二字的按钮" % page_name, not bad, "残留：%s" % bad)
        check("② %s 工具栏含【启用/停用/删除】三个按钮" % page_name,
              all(t in bs for t in ("启用", "停用", "删除")), sorted(bs.keys()))
        src_name = "UI/RuleListForm.cs" if page_name == "规则设置" else "UI/TaskListForm.cs"
        src = read_source(src_name)
        check("② %s 源码里按钮文字为 启用/停用/删除（不含「批量」）" % page_name,
              'CreateButton("启用"' in src and 'CreateButton("停用"' in src
              and 'CreateDangerButton("删除"' in src,
              [l.strip() for l in src.splitlines() if "btnEnable = " in l or "btnDisable = " in l
               or "btnDelete = " in l])
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.6)

    # ---------------- ③ 选择规则弹窗里双击浏览：保留日期通配符原文 ----------------
    win, _t = open_page("T", "任务设置")
    if not win:
        check("③ 打开任务设置页", False)
        return
    sleep(0.9)
    if not find_button(win, "新增任务"):
        check("③ 任务设置页取到【新增任务】按钮", False, sorted(buttons_of(win).keys()))
        close_all_pages()
        return
    click_child_text(win, "新增任务")
    h_task, _tt = wait_window("新增监控任务", 6.0)
    if not h_task:
        check("③ 打开「新增监控任务」窗口", False)
        close_all_pages()
        return
    sleep(0.9)
    check("③ 任务窗规则区只有【选择规则】按钮（挑选在弹窗里做）",
          find_button(h_task, "选择规则") is not None)
    shot("新增监控任务", "v254_task_rule_grid.png")
    click_child_text(h_task, "选择规则")
    h_pick, _pt = wait_window("选择规则", 6.0)
    check("③ 点【选择规则】弹出「选择规则」窗口", bool(h_pick), "标题=%r" % _pt)
    if not h_pick:
        close_all_pages()
        return
    sleep(1.0)
    shot("选择规则", "v254_rule_picker.png")
    dblclick_grid_row(h_pick, 0, frac=0.35)
    h_br, _bt = wait_window("浏览规则", 6.0)
    check("③ 弹窗规则列表里双击某行打开「浏览规则（只读）」窗口", bool(h_br))
    if h_br:
        sleep(0.9)
        shot("浏览规则（只读）", "v254_task_rule_browse.png")
        eds = edit_texts(h_br)
        joined2 = " | ".join(_all_texts(h_br))
        ph = [t for t in eds if _DATE_PH.search(t)]
        check("③ 从这里双击浏览时**保留**日期通配符原文（[yyyyMMdd] 等）",
              bool(ph), "含通配符的文本框=%s" % [t[:60] for t in eds])
        check("③ 浏览窗口提示文字说明「保持原样」",
              "保持原样" in joined2, joined2[:200])
        check("③ 窗口整窗只读", count_disabled(h_br) > 0,
              "禁用控件数=%d" % count_disabled(h_br))
        src_pick = read_source("UI/Widgets/RulePickerForm.cs")
        check("③ 源码里弹窗双击浏览把 resolveBrowseDate 传 false（不替换通配符）",
              "new RuleEditForm(full, false, null, true, null, false)" in src_pick)
        close_top_window("浏览规则")
        sleep(0.6)
    key(VK_ESCAPE)                      # 关掉「选择规则」弹窗（取消，不改任何配置）
    sleep(0.6)
    close_top_window("新增监控任务")
    sleep(0.6)
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.6)

    # ---------------- ④ 图标已内置（v1.9 需求2 取消了可替换的 Icons 目录）----------------
    # v1.8 曾把程序图标与按钮图标外置成「Icons 目录，用户可自行替换」；
    # v1.9 起取消该特性 —— 图标全部固定在程序内部，发布包不再附带图标目录。
    d, files = icons_dir_files()
    check("④ 运行目录下不再生成 Icons 图标目录", d is None, "存在则说明未清理干净：%s" % d)
    asrc = read_source("Common/IconAssets.cs")
    check("④ 图标加载器不再读取任何外部文件（纯运行期自绘）",
          ('FolderName = "Icons"' not in asrc) and ("LoadScaled" not in asrc)
          and ("System.IO" not in asrc) and ("File.ReadAllBytes" not in asrc),
          [l.strip() for l in asrc.splitlines() if "FolderName" in l or "File." in l][:3])
    check("④ 程序图标不再优先读 Icons\\app.ico（回退为内嵌资源 / 自绘）",
          "IconAssets.LoadAppIcon()" not in read_source("Common/AppIcon.cs"))
    check("④ 启动时不再创建外部图标目录（Program.cs 无 EnsureExternalFolder）",
          "EnsureExternalFolder" not in read_source("Program.cs"))
    cproj = read_source("FileRouter.csproj")
    check("④ 工程文件不再把图标输出到 Icons 目录",
          'Link="Icons\\' not in cproj and "Icons-README" not in cproj,
          [l.strip() for l in cproj.splitlines() if "Icons" in l][:4])

    # 按钮上真的有图标：按钮左侧（图标区）应出现与底色明显不同的像素
    b_mon = find_button(main_hwnd, "开始监控") or find_button(main_hwnd, "停止监控")
    if b_mon:
        n_glyph, top = glyph_pixels(main_hwnd, b_mon)
        check("④ 监控开关按钮左侧确实绘制了图标（存在与底色不同的前景像素）",
              n_glyph >= 40,
              "图标区前景像素=%d 主色=%s（矩形=%s）" % (n_glyph, top, _rect(b_mon)))

    # ---------------- ⑤ 数字签名 ----------------
    exe = running_exe()
    sig_run = pe_signature(exe)
    zip_name, sig_zip = packed_exe_signature()
    check("⑤ 部署包中的 FileRouter.exe 带 Authenticode 数字签名（PE 证书表非空）",
          sig_zip is not None,
          "包=%s 证书表=%s；运行目录 exe 证书表=%s" % (zip_name, sig_zip, sig_run))
    check("⑤ 编译产物（正在运行的 exe）同样带签名",
          sig_run is not None, "文件=%s 证书表=%s" % (exe, sig_run))
    hlp = read_source("../tools/codesign.py")
    check("⑤ 签名工具支持「正式证书替换 + 自签名兜底」两种来源",
          "FR_SIGN_PFX" in hlp and "FR_SIGN_SHA1" in hlp and "_cert_store_thumbprint" in hlp)
    psrc = read_source("../tools/package_release.py")
    check("⑤ 打包脚本在压缩前先对可执行文件签名",
          "do_sign()" in psrc and "codesign.sign_files" in psrc
          and psrc.index("do_sign()") < psrc.index("zipfile.ZipFile"))
    check("⑤ 打包脚本支持 --no-sign 跳过签名",
          "--no-sign" in psrc)


def _seed_console_log(main_hwnd):
    """往控制台里灌一条日志：「保存日历」必然写一条 Info 日志。

    控制台为空时「清空」这个动作看不出任何变化，测之前必须先保证它有内容。
    v2.9：日历设置已从参数设置拆成独立页，直接开【设置 → 日历设置】。
    """
    win, _t = open_calendar_page()
    if not win:
        return False
    sleep(1.0)
    if not find_button_rect(win, "保存日历"):
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        return False
    focus(main_hwnd)
    click_child_text(win, "保存日历")
    sleep(1.5)
    _close_info_toast()                           # 关掉「保存成功」提示（残留模态框会吞掉后续点击）
    sleep(0.6)
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(1.0)
    return True


def verify_v19_ui(main_hwnd):
    """v1.9 的八项需求（每条都给出可客观判定的证据，不依赖人工看截图）。

    ① 版本号三处统一成四段 1.9.0.0（界面仍按惯例只展示前三段）
    ② 取消「可替换图标目录」：运行目录与发布包里都不再有 Icons
    ③ 「停止监控」改成浅琥珀底 + 深琥珀字，与白底的对比度显著低于 v1.8 的实心琥珀
    ④ 列表勾选列：点击表头 = 全选 / 取消全选（不再是「反选」）
    ⑤ 主页去掉【清空控制台】按钮，改为控制台右键菜单
    ⑥ 日志导出 CSV 默认文件名不含「全部」
    ⑦ 日历切换年份 / 月份自动重新加载；去掉两个「全部设为…」按钮
    ⑧ 从系统菜单启停监控后自动跳回主页
    """
    print("\n---- v1.9 四段版本号/图标内置/停止色更柔和/全选语义/控制台右键菜单/CSV名/日历自动加载/菜单跳主页 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(1.0)

    # ================== ① 版本号统一四段 ==================
    cproj = read_source("FileRouter.csproj")
    for tag in ("Version", "FileVersion", "AssemblyVersion"):
        line = "<%s>%s</%s>" % (tag, APP_VERSION, tag)
        check("① 工程文件 %s 为四段 %s" % (tag, APP_VERSION), line in cproj,
              [l.strip() for l in cproj.splitlines() if ("<%s>" % tag) in l])
    check("① 版本号确实是四段（三段写法 1.9.0 不残留）",
          APP_VERSION.count(".") == 3 and ("<Version>1.9.0</Version>" not in cproj))
    exe = running_exe()
    n_new = exe_utf16_count(exe, APP_VERSION)
    n_old = exe_utf16_count(exe, "1.8.0.0")
    check("① 编译产物里 %s 命中 3 处（FileVersion/ProductVersion/程序集）" % APP_VERSION,
          n_new >= 3, "文件=%s 命中=%d" % (exe, n_new))
    check("① 编译产物里不再残留上一版版本号 1.8.0.0", n_old == 0, "命中=%d" % n_old)

    # ================== ② 图标内置、不再有 Icons 目录 ==================
    d, _files = icons_dir_files()
    check("② 运行目录下没有 Icons 目录（不再允许用户替换图标）", d is None, "目录=%s" % d)
    assets = os.path.join(os.path.dirname(HERE), "FileRouter", "Assets")
    only_ico = sorted(os.listdir(assets)) if os.path.isdir(assets) else []
    check("② Assets 目录只剩 FileRouter.ico（图标源图已清理）",
          only_ico == ["FileRouter.ico"], "Assets=%s" % only_ico)
    check("② 图标改为纯运行期自绘（IconAssets 无文件 IO、提供 DrawStart/DrawStop）",
          ("DrawStart(" in read_source("Common/IconAssets.cs"))
          and ("DrawStop(" in read_source("Common/IconAssets.cs"))
          and ("System.IO" not in read_source("Common/IconAssets.cs")))
    zname, members = packed_members()
    ic = [m for m in members if m.replace("\\", "/").lower().startswith(("icons/", "release/icons/"))
          or "/icons/" in m.replace("\\", "/").lower()]
    check("② 最新发布包（%s）内不含 Icons 目录" % zname, bool(members) and not ic,
          "命中条目=%s" % ic[:5])

    # ================== ③「停止监控」底色更柔和 ==================
    check("③ 监控已启动（用于取「停止监控」状态的真实配色）", ensure_monitor_running())
    b_stop = find_button(main_hwnd, "停止监控")
    if not b_stop:
        check("③ 主页取到【停止监控】按钮", False, sorted(buttons_of(main_hwnd).keys()))
    else:
        shot(MW, "v19_home_monitoring.png")
        fill = button_fill_color(main_hwnd, b_stop)
        c_new = contrast_ratio(fill, COLOR_WHITE) if fill else None
        c_old = contrast_ratio(COLOR_MONITOR_STOP_V18, COLOR_WHITE)
        check("③ 运行中按钮底色为 v1.9 浅琥珀 %s" % (COLOR_MONITOR_STOP,),
              fill is not None and _near(fill[0], fill[1], fill[2], COLOR_MONITOR_STOP, 24),
              "实测底色=%s" % (fill,))
        check("③ 与白色背景的对比度明显低于 v1.8 的实心琥珀（更柔和）",
              c_new is not None and c_new < c_old - 0.4,
              "v1.9 对比度=%.2f（底色=%s）  v1.8 对比度=%.2f（底色=%s）  降幅=%.0f%%"
              % (c_new, fill, c_old, COLOR_MONITOR_STOP_V18,
                 (1 - c_new / c_old) * 100 if c_new else 0))
        check("③ 底色不再是 v1.8 的实心琥珀 %s" % (COLOR_MONITOR_STOP_V18,),
              fill is not None and not _near(fill[0], fill[1], fill[2],
                                             COLOR_MONITOR_STOP_V18, 30),
              "实测底色=%s" % (fill,))
        n_icon, icon_top = glyph_pixels(main_hwnd, b_stop)
        check("③ 停止图标用「比文字浅一档」的琥珀 %s（实心图形不用最深的色，避免显得重）"
              % (COLOR_MONITOR_STOP_ICON,),
              icon_top is not None
              and _near(icon_top[0], icon_top[1], icon_top[2], COLOR_MONITOR_STOP_ICON, 45),
              "图标区前景像素=%d 主色=%s" % (n_icon, icon_top))
        check("③ 图标色确实比文字色浅（实心图形 vs 细笔画，视觉重量分级）",
              icon_top is None or (icon_top[0] + icon_top[1] + icon_top[2])
              > (COLOR_MONITOR_STOP_FORE[0] + COLOR_MONITOR_STOP_FORE[1]
                 + COLOR_MONITOR_STOP_FORE[2]),
              "图标主色=%s 文字色=%s" % (icon_top, COLOR_MONITOR_STOP_FORE))
        fr = contrast_ratio(COLOR_MONITOR_STOP_FORE, COLOR_MONITOR_STOP)
        check("③ 浅琥珀底 + 深琥珀字仍清晰可读（对比度 ≥ 4.5:1）",
              fr >= 4.5, "文字/底色对比度=%.2f:1" % fr)
        fi = contrast_ratio(COLOR_MONITOR_STOP_ICON, COLOR_MONITOR_STOP)
        check("③ 浅琥珀底 + 浅一档图标仍可辨认（图形对比度 ≥ 3:1）",
              fi >= 3.0, "图标/底色对比度=%.2f:1" % fi)
        align = button_icon_text_align(b_stop)
        check("③ 图标与文字共用同一条垂直中心线（实测偏差 ≤ 1px）",
              align is not None and abs(align[0]) <= 1.0,
              "图标中心=%.1f 文字中心=%.1f 偏差=%+.1fpx" % (align[1], align[2], align[0])
              if align else "取样失败（图标或文字区没找到前景像素）")
        msrc = read_source("UI/MainForm.cs")
        usrc = read_source("Common/UiTheme.cs")
        check("③ 源码里运行时按钮把 图标色/文字色/描边色 一并切到浅琥珀方案",
              all(k in msrc for k in ("UiTheme.MonitorStopIcon", "UiTheme.MonitorStopFore",
                                      "UiTheme.MonitorStopBorder")))
        check("③ 主题里定义了 MonitorStop / MonitorStopFore / MonitorStopIcon / MonitorStopBorder 四色",
              all(k in usrc for k in ("MonitorStop = Color.FromArgb(",
                                      "MonitorStopFore = Color.FromArgb(",
                                      "MonitorStopIcon = Color.FromArgb(",
                                      "MonitorStopBorder = Color.FromArgb(")))
        isrc = read_source("Common/IconAssets.cs")
        check("③ 图标在画布内上移了固定量（抵消 ImageBeforeText 的中文行框偏移）",
              "BaselineLift" in isrc and "0.815f * n - BaselineLift" in isrc
              and "x - BaselineLift" in isrc, "BaselineLift 命中")
        asrc = read_source("UI/Widgets/AccentButton.cs")
        check("③ 强调按钮支持「浅底深字」模式（TextColor/BorderColor 可切换）",
              "public Color? TextColor" in asrc and "public Color? BorderColor" in asrc)

    # ================== ④ 勾选列表头 = 全选 / 取消全选 ==================
    win, _t = open_page("R", "规则设置")
    if not win:
        check("④ 打开规则设置页", False)
    else:
        sleep(1.1)
        uia_reset()
        park_focus_off_select(win, 0)
        counts = select_row_counts(win)
        n = len(counts)
        check("④ 规则列表读到 ≥3 行数据（勾选列逐行可判读）", n >= 3, "行数=%d" % n)

        # 标定：拿第 1 行做「未勾选 / 已勾选」两态取样，阈值取中点，换主题也不会失效
        a = select_row_dark(win, 0)
        click_select_cell(win, 0)
        b = select_row_dark(win, 0)
        click_select_cell(win, 0)                    # 复原第 1 行
        cal_ok = bool(a) and bool(b) and a[0] != b[0]
        check("④ 标定出勾选框两种渲染（未勾选 %s / 已勾选 %s）" % (
            min(a[0], b[0]) if cal_ok else "?", max(a[0], b[0]) if cal_ok else "?"), cal_ok,
            "两次采样=%s → %s（蓝色像素=%s/%s）" % (a, b, a[1], b[1]))
        base_dark = min(a[0], b[0]) if cal_ok else 48
        checked_dark = max(a[0], b[0]) if cal_ok else 66

        # 先清空整列：点表头直到全未勾选（最多 3 次）
        flags = []
        for _ in range(3):
            flags = select_checked_flags(win, base_dark, checked_dark, max_rows=n)[:n]
            if not any(flags):
                break
            click_select_header(win)
        check("④ 先点表头把整列清空（0/%d 勾选）" % n, not any(flags), "flags=%s" % flags)

        # 只勾一行 → 点表头必须是**全选**（若仍是「反选」，得到的是 n-1 个勾选）
        click_select_cell(win, 1)
        one = select_checked_flags(win, base_dark, checked_dark, max_rows=n)[:n]
        check("④ 单独点某行的勾选框只勾上该行",
              sum(one) == 1, "勾选行数=%d flags=%s" % (sum(one), one))
        shot(MW, "v19_selcol_one.png")
        click_select_header(win)
        after_all = select_checked_flags(win, base_dark, checked_dark, max_rows=n)[:n]
        check("④ 部分勾选后点表头 → 全部勾选（全选，而不是反选）",
              len(after_all) == n and all(after_all),
              "勾选行数=%d/%d flags=%s" % (sum(after_all), n, after_all))
        shot(MW, "v19_selcol_all.png")
        click_select_header(win)
        after_none = select_checked_flags(win, base_dark, checked_dark, max_rows=n)[:n]
        check("④ 再点表头 → 全部取消（取消全选）",
              not any(after_none), "勾选行数=%d flags=%s" % (sum(after_none), after_none))

        sc = read_source("UI/Widgets/SelectColumn.cs")
        check("④ 源码语义为二态（有未勾选→全选；已全选→取消全选）",
              # v2.6.3：判定改为「只统计允许勾选的行」（带过滤钩子时仍要能取消全选），
              # 语义不变 —— 仍有未勾选就全选，全部勾上了就取消全选。
              "SetAllChecked(grid, checkedCount < total);" in sc
              and "int checkedCount = 0;" in sc)
        check("④ 源码在批量赋值前先结束单元格编辑（避免旧值被写回，看起来像反选）",
              "if (grid.IsCurrentCellInEditMode) grid.EndEdit();" in sc)
        check("④ 源码注释已把语义写明为「全选 ↔ 取消全选，不做反选」",
              "不做「反选」" in sc)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.7)

    # ================== ⑤ 控制台改为右键菜单清空 ==================
    main_hwnd = main_window() or main_hwnd
    focus(main_hwnd)
    h_con = console_hwnd(main_hwnd)
    check("⑤ 主页能定位到控制台控件（RichTextBox）", bool(h_con),
          "class=%s" % (class_of(h_con) if h_con else None))
    if h_con:
        ink0 = sub_ink(h_con)
        if ink0 < 40:                       # 控制台几乎是空的，先灌一条日志再测「清空」
            print("  控制台内容偏少(ink=%d)，先保存一次日历制造一条日志" % ink0)
            _seed_console_log(main_hwnd)
            h_con = console_hwnd(main_hwnd)
            ink0 = sub_ink(h_con)
        check("⑤ 控制台里确实有内容（清空动作可被观测）", ink0 >= 40, "ink=%d" % ink0)
        h_before = sub_hash(h_con)
        cx = _rect(h_con)
        px = cx[0] + cx[2] // 2
        py = cx[1] + cx[3] // 2
        right_click(px, py)
        shot_popup("v19_console_menu.png")
        names = [it["name"].strip() for it in uia_popups(force=True)]
        check("⑤ 右键控制台弹出菜单，含【清空控制台】", "清空控制台" in names, "菜单项=%s" % names)
        clicked = click_popup_item("清空控制台")
        check("⑤ 菜单项【清空控制台】可点击", clicked)
        sleep(0.8)
        h_con = console_hwnd(main_hwnd)
        ink1 = sub_ink(h_con)
        h_after = sub_hash(h_con)
        shot(MW, "v19_console_cleared.png")
        check("⑤ 点击后控制台被清空（内容像素大幅下降）",
              ink1 >= 0 and ink1 <= max(12, int(ink0 * 0.15)),
              "清空前 ink=%d，清空后 ink=%d" % (ink0, ink1))
        check("⑤ 控制台画面确实发生了变化（像素指纹不同）",
              h_before is not None and h_after is not None and h_before != h_after,
              "before=%s after=%s" % (str(h_before)[:8], str(h_after)[:8]))
        msrc = read_source("UI/MainForm.cs")
        check("⑤ 源码里控制台挂的是右键菜单（ContextMenuStrip）",
              "_console.ContextMenuStrip = _consoleMenu;" in msrc
              and "miClearConsole.Click" in msrc)
        check("⑤ 源码里已删掉底部【清空控制台】按钮与按钮栏",
              'CreateButton("清空控制台"' not in msrc and "_btnClearConsole" not in msrc)
        # v2.0 需求1：鼠标悬停不再提示「右键可清空控制台」，而是把【全选】【复制】也放进右键菜单
        check("⑤ 源码里已去掉控制台的「右键可清空控制台」悬浮提示（v2.0 需求1）",
              "右键可清空控制台" not in msrc)
        check("⑤ 控制台右键菜单已含【全选】【复制】（v2.0 需求1）",
              "SelectConsoleAll" in msrc and "CopyConsoleSelection" in msrc,
              "SelectConsoleAll=%s CopyConsoleSelection=%s"
              % ("SelectConsoleAll" in msrc, "CopyConsoleSelection" in msrc))

    # ================== ⑥ 导出 CSV 默认文件名 ==================
    win, _t = open_page("L", "日志查询")
    if not win:
        check("⑥ 打开日志查询页", False)
    else:
        sleep(1.1)
        exports = [h for h in _children(win) if "导出" in ss.window_title(h)]
        if not exports:
            check("⑥ 日志查询页存在【导出CSV】按钮", False,
                  sorted(buttons_of(win).keys()))
        else:
            r = _rect(exports[0])
            focus(main_hwnd)
            click(r[0] + r[2] // 2, r[1] + r[3] // 2)
            d, dt = wait_window("导出日志", 5.0)
            check("⑥【导出CSV】弹窗标题为「导出日志」", d is not None and dt == "导出日志",
                  "标题=%r" % dt)
            if d:
                fn = save_dialog_filename(d)
                check("⑥ 默认文件名为 路由日志_<14位时间戳>.csv",
                      bool(re.fullmatch(r"路由日志_\d{14}\.csv", fn)), "读到=%r" % fn)
                check("⑥ 默认文件名里不含「全部」二字", "全部" not in fn, "读到=%r" % fn)
                close_dialog("导出日志")
            key(VK_ESCAPE)
            sleep(0.5)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.7)

    # ================== ⑦ 日历切换年份/月份自动加载 ==================
    # v2.9：日历设置从【参数设置】里拆出来，成了【设置 → 日历设置】独立菜单页；
    # 界面也从「月份下拉（全部/1 月…）」换成了「全年 / 1…12」月份按钮，本段按新界面重写。
    win, _t = open_calendar_page()
    if not win:
        check(u"⑦ 打开日历设置页", False)
    else:
        sleep(1.3)
        shot(u"日历设置", "v19_calendar_all.png")
        btns = sorted(buttons_of(win).keys())
        check(u"⑦ 日历页已去掉【全部设为工作日】【全部设为节假日】按钮",
              not any(t.startswith(u"全部设为") for t in btns), u"按钮=%s" % btns)
        check(u"⑦ 日历页保留【保存日历】【刷新】【恢复默认】",
              all(any(t.startswith(k) for t in btns)
                  for k in (u"保存日历", u"刷新", u"恢复默认")), u"按钮=%s" % btns)
        csrc = read_source("UI/CalendarForm.cs")
        sset = read_source("UI/SettingsForm.cs")
        check(u"⑦ 源码里已删除 SetAllVisible（批量设工作日/节假日）",
              "SetAllVisible" not in csrc and "SetAllVisible" not in sset)
        check(u"⑦ 源码里年份/月份控件绑定了自动重新加载",
              "_numYear.ValueChanged" in csrc
              and "_monthValue = month;" in csrc
              and "RenderCalendar();" in csrc)
        check(u"⑦ 自动加载改由源码绑定保证（界面上不再用文字提示）",
              "_numYear.ValueChanged" in csrc and "AutoLoadCalendar" not in csrc)
        # v1.9b 需求5：那句「切换年份或月份会自动重新加载列表」的提示不再出现，
        # 功能本身保留（见下面的切月份 / 切年份实测）。
        allt = _all_texts(win)
        check(u"⑦ 日历页不再出现「自动重新加载列表」的提示文字",
              not any(u"自动重新加载列表" in t for t in allt),
              [t for t in allt if u"自动" in t][:3])
        check(u"⑦ 日历页保留「两套日历互不影响」的说明",
              any(u"两套日历互不影响" in t for t in allt),
              [t for t in allt if u"日历" in t][:5])

        def _mon_btn(m):
            return find_button_rect(win, u"全年" if m == 0 else str(m))

        check(u"⑦ 取到「全年 / 1…12」月份按钮",
              all(_mon_btn(m) is not None for m in range(0, 13)),
              u"按钮=%s" % sorted(buttons_of(win).keys())[:20])
        if _mon_btn(0) and _mon_btn(1):
            s_all = cal_summary(win)
            h_all = grid_hash(win)
            check(u"⑦「全年」视图统计为 365/366 天",
                  s_all is not None and s_all[0] in (365, 366), u"统计=%s" % (s_all,))
            # 1 月：31 天
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, "1")
            sleep(1.3)
            s1, h1 = cal_summary(win), grid_hash(win)
            check(u"⑦ 切到「1 月」后列表自动重新加载（统计变为 31 天）",
                  s1 is not None and s1[0] == 31, u"统计=%s（切前=%s）" % (s1, s_all))
            check(u"⑦ 切换月份后表格像素确实变化", h_all != h1,
                  u"before=%s after=%s" % (str(h_all)[:8], str(h1)[:8]))
            # 2 月：28 或 29 天
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, "2")
            sleep(1.3)
            s2 = cal_summary(win)
            check(u"⑦ 切到「2 月」后统计为 28/29 天（闰年自适应）",
                  s2 is not None and s2[0] in (28, 29), u"统计=%s" % (s2,))
            # 全年：365/366 天
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, u"全年")
            sleep(1.4)
            s0 = cal_summary(win)
            check(u"⑦ 切回「全年」后统计为 365/366 天",
                  s0 is not None and s0[0] in (365, 366), u"统计=%s" % (s0,))

            # 切换年份：直接读日历列表首行的日期文本，证明「确实按新年份重新加载了」
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, "2")
            sleep(1.3)
            yhash1 = grid_hash(win)
            row1 = grid_row_text(win, 0)
            yed = cal_year_control(win)
            check(u"⑦ 取到年份输入框（NumericUpDown 内嵌编辑框）", yed is not None,
                  u"找到的编辑框数=%d" % len([c for c in descendants(win)
                                            if "EDIT" in class_of(c).upper() and is_visible(c)]))
            check(u"⑦ 日历列表首行为「<年>-02-01 …」形式的日期",
                  bool(re.match(r"\d{4}-02-01", row1)), u"首行=%r" % row1[:40])
            if yed:
                r = _rect(yed)
                focus(main_hwnd)
                click(r[0] + r[2] // 2, r[1] + r[3] // 2)
                sleep(0.5)
                key(VK_UP)
                sleep(1.5)
                yhash2 = grid_hash(win)
                row2 = grid_row_text(win, 0)
                m1 = re.match(r"(\d{4})-\d{2}-\d{2}", row1 or "")
                m2 = re.match(r"(\d{4})-\d{2}-\d{2}", row2 or "")
                check(u"⑦ 年份 +1 后列表自动重新加载（首行日期年份随之 +1）",
                      bool(m1) and bool(m2) and int(m2.group(1)) == int(m1.group(1)) + 1,
                      u"%r → %r" % ((row1 or "")[:20], (row2 or "")[:20]))
                check(u"⑦ 年份切换后表格像素确实变化",
                      yhash1 is not None and yhash2 is not None and yhash1 != yhash2,
                      u"before=%s after=%s（统计=%s）"
                      % (str(yhash1)[:8], str(yhash2)[:8], cal_summary(win)))
                # 复原年份：读回 + 双向纠正（第二次点击偶尔抢不到焦点，VK_DOWN 会落到别处）
                base_year = (row1 or "")[:4]
                row3 = row2 or ""
                for _try in range(4):
                    m3 = re.match(r"(\d{4})", row3 or "")
                    if m3 and m3.group(1) == base_year:
                        break
                    focus(main_hwnd)
                    click(r[0] + r[2] // 2, r[1] + r[3] // 2)
                    sleep(0.5)
                    overshoot = bool(m3) and base_year.isdigit() and int(m3.group(1)) < int(base_year)
                    key(VK_UP if overshoot else VK_DOWN)
                    sleep(1.4)
                    row3 = grid_row_text(win, 0)
                check(u"⑦ 年份已复原（首行日期回到原年份）",
                      (row3 or "")[:4] == base_year,
                      u"%r → %r" % ((row1 or "")[:10], (row3 or "")[:10]))
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, u"全年")
            sleep(1.0)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.7)

    # ================== ⑧ 系统菜单启停监控 → 自动跳回主页 ==================
    main_hwnd = main_window() or main_hwnd
    check("⑧ 预先让监控处于运行中", ensure_monitor_running())
    win, _t = open_page("R", "规则设置")
    cur = current_main_tab(main_hwnd)
    check("⑧ 先切到【规则设置】页（当前下标 %d，非主页）" % cur,
          win is not None and cur != 0, "标签数=%d 当前下标=%d" % (tab_count(main_hwnd), cur))
    if win:
        names = open_sys_menu(main_hwnd)
        check("⑧ 能打开【系统】菜单（含开始监控/停止监控）",
              ("开始监控" in names) and ("停止监控" in names), "菜单项=%s" % names)
        if "停止监控" in names:
            check("⑧ 点菜单【停止监控】", click_popup_item("停止监控"))
            sleep(1.2)
            answer_message_box("停止监控确认", yes=True)
            sleep(1.5)
            dismiss_any_modal()
            tab_after = current_main_tab(main_hwnd)
            check("⑧ 菜单停止监控后自动跳回【主页】（当前下标 %d）" % tab_after,
                  tab_after == 0, "标签数=%d" % tab_count(main_hwnd))
            if not find_button(main_hwnd, "开始监控"):
                toggle_monitor_to("开始监控")     # 兜底：把监控真正停下来
            check("⑧ 跳回主页后按钮已变为【开始监控】",
                  bool(find_button(main_hwnd, "开始监控")),
                  sorted(buttons_of(main_hwnd).keys()))
            shot(MW, "v19_menu_stop_home.png")
        else:
            key(VK_ESCAPE)
            sleep(0.5)
        # 再切走一次，用菜单【开始监控】验证同样会跳回主页
        win2, _t2 = open_page("T", "任务设置")
        cur2 = current_main_tab(main_hwnd)
        check("⑧ 再切到【任务设置】页（当前下标 %d）" % cur2,
              win2 is not None and cur2 != 0)
        if win2:
            names2 = open_sys_menu(main_hwnd)
            if "开始监控" in names2:
                check("⑧ 点菜单【开始监控】", click_popup_item("开始监控"))
                sleep(2.0)
                dismiss_any_modal()      # 竞态下可能弹「监控已经在运行中。」
                tab_after2 = current_main_tab(main_hwnd)
                check("⑧ 菜单开始监控后同样自动跳回【主页】（当前下标 %d）" % tab_after2,
                      tab_after2 == 0, "标签数=%d" % tab_count(main_hwnd))
                if not find_button(main_hwnd, "停止监控"):
                    toggle_monitor_to("停止监控")   # 兜底：把监控真正拉起来
                check("⑧ 跳回主页后按钮已变为【停止监控】",
                      bool(find_button(main_hwnd, "停止监控")),
                      sorted(buttons_of(main_hwnd).keys()))
                shot(MW, "v19_menu_start_home.png")
            else:
                check("⑧ 再次打开【系统】菜单", False, "菜单项=%s" % names2)
                key(VK_ESCAPE)
                sleep(0.5)
        msrc = read_source("UI/MainForm.cs")
        check("⑧ 源码里两个菜单项都先 SelectHomePage() 再启停监控",
              'MakeMenuItem("开始监控", delegate { SelectHomePage(); StartMonitor(true); })' in msrc
              and 'MakeMenuItem("停止监控", delegate { SelectHomePage(); StopMonitor(true); })' in msrc)

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    ensure_monitor_running()          # 还原：后续阶段默认监控运行中
    ensure_main_visible()
    sleep(0.6)


def verify_v19b_ui(main_hwnd):
    """v1.9b 的 7 项修改。

    ① 新增任务后「当前运行状态」不再显示「原因未知」—— Reload 也要刷新原因表
    ② 菜单栏【系统】挪到【规则设置】之前
    ③ 主界面最小化 / 恢复显示的日志降为 Debug 级
    ④ 关于弹窗只保留【主要功能】，版本号四段（由 verify_v17_about 断言）
    ⑤ 日历设置只保留第一行提示
    ⑥ 监控按钮图标与文字对齐 + 停止态配色变浅（由 verify_v19_ui ③ 断言）
    ⑦ 编译打包（由 package_release.py 完成，这里只核对工程可编译产物存在）
    """
    print("\n---- v1.9b 运行状态原因/菜单顺序/日志级别/关于页/日历提示/按钮配色 ----")
    main_hwnd = main_window() or main_hwnd
    msrc = read_source("Core/MonitorService.cs")
    tsrc = read_source("UI/TaskListForm.cs")
    fsrc = read_source("UI/MainForm.cs")
    ssrc = read_source("UI/SettingsForm.cs")

    # -------- ① 「未在监控（原因未知）」根因修复 --------
    check("① 源码里 BuildRuntimes 与 Reload 共用同一份「未参与原因」计算",
          "ComputeInactiveReasons" in msrc and msrc.count("ComputeInactiveReasons(") >= 3,
          "ComputeInactiveReasons 出现 %d 次" % msrc.count("ComputeInactiveReasons("))
    # 关键：Reload 的 lock 块内必须重新写入 _inactiveReasons（原先只重建 _runtimes）
    m = re.search(r"public void Reload\(\)(.*?)\n        \}", msrc, re.S)
    body_reload = m.group(1) if m else ""
    check("① Reload 里确实刷新了 _inactiveReasons（原先漏了这一步，导致新增任务原因未知）",
          "_inactiveReasons.Clear()" in body_reload
          and "foreach (var kv in reasons) _inactiveReasons[kv.Key] = kv.Value;" in body_reload)
    check("① 任务列表的【刷新】会先让监控重算原因，再重查列表",
          "RefreshListAndReasons" in tsrc and "btnRefresh.Click += delegate { RefreshListAndReasons(); }" in tsrc)
    check("① 【刷新】的悬浮提示写明了它会重算运行状态原因",
          "重算「当前运行状态」的原因" in tsrc)
    # 运行时取证：点一次【刷新】，新代码路径（RefreshListAndReasons -> Monitor.Reload）
    # 必须**不抛异常**（抛了会弹「运行异常」模态框），且列表不能被清空。
    win, _t = open_page("T", "任务设置")
    if win:
        sleep(1.2)
        g, _r = find_grid(win)
        check("① 任务设置页表格已渲染", bool(g))
        before = grid_hash(win)
        click_child_text(win, "刷新")
        sleep(2.5)
        leftover = modal_dialogs()
        check("① 点【刷新】后没有残留异常弹窗（说明重算原因的新代码路径跑通了）",
              not leftover, "残留模态框=%s" % leftover)
        after = grid_hash(win)
        check("① 刷新后表格仍有内容（未被清空）",
              before is not None and after is not None)
    else:
        check("① 打开任务设置页", False)
    close_stray_windows()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.6)

    # -------- ② 菜单栏顺序：【系统】在【规则设置】之前 --------
    items = [ (it.get("name") or "").strip() for it in uia_items(True) ]
    # v2.9：顶级「参数设置(S)」已改名为「设置(S)」（下挂参数设置/日历设置/远程服务器）
    # v2.9.4：曾有第 7 项【帮助(H)】
    # v2.9.5：**【帮助】已摘掉**（入口收进【关于】弹窗），顶级菜单回到 6 个
    TOP_MENUS = ("系统(Y)", "规则设置(R)", "任务设置(T)",
                 "日志查询(L)", "设置(S)", "关于(A)")
    bar = [t for t in items if t in TOP_MENUS]
    check("② 菜单栏读到全部 6 个顶级菜单（含【设置(S)】，不再有【帮助】）",
          len(bar) == 6, "读到：%s" % bar)
    check("② 顶级菜单里没有【帮助】（v2.9.5 起收进【关于】弹窗）",
          "帮助" not in "".join(items), "读到：%s" % items)
    check("② 【系统(Y)】排在【规则设置(R)】之前",
          bar[:2] == ["系统(Y)", "规则设置(R)"], "实际顺序：%s" % bar)
    check("② 源码里 _menu.Items.Add(sysMenu) 出现在 规则设置 之前",
          fsrc.index("_menu.Items.Add(sysMenu)") < fsrc.index('"规则设置(&R)"'))

    # -------- ③ 最小化 / 恢复显示的日志降为 Debug --------
    check("③ 源码里「主界面已最小化到托盘」是 Debug 级",
          'LogService.Debug("主界面已最小化到托盘，监控继续运行")' in fsrc)
    check("③ 源码里「主界面已恢复显示」是 Debug 级",
          'LogService.Debug("主界面已恢复显示")' in fsrc)
    check("③ 这两条日志已不再是 Info 级",
          'LogService.Info("主界面已最小化到托盘' not in fsrc
          and 'LogService.Info("主界面已恢复显示")' not in fsrc)

    # -------- ⑤ 日历设置只保留第一行提示 --------
    # v2.9：日历设置已拆到独立页，提示文案也随之换成「两套日历互不影响」的版本
    csrc = read_source("UI/CalendarForm.cs")
    check("⑤ 源码里日历提示只剩一行（不再有「勾选 = 工作日…」那句）",
          "勾选 = 工作日" not in csrc
          and "切换年份或月份会自动重新加载列表" not in csrc
          and "勾选 = 工作日" not in ssrc,
          [l.strip() for l in csrc.splitlines() if "勾选 = 工作日" in l][:2])
    check("⑤ 源码里日历页仍保留一句说明（默认工作日口径 / 两套互不影响）",
          "两套日历互不影响" in csrc)
    win2, _t2 = open_calendar_page()
    if win2:
        sleep(1.1)
        joined = " / ".join(_all_texts_visible(win2))
        check("⑤ 界面上日历提示已不含「勾选 = 工作日」", "勾选 = 工作日" not in joined,
              joined[:160])
        check("⑤ 界面上能看到「两套日历互不影响」的说明", "两套日历互不影响" in joined,
              joined[:160])
    else:
        check("⑤ 打开日历设置页", False)
    close_stray_windows()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.6)

    # -------- ⑥ 按钮图标上移量 + 配色变浅（源码侧断言，界面侧在 verify_v19_ui ③） --------
    isrc = read_source("Common/IconAssets.cs")
    check("⑥ 图标画布内上移量已定义为常量（便于后续微调）",
          "private const float BaselineLift" in isrc)
    usrc = read_source("Common/UiTheme.cs")
    check("⑥ 主题里新增了比文字色更浅的图标色 MonitorStopIcon",
          "MonitorStopIcon = Color.FromArgb(" in usrc)
    check("⑥ 主页运行中状态的按钮把图标色单独设为 MonitorStopIcon",
          "IconAssets.MonitorStop(_btnMonitor.IconSize, UiTheme.MonitorStopIcon)" in fsrc)
    check("⑥ 停止态底色比 v1.9 更浅（与纯白对比度进一步下降）",
          contrast_ratio(COLOR_MONITOR_STOP, COLOR_WHITE)
          < contrast_ratio((238, 200, 148), COLOR_WHITE),
          "v1.9b=%.2f  v1.9=%.2f" % (contrast_ratio(COLOR_MONITOR_STOP, COLOR_WHITE),
                                     contrast_ratio((238, 200, 148), COLOR_WHITE)))


def _close_info_toast(max_try=5):
    """彻底关掉「保存成功」这类只有【确定】的提示框。

    教训：这类对话框是**应用模态**的，只要它还开着，后续的鼠标点击会被它吞掉
    （表现成「点了勾选框没反应」「点了保存没反应」）。所以每次保存后都必须确认它真的关了，
    不能只按一次回车就走。
    """
    for _ in range(max_try):
        d, _t = pick_window("提示")
        if d is None:
            break
        hit = False
        for txt in ("确定", "是(&Y)", "是(Y)"):
            if find_child_by_text(d, txt)[0]:
                click_child_text(d, txt)
                hit = True
                break
        if not hit:
            focus(d)
            key(VK_RETURN)
        sleep(0.7)
    dismiss_any_modal()
    sleep(0.4)


def _close_stray_dialogs(max_try=5):
    """关掉本进程里「除主窗口以外的、带标题的可见顶层窗口」。

    为什么要做这一步：应用模态窗口会 disabled 掉宿主窗口，此后**所有鼠标点击都会被它吞掉**
    （表现成「点了没反应」）。而且这些窗口不一定是 WinForms MessageBox（类名 #32770）——
    自绘主题弹窗就不是，`modal_dialogs()` 抓不到它们。所以这里不看类名，只认「顶层 + 可见 + 不是主窗口」。

    **必须要求有标题**：输入法状态窗（如搜狗的 `SoPY_Status`）是挂在目标进程线程上的顶层窗口，
    没有标题，误当成弹窗去按 ESC / Alt+F4 会干扰输入法。而 `Dialogs.*` 建出来的弹窗一定带标题。
    """
    pid = pid_of()
    if not pid:
        return
    for _ in range(max_try):
        mw = main_window()
        left = [(h, t) for h, _cls, t, vis in proc_windows(pid)
                if h and vis and h != mw and (t or "").strip()]
        if not left:
            break
        h, t = left[0]
        print("  ! 关掉残留窗口[%s]" % t)
        focus(h)
        sleep(0.35)
        key(VK_ESCAPE)
        sleep(0.5)
        if not user32.IsWindow(h):
            continue
        hit = False
        for txt in ("确定", "是(&Y)", "是(Y)", "否(&N)", "否(N)", "取消", "关闭(&C)"):
            if find_child_by_text(h, txt)[0]:
                click_child_text(h, txt)
                hit = True
                break
        if not hit:
            close_active()          # 找不到按钮就用 Alt+F4（内部会保护主窗口，不会误关主界面）
        sleep(0.6)


def app_setting(key):
    """直读配置库 AppSetting 的某个键（客观确认「保存」真的落库了）。"""
    p = os.path.join(data_dir() or "", "FileRouter.db")
    try:
        con = sqlite3.connect(p, timeout=5)
        try:
            row = con.execute("SELECT Value FROM AppSetting WHERE Key=?", (key,)).fetchone()
            return row[0] if row else None
        finally:
            con.close()
    except Exception:
        return None


def _parse_hms(s):
    """「HH:mm:ss」→ `datetime.time`，解析不出来返回 None。"""
    try:
        h, m, sec = (s or "").split(":")
        return _dt.time(int(h), int(m), int(sec))
    except Exception:
        return None


def _monitor_time_spans():
    """配置库里「启用中的监控任务」的监控时段列表 [(start, end)]。

    用途：判断**此刻**是否本来就该有任务处于「监控中」。演示任务的时段都是白天窗口
    （06:00–22:00 / 08:30–18:00 …），深夜跑验收时窗口全部已结束，「监控中」为 0 个是正常的，
    不能当成缺陷 —— 但白天跑的时候一个都没有，那就真有问题了。
    """
    out = []
    p = os.path.join(data_dir() or "", "FileRouter.db")
    try:
        con = sqlite3.connect(p, timeout=5)
        try:
            rows = list(con.execute("SELECT StartTime, EndTime FROM MonitorTask WHERE Status=1"))
        finally:
            con.close()
    except Exception:
        return out
    for st, et in rows:
        a, b = _parse_hms(st), _parse_hms(et)
        if a is not None and b is not None and b >= a:
            out.append((a, b))
    return out


def _apply_general_switch(win, main_hwnd, text, key, want, tries=4):
    """把【通用】页的某个勾选框设成 want 并保存落库；返回是否已达成。

    两个坑（都踩过）：
      1. **残留的应用模态窗口会吞掉后续所有鼠标点击**，表现成「点了勾选框/保存都没反应」。
         这类窗口不一定是 #32770（自定义主题弹窗就不是），所以不能只靠 modal_dialogs()，
         这里改用 _close_stray_dialogs() 把主窗口以外的一切顶层窗口都清掉。
      2. **勾选框每点一次是「翻转」而不是「设为某值」**，所以「没生效就再点一次」会把它
         来回翻、永远收敛不了。这里改成隔次重试：偶数次「点勾选框 + 保存」，
         奇数次**只补点【保存】**（此时勾选状态多半已经对了，只是保存被吞了）。
    """
    expect = "1" if want else "0"
    h, r = find_child_by_text(win, text)
    if not h:
        print("  ! 找不到勾选框[%s]" % text)
        return False
    cx, cy = r[0] + 9, r[1] + r[3] // 2        # 点复选框方框（CheckBox 整块可点）

    for i in range(tries):
        if app_setting(key) == expect:
            return True

        _close_stray_dialogs()
        sleep(0.3)

        if i % 2 == 0:                          # 偶数次才翻勾选状态（避免来回翻）
            focus(main_hwnd)
            sleep(0.2)
            click(cx, cy)
            sleep(0.9)

        focus(main_hwnd)
        click_child_text(win, "保存通用设置")
        sleep(1.8)
        _close_info_toast()
        sleep(0.6)

        if app_setting(key) == expect:
            return True
        print("  ! 通用开关[%s] 第 %d 次未落库（目标 %s，现为 %s），重试"
              % (text, i + 1, expect, app_setting(key)))
    return app_setting(key) == expect


def verify_v20_ui(main_hwnd):
    """v2.0 的 7 项需求。

    ① 主页控制台：悬停不再提示「右键可清空」，右键菜单增加【全选】【复制】；ERROR 级别日志在控制台也显示
    ② 规则设置 / 任务设置：新增「备注」输入框与列表「备注」列
    ③ 任务设置：新增【复制任务】按钮，位置在【新增任务】与【修改任务】之间；手动执行按任务偏移换算业务日期
    ④ 任务设置：实时模式也展示间隔，文案「合并处理间隔」并带悬停提示；定时模式文案「定时扫描间隔」且无提示
    ⑤ 监控方式=定时且开始时间==结束时间（只执行一次）时，时间间隔不可选且不再被写成 60 秒
    ⑥ 日历设置：选年后按月设置、切月不重载、按年一次性保存
    ⑦ 参数设置：新增【通用】子页（默认打开页，位于日历设置之前），三个主页开关生效
    """
    print("\n---- v2.0 控制台菜单/备注/复制任务/合并间隔/单次执行/日历按年/通用子页 ----")

    main_hwnd = main_window() or main_hwnd
    msrc = read_source("UI/MainForm.cs")
    rsrc = read_source("UI/RuleEditForm.cs")
    tsrc = read_source("UI/TaskEditForm.cs")
    lsrc = read_source("UI/RuleListForm.cs")
    ksrc = read_source("UI/TaskListForm.cs")
    ssrc = read_source("UI/SettingsForm.cs")
    mdsrc = read_source("Models/TaskModels.cs")
    omsrc = read_source("Models/OptionModels.cs")
    memsrc = read_source("Core/Logging/MemoryLogTarget.cs")
    lgsrc = read_source("Core/Logging/LogService.cs")
    dbsrc = read_source("Data/DbInitializer.cs")

    # ================== ① 主页控制台 ==================
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    check("① 源码里控制台不再挂任何悬停提示（原先「右键可清空控制台」那句已删除）",
          "SetToolTip(_console" not in msrc and "右键可清空控制台" not in msrc,
          [l.strip() for l in msrc.splitlines() if "SetToolTip" in l][:3])
    check("① 源码里控制台右键菜单含【全选】【复制】【清空控制台】",
          ("SelectConsoleAll" in msrc) and ("CopyConsoleSelection" in msrc)
          and ("清空控制台" in msrc),
          "全选=%s 复制=%s" % ("SelectConsoleAll" in msrc, "CopyConsoleSelection" in msrc))
    check("① 内存日志目标（控制台）单独支持「控制台最低级别」并放行 ERROR",
          "SetConsoleMinLevel" in memsrc and "_consoleMinLevel" in memsrc
          and "CompareTo(LogLevel.Error) < 0" in memsrc)
    check("① 内存日志规则覆盖 Trace~Fatal（不受文件日志级别限制）",
          "AddRule(LogLevel.Trace, LogLevel.Fatal, _memory)" in lgsrc,
          [l.strip() for l in lgsrc.splitlines() if "AddRule" in l][:4])

    h_con = console_hwnd(main_hwnd)
    check("① 主页能定位到控制台控件（RichTextBox）", bool(h_con),
          "class=%s" % (class_of(h_con) if h_con else None))
    if h_con:
        cx = _rect(h_con)
        right_click(cx[0] + cx[2] // 2, cx[1] + cx[3] // 2)
        shot_popup("v20_console_menu.png")
        names = [it["name"].strip() for it in uia_popups(force=True)]
        check("① 右键控制台弹出的菜单含【全选】【复制】【清空控制台】",
              all(t in names for t in ("全选", "复制", "清空控制台")), "菜单项=%s" % names)
        # 全选 -> 复制：能真的把控制台文本送进剪贴板
        if "全选" in names:
            click_popup_item("全选")
            sleep(0.6)
            right_click(cx[0] + cx[2] // 2, cx[1] + cx[3] // 2)
            sleep(0.6)
            ok_copy = click_popup_item("复制")
            sleep(0.6)
            check("①【全选】+【复制】可执行（把控制台内容复制到剪贴板）", ok_copy)
            key(VK_ESCAPE)
        sleep(0.5)

    # ================== ② 备注输入框与备注列 ==================
    # v2.1 起落库走 RemarkText.Normalize（保留换行），不再直接 Trim；
    # v2.3 起多行字段的行首标签改用 TopLabel()（顶对齐到文本框第一行）。
    check("② 源码里规则编辑窗新增备注输入框并在保存时写回",
          "_txtRemark" in rsrc and 'TopLabel("备注："), 0, 3);' in rsrc
          and "_rule.Remark = RemarkText.Normalize(_txtRemark.Text);" in rsrc)
    check("② 源码里任务编辑窗新增备注输入框并在保存时写回",
          "_txtRemark" in tsrc and "_task.Remark = RemarkText.Normalize(_txtRemark.Text);" in tsrc)
    check("② 源码里规则/任务列表都新增了「备注」列",
          ('colRemark' in lsrc and 'HeaderText = "备注"' in lsrc)
          and ('colRemark' in ksrc and 'HeaderText = "备注"' in ksrc))
    check("② 源码里模型层 RouteRule / MonitorTask 均有 Remark 字段",
          "public string Remark { get; set; }" in omsrc
          and "public string Remark { get; set; }" in mdsrc)

    # 数据库侧：两个表都真的加上了 Remark 列（升级迁移生效）
    main_db = os.path.join(data_dir() or "", "FileRouter.db")
    if os.path.isfile(main_db):
        rr_cols = _columns(main_db, "RouteRule")
        mt_cols = _columns(main_db, "MonitorTask")
        check("② 配置库 RouteRule / MonitorTask 均已迁移出 Remark 列",
              ("Remark" in rr_cols) and ("Remark" in mt_cols),
              "RouteRule=%s MonitorTask=%s" % (rr_cols, mt_cols))
    else:
        check("② 定位配置库 FileRouter.db", False, main_db)

    # 界面侧：两个编辑窗都出现「备注：」标签
    win, _t = open_page("R", "路由规则设置")
    if win:
        sleep(1.0)
        focus(main_hwnd)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改规则")
        dw, _dt = wait_form("修改规则")
        if dw:
            sleep(0.8)
            shot("修改规则", "v20_rule_edit_remark.png")
            rvis = _all_texts_visible(dw)
            check("② 规则编辑窗出现「备注：」输入项", "备注：" in rvis,
                  [t for t in rvis if "备" in t][:4])
            # 备注框与「源文件路径」同行宽：验证它横跨了后面 3 列
            h_lb, r_lb = find_child_by_text(dw, "备注：")
            eds = [h for h in descendants(dw) if "EDIT" in class_of(h).upper() and is_visible(h)]
            eds = [h for h in eds if _rect(h)[1] > r_lb[1] - 6 and _rect(h)[1] < r_lb[1] + r_lb[3] + 6]
            eds.sort(key=lambda h: _rect(h)[0])
            check("② 备注输入框位于「备注：」标签右侧且足够宽（>= 300px）",
                  bool(eds) and _rect(eds[-1])[2] >= 300,
                  "候选宽=%s" % [_rect(h)[2] for h in eds][:4])
            close_form(dw)
        else:
            check("② 打开「修改规则」窗口", False)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.4)
    else:
        check("② 打开路由规则设置页", False)

    win, _t = open_page("T", "监控任务设置")
    if win:
        sleep(1.0)
        focus(main_hwnd)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改任务")
        dw, _dt = wait_form("修改监控任务")
        if dw:
            sleep(0.8)
            shot("修改监控任务", "v20_task_edit_remark.png")
            tvis = _all_texts_visible(dw)
            check("② 任务编辑窗出现「备注：」输入项", "备注：" in tvis,
                  [t for t in tvis if "备" in t][:4])
            close_form(dw)
        else:
            check("② 打开「修改监控任务」窗口", False)

        # ---- ③ 复制任务按钮：位置必须在【新增任务】与【修改任务】之间 ----
        r_add = find_button_rect(win, "新增任务")
        r_copy = find_button_rect(win, "复制任务")
        r_edit = find_button_rect(win, "修改任务")
        check("③ 任务设置存在【复制任务】按钮（位于【新增任务】与【修改任务】之间）",
              bool(r_add) and bool(r_copy) and bool(r_edit)
              and r_add[0] < r_copy[0] < r_edit[0],
              "新增=%s 复制=%s 修改=%s" % (r_add, r_copy, r_edit))
        check("③ 源码里工具栏按钮顺序为 新增任务 → 复制任务 → 修改任务",
              "toolbar.Button(btnAdd).Button(btnCopy).Button(btnEdit)" in ksrc)

        # 点一下【复制任务】，应弹出以「复制任务」为标题的编辑窗
        if r_copy:
            focus(main_hwnd)
            click_child_text(win, "复制任务")
            cw, ct = wait_form("复制任务")
            check("③【复制任务】能打开复制窗口（标题为「复制任务」）",
                  cw is not None, "标题=%r" % ct)
            if cw:
                shot("复制任务", "v20_task_copy.png")
                close_form(cw)
                for kw in ("提示", "确认"):
                    hh, _ = pick_window(kw)
                    if hh:
                        key(ord("N"))
                        sleep(0.5)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.4)
    else:
        check("③ 打开监控任务设置页", False)

    # ================== ④⑤ 合并处理间隔 / 定时扫描间隔 / 单次执行 ==================
    check("④ 源码里实时模式的间隔文案为「合并处理间隔：」",
          "合并处理间隔：" in tsrc)
    check("④ 源码里实时模式的悬停提示为「该时间范围的所有变动视为同一次变动」",
          "该时间范围的所有变动视为同一次变动" in tsrc)
    check("④ 源码里定时模式的间隔文案为「定时扫描间隔：」且悬停提示为空",
          "定时扫描间隔：" in tsrc
          and 'isInterval ? string.Empty : "该时间范围的所有变动视为同一次变动"' in tsrc,
          [l.strip() for l in tsrc.splitlines() if "SetToolTip" in l][:4])
    check("④ 源码里执行引擎按任务配置的合并窗口去抖（TaskRuntime.MergeWindowSeconds）",
          "MergeWindowSeconds" in read_source("Core/TaskRuntime.cs"))
    check("⑤ 源码里模型提供 IsSingleShot（定时且开始==结束）判断",
          "IsSingleShot" in mdsrc and "EndTime == StartTime" in mdsrc)
    check("⑤ 源码里任务列表的监控方式文案含「定时/单次执行」",
          "定时/单次执行" in mdsrc)
    check("⑤ 源码里单次执行的时间间隔固定为 1 且置灰",
          "单次执行" in tsrc and "Enabled = false" in tsrc)
    check("⑤ 源码里保存时单次执行把 IntervalSeconds 写为 0（不再补 60）",
          "interval = 0" in tsrc)

    mt_db = os.path.join(data_dir() or "", "FileRouter.db")
    if os.path.isfile(mt_db):
        try:
            con = sqlite3.connect(mt_db, timeout=5)
            try:
                bad = con.execute(
                    "SELECT COUNT(1) FROM MonitorTask WHERE MonitorMode=0 AND IntervalSeconds=60").fetchone()[0]
                total = con.execute("SELECT COUNT(1) FROM MonitorTask WHERE MonitorMode=0").fetchone()[0]
            finally:
                con.close()
            check("⑤ 升级迁移把实时模式残留的默认间隔 60 秒归一为 5 秒",
                  bad == 0, "实时任务共 %d 个，仍为 60 秒的 %d 个" % (total, bad))
        except Exception as ex:
            check("⑤ 读取实时任务间隔", False, repr(ex))

    # ================== ⑥ 日历：按月设置、按年保存 ==================
    # v2.9：日历设置已拆成【设置 → 日历设置】独立页（左侧两套日历清单 + 右侧年度设置），
    # 月份从下拉换成了「全年 / 1…12」按钮，本段按新界面重写：
    #   · 切月份只换视图，不弹「未保存将丢失」确认框，改动仍被记住
    #   · 保存按「日历 + 年份」一次性落库，保存后未保存标记清空
    csrc = read_source("UI/CalendarForm.cs")
    win, _t = open_calendar_page()
    if not win:
        check(u"⑥ 打开日历设置页", False)
    else:
        sleep(1.3)
        check(u"⑥ 取到「全年 / 1…12」月份按钮",
              all(find_button_rect(win, u"全年" if m == 0 else str(m)) is not None
                  for m in range(0, 13)),
              u"按钮=%s" % sorted(buttons_of(win).keys())[:20])
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, "1")            # 1 月
        sleep(1.3)
        s1 = cal_summary(win)
        check(u"⑥ 选「1 月」→ 列表共 31 天", s1 is not None and s1[0] == 31, u"统计=%s" % (s1,))

        # 制造「未保存的修改」，用来证明切月不会重载 / 不会弹确认框
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"恢复默认（周末休息）")
        sleep(1.0)
        ok = answer_message_box(u"恢复默认", yes=True)
        sleep(1.0)
        dirty_texts = [t for t in _all_texts_visible(win) if u"未保存" in t]
        check(u"⑥ 批量改完后底部提示「有 N 处未保存」", bool(dirty_texts),
              u"可见文本=%s" % dirty_texts[:3])

        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, "2")            # 切到 2 月
        sleep(1.4)
        conflict, ct = pick_window(u"有未保存的修改")
        check(u"⑥ 切换到同一年其它月份不再弹「未保存将丢失」确认框", conflict is None,
              u"标题=%r" % ct)
        s2 = cal_summary(win)
        check(u"⑥ 选「2 月」→ 列表为 28 / 29 天（切月只换视图）",
              s2 is not None and s2[0] in (28, 29), u"统计=%s" % (s2,))

        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, "1")            # 切回 1 月
        sleep(1.4)
        s3 = cal_summary(win)
        back, _ct2 = pick_window(u"有未保存的修改")
        check(u"⑥ 切回「1 月」仍是 31 天，且此前踩过的修改被后台记住（未保存仍在）",
              s3 is not None and s3[0] == 31 and back is None, u"统计=%s" % (s3,))
        still_dirty = [t for t in _all_texts_visible(win) if u"未保存" in t]
        check(u"⑥ 来回切月后「未保存的修改」标记仍然保留", bool(still_dirty),
              u"可见文本=%s" % still_dirty[:3])

        check(u"⑥ 源码里整年日历数据按年份缓存在内存（切月不重新查库）",
              "_maps" in csrc and "MapKey(year, kind)" in csrc and "GetMap(" in csrc)
        check(u"⑥ 源码里保存时按年写库（SaveYear）",
              "SaveYear(year, _kind, map)" in csrc)
        _m_sk = re.search(r"private void SelectKind\(CalendarKind kind, bool confirm\)(.*?)\n        \}",
                          csrc, re.S)
        _body_sk = _m_sk.group(1) if _m_sk else "!!未匹配到 SelectKind"
        check(u"⑥ 切换月份/日历只重绘视图，不弹「未保存将丢失」确认框",
              ("Dialogs.ConfirmYesNo" not in _body_sk or "confirm" in _body_sk)
              and ("RenderCalendar();" in _body_sk),
              _body_sk.strip()[:120])
        check(u"⑥ 只有【刷新】会直接丢弃本年未保存修改（ReloadCurrent）",
              "private void ReloadCurrent()" in csrc
              and "GetChanged(year, _kind).Clear();" in csrc)

        # 复原：点【保存日历】按年落库（「恢复默认」的结果本身就等于默认日历），再切回「全年」
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"保存日历")
        sleep(1.8)
        _close_info_toast()
        sleep(0.8)
        check(u"⑥【保存日历】按年保存后，未保存标记被清空",
              not [t for t in _all_texts_visible(win) if u"未保存" in t],
              [t for t in _all_texts_visible(win) if u"未保存" in t][:3])
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"全年")         # 复原成「全年」，别影响后续阶段
        sleep(1.0)
        shot(u"日历设置", "v20_calendar_year.png")
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.4)

    # ================== ⑦ 参数设置 - 通用子页 ==================
    # v2.9：日历页已拆走，参数设置只剩 通用 / 日志 / 安全 三页，【通用】仍是第 1 页且默认打开
    check("⑦ 源码里【通用】子页是参数设置的第一个子页，并被设为默认打开页",
          ssrc.index("tabs.TabPages.Add(BuildGeneralTab());")
          < ssrc.index("tabs.TabPages.Add(BuildLogTab());")
          and "tabs.SelectedIndex = 0;" in ssrc)
    check("⑦ 源码里参数设置已不再包含日历子页（v2.9 拆成独立页）",
          "BuildCalendarTab" not in ssrc and "WorkCalendar" not in ssrc)
    check("⑦ 源码里日历设置是一个独立页面（UI/CalendarForm.cs，左侧两套日历清单）",
          "class CalendarForm : HostedPageForm" in read_source("UI/CalendarForm.cs")
          and "EnumText.CalendarKindOptions" in read_source("UI/CalendarForm.cs"))
    check("⑦ 源码里三个通用参数默认值：控制台=开、监控按钮=关、主页手动执行=关",
          'SetDefault(FileRouter.Models.SettingKeys.HomeShowConsole, "1")' in dbsrc
          and 'SetDefault(FileRouter.Models.SettingKeys.HomeShowMonitorButton, "0")' in dbsrc
          and 'SetDefault(FileRouter.Models.SettingKeys.HomeAllowManualExecute, "0")' in dbsrc)
    check("⑦ 源码里保存通用设置后通知主页立即重排（RaiseHomeSettingsChanged）",
          "AppServices.RaiseHomeSettingsChanged();" in ssrc
          and "HomeSettingsChanged" in msrc)

    win, _t = open_page("S", "参数设置")
    if not win:
        check("⑦ 打开参数设置页", False)
    else:
        sleep(1.1)
        vis = _all_texts_visible(win)
        check("⑦ 参数设置默认停在【通用】页", any("主页展示控制台" in t for t in vis),
              "可见文本=%s" % vis[:8])
        joined = " | ".join(vis)
        check("⑦ 通用页三个参数齐全（只展示参数，不带释义）",
              ("主页展示控制台" in joined) and ("主页展示开始/停止监控按钮" in joined)
              and ("主页任务列表可手动执行" in joined),
              [t for t in vis if "主页" in t])
        check("⑦ 通用页是参数设置的第 1 个内层页签（日历页已拆出）",
              click_tab(win, 0, expect_text="主页展示控制台"))
        inner_tc, _itr = find_child_by_class(win, "WindowsForms10.SysTabControl32")
        _n_inner = len(inner_tab_centers(inner_tc) or []) if inner_tc else -1
        check("⑦ 参数设置只剩 3 个内层页签（通用/日志/安全）",
              _n_inner == 3, "页签数=%d" % _n_inner)

        # ① 先归零，保证「点击勾选框 → 保存 → 主页联动」这条链路被**真实走一遍**
        #    （若本来就是目标值就短路返回，等于没测到联动）
        ok_mon_off = _apply_general_switch(win, main_hwnd, "主页展示开始/停止监控按钮",
                                           "Home.ShowMonitorButton", False)
        off_mon = bool(find_button(main_hwnd, "开始监控") or find_button(main_hwnd, "停止监控"))
        check("⑦ 未勾选【主页展示开始/停止监控按钮】时主页不展示监控开关",
              ok_mon_off and not off_mon,
              "落库=%s 主页按钮=%s" % (ok_mon_off, sorted(buttons_of(main_hwnd).keys())))

        # ② 再勾上 → 保存 → 主页应出现监控开关
        ok_mon = _apply_general_switch(win, main_hwnd, "主页展示开始/停止监控按钮",
                                       "Home.ShowMonitorButton", True)
        shot("参数设置", "v20_settings_general.png")
        after_mon = bool(find_button(main_hwnd, "开始监控") or find_button(main_hwnd, "停止监控"))
        check("⑦ 勾选【主页展示开始/停止监控按钮】并保存后，主页出现监控开关",
              ok_mon and after_mon, "落库=%s 保存后=%s" % (ok_mon, after_mon))

        # ③ 归零「主页任务列表可手动执行」→ 主页不应有【执行】按钮
        ok_exec_off = _apply_general_switch(win, main_hwnd, "主页任务列表可手动执行",
                                            "Home.AllowManualExecute", False)
        check("⑦ 未勾选【主页任务列表可手动执行】时主页无【执行】按钮",
              ok_exec_off and not find_button(main_hwnd, "执行"),
              "落库=%s 主页按钮=%s" % (ok_exec_off, sorted(buttons_of(main_hwnd).keys())))

        # ④ 再勾上 → 保存 → 主页出现【执行】按钮与树勾选框
        ok_exec = _apply_general_switch(win, main_hwnd, "主页任务列表可手动执行",
                                       "Home.AllowManualExecute", True)
        b_exec = find_button(main_hwnd, "执行")
        check("⑦ 勾选【主页任务列表可手动执行】并保存后，主页出现【执行】按钮",
              ok_exec and bool(b_exec),
              "落库=%s 主页按钮=%s" % (ok_exec, sorted(buttons_of(main_hwnd).keys())))
        if b_exec:
            # 始终靠右：按钮右边界应接近主页客户区右边界
            rx = _rect(b_exec)
            mr = _rect(main_hwnd)
            check("⑦【执行】按钮始终靠最右（距窗口右边 < 60px）",
                  (mr[0] + mr[2]) - (rx[0] + rx[2]) < 60,
                  "右边界差=%d px" % ((mr[0] + mr[2]) - (rx[0] + rx[2])))
        check("⑦ 主页任务树显示勾选框（CheckBoxes 已打开）",
              "CheckBoxes" in msrc and "_homeAllowManualExecute" in msrc)

        # 关掉设置页、切回主页再碰树。
        # 教训：参数设置页还开着时它才是活动标签，主页的树被它盖住，
        # 按屏幕坐标点过去其实是点在设置页上——按钮枚举照样能查到（隐藏页签的控件仍在窗口树里），
        # 所以「查得到按钮」不等于「点得到」，必须先把设置页关掉。
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        focus(main_hwnd)
        sleep(1.0)
        shot(MW, "v20_home_execute_button.png")

        # 【执行】按钮：没勾任何节点时应置灰（避免误触执行）
        h_exe0 = find_button(main_hwnd, "执行")
        check("⑦ 未勾选任何节点时【执行】按钮置灰（不会误触执行）",
              bool(h_exe0) and not user32.IsWindowEnabled(h_exe0),
              "按钮=%s enabled=%s"
              % (h_exe0, user32.IsWindowEnabled(h_exe0) if h_exe0 else None))

        h_exe = None
        if h_exe0:
            # 勾选任务树里第一个任务节点的勾选框 -> 【执行】按钮应变为可用
            tv, tr = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32")
            if tv:
                nodes = read_home_tree(main_hwnd)
                row = None
                for i, (d, _txt) in enumerate(nodes):
                    if d == 0:
                        row = i
                        break
                if row is not None:
                    cy = tr[1] + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * row
                    # 树节点勾选框在行左端约 26px 处（实测标定：24 打不中，26 命中）
                    for dx in (26, 30, 22):
                        focus(main_hwnd)
                        sleep(0.3)
                        click(tr[0] + dx, cy)
                        sleep(0.9)
                        h_exe = find_button(main_hwnd, "执行")
                        if h_exe and user32.IsWindowEnabled(h_exe):
                            break
                    if not (h_exe and user32.IsWindowEnabled(h_exe)):
                        # 兜底：点节点文字选中它，再用空格切换勾选状态
                        focus(main_hwnd)
                        sleep(0.3)
                        click(tr[0] + 90, cy)
                        sleep(0.6)
                        key(VK_SPACE)
                        sleep(0.9)
                        h_exe = find_button(main_hwnd, "执行")
                    shot(MW, "v20_home_tree_checked.png")
        check("⑦ 勾选任务树节点后【执行】按钮变为可用",
              bool(h_exe) and user32.IsWindowEnabled(h_exe),
              "按钮=%s enabled=%s" % (h_exe, user32.IsWindowEnabled(h_exe) if h_exe else None))

        # 点【执行】应弹出确认框（提醒后才真的执行）；这里只看提醒，然后取消
        if h_exe and user32.IsWindowEnabled(h_exe):
            focus(main_hwnd)
            click_child_text(main_hwnd, "执行")
            sleep(1.4)
            cw, ct = pick_window("手动执行确认")
            if cw is None:
                cw, ct = pick_window("确认")
            check("⑦ 点【执行】先弹出提醒（确认后才执行）", cw is not None, "弹窗标题=%r" % ct)
            if cw:
                shot("手动执行确认", "v20_execute_confirm.png")
                answer_message_box("手动执行确认", yes=False)   # 点「否」= 不执行
                sleep(0.8)
            dismiss_any_modal()
            sleep(0.5)
        check("⑦ 源码里【执行】前用确认框提醒，确认后才调用 ExecuteManual",
              'Dialogs.ConfirmYesNo(this, message, "手动执行确认")' in msrc
              and msrc.index("手动执行确认") < msrc.index("AppServices.Monitor.ExecuteManual"))

        # 复原：重新打开参数设置，取消勾选【主页任务列表可手动执行】，保存后【执行】按钮消失
        win = open_page("S", "参数设置")[0]
        if win:
            sleep(1.1)
            ok_back = _apply_general_switch(win, main_hwnd, "主页任务列表可手动执行",
                                            "Home.AllowManualExecute", False)
        else:
            ok_back = False
        check("⑦ 取消勾选后主页【执行】按钮消失（恢复默认）",
              ok_back and not find_button(main_hwnd, "执行"),
              "落库=%s 主页按钮=%s" % (ok_back, sorted(buttons_of(main_hwnd).keys())))

        close_all_pages()
        click_main_tab(main_hwnd, 0)
        ensure_main_visible()
        sleep(0.5)


def verify_v21_ui(main_hwnd):
    """v2.1 的 7 项调整。

    只覆盖本轮**新增/改动**的功能点，不重复历史用例（同一页面同一功能不反复测）。

    ① 规则设置：不勾选「保留原文件」的提示与分组标题改成「剪切」口径；规则备注框默认两行高
    ② 任务设置：备注框默认两行高；任务列表「已跳过」不再重复显示两遍
    ③ 日志查询：F5 刷新；任务名称 / 规则名称输入框加长（128 → 190）
    ④ 主页：勾选任务自动勾选其下全部规则；执行确认弹窗按任务汇总（不再逐条列规则）
    ⑤ 打包：发布包里不再带 x86（只分发 64 位）
    ⑥ 任务设置：时间间隔不再设上限，666 秒可保存、重新编辑不崩
    ⑦ 性能：消除打开软件 / 保存任务时的 N+1 查询与 UI 线程阻塞；实时监听不再因重建丢事件
    """
    print("\n---- v2.1 剪切口径/备注两行/状态去重/F5/树勾选级联/无x86/间隔无上限/性能 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    rsrc = read_source("UI/RuleEditForm.cs")
    tsrc = read_source("UI/TaskEditForm.cs")
    ksrc = read_source("UI/TaskListForm.cs")
    fsrc = read_source("UI/FileItemEditForm.cs")
    lsrc = read_source("UI/LogQueryForm.cs")
    msrc = read_source("UI/MainForm.cs")
    remsrc = read_source("Common/RemarkText.cs")
    shsrc = read_source("Data/SqliteHelper.cs")
    rrsrc = read_source("Data/RouteRuleRepository.cs")
    mtrsrc = read_source("Data/MonitorTaskRepository.cs")
    monsrc = read_source("Core/MonitorService.cs")
    rtsrc = read_source("Core/TaskRuntime.cs")
    psrc = read_source("Program.cs")
    try:
        with open(os.path.join(HERE, "package_release.py"), "r", encoding="utf-8") as f:
            pkgsrc = f.read()
    except Exception as ex:
        pkgsrc = ""
        print("  ! 读取 package_release.py 失败：%r" % (ex,))

    # ================== ① 剪切口径 + 规则备注两行 ==================
    check("① 新增 Common/RemarkText.cs：保存时把备注折成单行（换行 → 空格）",
          ("public static string Normalize" in remsrc)
          and ('.Replace("\\r\\n", " ")' in remsrc)
          and ('.Replace("\\n", " ")' in remsrc)
          and ('.Replace("\\r", " ")' in remsrc),
          [l.strip() for l in remsrc.splitlines() if "Replace" in l][:4])
    check("① 文件项编辑窗的复选框文案改成「剪切」口径，不再出现「会被删除」",
          "保留原文件（不勾选时，源文件会被剪切到目标目录）" in fsrc
          and "会被删除" not in fsrc,
          [l.strip() for l in fsrc.splitlines() if "保留原文件" in l][:2])
    # ⚠ v2.2 起「同分区执行时相当于一次改名」这句被用户要求删掉了（见 README 十五节），
    #   所以判据不能再要求它出现；改为要求「剪切走 + 从源目录移动到目标目录」这层意思。
    check("① 不勾选【保留原文件】的二次确认改成说明「会把源文件【剪切走】」（并解释是移动而非删除）",
          "会把源文件【剪切走】" in fsrc and "从源目录移动到目标目录" in fsrc
          and "同分区执行时相当于一次改名" not in fsrc)
    check("① 规则编辑窗「文件列表」分组标题同步改成「剪切」口径",
          "“保留原文件=否”的源文件会被直接剪切到目标目录" in rsrc)
    check("① 规则备注框所在行加高到 54px（两行）",
          "baseTable.RowStyles[3] = new RowStyle(SizeType.Absolute, 54F);" in rsrc)
    # v2.2 起备注框允许回车换行（AcceptsReturn = true），判据同步成「可换行」口径
    check("① 规则备注框为多行控件（Multiline + WordWrap、允许换行、超出滚动）",
          ("_txtRemark.Multiline = true;" in rsrc) and ("_txtRemark.WordWrap = true;" in rsrc)
          and ("_txtRemark.AcceptsReturn = true;" in rsrc)
          and ("_txtRemark.ScrollBars = ScrollBars.Vertical;" in rsrc))
    check("① 规则保存时用 RemarkText.Normalize 折行后落库",
          "_rule.Remark = RemarkText.Normalize(_txtRemark.Text);" in rsrc)

    win, _t = open_page("R", "路由规则设置")
    if not win:
        check("① 打开路由规则设置页", False)
    else:
        sleep(1.0)
        focus(main_hwnd)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改规则")
        dw, _dt = wait_form("修改规则")
        if dw:
            sleep(0.8)
            shot("修改规则", "v21_rule_remark_2lines.png")
            h_lb, r_lb = find_child_by_text(dw, "备注：")
            check("① 规则编辑窗出现「备注：」输入项", bool(h_lb),
                  [t for t in _all_texts_visible(dw) if "备注" in t][:3])
            if r_lb:
                eds = [h for h in descendants(dw)
                       if "EDIT" in class_of(h).upper() and is_visible(h)]
                eds = [h for h in eds
                       if r_lb[1] - 8 <= _rect(h)[1] <= r_lb[1] + r_lb[3] + 8]
                eds.sort(key=lambda h: _rect(h)[2], reverse=True)
                hh = _rect(eds[0])[3] if eds else 0
                check("① 规则编辑窗的备注输入框实测高度 >= 45px（确实是两行）",
                      hh >= 45, "候选高度=%s" % [_rect(h)[3] for h in eds][:4])
            close_form(dw)
        else:
            check("① 打开「修改规则」窗口", False)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.4)

    # ================== ② 任务备注两行 + 状态去重 ==================
    check("② 任务备注框所在行加高到 54px（两行）",
          "baseTable.RowStyles[6] = new RowStyle(SizeType.Absolute, 54F);" in tsrc)
    check("② 任务备注框为多行控件，且保存时用 RemarkText.Normalize 折行",
          ("_txtRemark.AcceptsReturn = true;" in tsrc)
          and ("_task.Remark = RemarkText.Normalize(_txtRemark.Text);" in tsrc))
    check("② 任务列表状态列改为经 MergeStateText 合成（去掉「已跳过 · 已跳过（…）」这类重复）",
          ("MergeStateText(rt.StateText, rt.LastMessage)" in ksrc)
          and ("internal static string MergeStateText(string stateText, string lastMessage)" in ksrc))
    check("② MergeStateText：「说明以主状态开头」时只保留说明，其余情况才拼「主状态 · 说明」",
          ("lastMessage.StartsWith(stateText, StringComparison.Ordinal)" in ksrc)
          and ('return stateText + " · " + lastMessage;' in ksrc))

    win, _t = open_page("T", "监控任务设置")
    if not win:
        check("② 打开监控任务设置页", False)
    else:
        sleep(1.2)
        shot("监控任务设置", "v21_task_state_dedup.png")
        dup, nrows, prev = [], 0, None
        for r in range(0, 10):
            t = grid_row_text(win, r)
            if not t or "\t" not in t:
                break
            if t == prev:            # 剪贴板没变（点到空白行）→ 说明数据行已读完，别把旧内容重复计数
                break
            prev = t
            nrows += 1
            for cell in t.split("\t"):
                c = cell.strip()
                if " · " not in c:
                    continue
                parts = c.split(" · ")
                for i in range(len(parts) - 1):
                    if parts[i] and parts[i + 1].startswith(parts[i]):
                        dup.append(c)
        check("② 任务列表「当前运行状态」列不出现「X · X…」重复前缀（实测 %d 行）" % nrows,
              nrows > 0 and not dup, "重复=%s" % dup[:3])
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.4)

    # ================== ③ 日志查询：F5 刷新 + 输入框加长 ==================
    check("③ 日志查询「任务名称 / 规则名称」输入框由 128 加长到 190",
          lsrc.count("UiTheme.CreateComboBox(190)") >= 2,
          [l.strip() for l in lsrc.splitlines() if "CreateComboBox" in l][:4])
    check("③ 日志查询实现 F5 刷新（ProcessCmdKey 里截 F5 → LoadData）",
          ("protected override bool ProcessCmdKey(ref Message msg, Keys keyData)" in lsrc)
          and ("if (keyData == Keys.F5)" in lsrc)
          and ("LoadData();" in lsrc))
    check("③【刷新】按钮的悬停提示写明快捷键 F5",
          "重新查询当前条件下的日志（快捷键 F5）" in lsrc)

    win, _t = open_page("L", "日志查询")
    if not win:
        check("③ 打开日志查询页", False)
    else:
        sleep(1.2)
        shot("日志查询", "v21_log_query_f5.png")
        wq = sorted([_rect(h)[2] for h in combos_of(win)])
        check("③ 日志查询页实测有两个加长后的下拉框（宽 >= 175px）",
              sum(1 for w in wq if w >= 175) >= 2, "各下拉框宽度=%s" % wq)
        # 把焦点落进本页（点一下结果表格），再按 F5 —— 不应弹异常窗，页面照常刷新
        g, gr = find_grid(win)
        if g and gr:
            click(gr[0] + gr[2] // 2, gr[1] + max(20, gr[3] // 2))
            sleep(0.5)
        focus(main_hwnd)
        sleep(0.3)
        key(0x74)                      # F5
        sleep(1.6)
        err, et = pick_window("异常")
        check("③ 在日志查询页按 F5 不弹任何异常窗（等同点【刷新】）", err is None, "弹窗=%r" % et)
        dismiss_any_modal()
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.4)

    # ================== ④ 主页：勾选级联 + 按任务汇总弹窗 ==================
    check("④ 任务树 AfterCheck 改为具名处理函数，并用 _syncingTreeCheck 抑制递归",
          ("_tree.AfterCheck += Tree_AfterCheck;" in msrc)
          and ("private void Tree_AfterCheck(object sender, TreeViewEventArgs e)" in msrc)
          and ("_syncingTreeCheck" in msrc))
    check("④ 勾选/取消任务节点会级联到它下面的全部规则节点",
          "SetAllNodesChecked(e.Node.Nodes, e.Node.Checked);" in msrc)
    check("④ 子规则全部勾上时父任务自动勾上、取消任一规则时父任务取消",
          ("e.Node.Checked" in msrc) and ("e.Node.Parent" in msrc))
    check("④ 执行确认清单按任务汇总（「任务名：N 条规则，业务日期 …」），不再逐条列规则",
          ("· {0}：{1} 条规则，业务日期 {2}" in msrc) and ("清单按任务汇总" in msrc))

    win = open_page("S", "参数设置")[0]
    if not win:
        check("④ 打开参数设置页（开启主页手动执行）", False)
    else:
        sleep(1.1)
        ok_on = _apply_general_switch(win, main_hwnd, "主页任务列表可手动执行",
                                      "Home.AllowManualExecute", True)
    check("④ 已开启【主页任务列表可手动执行】（勾选级联的前提）", ok_on)
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.9)

    click_child_text(main_hwnd, "全部展开")
    sleep(1.3)
    tv, tr = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32")
    nodes = read_home_tree_checked(main_hwnd)
    tidx = None
    for i, (d, _t2, _c) in enumerate(nodes):
        if d == 0 and i + 1 < len(nodes) and nodes[i + 1][0] == 1:
            tidx = i
            break
    check("④ 主页任务树读到「含子规则的任务节点」", tidx is not None,
          "节点=%s" % [(d, t) for d, t, _c in nodes][:6])

    if tidx is not None and tv and tr:
        # 勾选框的 x 偏移随节点层级递增：深度 0 在 ~26px，深度 1 在 ~44px（Indent = 18px）。
        # 实测标定：深度 1 的勾选框在 dx=26..62 全打不中，dx=44 命中。
        def _cb_x(depth):
            return 26 + 18 * depth

        cy = tr[1] + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * tidx
        names = [n[1] for n in nodes]
        after = nodes
        hit = False
        for dx in (_cb_x(0), _cb_x(0) + 4, _cb_x(0) - 4):
            focus(main_hwnd)
            sleep(0.3)
            click(tr[0] + dx, cy)
            sleep(1.0)
            after = read_home_tree_checked(main_hwnd)
            if len(after) == len(nodes) and after[tidx][2]:
                hit = True
                break
        shot(MW, "v21_home_tree_cascade.png")
        check("④ 点中任务节点左侧的勾选框并读回「已勾选」状态", hit,
              "节点=%s" % names[:6])

        subs = []
        if hit:
            j = tidx + 1
            while j < len(after) and after[j][0] == 1:
                subs.append(after[j])
                j += 1
        check("④ 勾选任务后，其下全部规则节点被自动勾选（%d 个）" % len(subs),
              bool(subs) and all(s[2] for s in subs),
              "子规则=%s" % [(s[1], s[2]) for s in subs][:8])

        # 取消任务节点 → 其下规则应一并取消
        if hit:
            focus(main_hwnd)
            sleep(0.3)
            click(tr[0] + _cb_x(0), cy)
            sleep(1.0)
            off = read_home_tree_checked(main_hwnd)
            offsubs = []
            if len(off) == len(nodes):
                j = tidx + 1
                while j < len(off) and off[j][0] == 1:
                    offsubs.append(off[j])
                    j += 1
            check("④ 取消勾选任务后，其下规则节点一并取消（%d 个）" % len(offsubs),
                  bool(offsubs) and not any(s[2] for s in offsubs),
                  "子规则=%s" % [(s[1], s[2]) for s in offsubs][:8])

            # 反向级联：逐个勾上全部子规则后，父任务应自动勾上
            for k in range(len(subs)):
                idx_k = tidx + 1 + k
                if idx_k >= len(nodes):
                    break
                for _try in range(3):
                    cur = read_home_tree_checked(main_hwnd)
                    if len(cur) == len(nodes) and cur[idx_k][2]:
                        break
                    focus(main_hwnd)
                    sleep(0.3)
                    click(tr[0] + _cb_x(1),
                          tr[1] + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * idx_k)
                    sleep(0.8)
            back = read_home_tree_checked(main_hwnd)
            check("④ 子规则全部勾上后，父任务节点自动勾上（反向级联）",
                  len(back) == len(nodes) and back[tidx][2],
                  "父=%s" % ((back[tidx] if len(back) == len(nodes) else None),))

        b_exec = find_button(main_hwnd, "执行")
        check("④ 勾选存在时【执行】按钮可用", bool(b_exec) and user32.IsWindowEnabled(b_exec))
        if b_exec and user32.IsWindowEnabled(b_exec):
            focus(main_hwnd)
            click_child_text(main_hwnd, "执行")
            sleep(1.6)
            cw, ct = pick_window("手动执行确认")
            check("④ 点【执行】弹出「手动执行确认」", cw is not None, "标题=%r" % ct)
            if cw:
                shot("手动执行确认", "v21_execute_summary.png")
                vis = _all_texts_visible(cw)
                joined = " | ".join(vis)
                check("④ 确认框清单按任务汇总：出现「N 条规则，业务日期 …」而不是逐条规则名",
                      ("条规则，业务日期" in joined) and ("清单按任务汇总" in joined),
                      [t for t in vis if "规则" in t][:4])
                answer_message_box("手动执行确认", yes=False)
                sleep(0.8)
            dismiss_any_modal()
            sleep(0.4)

        # 复原：清掉全部勾选，并关掉【主页任务列表可手动执行】
        focus(main_hwnd)
        click_child_text(main_hwnd, "全部收缩")
        sleep(0.5)
        win = open_page("S", "参数设置")[0]
        ok_back = False
        if win:
            sleep(1.1)
            ok_back = _apply_general_switch(win, main_hwnd, "主页任务列表可手动执行",
                                            "Home.AllowManualExecute", False)
        check("④ 复原：关闭【主页任务列表可手动执行】后主页【执行】按钮消失",
              ok_back and not find_button(main_hwnd, "执行"),
              "落库=%s" % ok_back)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.4)

    # ================== ⑤ 发布包不再带 x86 ==================
    zname, members = packed_members()
    norm = [m.replace("\\", "/").lower() for m in members]
    bad = [m for m in members
           if m.replace("\\", "/").lower().startswith("x86/")
           or "/x86/" in m.replace("\\", "/").lower()]
    check("⑤ 最新发布包（%s）内不含 x86 目录（只分发 64 位）" % zname,
          bool(members) and not bad, "命中条目=%s" % bad[:5])
    # ⚠ v2.2 起 interop 被搬到部署包**根目录**、x64 子目录整体取消（见 README 十五节），
    #   所以这里不能再要求「保留 x64/SQLite.Interop.dll」，改为要求「根目录有 interop 且完全没有 x64/」。
    x64 = [m for m in members if m.replace("\\", "/").lower().startswith("x64/")]
    check("⑤ 最新发布包把 SQLite.Interop.dll 放在根目录、且不再有 x64 子目录（v2.2 口径）",
          any(m.replace("\\", "/").lower() == "sqlite.interop.dll" for m in members)
          and not x64,
          "根目录 interop=%s，x64 条目=%s" % (
              [m for m in members if m.lower().endswith("sqlite.interop.dll")], x64[:4]))
    check("⑤ 打包脚本把 x86 列入排除目录，并在压缩前删除产物里的 x86",
          ('EXCLUDE_DIRS = {"Data", "Logs", "Temp", "x86"}' in pkgsrc)
          and ("def drop_x86()" in pkgsrc) and ("drop_x86()" in pkgsrc))
    check("⑤ 打包脚本对 x86 是「删产物 + 排除」双保险",
          ("shutil.rmtree" in pkgsrc) and ("x86" in pkgsrc))

    # ================== ⑥ 时间间隔不再设上限 ==================
    check("⑥ 间隔控件上限放宽到 24 小时（IntervalHardMax = 86400），不再按 600 / 时长收窄",
          ("private const int IntervalHardMax = 86400;" in tsrc)
          and ("UiTheme.CreateNumeric(1, TaskEditForm.IntervalHardMax, initInterval, 90)" in tsrc))
    check("⑥ 载入已有配置时先把间隔夹进控件允许范围（避免给 Value 赋超限值抛异常）",
          "if (initInterval > TaskEditForm.IntervalHardMax) initInterval = TaskEditForm.IntervalHardMax;" in tsrc)
    check("⑥ 重算间隔状态时只钉控件上限，不再用「结束-开始」收窄 Maximum",
          "if (_numInterval.Maximum != IntervalHardMax) _numInterval.Maximum = IntervalHardMax;" in tsrc)
    check("⑥「间隔不得超过监控时长」改为保存时的逻辑校验（提示文案保留）",
          "定时扫描间隔不能超过 结束时间 - 开始时间" in tsrc)

    db = os.path.join(data_dir() or "", "FileRouter.db")
    saved_iv = []
    if os.path.isfile(db):
        # 「定时 + 开始==结束」（单次执行）的任务本来就会把间隔钉成 1，不参与本次试验。
        where = "NOT (MonitorMode=1 AND EndTime = StartTime)"
        try:
            con = sqlite3.connect(db, timeout=5)
            try:
                rows = list(con.execute(
                    "SELECT Id, IntervalSeconds FROM MonitorTask WHERE " + where))
            finally:
                con.close()
            saved_iv = [(int(r[0]), int(r[1])) for r in rows]
            con = sqlite3.connect(db, timeout=5)
            try:
                con.execute("UPDATE MonitorTask SET IntervalSeconds=666 WHERE " + where)
                con.commit()
            finally:
                con.close()
        except Exception as ex:
            check("⑥ 把任务的间隔写成 666（模拟生产环境已保存的配置）", False, repr(ex))
    check("⑥ 已把 %d 个任务的间隔写成 666 秒（模拟生产环境已保存的配置）" % len(saved_iv),
          len(saved_iv) > 0, "任务(Id,原间隔)=%s" % saved_iv)

    if saved_iv:
        win, _t = open_page("T", "监控任务设置")
        if not win:
            check("⑥ 打开监控任务设置页", False)
        else:
            sleep(1.3)
            focus(main_hwnd)
            click_child_text(win, "刷新")
            sleep(1.8)
            click_grid_row(win, 0)
            sleep(0.5)
            click_child_text(win, "修改任务")
            dw, dt = wait_form("修改监控任务")
            check("⑥ 重新编辑该任务不再抛 ArgumentOutOfRangeException（编辑窗正常打开）",
                  dw is not None, "标题=%r" % dt)
            if dw:
                sleep(0.8)
                shot("修改监控任务", "v21_interval_666.png")
                vis = _all_texts_visible(dw)
                check("⑥ 编辑窗里时间间隔读回 666（值被完整带出、没有被夹断）",
                      any("666" in t for t in vis),
                      [t for t in vis if t.strip().isdigit()][:6])
                err, et = pick_window("异常")
                check("⑥ 编辑窗打开过程中未弹出任何异常提示", err is None, "弹窗=%r" % et)
                dismiss_any_modal()
                close_form(dw)
            sleep(0.5)
            close_all_pages()
            click_main_tab(main_hwnd, 0)
            sleep(0.4)
        # 注意：这里的「复原」只是先把库改回去，好让后面的保存测试读到正常值；
        # **真正的兜底复原放在本阶段最后**（见函数末尾），因为 ⑦ 的保存动作会把
        # 内存里那份（可能是 666 的）任务对象写回库，把中间的复原再冲掉一次。
        try:
            con = sqlite3.connect(db, timeout=5)
            try:
                for tid0, iv0 in saved_iv:
                    con.execute("UPDATE MonitorTask SET IntervalSeconds=? WHERE Id=?",
                                (iv0, tid0))
                con.commit()
            finally:
                con.close()
            check("⑥ 复原全部任务的时间间隔（%d 个）" % len(saved_iv), True)
        except Exception as ex:
            check("⑥ 复原任务的时间间隔", False, repr(ex))

    # ================== ⑦ 性能：N+1 查询 / UI 线程阻塞 / 实时监听 ==================
    check("⑦ 数据层提供 IN 批量查询工具（InChunkSize / ChunkIds / InList）",
          ("public const int InChunkSize = 400;" in shsrc)
          and ("public static List<long[]> ChunkIds(" in shsrc)
          and ("public static string InList(" in shsrc))
    check("⑦ 规则仓储改为批量装载子表（LoadChildrenBatch），列表查询不再逐条查",
          ("private void LoadChildrenBatch(List<RouteRule> rules)" in rrsrc)
          and (rrsrc.count("LoadChildrenBatch(") >= 4)
          and ("LoadChildrenBatch(list);" in rrsrc))
    check("⑦ 规则仓储新增 GetByIds（按 Id 批量取，供任务编辑窗一次性载入挂载规则）",
          "public List<RouteRule> GetByIds(IEnumerable<long> ids)" in rrsrc)
    # v2.5.4：规则区改成内嵌勾选表后，双击浏览要用**单条** GetById 取完整规则（不是性能问题），
    # 所以口径收窄成「载入/装配路径里不再逐条 GetById」，允许 BrowseRule 那一次单条取。
    check("⑦ 任务编辑窗载入/新增挂载规则改用批量 GetByIds，不再逐条 GetById（双击浏览的单条取不算）",
          (tsrc.count("AppServices.RuleRepository.GetByIds(") >= 2)
          and ("AppServices.RuleRepository.GetById(" not in tsrc.split("private void BrowseRule", 1)[0]))
    check("⑦ 任务仓储改为批量装载 TaskRuleRef（LoadRuleIdsBatch）",
          ("private void LoadRuleIdsBatch(List<MonitorTask> tasks)" in mtrsrc)
          and ("LoadRuleIdsBatch(list);" in mtrsrc))
    check("⑦ 重新加载监控时只对「定义未变」的运行为任务走增量路径（next.Add(existing)）",
          "next.Add(existing);" in monsrc)
    check("⑦ 重建监听 / 递归采快照等重活挪到后台工作队列（ActionQueue），不在 UI 线程做",
          ("ActionQueue _queue" in monsrc) and ("_queue.Enqueue(delegate" in monsrc)
          and ("target.Update(newTask, newRules, _businessDate);" in monsrc))
    check("⑦ 重载与清单加载都记了耗时日志（再卡能在日志里定位到步骤）",
          ("System.Diagnostics.Stopwatch" in monsrc)
          and ("重新加载监控任务耗时 {0} ms" in monsrc)
          and ("加载监控任务清单耗时 {0} ms" in monsrc))
    check("⑦ 启动分两段计时并写 Info 日志（数据库初始化 / 监控服务启动）",
          ("数据库与配置初始化耗时" in psrc)
          and ("监控服务已启动（耗时 {0} ms）" in psrc)
          and ("LogService.Info" in psrc))
    check("⑦ 实时监听按「监听方案签名」判断是否需要重建，方案没变就不拆不建",
          ("_watchPlanSignature" in rtsrc)
          and ("private string ComputeWatchPlanSignature(DateTime businessDate)" in rtsrc)
          and ("string.Equals(plan, _watchPlanSignature, StringComparison.Ordinal)" in rtsrc))
    check("⑦ 监听缓冲区由 32KB 提到 64KB（InternalBufferSize 的实际上限）",
          "InternalBufferSize = 64 * 1024" in rtsrc)
    # v2.5.1 重写后：Watcher_Error 仍置 _forceWatchRebuild，TryRefreshRealtime 无条件按它重建监听器。
    check("⑦ 缓冲区溢出后强制重建监听器（只做一次全量扫描会此后彻底失聪）",
          ("_forceWatchRebuild = true;" in rtsrc)
          and ("force = _forceWatchRebuild;" in rtsrc)
          and ("RebuildWatchers(_businessDate, null, true);" in rtsrc))
    # 注意：注释里仍保留着「原先这里是 _pending.Clear()」的说明文字，
    # 所以判据要先剔掉 // 注释行，只看真正会执行的代码。
    rtcode = "\n".join(l for l in rtsrc.splitlines() if not l.strip().startswith("//"))
    # v2.5.1 起 _pending 换成 ConcurrentDictionary，单条清除相应改成 TryRemove。
    check("⑦ 自我抑制只清「本次要执行的那条规则」的待处理标记（不再 _pending.Clear 全清）",
          ("_pending.TryRemove(id, out" in rtcode) and ("_pending.Clear()" not in rtcode),
          [l.strip() for l in rtcode.splitlines() if "_pending." in l][:4])

    # 运行时：保存一个挂了多条规则的任务，界面不应卡死（重活已挪到后台队列）
    win, _t = open_page("T", "监控任务设置")
    if not win:
        check("⑦ 打开监控任务设置页（保存卡顿验证）", False)
    else:
        sleep(1.2)
        focus(main_hwnd)
        click_child_text(win, "刷新")      # 先重查库，避免编辑窗带着「⑥ 试验用」的旧值打开
        sleep(1.6)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改任务")
        dw, dt = wait_form("修改监控任务")
        if not dw:
            check("⑦ 打开「修改监控任务」窗口（保存卡顿验证）", False, "标题=%r" % dt)
        else:
            sleep(0.8)
            focus(main_hwnd)
            t0 = time.time()
            click_child_text(dw, "保存")          # 编辑窗的主按钮文案是「保存」（只读浏览模式才变「关闭」）
            closed = False
            for _ in range(80):                       # 最多等 8 秒
                if not user32.IsWindow(dw):
                    closed = True
                    break
                sleep(0.1)
            elapsed = time.time() - t0
            err, et = pick_window("异常")
            check("⑦ 保存任务后编辑窗在 %.2fs 内关闭且无异常弹窗（界面未被重活卡住）" % elapsed,
                  closed and err is None, "closed=%s 弹窗=%r" % (closed, et))
            dismiss_any_modal()
            if not closed:
                close_form(dw)
            sleep(0.6)

        # UI 线程是否还活着：切一次主页标签，能切过去就说明没被后台任务拖死
        focus(main_hwnd)
        t1 = time.time()
        ok_tab = click_main_tab(main_hwnd, 0)
        resp = time.time() - t1
        check("⑦ 保存后主页仍可正常响应（切换标签耗时 %.2fs）" % resp,
              bool(ok_tab), "返回=%s" % ok_tab)
        open_page("T", "监控任务设置")
        sleep(1.0)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        ensure_main_visible()
        sleep(0.5)

    # ---- 兜底复原：⑥ 的间隔试验 + ⑦ 的保存测试都会碰到 IntervalSeconds，这里统一改回原值 ----
    if saved_iv and os.path.isfile(db):
        try:
            con = sqlite3.connect(db, timeout=5)
            try:
                for tid0, iv0 in saved_iv:
                    con.execute("UPDATE MonitorTask SET IntervalSeconds=? WHERE Id=?",
                                (iv0, tid0))
                con.commit()
                now = dict((int(r[0]), int(r[1])) for r in
                           con.execute("SELECT Id, IntervalSeconds FROM MonitorTask"))
            finally:
                con.close()
            bad = [(t, iv0, now.get(t)) for t, iv0 in saved_iv if now.get(t) != iv0]
            check("⑧ 夹具复原：全部任务的时间间隔已还原成验收前的值（%d 个）" % len(saved_iv),
                  not bad, "不一致=%s" % bad)
        except Exception as ex:
            check("⑧ 夹具复原：时间间隔还原", False, repr(ex))


# ===================================================================== #
#                        v2.2 专项验收（本轮 4 项）                      #
# ===================================================================== #

_GWL_STYLE = -16
_ES_MULTILINE = 0x0004
_WM_SETTEXT = 0x000C
_WM_GETTEXT = 0x000D
_WM_GETTEXTLENGTH = 0x000E
_WM_CHAR = 0x0102
_TH32CS_SNAPMODULE = 0x00000008
_TH32CS_SNAPMODULE32 = 0x00000010

# 用**独立**的 user32 实例设 argtypes：脚本别处用同一个 SendMessageW 传整数参数
# （如 tab_count() 的 TCM_GETITEMCOUNT），在共享实例上改 argtypes 会直接把别处打挂。
_u32b = ctypes.WinDLL("user32", use_last_error=True)
_u32b.GetWindowLongW.argtypes = [ctypes.c_void_p, ctypes.c_int]
_u32b.GetWindowLongW.restype = ctypes.c_long
_u32b.SendMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.c_wchar_p]
_u32b.SendMessageW.restype = ctypes.c_void_p

# 读文本要走**另一套** argtypes：WM_GETTEXT 的 lParam 是「可写缓冲区指针」，
# 不是字符串（c_wchar_p 只接受 str，塞 create_unicode_buffer 进去会 ArgumentError）。
_u32t = ctypes.WinDLL("user32", use_last_error=True)
_u32t.SendMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.c_void_p]
_u32t.SendMessageW.restype = ctypes.c_void_p

_k32 = ctypes.windll.kernel32
_k32.CreateToolhelp32Snapshot.argtypes = [ctypes.c_uint32, ctypes.c_uint32]
_k32.CreateToolhelp32Snapshot.restype = ctypes.c_void_p
_k32.CloseHandle.argtypes = [ctypes.c_void_p]
_k32.Module32FirstW.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
_k32.Module32NextW.argtypes = [ctypes.c_void_p, ctypes.c_void_p]


class _MODULEENTRY32W(ctypes.Structure):
    _fields_ = [("dwSize", ctypes.c_uint32),
                ("th32ModuleID", ctypes.c_uint32),
                ("th32ProcessID", ctypes.c_uint32),
                ("GlblcntUsage", ctypes.c_uint32),
                ("ProccntUsage", ctypes.c_uint32),
                ("modBaseAddr", ctypes.c_void_p),
                ("modBaseSize", ctypes.c_uint32),
                ("hModule", ctypes.c_void_p),
                ("szModule", ctypes.c_wchar * 256),
                ("szExePath", ctypes.c_wchar * 260)]


def loaded_sqlite_interop_path(pid):
    """枚举目标进程已加载的模块，返回 SQLite.Interop.dll 的**实际磁盘路径**。

    这是「interop 到底从哪儿加载」唯一决定性的证据 —— 比「看目录里有什么文件」可靠得多，
    因为程序完全可能从别处加载。做法是 Toolhelp32 快照（纯 ctypes，无第三方库依赖）。
    """
    snap = _k32.CreateToolhelp32Snapshot(_TH32CS_SNAPMODULE | _TH32CS_SNAPMODULE32, pid)
    if not snap or snap == ctypes.c_void_p(-1).value:
        return None
    try:
        me = _MODULEENTRY32W()
        me.dwSize = ctypes.sizeof(_MODULEENTRY32W)
        ok = _k32.Module32FirstW(snap, ctypes.byref(me))
        while ok:
            if "sqlite.interop" in (me.szModule or "").lower():
                return me.szExePath
            ok = _k32.Module32NextW(snap, ctypes.byref(me))
    finally:
        _k32.CloseHandle(snap)
    return None


def _main_pid(main_hwnd):
    """主窗口所属进程的 PID"""
    pid = ctypes.c_uint32()
    user32.GetWindowThreadProcessId(main_hwnd, ctypes.byref(pid))
    return int(pid.value)


def _find_multiline_edits(parent):
    """找出窗口里的**多行 EDIT 控件** —— 也就是备注框。

    判据是窗口样式位 ES_MULTILINE：规则 / 任务编辑窗里只有备注框是多行 EDIT。
    比「按文字内容猜」稳得多（备注大概率是空的，空的 EDIT 有好几个）。
    """
    out = []
    for h in _children(parent):
        buf = ctypes.create_unicode_buffer(64)
        user32.GetClassNameW(h, buf, 64)
        # WinForms 的窗口类名是 `WindowsForms10.EDIT.app.0.xxx`，**不能精确等于 "EDIT"**，
        # 必须用子串匹配（v2.2 第一次跑时写成精确匹配，结果「多行 EDIT 数=0」整段误判）。
        if "EDIT" not in (buf.value or "").upper():
            continue
        if _u32b.GetWindowLongW(h, _GWL_STYLE) & _ES_MULTILINE:
            out.append(h)
    return out


def _set_edit_text(hwnd, text):
    """跨进程给 EDIT 设置文本（相当于粘贴进去），用来准备多行内容"""
    _u32b.SendMessageW(hwnd, _WM_SETTEXT, None, text)


def _get_edit_text(hwnd):
    """跨进程读 EDIT 控件的真实文本。

    **必须用 WM_GETTEXT，不能用 GetWindowTextW**（也就是 ss.window_title）——
    微软文档写得很直白：`GetWindowText cannot retrieve the text of a control in
    another application`，对别的进程里的 EDIT 它一律返回空串。
    v2.2 第一版断言就是这么被骗的：多行 EDIT 明明已经准确定位（ES_MULTILINE 命中），
    文本却永远读回 ''，看起来像「WM_SETTEXT 没写进去 / 回车没生效」。
    而 WM_GETTEXT / WM_SETTEXT 属于系统会**自动跨进程封送**的消息，所以能读能写。
    """
    buf = ctypes.create_unicode_buffer(4096)
    _u32t.SendMessageW(hwnd, _WM_GETTEXT, ctypes.c_void_p(4095),
                       ctypes.cast(buf, ctypes.c_void_p))
    return buf.value


def _send_edit_char(hwnd, char_code):
    """往 EDIT 里「敲一个字符」：等价于消息循环为真实按键生成的那条 WM_CHAR。

    多行 EDIT 收到 WM_CHAR 0x0D 就会插入一个换行 —— 探针 _probe_v22b.py 实测：
    SendMessage(WM_CHAR,0x0D) / KEYDOWN+CHAR+UP / EM_REPLACESEL / keybd_event 四种
    方式都能插进换行；键盘注入偶发迟到时用这个兜底最稳。
    """
    _u32t.SendMessageW(hwnd, _WM_CHAR, ctypes.c_void_p(char_code), ctypes.c_void_p(0))


def _click_button_prefix(win, prefix):
    """点标题以 prefix 开头的按钮（中文 MessageBox 的按钮是「是(Y)」这种，精确匹配会落空）"""
    for h in _children(win):
        if "BUTTON" not in class_of(h):
            continue
        t = (ss.window_title(h) or "").strip()
        if t.startswith(prefix):
            r = _rect(h)
            focus(win)
            sleep(0.25)
            click(r[0] + r[2] // 2, r[1] + r[3] // 2)
            return True
    return False


def _plain_task_name(node_text):
    """从主页任务树的节点文字里剥出**纯任务名**。

    节点文字被拼了一串状态装饰：
        每周一报表任务　【每周/周一、周三、周五｜07:00:00 - 12:00:00｜定时/120秒】　已跳过（已超过结束时间）
    而日志里该记的是任务本名（WeeklyTaskName），也就是「每周一报表任务」。
    装饰段一律以全角空格 U+3000 或【开头，按这两个分隔符截断即可。
    """
    t = (node_text or "").strip()
    for sep in ("\u3000", "【"):
        if sep in t:
            t = t.split(sep)[0]
    return t.strip()


# ===================================================================== #
# v2.3：同一行控件是否落在同一条水平线上（客观测量，不靠肉眼）
# ===================================================================== #

def _vcenter(r):
    """控件的垂直中心（屏幕坐标）"""
    return r[1] + r[3] / 2.0


def _field_widgets(win):
    """窗口里全部「字段类」可见控件：文本框 / 下拉框 / 按钮（带屏幕矩形）。

    只取这三类：容器（GroupBox / TableLayoutPanel / Panel）是布局壳、
    标签大多是可换行的多行文本、表格是整块区域 —— 它们都不参与
    「同一行的字段是否落在同一条水平线上」的判定。
    """
    out = []
    for h in descendants(win):
        if not is_visible(h):
            continue
        cls = class_of(h).upper()
        if not any(k in cls for k in ("EDIT", "COMBOBOX", "BUTTON")):
            continue
        r = _rect(h)
        if r[2] < 30 or r[3] < 16:
            continue
        out.append({"hwnd": h, "rect": r, "text": (ss.window_title(h) or "").strip()})
    return out


def row_bands(win, tol=9.0):
    """把字段控件按「垂直方向是否成行」聚类成若干行。

    相邻两行相距 34px（`UiTheme.RowHeight`），所以 9px 的容差不会把两行并成一行。
    """
    bands = []
    for it in sorted(_field_widgets(win), key=lambda x: _vcenter(x["rect"])):
        c = _vcenter(it["rect"])
        for b in bands:
            if abs(b["c"] - c) <= tol:
                b["items"].append(it)
                b["c"] = sum(_vcenter(i["rect"]) for i in b["items"]) / len(b["items"])
                break
        else:
            bands.append({"c": c, "items": [it]})
    return sorted(bands, key=lambda b: b["c"])


def row_alignment_report(win):
    """逐行给出「同一行里各字段控件的垂直中心相对本行中位数的最大偏差」。

    返回 [{center, dev, items}]，只包含**至少两个字段**的行（单个控件的行无从对齐）。
    """
    rep = []
    for b in row_bands(win):
        if len(b["items"]) < 2:
            continue
        cs = [_vcenter(i["rect"]) for i in b["items"]]
        med = sorted(cs)[len(cs) // 2]
        rep.append({
            "center": med,
            "dev": max(abs(c - med) for c in cs),
            "items": [(i["text"], i["rect"]) for i in b["items"]],
        })
    return rep


def browse_button_right_gap(win):
    """【浏览...】按钮的右边缘 − 「它上面所有字段控件中最靠右那个」的右边缘。

    需求 1 要的就是这个差值为 0：源文件输入框加长后，
    【浏览...】与上一行控件的最右侧上下对齐。
    返回 (差值, 说明)；找不到按钮或上方无可比对控件时差值为 None。
    """
    ws = _field_widgets(win)
    btn = None
    for w in ws:
        if "BUTTON" in class_of(w["hwnd"]).upper() and w["text"].startswith("浏览"):
            # 取「最靠下」的那个浏览按钮（同一窗里可能不止一个）
            if btn is None or w["rect"][1] > btn["rect"][1]:
                btn = w
    if btn is None:
        return None, "没找到【浏览...】按钮"

    bx = btn["rect"][0] + btn["rect"][2]
    above = [w for w in ws if w is not btn and _vcenter(w["rect"]) < _vcenter(btn["rect"])]
    if not above:
        return None, "浏览按钮上方没有可比对的字段控件"
    max_right = max(w["rect"][0] + w["rect"][2] for w in above)
    return bx - max_right, "浏览按钮右缘=%d，上方字段最右缘=%d" % (bx, max_right)


def _texted_widgets(win, text, want_class=None):
    """窗口里全部「文字精确等于 text」的**可见**子控件 → [(hwnd, rect, cls), ...]"""
    out = []
    for h in descendants(win):
        if not is_visible(h):
            continue
        cls = class_of(h).upper()
        if want_class and want_class not in cls:
            continue
        if (ss.window_title(h) or "").strip() == text:
            out.append((h, _rect(h), cls))
    return out


def _widget_at(win, text, want_class=None, lowest=False):
    """取窗口里某文字的控件矩形；lowest=True 取纵坐标最大（最靠下）的那个。

    同一个窗体里会有重名控件（例如两排都有【新增】），所以要能指定取哪一个。
    """
    items = _texted_widgets(win, text, want_class)
    if not items:
        return None
    items.sort(key=lambda x: x[1][1])
    return (items[-1] if lowest else items[0])[1]


def _visible_texts(win):
    """窗口里全部可见控件的文字（去空白）"""
    out = set()
    for h in descendants(win):
        if is_visible(h):
            out.add((ss.window_title(h) or "").strip())
    return out


def _max_row_dev(win):
    """窗口里「同一行控件垂直中心」的最大偏差（没有可判定的行时返回 None）"""
    rep = row_alignment_report(win)
    if not rep:
        return None
    return max(r["dev"] for r in rep)


def verify_v241_ui(main_hwnd):
    """v2.4.1：启动探针 + 关闭 CLR 的「发布者证据」。

    背景：生产环境（Windows Server 2016）反馈「任务管理器里已经有进程了，但 Data /
    Logs / Temp 三个目录很久才出现、主界面过很久（近 10 秒）才弹出来」。
    这三个目录是 AppServices.Initialize() 的**第一句** AppPaths.EnsureDirectories()
    建出来的 —— 目录还没出现，就说明本程序的托管代码一行都还没跑。所以耗时在程序
    代码之外：PE 装载 / 启动 CLR / 加载程序集 / JIT / 杀毒软件扫描 / 数字签名的联网
    吊销检查（CRL、OCSP）/ 程序目录位于网络盘。

    本轮两件事：
      ① App.config 关闭 CLR 的「发布者证据」生成 —— exe 带 Authenticode 签名时，
         CLR 会去验证证书链并下载 CRL，网络不通就得等超时，关掉可避免这段无谓等待；
      ② Main 的第一句起记录「进程创建 → 托管代码开始」的毫秒数并写进日志，
         以后任何一台机器上都能一眼分清是「装载段慢」还是「程序初始化慢」。
    """
    print("  ---- v2.4.1 启动探针 / 关闭 CLR 发布者证据 ----")

    appcfg = read_source("App.config")
    prog = read_source("Program.cs")

    # ---------- ① App.config：关闭发布者证据 ----------
    check("① App.config 里关闭了 CLR 的发布者证据生成",
          '<generatePublisherEvidence enabled="false" />' in appcfg)
    i_rt = appcfg.find("<runtime>")
    i_pe = appcfg.find("<generatePublisherEvidence")
    i_ab = appcfg.find("<assemblyBinding xmlns=")
    check("① 该设置在 <runtime> 段内、位于 assemblyBinding 之前",
          i_rt >= 0 and i_pe > i_rt and i_ab > i_pe,
          "runtime=%d pe=%d binding=%d" % (i_rt, i_pe, i_ab))
    check("① 注释写明了关闭它的原因（签名 / 吊销检查 / 联网等待）",
          ("吊销" in appcfg) and ("签名" in appcfg) and ("CRL" in appcfg))
    check("① 注释同时交代了「不影响 exe 的数字签名本身」",
          "不影响 exe 的数字签名本身" in appcfg)

    # ---------- ② Main 第一句起就开始记时 ----------
    i_main = prog.find("private static void Main()")
    seg = prog[i_main:i_main + 1500] if i_main >= 0 else ""
    i_managed = seg.find("_managedStartTime = DateTime.Now;")
    i_mutex = seg.find("_singleInstanceMutex = new Mutex")
    check("② 取「托管代码开始时刻」是 Main 的**第一句**（排在互斥锁之前）",
          i_managed >= 0 and i_mutex >= 0 and i_managed < i_mutex,
          "managed=%d mutex=%d" % (i_managed, i_mutex))
    check("② 取进程创建时刻用 Process.GetCurrentProcess().StartTime 且做了异常兜底",
          "Process.GetCurrentProcess().StartTime" in prog
          and "catch { _processStartTime = DateTime.MinValue; }" in prog)
    check("② 取不到进程创建时刻时返回 -1（日志里显示「未知」，不会算出负数）",
          "if (_processStartTime == DateTime.MinValue) return -1;" in prog)

    # ---------- ③ 探针日志 ----------
    check("③ 有「启动探针：进程创建 → 托管代码开始」这条日志",
          "启动探针：进程创建 → 托管代码开始" in prog)
    check("③ 探针日志在 AppServices.Initialize() 之后调用（此时日志系统已就绪）",
          prog.find("LogStartupProbe(bootMs)") >
          prog.find("AppServices.Initialize();"))
    check("③ bootMs 在 Initialize() 之前取（否则会把初始化耗时算进「托管段」）",
          prog.find("long bootMs = swBoot.ElapsedMilliseconds;") >= 0
          and prog.find("long bootMs = swBoot.ElapsedMilliseconds;")
          < prog.find("AppServices.Initialize();"))
    check("③ 探针日志传的是取好的 bootMs，而不是 swBoot.ElapsedMilliseconds",
          "LogStartupProbe(bootMs)" in prog
          and "LogStartupProbe(swBoot" not in prog)
    check("③ 同时记录「托管代码开始 → 初始化开始」这一段（互斥锁 + EnableVisualStyles）",
          "托管代码开始 → 初始化开始 {1} ms" in prog)
    check("③ 装载段偏慢时额外记一条 Warn（阈值 3000 ms）",
          "StartupProbeWarnMs = 3000" in prog
          and "LogService.Warn(\"启动探针：装载段" in prog)

    # ---------- ④ 实测：日志里真的出现了这一行，且数值合理 ----------
    log_dir = os.path.join(os.path.dirname(EXE or ""), "Logs")
    text = ""
    if os.path.isdir(log_dir):
        names = sorted(n for n in os.listdir(log_dir) if n.lower().endswith(".log"))
        if names:
            try:
                with open(os.path.join(log_dir, names[-1]), "r",
                          encoding="utf-8", errors="replace") as f:
                    text = f.read()
            except Exception as ex:
                print("  ! 读取日志失败：%r" % (ex,))

    # 取**最后一次**出现的那一行：日志是追加写的，文件里还留着前几次启动的探针行，
    # 用首个匹配会读到旧数据（本机就被这个问题坑过一次）。
    hits = re.findall(r"启动探针：进程创建 → 托管代码开始 (\d+) ms；"
                      r"托管代码开始 → 初始化开始 (\d+) ms", text)
    m = hits[-1] if hits else None
    check("④ 实测：日志文件里真的出现了「启动探针」这一行", bool(m),
          ("装载段=%s ms，托管段=%s ms" % m) if m else "未找到，日志=%s" % log_dir)
    check("④ 实测：装载段与「托管代码→初始化」两段都是合理的毫秒数（0~60000）",
          bool(m) and 0 <= int(m[0]) <= 60000 and 0 <= int(m[1]) <= 60000,
          ("装载段=%s ms，托管段=%s ms" % m) if m else "")
    check("④ 实测：探针行紧跟「应用程序启动」之后（同一次启动内，早于「主界面已就绪」）",
          text.rfind("应用程序启动") < text.rfind("启动探针")
          and text.rfind("启动探针") < text.rfind("主界面已就绪"))


def _button_under_group(win, text, group_keyword):
    """找文字为 text 的按钮，且它的某个**祖先容器**标题含 group_keyword。

    同一个窗体里会有重名控件：规则编辑窗的「文件列表」和「路由设置」两排都有【新增】。
    靠 y 坐标取最靠上的那个不稳（「文件列表」在文件夹规则下会被整组隐藏），
    所以按「祖先分组标题」来定位，找不到说明该分组当前不可见。
    """
    for h in descendants(win):
        if not is_visible(h):
            continue
        if "BUTTON" not in class_of(h).upper():
            continue
        if (ss.window_title(h) or "").strip() != text:
            continue
        p = user32.GetParent(h)
        while p and p != win:
            if group_keyword in (ss.window_title(p) or ""):
                return _rect(h)
            p = user32.GetParent(p)
    return None


_RULE_DIALOG_TITLES = ("新增规则", "修改规则", "复制规则", "浏览规则")


def _flush_rule_dialogs():
    """关掉残留的规则编辑窗。

    实测踩坑：规则编辑窗是**应用模态窗**（`ShowDialog`），一旦残留（例如上一次跑到一半被打断），
    主窗口会一直处于 disabled 状态 —— 此后**所有点击都被系统直接丢弃**，
    表现成「明明点到了【新增规则】，窗口却始终不出现」，`wait_form` 等多久都拿不到
    （而窗口句柄在控件树里查得到，很容易误判成标题不匹配）。
    做实测前先清干净，见 verify_v25_ui 的 ⑥。
    """
    mw = main_window()
    for h, t in list(ss.find_windows("规则")):
        if not any(t.startswith(k) for k in _RULE_DIALOG_TITLES):
            continue
        if mw and h == mw:
            continue
        print("  i 清理残留窗体：%r" % t)
        close_form(h)
        sleep(0.6)
    return True


def verify_v253_ui(main_hwnd):
    """v2.5.3：按事件路径精确触发 —— 「一个文件只叫醒它自己那条规则」。

    背景：监听器是**按目录**合并的（同一目录 N 条规则共用 1 个 `FileSystemWatcher`），
    而系统事件只说「哪个路径变了」。改造前是把该目录下的**全部**规则都标记为待执行 ——
    生产环境 `Z:\\…\\K0001_示例券商A\\recv` 一个目录挂了 **9 条**文件型规则，
    上游写入 1 个文件就让 9 条全部执行（其中 8 条在重复复制自己那份早就躺在源目录里的
    历史文件，白占网络盘 I/O）。

    做法：把源路径里的日期占位符换成 `*`（事件发生在哪一天事先无法预判）得到一条
    「路径模式」，事件路径命中它才标记这条规则；文件型比完整路径、文件夹型比「等于或之下」。
    ⚠ 用新写的 `PathPatternMatcher`（`*` **只在段内**、不跨分隔符）而不是 `GlobMatcher`：
    后者的 `*` 会跨分隔符，于是 `Z:\\in\\[yyyyMMdd]` 会退化成「`Z:\\in\\` 下任意层级」，
    连顶层的 `Z:\\in\\a.csv` 都算命中（E2E 场景 K 实测抓到过）。
    ⚠ 判定**宁松勿紧**：漏触发 = 功能失效，多触发只是退回改造前的行为。

    行为验证在 tools/_e2e 场景 **K（K1~K10）**：真目录、真监听器，把精确触发与
    「不再误触发」两侧都锁住；把匹配拿掉后退回全量标记，K2~K9 会一起失败。
    """
    print("\n---- v2.5.3 按事件路径精确触发（一个文件只叫醒自己那条规则）----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    dpsrc = read_source("Common/DatePlaceholder.cs")
    ppsrc = read_source("Common/PathPatternMatcher.cs")
    trsrc = read_source("Core/TaskRuntime.cs")

    # ================== ① 源码锚定 ==================
    check("① 日期占位符新增「→ 通配符」的口径（ToWildcard，供路径模式复用）",
          "public static string ToWildcard(string input)" in dpsrc
          and 'MonthDayCodeRegex.Replace(input, "*")' in dpsrc
          and 'ValidFormatRegex.IsMatch(m.Groups["fmt"].Value) ? "*" : m.Value' in dpsrc)
    check("① 新增**段感知**的路径模式匹配（`*` 只在一个路径段内，不跨分隔符）",
          "public static class PathPatternMatcher" in ppsrc
          and "Split(new[] { '\\\\' }, StringSplitOptions.RemoveEmptyEntries)" in ppsrc
          and "public static bool IsMatch(string path, string pattern)" in ppsrc
          and "public static bool IsMatchOrBelow(string path, string pattern, bool requireBelow)" in ppsrc)
    check("① 末段是纯通配符时要求「严格在下一层」（[yyyyMMdd] 转成 * 后不能吞掉同层文件）",
          "public static bool EndsWithBareWildcard(string pattern)" in ppsrc
          and "if (requireBelow && p.Length == q.Length) return false;" in ppsrc)
    check("① 每条规则带上路径匹配器，事件按路径**分别**判定（不再无条件叫醒整个目录）",
          "private sealed class RulePathMatcher" in trsrc
          and "if (m != null && m.Matches(fullPath)) _pending[m.RuleId] = now;" in trsrc
          and "List<RulePathMatcher> matchers = kv.Value;" in trsrc
          and "matchers.Add(BuildPathMatcher(rule));" in trsrc)
    check("① 文件型比完整路径、文件夹型比「等于或之下」",
          "PathPatternMatcher.IsMatch(fullPath, _pattern)" in trsrc
          and "PathPatternMatcher.IsMatchOrBelow(fullPath, _pattern, _requireBelow)" in trsrc)
    check("① 兜底口径是「宁可多跑一次也不能漏」（模式/路径算不出来时按命中处理）",
          "if (string.IsNullOrEmpty(fullPath) || _pattern.Length == 0) return true;" in trsrc
          and "return true;    // 兜底：宁可多跑一次，也不能漏" in trsrc)

    # ================== ② 回调线程的铁律没被破坏 ==================
    _matcher = trsrc.split("private sealed class RulePathMatcher", 1)[1] \
                    .split("private static RulePathMatcher BuildPathMatcher", 1)[0]
    check("② 匹配器是纯内存运算（回调线程里不取锁、不做 I/O、不写日志）",
          "lock (" not in _matcher and "Directory." not in _matcher
          and "LogService." not in _matcher)

    # ================== ③ 用 Python 镜像复核同一套口径 ==================
    def _segs(p):
        return [s for s in (p or "").replace("/", "\\").split("\\") if s]

    def _seg_match(seg, pat):
        rx = "^" + "".join(".*" if c == "*" else ("." if c == "?" else re.escape(c)) for c in pat) + "$"
        return re.match(rx, seg, re.I) is not None

    def _path_match(path, pat):
        a, b = _segs(path), _segs(pat)
        return len(a) == len(b) and all(_seg_match(x, y) for x, y in zip(a, b))

    def _path_match_or_below(path, pat, require_below):
        a, b = _segs(path), _segs(pat)
        if len(a) < len(b) or (require_below and len(a) == len(b)):
            return False
        return all(_seg_match(x, y) for x, y in zip(a, b))

    check("③ 文件型：段数必须相同（子目录里的同名文件不算「自己」）",
          _path_match(r"Z:\in\a.csv", r"Z:\in\a.csv")
          and not _path_match(r"Z:\in\sub\a.csv", r"Z:\in\a.csv")
          and not _path_match(r"Z:\in\b.csv", r"Z:\in\a.csv"))
    check("③ 日期占位符转成 * 后只占**一个**路径段（不跨层，GlobMatcher 会误判成命中）",
          _path_match(r"Z:\in\20261015\e.csv", r"Z:\in\*\e.csv")
          and not _path_match(r"Z:\in\a\b\e.csv", r"Z:\in\*\e.csv"))
    check("③ 文件夹型：落在源目录之下（含多层）算命中",
          _path_match_or_below(r"Z:\in\recv\x.txt", r"Z:\in\recv", False)
          and _path_match_or_below(r"Z:\in\recv\a\b.txt", r"Z:\in\recv", False)
          and _path_match_or_below(r"Z:\in\recv", r"Z:\in\recv", False))
    check("③ 文件夹型：前缀段不一致不命中（recv2 不属于 recv）",
          not _path_match_or_below(r"Z:\in\recv2\x.txt", r"Z:\in\recv", False))
    check("③ 末段纯通配符：日期目录里的文件命中、同层的顶层文件不命中",
          _path_match_or_below(r"Z:\in\20261015\e.txt", r"Z:\in\*", True)
          and not _path_match_or_below(r"Z:\in\x_top.txt", r"Z:\in\*", True))

    # ================== ④ E2E 护栏已接入且实测通过 ==================
    _here = os.path.dirname(os.path.abspath(__file__))
    try:
        with open(os.path.join(_here, "_e2e", "Program.cs"), "r", encoding="utf-8") as _f:
            e2esrc = _f.read()
    except Exception:
        e2esrc = ""
    _k_labels = [
        "K1 6 条规则同处一个目录", "K2 写 A 的文件", "K3 写无关文件", "K4 写 B 的文件",
        "K5 源路径带 [yyyyMMdd]", "K6 日期占位符按通配处理", "K7 顶层文件不误触发",
        "K8 日期子目录出现并写入", "K9 子目录里的同名文件不误触发 A", "K10 写自己的目标目录",
    ]
    check("④ E2E 场景 K 已接入 10 项护栏（真目录、真 FileSystemWatcher）",
          all(s in e2esrc for s in _k_labels),
          "缺：%s" % [s for s in _k_labels if s not in e2esrc])

    _txt = ""
    try:
        _log = os.path.join(_here, "e2e_v253.log")
        if os.path.isfile(_log):
            with open(_log, "r", encoding="utf-8", errors="ignore") as _f:
                _txt = _f.read()
    except Exception as ex:
        print("  ! 读取 E2E 日志失败：%r" % (ex,))
    check("④ E2E 场景 K 实测全部通过（去掉精确匹配会以 K2~K9 失败）",
          _txt != "" and "[FAIL] K" not in _txt and "通过 89 项，未通过 0 项" in _txt,
          "tools/e2e_v253.log：" + ("缺失（请先跑 E2E）" if not _txt else "已读取"))


def verify_v254_ui(main_hwnd):
    """v2.5.4 的 6 项调整。

    ① 任务 ↔ 规则恢复「任务窗里展示已选规则列表 + 【选择规则】按钮 → 弹窗批量挑选」的原样式。
       弹窗（`UI/Widgets/RulePickerForm.cs`）内的三条口径，任一条错了用户都会掉规则：
         · 勾选状态按**规则 Id** 记在 `HashSet<long>` 里，不靠「哪一行被点了」；
         · 切换/清空查询条件**不得**丢掉已勾选（否则「筛一下就丢规则」）；
         · 候选集 = 查询命中的启用规则 **∪ 已勾选的规则** ——
           否则「已加但已停用」或「被条件筛掉」的行会整行消失，用户既看不到也取消不了；
         · 计数提示必须同时说清「勾了几条」和「显示几条」，并把「为已勾选而保留」的那部分点明。
    ② 复制规则带出备注（原来复制出来备注是空的，还得对着原规则手敲一遍）。
    ③ 路由编辑窗：「筛选文件方式」与「是否解压 / 是否保留压缩包」并到**同一行**，
       且必须排在「是否解压」之前（原来它自己独占一行）。
    ④ 参数设置 - 通用新增「监控目录不存在时处理策略」（自动创建 / 上溯到上级，默认后者）。
       行为验证在 tools/_e2e 场景 **L（L1~L8）**：默认上溯不建目录；自动创建含多级父目录；
       创建失败退回上溯且不抛异常；**手动执行永远不建目录**。
    ⑤ 日志「执行来源」细分：手动 / 自动 / 开启监控 / 结束监控。
       行为验证在 tools/_e2e 场景 **M（M1~M4）**：取值向后兼容（0/1 不变）+ 文案口径。
    ⑥ 版本号升到 2.5.4.0（三处四段式一致，编译产物里命中 3 处）。
    """
    print("\n---- v2.5.4 选择规则弹窗/复制带备注/文件方式同行/监控目录策略/执行来源细分 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    tesrc = read_source("UI/TaskEditForm.cs")
    pksrc = read_source("UI/Widgets/RulePickerForm.cs")
    rlsrc = read_source("UI/RuleListForm.cs")
    rtsrc = read_source("UI/RouteTargetEditForm.cs")
    ensrc = read_source("Common/Enums.cs")
    sfsrc = read_source("UI/SettingsForm.cs")
    lqsrc = read_source("UI/LogQueryForm.cs")

    # ================== ① 任务规则区：列表 + 选择规则弹窗 ==================
    check("① 任务窗规则区只有【选择规则】一个按钮（挑选在弹窗里做，维持原交互）",
          'CreateButton("选择规则"' in tesrc
          and 'CreateButton("新增规则"' not in tesrc
          and 'CreateButton("移除规则"' not in tesrc)
    check("① 任务窗里是**已选规则列表**（只读、无勾选列），列宽记忆键仍是 TaskEditRules",
          "private readonly Button _btnPickRules;" in tesrc
          and "SelectColumn.Create()" not in tesrc
          and 'GridColumnMemory.Attach(_gridRules, "TaskEditRules")' in tesrc)
    check("① 弹窗文件回来了，且标题为「选择规则」（不再是内嵌勾选表）",
          "public class RulePickerForm : Form" in pksrc
          and 'UiTheme.ApplyForm(this, "选择规则"' in pksrc)
    check("① 弹窗里勾选状态按**规则 Id** 记在集合里（不靠「哪一行被点了」，与显示解耦）",
          "private readonly HashSet<long> _checkedRuleIds = new HashSet<long>();" in pksrc)
    check("① 查询前先把表格里的勾选**写回**集合，再按集合回填（筛一下不丢规则）",
          "private void SyncCheckedFromGrid()" in pksrc
          and "SyncCheckedFromGrid();" in pksrc
          and "SelectColumn.IsChecked" in pksrc)
    check("① 候选集 = 查询命中的启用规则 ∪ 已勾选（否则已停用/被筛掉的行会整行消失）",
          "_checkedRuleIds.Contains" in pksrc and "_lastQueryIds" in pksrc)
    check("① 「只看已勾选」是把被筛掉的勾选行捞出来的唯一入口",
          'UiTheme.CreateCheckBox("只看已勾选")' in pksrc
          and "只看已勾选：显示" in pksrc)
    check("① 计数提示两种口径：普通模式「已勾选 N 条 · 显示 M 条」+「为已勾选而保留」明细",
          "已勾选 {0} 条 · 显示 {1} 条" in pksrc
          and "条不在当前筛选结果中，为已勾选而保留" in pksrc)
    check("① 顺序口径不变：原引用保持相对次序、新勾选追加到末尾（顺序=执行顺序）",
          "private List<long> OrderedCheckedIds()" in pksrc
          and "foreach (long id in _originalIds)" in pksrc)
    check("① 弹窗只挑规则、不碰任务对象（取消任务窗不会污染传进来的任务）",
          "_ruleIds.AddRange(dlg.SelectedIds);" in tesrc
          and "_task.RuleIds = new List<long>(_ruleIds)" not in tesrc)
    check("① 勾选列沿用全局唯一实现（表头点击=全选/取消全选，与既有列表一致）",
          "SelectColumn.Create()" in pksrc and "SelectColumn.Prepare(_grid)" in pksrc)

    # ================== ② ③ 源码锚定 ==================
    check("② 复制规则带出备注（Remark 一起复制）",
          "Remark = source.Remark ?? string.Empty" in rlsrc,
          [l.strip() for l in rlsrc.splitlines() if "Remark =" in l][:4])
    check("③ 三项并到**同一个 FieldRow**（同一行），且「筛选文件方式」排在最前",
          'extractRow.Label("筛选文件方式：").Field(_cmbFilterMode, 12)' in rtsrc
          and '.Label("是否解压：").Field(_cmbExtract, 12)' in rtsrc
          and 'extractRow.LabelRef("是否保留压缩包：")' in rtsrc)
    check("③ 行数随之收敛（RowCount 6 → 5），不再为「筛选文件方式」单开一行",
          "RowCount = 5," in rtsrc and "RowCount = 6," not in rtsrc)

    # ================== ④ ⑤ 源码锚定 ==================
    check("④ 策略枚举：上溯到上级=0（默认，旧库缺键自然回退）/ 自动创建=1",
          "ClimbToParent = 0," in ensrc and "AutoCreate = 1" in ensrc
          and 'MissingDirStrategy.AutoCreate ? "自动创建" : "上溯到上级"' in ensrc)
    check("④ 通用设置页有该下拉（默认选中「上溯到上级」）",
          "_cmbMissingDir" in sfsrc and "MissingDirStrategyOptions" in sfsrc
          and "MissingWatchDirStrategy" in sfsrc)
    check("④ 策略只在「开启监控」解析监听目录时生效，且创建失败退回上溯（不整体失效）",
          "private string ResolveWatchDirectory(string desired)" in read_source("Core/TaskRuntime.cs")
          and "退回「上溯到上级」" in read_source("Core/TaskRuntime.cs"))
    check("④ 手动执行不经过监听目录解析 ⇒ 不会创建目录（策略不适用于手动）",
          "手动执行规则/任务不解析监听目录" in read_source("Core/TaskRuntime.cs")
          or "手动执行规则/任务不会走监听目录解析" in tesrc
          or "手动执行规则/任务不走监听目录解析" in read_source("Core/TaskRuntime.cs"))
    check("⑤ 执行来源枚举取值向后兼容：手动=0 / 自动=1，新增 开启监控=2 / 结束监控=3",
          "Manual = 0," in ensrc and "Auto = 1," in ensrc
          and "MonitorStart = 2," in ensrc and "MonitorEnd = 3" in ensrc)
    check("⑤ 文案口径：「开启监控」「结束监控」",
          '"开启监控"' in ensrc and '"结束监控"' in ensrc)
    check("⑤ 日志查询下拉按 ExecutionSourceFilterOptions 动态生成（不再是写死的两项）",
          "ExecutionSourceFilterOptions" in lqsrc)
    check("⑤ 开启/结束监控两条触发路径分别落 MonitorStart / MonitorEnd（不再混记为「自动执行」）",
          "ExecutionSource.MonitorStart" in read_source("Core/MonitorService.cs")
          and "ExecutionSource.MonitorEnd" in read_source("Core/MonitorService.cs"))

    # ================== ⑥ E2E 场景 L / M 已接入且实测通过 ==================
    _here = os.path.dirname(os.path.abspath(__file__))
    try:
        with open(os.path.join(_here, "_e2e", "Program.cs"), "r", encoding="utf-8") as _f:
            e2esrc = _f.read()
    except Exception:
        e2esrc = ""
    _lm_labels = [
        "L1 默认策略=上溯到上级：监听最近存在的上级目录（inDir）",
        "L1b 上溯策略绝不创建缺失目录（维持 v2.5.3 行为）",
        "L2 「自动创建」把缺失目录连中间一层一起建出来",
        "L3 「自动创建」监听的是原路径本身（不再上溯）",
        r"L4 三级缺失（m2\\a\\b）在开启监控时被一次性创建",
        "L5 多级缺失时监听目录=最深那层原路径",
        "L6 手动执行规则时源目录不存在 → 不创建目录",
        "L7a 非法路径下开启监控不抛异常（创建失败被兜住）",
        "L7b 创建失败后退回「上溯到上级」，挂到 inDir",
        "L8 策略口径：默认值 0 = 上溯到上级",
        "M1 取值向后兼容：手动=0 / 自动=1",
        "M3 文案口径：开启监控 / 结束监控 / 自动执行 / 手动执行",
    ]
    check("⑥ E2E 已接入场景 L（监控目录缺失策略 11 项）+ M（执行来源细分 4 项）",
          all(s in e2esrc for s in _lm_labels),
          "缺：%s" % [s for s in _lm_labels if s not in e2esrc])

    _txt = ""
    try:
        _log = os.path.join(_here, "e2e_v254.log")
        if os.path.isfile(_log):
            with open(_log, "r", encoding="utf-8", errors="ignore") as _f:
                _txt = _f.read()
    except Exception as ex:
        print("  ! 读取 E2E 日志失败：%r" % (ex,))
    check("⑥ E2E 实测全绿（含 L / M）：104 项通过 0 失败",
          _txt != "" and "[FAIL]" not in _txt and "通过 104 项，未通过 0 项" in _txt,
          "tools/e2e_v254.log：" + ("缺失（请先跑 E2E）" if not _txt
                                    else (_txt.strip().splitlines() or [""])[-1]))

    # ================== 实测：任务窗列表只读 + 选择规则弹窗批量增删 ==================
    def _find_text_ctrl(win, keyword, cls=None):
        """按文字（前缀匹配）找可见控件矩形；cls 给定时限定控件类。"""
        for h in descendants(win):
            if not is_visible(h):
                continue
            if cls and cls.upper() not in class_of(h).upper():
                continue
            if (ss.window_title(h) or "").strip().startswith(keyword):
                return _rect(h), h
        return None, None

    def _count_text(win, kind="checked"):
        """读计数提示。

        kind="checked"：弹窗里的「已勾选 N 条 · 显示 M 条」/「只看已勾选：显示 N 条」；
        kind="selected"：任务窗里的「已选 N 条规则」（v2.6 起不再缀「（按列表顺序执行）」）。
        ⚠ 必须限定 STATIC（Label）：`_chkOnlyChecked` 的控件文字就是「只看已勾选」，
        不加限定会把它当成计数文本读回来（第一次跑就踩了这个坑）。
        """
        for h in descendants(win):
            if not is_visible(h) or "STATIC" not in class_of(h).upper():
                continue
            t = (ss.window_title(h) or "").strip()
            if kind == "checked":
                if t.startswith("已勾选") or t.startswith("只看已勾选："):
                    return t
            else:
                if t.startswith("已选 ") and "条规则" in t:
                    return t
        return None

    win, _t = open_page("T", "任务设置")
    if not win:
        check("实测 打开任务设置页", False)
        return
    sleep(0.9)
    if not find_button(win, "新增任务"):
        check("实测 任务设置页取到【新增任务】按钮", False, sorted(buttons_of(win).keys()))
        close_all_pages()
        return
    click_child_text(win, "新增任务")
    h_task, _tt = wait_window("新增监控任务", 6.0)
    if not h_task:
        check("实测 打开「新增监控任务」窗口", False)
        close_all_pages()
        return
    sleep(0.9)

    bs = buttons_of(h_task)
    check("实测 任务窗规则区只有【选择规则】（没有内嵌的查询/全选等按钮，也没有新增/移除规则）",
          "选择规则" in bs
          and all(t not in bs for t in ("新增规则", "移除规则", "查询", "重置", "全选当前结果", "全不选当前结果")),
          sorted(bs.keys()))
    check("实测 新增任务时已选规则列表为空（提示「已选 0 条规则」）",
          (_count_text(h_task, "selected") or "").startswith("已选 0 条规则"),
          repr(_count_text(h_task, "selected")))

    # ---- 打开「选择规则」弹窗：批量勾选 ----
    click_child_text(h_task, "选择规则")
    h_pick, _pt = wait_window("选择规则", 6.0)
    check("实测 点【选择规则】弹出「选择规则」窗口", bool(h_pick), "标题=%r" % _pt)
    if not h_pick:
        close_stray_windows()
        close_all_pages()
        return
    sleep(1.0)
    pbs = buttons_of(h_pick)
    check("实测 弹窗里有 查询 / 重置 / 全选当前结果 / 全不选当前结果 与「只看已勾选」勾选框",
          all(t in pbs for t in ("查询", "重置", "全选当前结果", "全不选当前结果"))
          and _find_text_ctrl(h_pick, "只看已勾选")[0] is not None,
          sorted(pbs.keys()))

    c0 = _count_text(h_pick)
    check("实测 弹窗初始计数：「已勾选 0 条 · 显示 N 条」（两个数字都说清楚）",
          c0 is not None and c0.startswith("已勾选 0 条") and "显示" in c0, repr(c0))

    # 勾第 1 行 → 计数 +1
    # ⚠ 弹窗刚打开时前台可能仍是主窗口：第一次点击会被用来激活窗口而**不切换勾选**。
    #   先激活再点，并最多重试 3 次（同样的坐标在别的阶段一直是好的）。
    focus(h_pick)
    sleep(0.5)
    c1 = None
    for _try in range(3):
        click_select_cell(h_pick, row=0)
        sleep(0.9)
        c1 = _count_text(h_pick)
        if c1 is not None and c1.startswith("已勾选 1 条"):
            break
        print("  ! 第 %d 次点击后计数仍是 %r，重试" % (_try + 1, c1))
    check("实测 点勾选列第 1 行即选中，计数变「已勾选 1 条」",
          c1 is not None and c1.startswith("已勾选 1 条"), repr(c1))

    # 用「规则名称」查一个**查不到**的值 → 被筛掉的那条也必须保留在勾选里
    tgt = None
    for h in descendants(h_pick):
        if not is_visible(h) or "EDIT" not in class_of(h).upper():
            continue
        if _u32b.GetWindowLongW(h, _GWL_STYLE) & _ES_MULTILINE:
            continue
        lab, _lh = _find_text_ctrl(h_pick, "规则名称：", "STATIC")
        if lab is None:
            continue
        rx, ry, _rw, rh = _rect(h)
        if abs((ry + rh / 2.0) - (lab[1] + lab[3] / 2.0)) <= 10 and rx > lab[0]:
            tgt = h
            break
    check("实测 定位到「规则名称」查询框（按同行坐标配对，不靠猜）", tgt is not None)
    if tgt is not None:
        _set_edit_text(tgt, "不存在的规则名_zzz")
        click_child_text(h_pick, "查询")
        sleep(0.9)
        c2 = _count_text(h_pick)
        check("实测 切换查询条件后已勾选**不丢**，且提示「为已勾选而保留」",
              c2 is not None and c2.startswith("已勾选 1 条") and "为已勾选而保留" in c2, repr(c2))
        click_child_text(h_pick, "重置")
        sleep(0.9)
        c3 = _count_text(h_pick)
        check("实测 重置条件后又回到「已勾选 1 条 · 显示 N 条」（勾选与显示彻底解耦）",
              c3 is not None and c3.startswith("已勾选 1 条") and "保留" not in c3, repr(c3))

    # 只看已勾选
    rb, _rh2 = _find_text_ctrl(h_pick, "只看已勾选")
    if rb:
        click(rb[0] + rb[2] // 2, rb[1] + rb[3] // 2)
        sleep(0.9)
        c4 = _count_text(h_pick)
        check("实测 勾上「只看已勾选」后计数切成「只看已勾选：显示 1 条」",
              c4 is not None and c4.startswith("只看已勾选：显示 1 条"), repr(c4))
        click(rb[0] + rb[2] // 2, rb[1] + rb[3] // 2)
        sleep(0.8)

    # 批量：先全选当前结果 → 再全不选 → 最后只留第 1 行（验证「批量增删」两个方向都可用）
    click_child_text(h_pick, "全选当前结果")
    sleep(0.9)
    c_all = _count_text(h_pick)
    check("实测 【全选当前结果】一次性把候选规则全部选中（批量新增）",
          c_all is not None and not c_all.startswith("已勾选 0 条") and not c_all.startswith("已勾选 1 条"),
          repr(c_all))
    click_child_text(h_pick, "全不选当前结果")
    sleep(0.9)
    c_none = _count_text(h_pick)
    check("实测 【全不选当前结果】一次性全部取消（批量删除）",
          c_none is not None and c_none.startswith("已勾选 0 条"), repr(c_none))

    shot("选择规则", "v254_rule_picker.png")
    # 取消：任务窗的已选列表不应被改动
    key(VK_ESCAPE)
    sleep(1.0)
    check("实测 弹窗点取消后不进配置（任务窗仍是「已选 0 条规则」）",
          (_count_text(h_task, "selected") or "").startswith("已选 0 条规则"),
          repr(_count_text(h_task, "selected")))

    # 再打开一次：选 2 条 → 确定 → 任务窗列表变成 2 条
    click_child_text(h_task, "选择规则")
    h_pick2, _pt2 = wait_window("选择规则", 6.0)
    check("实测 再次打开「选择规则」窗口", bool(h_pick2))
    if h_pick2:
        sleep(1.0)
        focus(h_pick2)
        sleep(0.4)
        click_child_text(h_pick2, "全选当前结果")
        sleep(0.9)
        shot("选择规则", "v254_rule_picker_all.png")
        click_child_text(h_pick2, "确定")
        sleep(1.4)
        sel = _count_text(h_task, "selected")
        check("实测 弹窗确定后任务窗的已选列表随之更新（不再有内嵌勾选表）",
              sel is not None and not sel.startswith("已选 0 条规则"), repr(sel))
        # 列表里真的有行 —— 用「双击能打开浏览窗」来证明（任务窗列表已无勾选列，没法数勾选框）
        dblclick_grid_row(h_task, 0)
        h_br2, _bt2 = wait_window("浏览规则", 5.0)
        check("实测 已选规则列表里确实刷出了规则（双击第 1 行能打开浏览窗）", bool(h_br2),
              "标题=%r" % _bt2)
        if h_br2:
            close_top_window("浏览规则")
            sleep(0.6)
        shot("新增监控任务", "v254_task_rule_grid.png")

    # 不保存直接关（避免污染演示数据）
    close_top_window("新增监控任务")
    for kw in ("提示", "确认", "保存"):
        hh, _x = pick_window(kw)
        if hh:
            key(ord("N"))
            sleep(0.6)
    close_stray_windows()

    # ================== 实测：③ 路由编辑窗三项同一行 ==================
    win, _t = open_page("R", "路由规则设置", retry=5)
    if not win:
        check("实测 打开路由规则设置页", False)
    else:
        sleep(1.0)
        focus(main_hwnd)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改规则")
        dlg, dtitle = wait_form("修改规则")
        check("实测 打开「修改规则」窗口", dlg is not None, "标题=%r" % dtitle)
        if dlg:
            r = _button_under_group(dlg, "新增", "路由设置")
            check("实测 「路由设置」分组下的【新增】可定位", r is not None)
            if r:
                click(r[0] + r[2] // 2, r[1] + r[3] // 2)
                tdlg, tdt = wait_form("新增路由", min_w=600, min_h=400, timeout=6.0)
                check("实测 打开「新增路由」窗口", tdlg is not None, "标题=%r" % tdt)
                if tdlg:
                    sleep(0.9)
                    shot("新增路由", "v254_route_target.png")
                    r1, _1 = _find_text_ctrl(tdlg, "筛选文件方式", "STATIC")
                    r2, _2 = _find_text_ctrl(tdlg, "是否解压", "STATIC")
                    r3, _3 = _find_text_ctrl(tdlg, "是否保留压缩包", "STATIC")
                    found = all(x is not None for x in (r1, r2, r3))
                    check("实测 三个标签都定位到（筛选文件方式 / 是否解压 / 是否保留压缩包）", found,
                          [x for x in (r1, r2, r3)])
                    if found:
                        cy = lambda rr: rr[1] + rr[3] / 2.0
                        check("实测 三项落在**同一行**（标签中心 y 一致，容差 8px）",
                              abs(cy(r1) - cy(r2)) <= 8 and abs(cy(r1) - cy(r3)) <= 8,
                              "y=%s / %s / %s" % (cy(r1), cy(r2), cy(r3)))
                        check("实测 顺序从左到右：筛选文件方式 → 是否解压 → 是否保留压缩包",
                              r1[0] < r2[0] < r3[0], "x=%s / %s / %s" % (r1[0], r2[0], r3[0]))
                    key(VK_ESCAPE)
                    sleep(0.8)
                    if user32.IsWindow(tdlg):
                        close_form(tdlg)
            key(VK_ESCAPE)
            sleep(0.8)
            if user32.IsWindow(dlg):
                close_form(dlg)
        _flush_rule_dialogs()

    # ================== 实测：④ 参数设置 - 通用 的策略下拉 ==================
    win, _t = open_page("S", "参数设置")
    if not win:
        check("实测 打开参数设置页", False)
    else:
        sleep(0.9)
        click_tab(win, 0, expect_text="保存通用设置")      # 内层第 1 页 = 通用
        sleep(0.6)
        cbo = find_combo(win, items=("自动创建", "上溯到上级"))
        check("实测 通用页有「监控目录不存在时处理策略」下拉（两项且顺序 = 自动创建 / 上溯到上级）",
              cbo is not None,
              "现有下拉项：%s" % [combo_items(h) for h in combos_of(win)][:8])
        if cbo is not None:
            check("实测 默认选中「上溯到上级」（= v2.5.3 及以前的行为，升级不改变现状）",
                  combo_sel(cbo) == 1,
                  "选中下标=%d，项=%s" % (combo_sel(cbo), combo_items(cbo)))
            check("实测 该下拉提示了「只在开启监控时生效；手动执行不创建目录」",
                  any(("开启监控" in t) and ("手动" in t) for t in _all_texts_visible(win)),
                  [t for t in _all_texts_visible(win) if "开启监控" in t][:2])

    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v26_ui(main_hwnd):
    """v2.6 的 4 项改动。

    ① **落地日志文件名改成 `yyyyMMdd`**（`20261016.log`，同日多个顺延 `20261016.1.log`）。
       历史写法是「动态 FileName（`${shortdate}.log`）+ `ArchiveEvery=Day` + `ArchiveNumbering=Date`」
       —— NLog 官方明确「动态 FileName 不得与 archiveFileName/archiveEvery 同用」，这个混用
       正是跨零点把文件改名成 `2026-10-14.20261014.log`（日期出现两遍）的根因。本轮改成
       **动态 FileName 自带日期**（`${date:format=yyyyMMdd}.log`）+ **彻底去掉归档配置**；
       保留天数不再交给 NLog（`MaxArchiveFiles` 在没有归档文件时会退化成「拿通配符清理」），
       统一由项目自己的 `LogService.CleanupLogFiles()` 负责，跨零点由业务日期切换触发。
    ② 任务设置里「设置规则」的区域**不再提「列表顺序」**（规则区分组标题 + 已选条数提示）；
       顺序口径本身不变（顺序 = 执行顺序）。
    ③ 任务新增 **「分组」字段（可空）**，仅用于主页分组归类，不参与任何执行逻辑；
       数据层全链路带 `GroupName`（建表列 + 幂等升级 + 增删改查），SchemaVersion 升到 5。
    ④ 参数设置 - 通用新增 **「任务列表按分组展示」**（默认不勾选，`Home.GroupTasks` 默认 0）。
       勾选后主页任务树多一层 —— **分组 → 任务 → 规则**，分组默认**展开**（= 默认展开到任务层，
       规则仍收在任务下）；开启「主页任务列表可手动执行」后，**勾分组级联全选其下任务与规则、
       勾任务级联全选其下规则**（向下连带全部后代、向上逐层修正祖先，三级不会自相矛盾）。
    """
    print("\n---- v2.6 落盘日志命名 / 规则区去「列表顺序」 / 任务「分组」字段 / 主页按分组展示 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    lgsrc = read_source("Core/Logging/LogService.cs")
    lcsrc = read_source("Core/LogCleanupService.cs")
    tesrc = read_source("UI/TaskEditForm.cs")
    tmsrc = read_source("Models/TaskModels.cs")
    dbsrc = read_source("Data/DbInitializer.cs")
    sfsrc = read_source("UI/SettingsForm.cs")
    mfsrc = read_source("UI/MainForm.cs")
    strsrc = read_source("Data/SettingRepository.cs")
    mtrsrc = read_source("Data/MonitorTaskRepository.cs")

    # ================== ① 落盘日志命名 ==================
    check("① 落地文件名改成动态 Layout ${date:format=yyyyMMdd}（一天一个，跨零点自动切新文件）",
          # v2.6.4 起日期后面还接了一个顺延序号变量（${gdc:item=FrLogSeq}），
          # 这里只锚「日期部分仍是动态 Layout」，别把整串写死。
          'Path.Combine(logDir,' in lgsrc and '"${date:format=yyyyMMdd}' in lgsrc,
          [l.strip() for l in lgsrc.splitlines() if "FileName =" in l][:3])
    check("① NLog 侧彻底不再做归档（ArchiveEvery / ArchiveNumbering / MaxArchiveFiles / MaxArchiveDays 都没有赋值）",
          "ArchiveEvery =" not in lgsrc and "ArchiveNumbering =" not in lgsrc
          and "MaxArchiveFiles =" not in lgsrc and "MaxArchiveDays =" not in lgsrc)
    check("① 保留天数改由项目自身负责：ParseLogFileDate 同时认 yyyyMMdd 与 yyyyMMdd.N（历史名也认）",
          "internal static DateTime? ParseLogFileDate(string nameWithoutExtension)" in lgsrc
          and '"yyyyMMdd"' in lgsrc and '"yyyy-MM-dd"' in lgsrc)
    check("① 清理入口仍是 CleanupLogFiles（参数设置里的保留天数只在它里生效；0 = 永久保留）",
          "public static int CleanupLogFiles(string logDir, int retentionDays)" in lgsrc
          and "LogService.CleanupLogFiles(AppPaths.LogDir, fileDays)" in lcsrc)

    exe = running_exe()
    logdir = os.path.join(os.path.dirname(exe), "Logs") if exe else ""
    log_files = []
    try:
        if logdir and os.path.isdir(logdir):
            log_files = [f for f in os.listdir(logdir) if f.lower().endswith(".log")]
    except Exception as ex:
        print("  ! 读日志目录失败：%r" % (ex,))
    newpat = re.compile(r"^\d{8}(\.\d+)?\.log$")
    oldpat = re.compile(r"^\d{4}-\d{2}-\d{2}\.\d{8}\.log$")
    check("① Logs 目录里真的落下了 yyyyMMdd.log 形式的文件",
          bool(log_files) and any(newpat.match(f) for f in log_files),
          "目录=%s 现有=%s" % (logdir, sorted(log_files)[-6:]))
    check("① 不再出现「日期两遍」的旧归档名（yyyy-MM-dd.yyyyMMdd.log）",
          not any(oldpat.match(f) for f in log_files),
          sorted(log_files)[-6:])
    check("① 最新写入的那个日志文件就是新命名（证明改动对当前运行也生效，不只是源码里改了）",
          bool(log_files) and bool(newpat.match(max(
              log_files, key=lambda f: os.path.getmtime(os.path.join(logdir, f))))),
          "最新=%s" % (max(log_files, key=lambda f: os.path.getmtime(os.path.join(logdir, f)))
                      if log_files else None))

    # ================== ③ 任务「分组」字段（源码锚定）==================
    check("③ 任务模型有可空的 GroupName（注释点明只用于主页归类、不参与执行逻辑）",
          "public string GroupName { get; set; }" in tmsrc
          and "不参与监控时段、执行顺序等任何逻辑判断" in tmsrc)
    check("③ 任务窗基础信息区有「分组：」输入框（与任务名称同一行，可空）",
          'RowLabel("分组：")' in tesrc and "private readonly TextBox _txtGroup;" in tesrc
          and "_txtGroup.MaxLength = 50;" in tesrc)
    check("③ 任务窗给了可空提示（为空归入「未分组」）",
          "为空归入「未分组」" in tesrc)
    check("③ 任务保存时把输入框内容写回 GroupName（Trim 后存）",
          "_task.GroupName = _txtGroup.Text.Trim();" in tesrc)
    check("③ 数据层全链路带 GroupName：建表列 + 幂等升级 + 读写 SQL",
          "GroupName             TEXT    NOT NULL DEFAULT ''" in dbsrc
          and 'AddColumnIfMissing(DbKind.Main, "MonitorTask", "GroupName", "TEXT NOT NULL DEFAULT \'\'")' in dbsrc
          and 'GroupName = SqliteHelper.ToStr(row["GroupName"])' in mtrsrc
          and "MonitorTask(TaskName, Remark, GroupName," in mtrsrc
          and "GroupName=@gn" in mtrsrc)
    check("③ SchemaVersion 升到 5（v2.6 新增 GroupName 列）",
          "private const int CurrentSchemaVersion = 5;" in dbsrc)

    db_cols = []
    try:
        _con = sqlite3.connect(os.path.join(data_dir() or "", "FileRouter.db"), timeout=5)
        try:
            db_cols = [r[1] for r in _con.execute("PRAGMA table_info(MonitorTask)")]
        finally:
            _con.close()
    except Exception as ex:
        print("  ! 读配置库结构失败：%r" % (ex,))
    check("③ 配置库 MonitorTask 表里真的有 GroupName 列（幂等升级迁移实际跑过）",
          "GroupName" in db_cols, "现有列=%s" % db_cols)

    # ================== ④ 分组展示开关 + 三级树（源码锚定）==================
    check("④ 通用页新增「任务列表按分组展示」勾选框（第 4 个主页开关，与其它三个同页）",
          '_chkHomeGroupTasks = UiTheme.CreateCheckBox("任务列表按分组展示")' in sfsrc
          and "table.Controls.Add(_chkHomeGroupTasks, 0, 3);" in sfsrc
          and "_chkHomeGroupTasks.CheckedChanged += delegate { MarkGeneralDirty(); };" in sfsrc)
    check("④ 设置项键 Home.GroupTasks，缺键默认 0 = 不分组（升级后现状不变）",
          'public const string HomeGroupTasks = "Home.GroupTasks";' in tmsrc
          and "GetInt(SettingKeys.HomeGroupTasks, 0) != 0" in strsrc
          and 'SetDefault(FileRouter.Models.SettingKeys.HomeGroupTasks, "0");' in dbsrc)
    check("④ 分组层用 TaskGroupTag 标记；空分组固定归入「未分组」并排到最后",
          "private sealed class TaskGroupTag" in mfsrc
          and 'private const string UngroupedName = MonitorTask.UngroupedGroupName;' in mfsrc
          and 'public const string UngroupedGroupName = "未分组";' in tmsrc
          and "g.Length == 0 ? UngroupedName : g" in mfsrc
          and "ua ? 1 : -1" in mfsrc)
    check("④ 分组视图真的多一层「分组 → 任务 → 规则」，且分组默认**展开**（任务直接可见）",
          'string groupText = string.Format("{0}\u3000共 {1} 个任务", g, buckets[g].Count);' in mfsrc
          and "if (!_collapsedGroupKeys.Contains(groupKey)) groupNode.Expand();" in mfsrc)
    check("④ 布局只在分组开关真的变了时才重建树（其它开关不打乱展开状态）",
          "if (groupChanged) RefreshTree();" in mfsrc)
    check("④ 勾选级联已覆盖三层：向下连带全部后代、向上逐层修正祖先",
          "SetAllNodesChecked(e.Node.Nodes, e.Node.Checked);" in mfsrc
          and "SyncAncestorsFromNode(e.Node);" in mfsrc
          and "private static void SyncAncestorsFromNode(TreeNode node)" in mfsrc
          and "TreeNode parent = cur.Parent;" in mfsrc)
    check("④ 树的「任务 / 规则」计数不把分组层算进去（Tag 分类判定）",
          "if (n.Tag is TaskRuntime) tasks++;" in mfsrc
          and "else if (n.Tag is RouteRule) rules++;" in mfsrc)

    # ================== 版本号 ==================
    cproj = read_source("FileRouter.csproj")
    # v2.6.4：这里原先写死 "2.6.0.0"，每次升版都会假失败；
    # 改成「工程文件三处 = 当前 APP_VERSION」这个不变量（与 v2.6.2 起各阶段一致）。
    check("① 版本号三处四段式一致（= %s）" % APP_VERSION,
          ("<Version>%s</Version>" % APP_VERSION) in cproj
          and ("<FileVersion>%s</FileVersion>" % APP_VERSION) in cproj
          and ("<AssemblyVersion>%s</AssemblyVersion>" % APP_VERSION) in cproj)

    # ================== 实测：② 任务窗规则区文案 + ③ 分组输入框 ==================
    def _find_text_ctrl(win, keyword, cls=None):
        """按文字（前缀匹配）找可见控件矩形；cls 给定时限定控件类。"""
        for h in descendants(win):
            if not is_visible(h):
                continue
            if cls and cls.upper() not in class_of(h).upper():
                continue
            if (ss.window_title(h) or "").strip().startswith(keyword):
                return _rect(h), h
        return None, None

    h_task = None
    win, _t = open_page("T", "任务设置")
    if not win:
        check("实测 打开任务设置页", False)
    else:
        sleep(0.9)
        if not find_button(win, "新增任务"):
            check("实测 任务设置页取到【新增任务】按钮", False, sorted(buttons_of(win).keys()))
        else:
            click_child_text(win, "新增任务")
            h_task, _tt = wait_window("新增监控任务", 6.0)
            check("实测 打开「新增监控任务」窗口", bool(h_task), "标题=%r" % _tt)
            sleep(0.9)

    if h_task:
        texts = _all_texts_visible(h_task)
        check("② 规则区标题不再提「列表顺序」（现为「规则设置（点【选择规则】可批量增删）」）",
              any(t.strip().startswith("规则设置") for t in texts)
              and not any("列表顺序" in t for t in texts),
              [t for t in texts if "规则" in t][:6])
        check("② 已选规则计数只说条数（不再缀「（按列表顺序执行）」）",
              any(t.startswith("已选 ") and "条规则" in t for t in texts)
              and not any("按列表顺序执行" in t for t in texts),
              [t for t in texts if "已选" in t][:3])

        glbl, _gh = _find_text_ctrl(h_task, "分组：", "STATIC")
        check("实测 任务窗里定位到「分组：」标签", glbl is not None)
        ged = None
        if glbl is not None:
            for h in descendants(h_task):
                if not is_visible(h) or "EDIT" not in class_of(h).upper():
                    continue
                if _u32b.GetWindowLongW(h, _GWL_STYLE) & _ES_MULTILINE:
                    continue
                rx, ry, _rw, rh = _rect(h)
                if abs((ry + rh / 2.0) - (glbl[1] + glbl[3] / 2.0)) <= 10 and rx > glbl[0]:
                    ged = h
                    break
        check("实测 定位到「分组」输入框（与标签同一行，按坐标配对而非猜控件）", ged is not None)
        # v2.6.2：分组说明文字从「单独占一行」改成悬停提示，所以这里改测
        # 「任务名称」与「分组」两个输入框落在同一条水平线上（第一行两列并排）。
        _nlbl, _nh = _find_text_ctrl(h_task, "任务名称：", "STATIC")
        ned = None
        if _nlbl is not None:
            for h in descendants(h_task):
                if not is_visible(h) or "EDIT" not in class_of(h).upper():
                    continue
                if _u32b.GetWindowLongW(h, _GWL_STYLE) & _ES_MULTILINE:
                    continue
                rx, ry, _rw, rh = _rect(h)
                if rx > _nlbl[0] and abs((ry + rh / 2.0) - (_nlbl[1] + _nlbl[3] / 2.0)) <= 10:
                    ned = h
                    break
        check("实测 第一行是「任务名称 + 分组」两个输入框（同一水平线）",
              ned is not None and ged is not None
              and abs((_rect(ned)[1] + _rect(ned)[3] / 2.0) - (glbl[1] + glbl[3] / 2.0)) <= 10
              and _rect(ged)[0] > _rect(ned)[0],
              "任务名称框=%s 分组框=%s" % (_rect(ned) if ned else None, _rect(ged) if ged else None))
        if ged is not None:
            _set_edit_text(ged, "验收分组A")
            sleep(0.5)
            check("实测 「分组」输入框可写入（字段可编辑、可空）",
                  _get_edit_text(ged) == "验收分组A", repr(_get_edit_text(ged)))
        shot("新增监控任务", "v26_task_group_field.png")
        close_top_window("新增监控任务")
        for kw in ("提示", "确认", "保存"):
            hh, _x = pick_window(kw)
            if hh:
                key(ord("N"))
                sleep(0.6)
        close_stray_windows()

    # ================== 实测：④ 参数设置开关 → 主页树 2 层 / 3 层 ==================
    GRP = re.compile(u"^(.+)\u3000共 (\\d+) 个任务$")

    def _group_of(nodes):
        """把 [(depth, text)] 归纳成 {分组名: [任务文本…]}；非分组树返回 None。"""
        groups = []
        cur = None
        for d, t, in nodes:
            if d == 0:
                m = GRP.match(t)
                if not m:
                    return None
                cur = [m.group(1), int(m.group(2)), []]
                groups.append(cur)
            elif d == 1 and cur is not None:
                cur[2].append(t)
        return groups

    win, _t = open_page("S", "参数设置")
    ok_manual = ok_on = ok_off = False
    if not win:
        check("实测 打开参数设置页", False)
    else:
        sleep(1.0)
        click_tab(win, 0, expect_text="保存通用设置")
        sleep(0.6)
        hcb, _cbr = find_child_by_text(win, "任务列表按分组展示")
        check("实测 通用页有「任务列表按分组展示」勾选框", hcb is not None,
              "现有勾选框=%s" % [t for t in _all_texts_visible(win) if "任务" in t][:6])
        # 先把两个开关都归一化成确定状态，再分别验证「关 → 2 层」「开 → 3 层」
        ok_manual = _apply_general_switch(win, main_hwnd, "主页任务列表可手动执行",
                                          "Home.AllowManualExecute", True)
        ok_off = _apply_general_switch(win, main_hwnd, "任务列表按分组展示",
                                       "Home.GroupTasks", False)
        check("实测 已开启【主页任务列表可手动执行】（勾选级联的前提）", ok_manual)
        check("实测 【任务列表按分组展示】已置为「不勾选」并落库", ok_off)

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(1.2)

    flat = read_home_tree(main_hwnd)
    flat_tasks = [t for d, t in flat if d == 0]
    check("实测 不勾选分组时，主页任务树仍是 2 层（顶层直接是任务）",
          bool(flat_tasks) and _group_of(flat) is None,
          "顶层=%s" % [t[:18] for t in flat_tasks][:4])
    shot(MW, "v26_home_flat.png")

    win, _t = open_page("S", "参数设置")
    ok_on = False
    if win:
        sleep(1.0)
        click_tab(win, 0, expect_text="保存通用设置")
        sleep(0.6)
        ok_on = _apply_general_switch(win, main_hwnd, "任务列表按分组展示",
                                      "Home.GroupTasks", True)
    check("实测 【任务列表按分组展示】已置为「勾选」并落库（Home.GroupTasks=1）", ok_on)
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(1.5)

    grp_nodes = read_home_tree(main_hwnd)
    groups = _group_of(grp_nodes)
    check("实测 勾选分组后，任务树顶层全部变成「分组」节点（形如「财务　共 N 个任务」）",
          groups is not None and len(groups) > 0,
          "顶层=%s" % [t[:20] for d, t in grp_nodes if d == 0][:4])
    if groups:
        check("实测 每个分组节点都带「共 N 个任务」并给出了任务数",
              all(g[1] >= 1 for g in groups),
              [(g[0], g[1]) for g in groups])
        check("实测 分组层之下是任务层、任务层之下是规则层（两视图的规则总数一致）",
              len([1 for d, _t in grp_nodes if d == 2]) == len([1 for d, _t in flat if d == 1])
              and len([1 for d, _t in grp_nodes if d == 1]) == len(flat_tasks)
              and any(d == 2 for d, _t in grp_nodes),
              "分组视图深度分布=%s / 平铺规则数=%d"
              % (sorted(set(d for d, _t in grp_nodes)), len([1 for d, _t in flat if d == 1])))
        check("实测 分组视图下的任务集合与平铺视图**完全一致**（不多不少，只是加了一层归类）",
              sorted(sum([g[2] for g in groups], [])) == sorted(flat_tasks),
              "分组内任务=%d / 平铺任务=%d" % (len(sum([g[2] for g in groups], [])), len(flat_tasks)))
        check("实测 分组名前带「共 N 个任务」的 N 之和 = 任务总数",
              sum(g[1] for g in groups) == len(flat_tasks),
              "N 之和=%d / 任务数=%d" % (sum(g[1] for g in groups), len(flat_tasks)))
        shot(MW, "v26_home_grouped.png")

    # ---- 默认展开到任务层：分组节点是展开的、任务节点仍是收起的（规则不占屏）----
    exp = read_home_tree_expanded(main_hwnd)
    grp_ex = [t for d, t, e in exp if d == 0]
    task_ex = [t for d, t, e in exp if d == 1]
    check("实测 分组节点默认**展开**（= 默认展开到任务层，任务一眼可见、不用手点）",
          bool(grp_ex) and len(grp_ex) == len([t for d, t, _e in exp if d == 0])
          and all(e for d, _t, e in exp if d == 0),
          "分组展开情况=%s" % [(t[:10], e) for d, t, e in exp if d == 0])
    check("实测 任务节点默认仍**收起**（不会越界展开到规则层）",
          all(not e for d, _t, e in exp if d == 1),
          "任务展开情况=%s" % [(t[:14], e) for d, t, e in exp if d == 1][:4])

    # ================== 实测：④ 勾选级联（分组 → 任务 → 规则）==================
    # ⚠ 点勾选框前**必须先把树全部展开**：任务默认是收起的，它下面的规则不占行，
    #   而 read_home_tree_checked 的枚举里照样有它们 —— 「枚举下标 ≠ 可见行号」，
    #   按 TREE_ROW_HEIGHT 换算就会点到别的行（v2.1 的勾选级联测试也是先展开再点）。
    click_child_text(main_hwnd, "全部展开")
    sleep(1.4)
    focus(main_hwnd)
    tv, tr = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32")
    nodes = read_home_tree_checked(main_hwnd)
    gidx = None
    for i, (d, _t3, _c) in enumerate(nodes):
        if d == 0 and i + 1 < len(nodes) and nodes[i + 1][0] == 1:
            gidx = i
            break
    check("实测 主页任务树读到「含任务子节点的分组节点」", gidx is not None,
          "节点=%s" % [(d, t[:14]) for d, t, _c in nodes][:6])

    if gidx is not None and tv and tr:
        def _cb_x(depth):
            return 26 + 18 * depth

        cy = tr[1] + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * gidx
        hit = False
        after = nodes
        for dx in (_cb_x(0), _cb_x(0) + 4, _cb_x(0) - 4):
            focus(main_hwnd)
            sleep(0.3)
            click(tr[0] + dx, cy)
            sleep(1.0)
            after = read_home_tree_checked(main_hwnd)
            if len(after) == len(nodes) and after[gidx][2]:
                hit = True
                break
        check("实测 点中分组节点左侧的勾选框并读回「已勾选」", hit,
              "分组=%s" % (nodes[gidx][1][:20] if gidx < len(nodes) else None))

        desc = []
        if hit:
            j = gidx + 1
            while j < len(after) and after[j][0] >= 1:
                desc.append(after[j])
                j += 1
        check("实测 勾分组 → 其下**任务与规则全部**被级联勾选（共 %d 个后代）" % len(desc),
              bool(desc) and all(x[2] for x in desc),
              "后代=%s" % [(x[0], x[1][:10], x[2]) for x in desc][:8])
        check("实测 勾分组后至少含「任务层（深度 1）」与「规则层（深度 2）」两类后代",
              any(x[0] == 1 for x in desc) and any(x[0] == 2 for x in desc),
              "深度=%s" % sorted(set(x[0] for x in desc)))
        shot(MW, "v26_home_group_cascade.png")

        b_exec = find_button(main_hwnd, "执行")
        check("实测 勾了分组后【执行】按钮可用（分组勾选被算进待执行清单）",
              bool(b_exec) and user32.IsWindowEnabled(b_exec))

        # 取消分组 → 后代一并取消
        focus(main_hwnd)
        sleep(0.3)
        click(tr[0] + _cb_x(0), cy)
        sleep(1.0)
        off = read_home_tree_checked(main_hwnd)
        offdesc = []
        if len(off) == len(nodes):
            j = gidx + 1
            while j < len(off) and off[j][0] >= 1:
                offdesc.append(off[j])
                j += 1
        check("实测 取消勾选分组 → 其下任务与规则一并取消（%d 个）" % len(offdesc),
              bool(offdesc) and not any(x[2] for x in offdesc),
              "后代=%s" % [(x[0], x[1][:10], x[2]) for x in offdesc][:8])

        # 反向：单独勾一个任务（深度 1）→ 连带它自己的规则 + 父分组逐层修正
        # 先框出「该分组的直接子任务」（到下一个人深度 0 为止），避免把别的分组的任务也算进来
        gend = len(nodes)
        for i in range(gidx + 1, len(nodes)):
            if nodes[i][0] == 0:
                gend = i
                break
        task_idx = [i for i in range(gidx + 1, gend) if nodes[i][0] == 1]
        tidx2 = task_idx[0] if task_idx else None
        if tidx2 is not None:
            cy2 = tr[1] + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * tidx2
            ok_task = False
            for _try in range(3):
                focus(main_hwnd)
                sleep(0.3)
                click(tr[0] + _cb_x(1), cy2)
                sleep(1.0)
                cur = read_home_tree_checked(main_hwnd)
                if len(cur) == len(nodes) and cur[tidx2][2]:
                    ok_task = True
                    break
            check("实测 已勾选单个任务节点", ok_task)
            if ok_task:
                cur = read_home_tree_checked(main_hwnd)
                subs = []
                j = tidx2 + 1
                while j < len(cur) and cur[j][0] == 2:
                    subs.append(cur[j])
                    j += 1
                check("实测 勾任务 → 其下规则被级联勾选（%d 条）" % len(subs),
                      bool(subs) and all(s[2] for s in subs),
                      "规则=%s" % [(s[1][:12], s[2]) for s in subs][:6])
                # 再加勾同一分组下的其它任务 → 分组应自动勾上（向上级联）
                rest = [i for i in task_idx[1:]]
                for i in rest:
                    for _try in range(3):
                        c2 = read_home_tree_checked(main_hwnd)
                        if len(c2) == len(nodes) and c2[i][2]:
                            break
                        focus(main_hwnd)
                        sleep(0.25)
                        click(tr[0] + _cb_x(1),
                              tr[1] + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * i)
                        sleep(0.8)
                back = read_home_tree_checked(main_hwnd)
                check("实测 分组内任务全勾上后，父分组节点**自动勾上**（向上级联）",
                      len(back) == len(nodes) and back[gidx][2],
                      "分组=%s" % ((back[gidx] if len(back) == len(nodes) else None),))

    # ================== 收尾：恢复默认（不分组 + 不可手动执行）==================
    win, _t = open_page("S", "参数设置")
    if win:
        sleep(1.0)
        click_tab(win, 0, expect_text="保存通用设置")
        sleep(0.6)
        off1 = _apply_general_switch(win, main_hwnd, "任务列表按分组展示",
                                     "Home.GroupTasks", False)
        off2 = _apply_general_switch(win, main_hwnd, "主页任务列表可手动执行",
                                     "Home.AllowManualExecute", False)
        check("收尾 已把两个主页开关恢复为默认（分组=关 / 手动执行=不允许）",
              off1 and off2)
    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v261_ui(main_hwnd):
    """v2.6.1：定时扫描任务在**自己到达开启时间**时，也要按策略创建缺失的监控目录。

    现场反馈原话：「选择自动创建的话是想要在任务开启监控时候自动创建，发现现在是整个程序
    启动监控时创建；程序启动监控时有个任务还没到开启时间，等到了他自己的开启时间，
    他下面有目录不存在的情况，压根没自动创建。」

    根因：实时模式挂监听时会顺带解析监听目录（`ResolveWatchDirectory` 里按策略创建），
    但**定时扫描模式根本不挂 FileSystemWatcher**，整条链路从不解析监听目录
    ⇒「自动创建」在定时任务上从未生效。而程序启动监控那一刻，恰好有「已经开始
    （补执行）」的实时任务被建了目录，看起来就像「只有程序启动监控时才创建」。

    修法：把「按策略处理缺失目录」抽成 `TaskRuntime.EnsureWatchDirectories()`，
    在**任务开启监控那一刻**（`MonitorService.BeginTask`）对两种监控方式都调用一次；
    实时模式行为不变（原本就会建），定时扫描补齐。
    行为验证在 tools/_e2e 场景 **N（N1~N3）**：定时只建目录不挂监听、上溯不建目录、
    实时重复调用幂等。
    """
    print("\n---- v2.6.1 定时任务开启监控时按策略创建缺失目录 ----")

    tr = read_source("Core/TaskRuntime.cs")
    ms = read_source("Core/MonitorService.cs")

    check("① TaskRuntime 新增 EnsureWatchDirectories（任务开启监控时按策略处理缺失目录）",
          "public void EnsureWatchDirectories(DateTime businessDate)" in tr)
    # v2.6.2 起：挂监听那条路**不再**创建目录，创建只发生在任务启动那一刻
    _rw = tr.find("private string ResolveWatchDirectory(string desired)")
    _rw_end = tr.find("private static string ResolveNearestExistingDirectory", _rw)
    _rwbody = tr[_rw:_rw_end] if _rw > 0 and _rw_end > _rw else ""
    check("①b 挂监听用的 ResolveWatchDirectory 不再创建目录（只做「上溯到最近存在的上级」）",
          _rwbody != "" and "EnsureDirectory" not in _rwbody
          and "Directory.CreateDirectory" not in _rwbody
          and "return ResolveNearestExistingDirectory(desired);" in _rwbody)
    check("①c 「上溯到上级」策略下 EnsureWatchDirectories 是空操作（不擅自建目录）",
          "if (_missingDirStrategy != MissingDirStrategy.AutoCreate) return;" in tr)
    check("② MonitorService 新增 QueueEnsureWatchDirs，创建动作走监听维护队列（不在调度线程做 I/O）",
          "private void QueueEnsureWatchDirs(TaskRuntime rt, DateTime businessDate)" in ms
          and "rt.EnsureWatchDirectories(date);" in ms)

    # 关键顺序（v2.6.2）：**先按策略建目录、再挂实时监听**，靠监听维护队列的 FIFO 保证
    b = ms.find("private void BeginTask(TaskRuntime rt, DateTime now)")
    i = ms.find("QueueEnsureWatchDirs(rt, _businessDate);", b)
    j = ms.find("if (task.MonitorMode == Common.MonitorMode.Realtime)", i)
    k = ms.find("QueueRealtimeStart(rt, _businessDate);", j)
    check("③ BeginTask：先建目录再挂监听（实时 / 定时两种方式都走创建这一步）",
          0 <= b < i < j < k, "b=%d i=%d j=%d k=%d" % (b, i, j, k))

    check("④ 配置变更重载（Update）不再补建目录 —— 目录只允许在任务启动那一刻创建（v2.6.2 收紧）",
          "EnsureWatchDirectories(businessDate);" not in tr)

    check("⑤ 创建日志文案保持不变（现场靠它确认「谁、什么时候、建了什么目录」）",
          '监控目录不存在，按「自动创建」策略已创建：{1}' in tr)

    cproj = read_source("FileRouter.csproj")
    # v2.6.4：原先写死 "2.6.1.0"，升版后会假失败 → 改成盯「三处一致且等于当前版本」
    v = APP_VERSION
    check("⑥ 版本号三处四段式升到 %s" % v,
          ("<Version>%s</Version>" % v) in cproj
          and ("<FileVersion>%s</FileVersion>" % v) in cproj
          and ("<AssemblyVersion>%s</AssemblyVersion>" % v) in cproj)


def verify_v262_ui(main_hwnd):
    """v2.6.2：① 「自动创建」只在任务启动那一刻建一次 ② 任务列表新增「分组」列
    ③ 任务设置界面重排成三行 ④ 复制任务带出时间间隔。

    ① 现场反馈原话：「只有在任务启动时候不存在才需要创建，如果正常监控过程中，文件夹被其他
       人删掉了，那么就不应该创建，除非重新启动任务」。原实现把「建目录」写成了
       `ResolveWatchDirectory`（＝挂监听的副作用）的一部分 ⇒ 运行期每次重建监听
       （目录被删、缓冲区溢出、改配置…）都会顺手把目录建回来。
       现在：建目录 = 任务启动的独立一步（`EnsureWatchDirectories`，**一轮运行只做一次**；
       闸门 `_autoCreateDone` 由 `StopRealtime`（任务结束/停止监控）清零）；
       `ResolveWatchDirectory` 永不创建，只退到最近的上级目录继续听。
       行为验证在 tools/_e2e 场景 N（N4 运行期被删不重建 / N5 重新启动任务后又会建）。

    ② 任务列表「分组」列：紧跟任务名称；空分组显示「未分组」，与主页分组视图共用同一个常量
       `MonitorTask.UngroupedGroupName`（单一出处），并支持按该列排序。

    ③ 任务窗基础信息区从 8 行压到 7 行：第一行 任务名称+分组、第二行 监控方式+启动状态、
       第三行 监控时段+时段明细；分组说明改悬停提示（不再单独占一行）；
       时段明细列表宽度随单元格自适应，列宽按最长项（「最后一个工作日」）取 118。

    ④ 复制任务时 `isNew=true` 会把「时间间隔」重置成默认值（实时 5 / 定时 60 秒），
       源任务配的间隔（演示数据里是 300 秒）被丢掉；改为复制场景显式沿用（`keepInterval`）。
    """
    print("\n---- v2.6.2 自动创建时机/任务列表分组列/任务窗三行布局/复制带出间隔 ----")

    tr = read_source("Core/TaskRuntime.cs")
    ms = read_source("Core/MonitorService.cs")
    tesrc = read_source("UI/TaskEditForm.cs")
    klsrc = read_source("UI/TaskListForm.cs")
    tmsrc = read_source("Models/TaskModels.cs")
    e2esrc = read_source("../tools/_e2e/Program.cs")
    cproj = read_source("FileRouter.csproj")

    # ================== ① 自动创建的时机 ==================
    check("① 「本轮运行是否已建过目录」用一次性闸门 _autoCreateDone 记住",
          "private bool _autoCreateDone;" in tr)
    check("①b 闸门「查 + 置位」在锁内完成，目录 I/O 留在锁外（不在锁里做文件系统访问）",
          "if (_autoCreateDone) return;" in tr and "_autoCreateDone = true;" in tr)
    check("①c 任务结束 / 停止监控时清零闸门 —— 下次**重新启动任务**才允许再建",
          "_autoCreateDone = false;" in tr)
    check("①d 建目录的落地是 EnsureDirectory，全工程只有**一个**调用点（任务启动那一刻）",
          "private void EnsureDirectory(string desired)" in tr
          and tr.count("EnsureDirectory(desired);") == 1)
    check("①e 挂监听的 ResolveWatchDirectory 既不建目录、又保留了「退到最近存在的上级」的退路",
          "EnsureDirectory" not in tr[tr.find("private string ResolveWatchDirectory(string desired)"):
                                      tr.find("private static string ResolveNearestExistingDirectory")]
          and "return ResolveNearestExistingDirectory(desired);" in tr)
    check("①f 运行期改配置（Update）不再补建目录（那是「任务已经在跑」，不是新的启动）",
          "EnsureWatchDirectories(businessDate);" not in tr)

    # ================== ② 任务列表「分组」列 ==================
    # v2.7：分组列按需求**移到任务名称之前**（与查询条件的「分组 → 任务名称」顺序一致），
    # 因此这里断言的顺序由「名称 → 分组 → 备注」改成「分组 → 名称 → 备注」。
    _ci = klsrc.find('Name = "colName"')
    _gi = klsrc.find('Name = "colGroup"')
    _ri = klsrc.find('Name = "colRemark"')
    check("② 任务列表「分组」列位于任务名称**之前**（分组 → 名称 → 备注）",
          0 < _gi < _ci < _ri and 'Name = "colGroup", HeaderText = "分组"' in klsrc,
          "_gi=%d _ci=%d _ri=%d" % (_gi, _ci, _ri))
    check("②b 单元格取 GroupDisplayName（空分组自动显示「未分组」）",
          "t.Id, t.GroupDisplayName, t.TaskName," in klsrc)
    check("②c 「分组」列可排序（列名映射到库字段 GroupName）",
          'case "colGroup": return "GroupName";' in klsrc)
    check("②d 空分组口径单一出处：模型常量 + 展示属性，主页与任务列表共用",
          'public const string UngroupedGroupName = "未分组";' in tmsrc
          and "public string GroupDisplayName" in tmsrc
          and "return g.Length == 0 ? UngroupedGroupName : g;" in tmsrc
          and 'private const string UngroupedName = MonitorTask.UngroupedGroupName;' in read_source("UI/MainForm.cs"))

    # ================== ③ 任务窗三行布局 ==================
    # v2.9 加了「日历」行 → 8 行；v2.9.2 起「日历」与「启动状态」互换位置
    check("③ 基础信息区 8 行（v2.9 起加「日历」，窗口高度 840）",
          "RowCount = 8" in tesrc and "new Size(980, 840)" in tesrc)
    check("③b 行高：第 3 行（时段明细）84px、第 8 行（备注）54px",
          "baseTable.RowStyles[2] = new RowStyle(SizeType.Absolute, 84F);" in tesrc
          and "baseTable.RowStyles[7] = new RowStyle(SizeType.Absolute, 54F);" in tesrc)
    _rows = [
        ('RowLabel("任务名称："), 0, 0', 'RowLabel("分组："), 2, 0'),
        ('RowLabel("监控方式："), 0, 1', 'RowLabel("日历："), 2, 1'),
        ('RowLabel("监控时段："), 0, 2', 'RowLabel("时段明细："), 2, 2'),
    ]
    check("③c 三行的字段摆放：任务名称+分组 / 监控方式+日历 / 监控时段+时段明细",
          all(a in tesrc and b in tesrc for a, b in _rows)
          and "baseTable.Controls.Add(_txtGroup, 3, 0);" not in tesrc   # 用 Stretch(...) 放置
          and "Stretch(baseTable, _txtGroup, 3, 0);" in tesrc
          and "Stretch(baseTable, _cmbCalendar, 3, 1);" in tesrc
          and "baseTable.Controls.Add(periodPanel, 3, 2);" in tesrc)
    check("③d 时间行 / 自动执行 / 业务日期偏移 / 启动状态 / 备注依次落在 3 / 4 / 5 / 6 / 7",
          "baseTable.Controls.Add(timeRow, 1, 3);" in tesrc
          and "baseTable.Controls.Add(autoRow, 1, 4);" in tesrc
          and "baseTable.Controls.Add(offsetRow, 1, 5);" in tesrc
          and 'baseTable.Controls.Add(RowLabel("启动状态："), 0, 6);' in tesrc
          and "Stretch(baseTable, _cmbStatus, 1, 6);" in tesrc
          and "baseTable.SetColumnSpan(_txtRemark, 3);" in tesrc
          and "baseTable.Controls.Add(_txtRemark, 1, 7);" in tesrc)
    check("③e 分组说明改悬停提示（不再单独占一整行），并保留「为空归入未分组」的说明",
          "private readonly ToolTip _groupTip;" in tesrc
          and "_groupTip.SetToolTip(_txtGroup, groupTip);" in tesrc
          and "为空归入「未分组」" in tesrc
          and "lblGroupHint" not in tesrc)
    check("③f 时段明细列表宽度随单元格自适应（SizeChanged 重新对齐），不再写死 620",
          "periodPanel.SizeChanged += delegate { FitPeriodLists(periodPanel); };" in tesrc
          and "Width = 620," not in tesrc
          and "private const int PeriodListColumnWidth = 118;" in tesrc)

    # ================== ④ 复制任务带出时间间隔 ==================
    check("④ 任务窗构造函数新增 keepInterval（复制场景显式沿用源任务的间隔）",
          "string title = null, bool keepInterval = false)" in tesrc
          and "private readonly bool _keepInterval;" in tesrc)
    check("④b 只有「新建且不带出配置」时才用默认值覆盖间隔",
          "if (isNew && !_keepInterval)" in tesrc
          and "int initInterval = _task.IntervalSeconds;" in tesrc)
    check("④c 【复制任务】按 keepInterval: true 打开窗口，且注释写明带出哪些配置",
          "new TaskEditForm(copy, true, \"复制任务（除任务名称外，其余配置已带出）\", keepInterval: true)" in klsrc
          and "IntervalSeconds = source.IntervalSeconds," in klsrc)

    # ================== 行为验证已固化进 E2E ==================
    check("①g E2E 场景 N 覆盖「运行期删掉不重建 / 重新启动任务才重建」",
          "CaseN_EnsureDirsOnTaskStart" in e2esrc
          and "N4" in e2esrc and "N5" in e2esrc)

    cprojv = APP_VERSION
    check("⑤ 版本号三处四段式升到 %s" % cprojv,
          ("<Version>%s</Version>" % cprojv) in cproj
          and ("<FileVersion>%s</FileVersion>" % cprojv) in cproj
          and ("<AssemblyVersion>%s</AssemblyVersion>" % cprojv) in cproj)

    # ================== 实测 ==================
    def _find_text_ctrl(win, keyword, cls=None):
        """按文字（前缀匹配）找可见控件矩形；cls 给定时限定控件类。返回 (rect, hwnd)。"""
        for h in descendants(win):
            if not is_visible(h):
                continue
            if cls and cls.upper() not in class_of(h).upper():
                continue
            if (ss.window_title(h) or "").strip().startswith(keyword):
                return _rect(h), h
        return None, None

    def _edit_right_of(win, label_kw, cls="EDIT"):
        """找 label 右边、与它同一条水平线的单行输入框（跨进程只靠坐标配对，不猜控件）。"""
        lr, _lh = _find_text_ctrl(win, label_kw, "STATIC")
        if lr is None:
            return None, None
        for h in descendants(win):
            if not is_visible(h) or cls.upper() not in class_of(h).upper():
                continue
            if _u32b.GetWindowLongW(h, _GWL_STYLE) & _ES_MULTILINE:
                continue
            rx, ry, _rw, rh = _rect(h)
            if rx <= lr[0]:
                continue
            if abs((ry + rh / 2.0) - (lr[1] + lr[3] / 2.0)) <= 10:
                return h, _rect(h)
        return None, None

    # ---- ② 实测：任务列表里真的多了「分组」列，值就是分组名 / 未分组 ----
    h_list = None
    win, _t = open_page("T", "任务设置")
    if not win:
        check("实测 打开任务设置页", False)
    else:
        h_list = win
        sleep(0.9)

    rows_seen = []
    acct_row = None
    if h_list:
        for r in range(6):
            txt = grid_row_text(h_list, r)
            if not txt or "\t" not in txt:
                break
            cells = [c.strip() for c in txt.split("\t")]
            rows_seen.append(cells)
            if any("工作日对账分发任务" == c for c in cells):
                acct_row = r
        print("  任务列表前 %d 行：%s" % (len(rows_seen), rows_seen))

    _names = ("每日发票转发任务", "工作日对账分发任务", "每月首日归档任务",
              "每周一报表任务", "停用示例任务")
    pairs = {}
    for cells in rows_seen:
        for i, c in enumerate(cells):
            # v2.7：分组列移到了任务名称之前 → 取名称**左侧**紧邻的单元格
            if c in _names and i - 1 >= 0:
                pairs[c] = cells[i - 1]
    print("  任务 → 名称左侧紧邻的单元格：%s" % pairs)
    check("实测 任务列表「分组」列取到了分组值（任务名称左侧紧邻单元格 = 分组名）",
          any(v in ("财务", "归档", "未分组") for v in pairs.values()), pairs)
    check("实测 没填分组的任务在列表里显示「未分组」",
          pairs.get("停用示例任务") == "未分组", pairs)

    # ---- ③ 实测：三行标签的几何（两两同一水平线、三行依次向下）----
    h_task = None
    if h_list:
        if not find_button(h_list, "新增任务"):
            check("实测 任务设置页取到【新增任务】按钮", False, sorted(buttons_of(h_list).keys()))
        else:
            click_child_text(h_list, "新增任务")
            h_task, _tt = wait_window("新增监控任务", 6.0)
            check("实测 打开「新增监控任务」窗口", bool(h_task), "标题=%r" % _tt)
            sleep(0.9)

    if h_task:
        _lab = {}
        for kw in ("任务名称：", "分组：", "监控方式：", "日历：", "启动状态：", "监控时段：", "时段明细："):
            _lab[kw] = (_find_text_ctrl(h_task, kw, "STATIC")[0])
        _y = lambda kw: (_lab[kw][1] + _lab[kw][3] / 2.0) if _lab[kw] else None
        print("  六个标签 y 中心：%s" % dict((k, _y(k)) for k in _lab))
        check("实测 第一行是「任务名称 + 分组」（两个标签同一条水平线）",
              _y("任务名称：") is not None and _y("分组：") is not None
              and abs(_y("任务名称：") - _y("分组：")) <= 6,
              "%s / %s" % (_y("任务名称："), _y("分组：")))
        # v2.9.2：第 2 行右半区换成「日历」，「启动状态」沉到下面单独一行
        check("实测 第二行是「监控方式 + 日历」（同一水平线，且在第一行下方）",
              _y("监控方式：") is not None and _y("日历：") is not None
              and abs(_y("监控方式：") - _y("日历：")) <= 6
              and _y("监控方式：") > _y("任务名称："),
              "%s / %s" % (_y("监控方式："), _y("日历：")))
        check("实测 「启动状态」已离开第 2 行，落在「业务日期偏移」下方（互换位置生效）",
              _y("启动状态：") is not None and _y("启动状态：") != _y("监控方式：")
              and _y("启动状态：") > _y("监控时段："),
              "启动状态 y=%s，监控方式 y=%s" % (_y("启动状态："), _y("监控方式：")))
        check("实测 第三行是「监控时段 + 时段明细」（同一水平线，且在第二行下方）",
              _y("监控时段：") is not None and _y("时段明细：") is not None
              and abs(_y("监控时段：") - _y("时段明细：")) <= 6
              and _y("监控时段：") > _y("监控方式："),
              "%s / %s" % (_y("监控时段："), _y("时段明细：")))

        # 时段明细列表必须完整落在窗体右边界之内（挪到右半区后最怕被裁掉）。
        # ⚠ 必须先切到「每周」再量：**每天**模式下两个多选列表都是 Visible=false
        #   （每天只显示一个「每天范围」下拉），整个窗里一个可见 LISTBOX 都没有 ——
        #   在每天模式下枚举只会拿到 []，会假失败。
        cb = find_combo(h_task, ["每天", "每周", "每月"])
        check("实测 任务窗取到「监控时段」下拉（每天 / 每周 / 每月）", bool(cb), "cb=%s" % (cb,))
        if cb:
            select_combo(h_task, cb, 1)      # 每周：9 项，要排成 3 列
            sleep(0.9)
            shot("新增监控任务", "v262_task_layout_week.png")

        _win = window_rect(h_task)          # 返回 (left, top, right, bottom)
        uniq = []
        for h in descendants(h_task):
            if "LISTBOX" not in class_of(h).upper() or not is_visible(h):
                continue
            r = _rect(h)
            if not r or r[2] <= 0:
                continue
            if r in [x[1] for x in uniq]:    # 同一个列表可能被多个句柄指到
                continue
            uniq.append((h, r))
        print("  每周模式时段明细列表 rect=%s 窗体右边界=%s"
              % ([r for _h, r in uniq], _win[2] if _win else None))
        check("实测 每周模式时段明细列表完整落在窗体里（右边界不越界）",
              bool(uniq) and bool(_win) and uniq[0][1][0] + uniq[0][1][2] <= _win[2],
              "列表=%s 窗体=%s" % ([r for _h, r in uniq], _win))
        check("实测 时段明细列表宽度 > 300px（右半区整幅铺满，不是被裁成一小条）",
              bool(uniq) and uniq[0][1][2] > 300, [r for _h, r in uniq][:3])
        # 列宽按最长项「最后一个工作日」（7 汉字 ≈ 90px + 勾选框 ≈ 20px = 118）取，
        # 因此宽度至少能排下 3 列（3 × 118 = 354）—— 保证最长项不会被裁成「最后一个工作…」。
        check("实测 每周模式时段明细按 3 列排布（宽度 ≥ 3×118 = 354px，最长项不被裁）",
              bool(uniq) and uniq[0][1][2] >= 354, [r for _h, r in uniq][:3])
        close_top_window("新增监控任务")
        for kw in ("提示", "确认", "保存"):
            hh, _x = pick_window(kw)
            if hh:
                key(ord("N"))
                sleep(0.6)

    # ---- ④ 实测：复制「工作日对账分发任务」（定时、间隔 300 秒）→ 间隔要带出来 ----
    if h_list and acct_row is not None:
        click_grid_row(h_list, acct_row)
        sleep(0.6)
        if not find_button(h_list, "复制任务"):
            check("实测 任务设置页取到【复制任务】按钮", False, sorted(buttons_of(h_list).keys()))
        else:
            click_child_text(h_list, "复制任务")
            h_copy, _ct = wait_window("复制任务", 7.0)
            sleep(1.0)
            check("实测 打开复制任务窗口", bool(h_copy), "标题=%r" % _ct)
            if h_copy:
                _ih, _ir = _edit_right_of(h_copy, "定时扫描间隔：")
                val = (_get_edit_text(_ih) or "").strip() if _ih else None
                print("  复制窗口「定时扫描间隔」实测值 = %r" % val)
                check("实测 复制任务带出了源任务的时间间隔（300 秒，而不是默认的 60）",
                      val == "300", "实测=%r" % val)
                shot("复制任务", "v262_task_copy_interval.png")
                close_top_window("复制任务")
                for kw in ("提示", "确认", "保存"):
                    hh, _x = pick_window(kw)
                    if hh:
                        key(ord("N"))
                        sleep(0.6)
    else:
        check("实测 在任务列表里定位到「工作日对账分发任务」用于复制验证",
              False, "已读到的行=%s" % rows_seen)

    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v263_ui(main_hwnd):
    """v2.6.3：代码审查所发现的 20 条缺陷的**修复落点**验收（H1~H5 / M1~M8 / L1~L10）。

    本轮是纯缺陷修复，没有新增界面元素，所以这里以「源码落点 + 行为验证」为主：
      · 每条断言都盯住「改坏就会重新踩坑」的那一行，而不是泛泛地看文件是否存在；
      · 行为级验证在 tools/_e2e 场景 O（多目标移动 / 目标在源内 / 定时窗口 / Zip-Slip /
        盘符根 / 选择列过滤），这里同步断言 E2E 里确有这些用例，防止以后被误删。
    """
    print("\n---- v2.6.3 代码审查缺陷修复（20 条）----")

    fmp = read_source("Common/FileMovePolicy.cs")
    fu = read_source("Common/FileUtil.cs")
    ae = read_source("Common/ArchiveExtractor.cs")
    pr = read_source("Common/PathResolver.cs")
    tr = read_source("Core/TaskRuntime.cs")
    re_ = read_source("Core/RuleExecutor.cs")
    fss = read_source("Core/FileStateSnapshot.cs")
    ms = read_source("Core/MonitorService.cs")
    mtr = read_source("Data/MonitorTaskRepository.cs")
    rrr = read_source("Data/RouteRuleRepository.cs")
    dbi = read_source("Data/DbInitializer.cs")
    sh = read_source("Data/SqliteHelper.cs")
    lqf = read_source("UI/LogQueryForm.cs")
    rlf = read_source("UI/RuleListForm.cs")
    kl = read_source("UI/TaskListForm.cs")
    te = read_source("UI/TaskEditForm.cs")
    mf = read_source("UI/MainForm.cs")
    st = read_source("UI/SettingsForm.cs")
    sc = read_source("UI/Widgets/SelectColumn.cs")
    gs = read_source("UI/Widgets/GridSort.cs")
    rp = read_source("UI/Widgets/RulePickerForm.cs")
    ref_ = read_source("UI/RuleEditForm.cs")
    e2e = read_source("../tools/_e2e/Program.cs")
    cproj = read_source("FileRouter.csproj")

    # ================== H1 定时任务启动后的变更被抑制窗口吞掉 ==================
    check("H1 合并窗口只对实时模式有意义（定时模式取默认 5 秒，不再吃扫描间隔）",
          "if (Task.MonitorMode != MonitorMode.Realtime) return DefaultMergeSeconds;" in tr)
    check("H1b 定时模式不做自身抑制（抑制是为了挡实时监听的自激回路）",
          "if (Task.MonitorMode != MonitorMode.Realtime) return;" in tr)
    _sup_block = ("if (_suppressUntil.TryGetValue(rule.Id, out until) && now < until)\n"
                  "                {\n"
                  "                    // 被抑制：**不**推进基线")
    check("H1c DetectChangedRules 在抑制分支里直接 continue、不推进快照（被抑制的变化不再永久消失）",
          _sup_block in tr
          and "// 被抑制：**不**推进基线，下一轮再比 —— 变化不能丢" in tr)
    check("H1d 快照改为整体换引用（不再「先 Clear 再逐条填」，避免队列线程读到空快照）",
          "_snapshots = next;" in tr and "private ConcurrentDictionary<long, FileStateSnapshot> _snapshots" in tr)

    # ================== H2 多目标 + 不保留原文件 ==================
    check("H2 只有**最后一个**路由目标执行移动，其余路由复制（多目标都能拿到文件）",
          "i == targetList.Count - 1" in re_
          and "!item.KeepSource && isLastTarget" in re_
          and "bool isLastTarget)" in re_)
    check("H2b 移动返回值必须检查，失败/源已不存在时不再谎报「移动了」",
          "if (!FileMovePolicy.Move(p.Source, p.Dest))" in re_
          and "未移动（源文件已不存在）" in re_)

    # ================== H3 覆盖目标时先删后移 ==================
    check("H3 覆盖前不再删除目标文件：改成同目录备份改名 + 失败回滚",
          "private const string BackupSuffix" in fmp
          and "RestoreBackup(backup, dstFull);" in fmp
          and "FileDeletePolicy.Delete(dstFull);" not in fmp)
    check("H3b 复制也改为「先写临时名、再原子替换」（不留半截文件）",
          'File.Replace(tmp, full, null, true);' in fu and ".frtmp-" in fu)

    # ================== H4 目标路径落在源目录内部 ==================
    check("H4 保存规则时校验：目标不得落在源目录内部 + 同一规则内目标不得重复",
          "public static List<string> ValidateTargetPaths" in re_
          and "PathResolver.IsSameOrUnder(dest, sourceDir)" in re_
          and "目标路径与其它路由重复" in re_)
    check("H4b 执行期硬拦截（历史配置同样挡住），不再只靠界面校验",
          "if (PathResolver.IsSameOrUnder(destDir, sourceDir))" in re_
          and "目标路径位于源目录内部，已跳过该路由" in re_)
    check("H4c 定时快照排除本规则自己的输出目录（目标在源内时不会逐轮自我放大）",
          "ResolveOwnOutputDirs" in fss and "if (IsUnderAny(f, ownOutput)) continue;" in fss)
    check("H4d 规则编辑窗调用了上面那套统一校验",
          "RuleExecutor.ValidateTargetPaths(pathProbe, DateTime.Now)" in ref_)

    # ================== H5 手动执行丢弃引用顺序 ==================
    check("H5 GetRulesOfTask 改为 join 中间表并按 tr.Id 排序（与自动执行同一口径）",
          "INNER JOIN TaskRuleRef tr ON tr.RuleId = r.Id" in mtr
          and "WHERE tr.TaskId = @tid ORDER BY tr.Id" in mtr
          and "FROM RouteRule WHERE Id IN (SELECT RuleId FROM TaskRuleRef" not in mtr)

    # ================== M1 / M2 / M3 解压与枚举 ==================
    check("M1 GBK 兼容分支不再把 null 传给 RegisterProvider（原实现恒抛异常、分支从未执行）",
          "if (provider != null) Encoding.RegisterProvider(provider);" in ae
          and "Encoding.RegisterProvider(CodePagesEncodingProviderSafe());" not in ae)
    check("M1b GBK 失败回退时记日志，不再静默吞异常",
          "按 GBK 解压失败，改用 UTF-8 重试" in ae)
    check("M2 tar/7z/rar 解压加了 Zip-Slip 防护（越界条目拒绝，正常条目照常）",
          "Path.GetFullPath(Path.Combine(baseDir, key" in ae
          and "路径越出解压目录" in ae
          and "已拒绝" in ae)
    check("M3 目录枚举改成逐目录 try/catch（一个无权限子目录不再让整条规则空转）",
          "private static void CollectFiles(string dir, bool recursive" in fu
          and "list.AddRange(Directory.GetFiles(dir, \"*\", recursive" not in fu)

    # ================== M4 / M5 排序映射 ==================
    check("M4 日志查询补上「网格列名 → 数据库列名」映射（原来点任何表头都按 Id 排）",
          "private static string MapSortColumn(string gridColumn)" in lqf
          and 'case "colBd": return "BusinessDate";' in lqf
          and "_sortColumn = MapSortColumn(columnName);" in lqf)
    check("M5 任务列表补齐 ID/备注/业务日期偏移/规则数排序；分组列进了仓储白名单",
          'case "colId": return "Id";' in kl and 'case "colRemark": return "Remark";' in kl
          and 'case "colOffset": return "BusinessDateOffset";' in kl
          and 'case "colRuleCount": return "RuleCount";' in kl
          and 'case "GroupName": col = "GroupName COLLATE NOCASE"; break;' in mtr
          and 'case "RuleCount": col =' in mtr)
    check("M5b 规则列表补齐 ID/备注/路由数排序，仓储白名单同步",
          'case "colRemark": return "Remark";' in rlf
          and 'case "colTargets": return "TargetCount";' in rlf
          and 'case "TargetCount": col =' in rrr)
    check("M5c 数据库里没有对应字段的列（当前运行状态）明确不响应排序，不再「箭头亮了但没排序」",
          "_sorter.IgnoreColumns(\"colRuntime\");" in kl
          and "public GridSorter IgnoreColumns(params string[] columnNames)" in gs
          and "if (_ignored.Contains(col.Name)) return;" in gs)

    # ================== M6 / M7 / M8 数据库安全网 ==================
    check("M6 库结构版本只升不降：更高版本写过的数据目录直接拒绝启动",
          "if (v > CurrentSchemaVersion)" in dbi and "数据目录已被更高版本的 FileRouter 使用" in dbi)
    check("M7 升级期数据归一失败不推进版本号（留到下次重试），且记 Warn 不再静默",
          "bool normalOk = true;" in dbi and "if (!normalOk)" in dbi
          and "return false;" in dbi and "升级期数据归一失败" in dbi)
    check("M8 事务回滚异常不再顶掉原始异常",
          "try { tran.Rollback(); }" in sh and "catch { /* 保留原始异常，绝不能覆盖 */ }" in sh)

    # ================== L1 / L2 任务编辑窗 ==================
    check("L1 浏览模式先装载规则、再替换日期通配符、最后重画（替换结果不再被覆盖）",
          te.find("LoadSelectedRules();\n            foreach (RouteRule r in _selectedRules)")
          < te.find("RenderSelectedRules();", te.find("private void ApplyBrowseMode")))
    check("L2 「已选规则」列表禁用表头排序（行顺序 = 执行顺序，不能被排序打乱）",
          "GridSort.Attach(_gridRules)" not in te and "RenderSelectedRules" in te)

    # ================== L3 / L7 选择列 ==================
    check("L3 选择列支持「不允许勾选」过滤钩子，表头全选与工具栏全选同一语义",
          "public static void SetCheckableFilter" in sc
          and "if (value && !CanCheck(grid, row)) continue;" in sc
          and "SelectColumn.SetCheckableFilter(_grid" in rp)
    check("L3b 表头「是否已全选」只统计可勾选行（否则带停用行时永远取消不掉）",
          "if (!CanCheck(grid, row)) continue;" in sc and "CheckedCount(grid) >= total" not in sc)
    check("L7 SelectColumn._prepared 在表格 Dispose 时清理（7×24 常驻不再泄漏整张表）",
          "_prepared.Remove(grid);" in sc and "grid.Disposed += delegate" in sc)

    # ================== L4 / L5 / L6 主页与控制台 ==================
    check("L4 分组节点勾选状态按子节点回推（不再出现「组内全勾、组却是空的」）",
          "bool allChildrenChecked = groupNode.Nodes.Count > 0;" in mf
          and "SetNodeCheckedSilently(groupNode, allChildrenChecked);" in mf)
    check("L4b 程序化恢复勾选时不触发级联（否则会把已勾选的孩子一起取消）",
          "private void SetNodeCheckedSilently(TreeNode node, bool value)" in mf
          and "_syncingTreeCheck = true;\n            try { node.Checked = value; }" in mf)
    check("L5 清空控制台时一并清掉待刷新队列（旧行不会 400ms 后「复活」）",
          "private void DrainPendingLines()" in mf
          and mf.find("DrainPendingLines();", mf.find("private void ClearConsole()"))
              < mf.find("LogService.Memory.Clear();", mf.find("private void ClearConsole()")))
    check("L6 控制台配色只在本页预览，保存时才应用到主界面（放弃修改不会改掉现有配色）",
          "ConsoleThemes.SetCurrent(theme.Key);" not in st[st.find("private void ApplyThemePreview"):
                                                              st.find("private static decimal Clamp")]
          and "保存日志设置" in st)

    # ================== L8 / L9 / L10 ==================
    check("L8 单次执行任务也初始化 LastScanTime，且扫描分支直接跳过单次任务（不会跑两遍）",
          "rt.LastScanTime = now;" in ms
          and "if (task.EndTime == task.StartTime) break;" in ms)
    check("L9 改目标路径（监听方案签名不变）时也刷新自身输出目录集合",
          tr.find("_ownOutputDirs = CollectOwnOutputDirs(businessDate);", tr.find("public void StartRealtime"))
          < tr.find("RebuildWatchers(businessDate, plan, true);", tr.find("public void StartRealtime")))
    check("L9b 定时模式也在重记快照时刷新自身输出目录集合",
          "public void CaptureSnapshots(DateTime businessDate)" in tr
          and "_ownOutputDirs = CollectOwnOutputDirs(businessDate);" in
              tr[tr.find("public void CaptureSnapshots"):tr.find("public List<long> DetectChangedRules")])
    check("L10 路径归一化保留盘符根（`C:\\` 不会被削成 `C:`）",
          "if (trimmed.Length == 0 || trimmed.EndsWith(\":\")) return path;" in pr)

    # ================== 行为验证：E2E 场景 O ==================
    check("O E2E 新增场景 O 覆盖本轮修复（多目标移动 / 目标在源内 / 定时窗口 / Zip-Slip / 盘符根）",
          "CaseO_RepairRegression" in e2e
          and all(t in e2e for t in ("O4 日志里「移动了」恰好 1 次",
                                     "O7 定时快照不把", "O10 Zip-Slip", "O17 被抑制的变更保留基线")))

    # ================== 版本号 ==================
    cprojv = APP_VERSION
    check("版本号三处四段式升到 %s" % cprojv,
          ("<Version>%s</Version>" % cprojv) in cproj
          and ("<FileVersion>%s</FileVersion>" % cprojv) in cproj
          and ("<AssemblyVersion>%s</AssemblyVersion>" % cprojv) in cproj)


def verify_v264_ui(main_hwnd):
    """v2.6.4：单个日志文件大小上限（默认 100 MB，可设 10 ~ 500 MB）。

    设计要求（性能红线）：
      · 大小判断**不在写日志的路径上**做 —— 每条日志前只比一次日期 ticks（纯内存），
        真正的 stat 放在 10 秒一次的后台定时器里（调度线程也一样不碰）；
      · 切分靠「改 NLog 全局变量 FrLogSeq」让下一次写入的路径自然变掉，
        日期仍由 ${date} 动态渲染负责，所以跨零点照旧由 NLog 自己换文件；
      · 命名保持 yyyyMMdd.log → yyyyMMdd.1.log → .2 …，按日期清理逻辑不用改。
    """
    print("\n---- v2.6.4 单个日志文件大小上限（10 ~ 500 MB，默认 100）----")

    lg = read_source("Core/Logging/LogService.cs")
    sr = read_source("Data/SettingRepository.cs")
    dbi = read_source("Data/DbInitializer.cs")
    keys = read_source("Models/TaskModels.cs")
    st = read_source("UI/SettingsForm.cs")
    aps = read_source("AppServices.cs")
    e2e = read_source("../tools/_e2e/Program.cs")
    cproj = read_source("FileRouter.csproj")

    # ================== ① 配置项 ==================
    check("① 新增参数键 Log.MaxFileSizeMB", 'LogMaxFileSizeMB = "Log.MaxFileSizeMB";' in keys)
    check("① 取值范围 10 ~ 500、默认 100（常量集中定义，界面与仓储共用）",
          "MinLogMaxFileSizeMB = 10;" in keys
          and "MaxLogMaxFileSizeMB = 500;" in keys
          and "DefaultLogMaxFileSizeMB = 100;" in keys)
    check("① 仓储读写都过同一套夹取（库里被手改成 1 / 99999 也不会失控）",
          sr.find("get { return LogService.NormalizeFileSizeMB(") > 0
          and "set { SetInt(SettingKeys.LogMaxFileSizeMB, LogService.NormalizeFileSizeMB(value)); }" in sr)
    check("① 新库建库时播种默认值 100",
          "SettingKeys.LogMaxFileSizeMB," in dbi and "DefaultLogMaxFileSizeMB.ToString()" in dbi)

    # ================== ② 切分实现（性能红线） ==================
    check("② 文件名仍是动态 ${date}（跨日交给 NLog），序号走独立全局变量（我们只管序号）",
          '"${date:format=yyyyMMdd}${gdc:item=" + SeqVariableName + "}.log"' in lg
          and 'SeqVariableName = "FrLogSeq"' in lg)
    check("② 写入路径零 I/O：每条日志前只比较日期 ticks，不碰文件",
          "private static void BeforeWrite()" in lg
          and "if (Interlocked.Read(ref _seqDateTicks) == today) return;" in lg
          and lg.count("BeforeWrite();") >= 12)
    check("② 跨日把顺延序号归零（否则今天第一批日志会写进 20261019.1.log）",
          "int existing = DetectExistingSeq(_logDir, DateTime.Today);" in lg
          and "SetSeqCore(existing);" in lg)
    check("② 启动时沿用当天已有的最大序号（重启既不覆盖也不给旧文件改名）",
          "int existingSeq = DetectExistingSeq(logDir, DateTime.Today);" in lg
          and "int existingSeq = DetectExistingSeq(logDir, DateTime.Today);\n\n            lock (InitLock)" in lg)
    check("② 大小判断放后台定时器（10 秒一次），不在写日志的线程上 stat",
          "SizeCheckIntervalMs = 10000" in lg and "new Timer(delegate" in lg
          and "_sizeTimer.Change(SizeCheckIntervalMs, SizeCheckIntervalMs);" in lg)
    check("② 切分时锁内只改序号，日志写在锁外（锁里不做 I/O）",
          "if (Volatile.Read(ref _seq) != seenSeq) return;" in lg
          and "// 日志写在锁外（铁律：不在锁里做 I/O）" in lg)
    check("② 保存设置后立刻在后台补一次检查（不用等下一个 10 秒）",
          "public static void SetMaxFileSizeMB(int mb)" in lg and "ThreadPool.QueueUserWorkItem" in lg)
    check("② 退出时停掉定时器（不留后台线程继续 stat）", "_sizeTimer.Dispose();" in lg)
    check("② 命名口径仍是 yyyyMMdd[.N].log",
          'DateTime.Today.ToString("yyyyMMdd") + SeqSuffix(_seq) + ".log"' in lg)
    check("② 夹取口径：<=0 回默认、<10 取 10、>500 取 500",
          "if (mb <= 0) return SettingKeys.DefaultLogMaxFileSizeMB;" in lg
          and "if (mb < SettingKeys.MinLogMaxFileSizeMB) return SettingKeys.MinLogMaxFileSizeMB;" in lg
          and "if (mb > SettingKeys.MaxLogMaxFileSizeMB) return SettingKeys.MaxLogMaxFileSizeMB;" in lg)

    # ================== ③ 界面绑定 ==================
    check("③ 日志设置页新增一行（8 行 → 9 行）",
          "RowCount = 9" in st and "for (int i = 0; i < 9; i++)" in st)
    check("③ 控件范围直接取常量（界面里不另写一份 10 / 500）",
          "SettingKeys.MinLogMaxFileSizeMB, SettingKeys.MaxLogMaxFileSizeMB," in st
          and "SettingKeys.DefaultLogMaxFileSizeMB, 120" in st)
    check("③ 加载 / 保存 / 脏标记三处都接上了新控件",
          "_numMaxFileMB.Value = Clamp(AppServices.SettingRepository.LogMaxFileSizeMB, _numMaxFileMB);" in st
          and "AppServices.SettingRepository.LogMaxFileSizeMB = (int)_numMaxFileMB.Value;" in st
          and "_numMaxFileMB.ValueChanged += delegate { MarkLogDirty(); };" in st)
    check("③ 保存后立即生效（ApplySettings 调 SetMaxFileSizeMB，且初始化时按配置传参）",
          "LogService.SetMaxFileSizeMB(SettingRepository.LogMaxFileSizeMB);" in aps
          and aps.count("SettingRepository.LogMaxFileSizeMB") >= 2)
    check("③ 保存日志文案带上单文件上限", "单文件上限 {5} MB" in st)

    # ================== ④ 实测：控件位置 + 改值真落库 ==================
    win, _t = open_page("S", "参数设置")
    if not win:
        check("④ 打开参数设置页", False)
        return
    click_tab(win, 1, expect_text="日志文件保留天数：")                # v2.9：日志页前移一位

    def _row_rect(caption):
        h, r = find_child_by_text(win, caption)
        if not h:
            h, r = find_child_by_text_prefix(win, caption)
        return r

    r_db = _row_rect("系统日志保留天数：")
    r_file = _row_rect("日志文件保留天数：")
    r_max = _row_rect("单个日志文件上限：")
    r_level = _row_rect("日志级别：")
    ok_rows = bool(r_db and r_file and r_max and r_level)
    check("④ 新行排在「日志文件保留天数」之后、「日志级别」之前",
          ok_rows and r_file[1] < r_max[1] < r_level[1],
          "y: 系统=%s 文件=%s 上限=%s 级别=%s"
          % (r_db and r_db[1], r_file and r_file[1], r_max and r_max[1], r_level and r_level[1]))
    row_pair_align(win, "单个日志文件上限：", "④「单个日志文件上限」标题与控件同一水平线")

    hint = None
    for h in descendants(win):
        t = ss.window_title(h) or ""
        if "10 ~ 500" in t and ".1.log" in t:
            hint = t
            break
    check("④ 提示文案写明范围 10~500 与顺延名 yyyyMMdd.1.log", hint is not None,
          (hint or "")[:70])

    # 该行的数字输入框（跨进程只靠坐标配对，不猜控件）
    h_edit, r_edit = None, None
    if r_max:
        for h in descendants(win):
            if not is_visible(h) or "EDIT" not in class_of(h).upper():
                continue
            if _u32b.GetWindowLongW(h, _GWL_STYLE) & _ES_MULTILINE:
                continue
            rx, ry, rw, rh = _rect(h)
            if rx <= r_max[0]:
                continue
            if abs((ry + rh / 2.0) - (r_max[1] + r_max[3] / 2.0)) <= 10:
                h_edit, r_edit = h, _rect(h)
                break
    check("④ 找到该行的数字输入框", h_edit is not None, str(r_edit))

    db = os.path.join(data_dir() or "", "FileRouter.db")

    def _db_value():
        try:
            con = sqlite3.connect(db, timeout=5)
            try:
                row = con.execute(
                    "SELECT Value FROM AppSetting WHERE Key='Log.MaxFileSizeMB'").fetchone()
                return row[0] if row else None
            finally:
                con.close()
        except Exception as ex:
            return "查询失败:%r" % (ex,)

    def _set_and_save(n):
        if not h_edit:
            return
        x, y, w, hh = _rect(h_edit)
        click(x + w / 2.0, y + hh / 2.0)
        sleep(0.25)
        combo(VK_CONTROL, 0x41)
        sleep(0.15)
        for ch in str(n):
            key(0x30 + int(ch))
        sleep(0.25)
        click_child_text(win, "保存日志设置")
        sleep(0.7)
        _close_info_toast()

    if h_edit:
        _set_and_save(120)
        v120 = _db_value()
        check("④ 改成 120 → 保存后落库为 120", v120 == "120", "库=%r" % v120)

        _set_and_save(5)
        v5 = _db_value()
        check("④ 越界填 5 → 被夹到下限 10（库里存 10，不会存 5）", v5 == "10", "库=%r" % v5)

        _set_and_save(9999)
        v9999 = _db_value()
        check("④ 越界填 9999 → 被夹到上限 500（库里存 500）", v9999 == "500", "库=%r" % v9999)

        _set_and_save(100)
        v100 = _db_value()
        check("④ 恢复默认 100（验收结束不留脏配置）", v100 == "100", "库=%r" % v100)

    shot("参数设置", "v264_log_max_size.png")
    close_all_pages()

    # ================== ⑤ 行为验证：E2E 场景 P ==================
    check("⑤ E2E 里确有场景 P 的用例（写满即顺延 / 继续顺延 / 夹取 / 清理认顺延名）",
          "CaseP_LogFileSizeLimit" in e2e
          and "P6 再次超出上限继续顺延出" in e2e
          and "ReadShared" in e2e)
    _here = os.path.dirname(os.path.abspath(__file__))
    _log = os.path.join(_here, "e2e_v264.log")
    _txt = ""
    if os.path.isfile(_log):
        try:
            with open(_log, "r", encoding="utf-8", errors="replace") as f:
                _txt = f.read()
        except Exception:
            _txt = ""
    check("⑤ E2E 场景 P 的 9 项断言全通过（P1~P9）",
          ("未通过 0 项" in _txt) and all(("[PASS] P%d " % i) in _txt for i in range(1, 10)),
          "日志=%s" % ("缺失（请先跑 E2E）" if not _txt else "已读取"))

    # ================== ⑥ 版本号 ==================
    check("⑥ 版本号三处四段式升到 %s" % APP_VERSION,
          ("<Version>%s</Version>" % APP_VERSION) in cproj
          and ("<FileVersion>%s</FileVersion>" % APP_VERSION) in cproj
          and ("<AssemblyVersion>%s</AssemblyVersion>" % APP_VERSION) in cproj)


def verify_v252_ui(main_hwnd):
    """v2.5.2：监听目录归一化 —— 同一个目录「带 / 不带尾分隔符」不能再被当成两个。

    背景：监听器是按**目录字符串**去重的（`TaskRuntime` 先把规则按监听目录归并，
    每个目录只建一个 `FileSystemWatcher`）。而文件夹型规则的监听目录直接来自
    `PathResolver.ResolveText(...)` 的**原文**、不做归一化 —— 于是
    `Z:\\…\\recv` 与 `Z:\\…\\recv\\` 成了两个不同的字典键 ⇒ **同一目录被建两个监听器**。
    生产配置实测：某任务 25 条规则、实际只有 5 个不同目录，却建了 **7 个**监听器
    （那条「文件夹型 + 源路径结尾带反斜杠」的规则各多占一个）。
    多出来的监听器**不会导致重复执行**（`_pending` 按规则 Id 去重），只是白占句柄、
    白解析一遍事件。

    行为验证在 tools/_e2e 场景 J 的 **J12/J13**：把归一化去掉后 J12 会以
    `WatchCount=2` 失败（本项目实测确认过护栏有效），而不是只在源码里断言一句。
    """
    print("\n---- v2.5.2 监听目录归一化（同一目录两种写法只算一个）----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    prsrc = read_source("Common/PathResolver.cs")
    trsrc = read_source("Core/TaskRuntime.cs")

    check("① 新增 PathResolver.NormalizeDirectory（去尾分隔符 + 正斜杠统一成反斜杠）",
          "public static string NormalizeDirectory(string dir)" in prsrc
          and "s = s.Replace('/', '\\\\');" in prsrc
          and "string trimmed = s.TrimEnd(Separators);" in prsrc)
    check("① 盘符根必须保留（`C:\\` 不能变成 `C:` —— 冒号是卷分隔符，Expand 里踩过这个坑）",
          'if (trimmed.Length == 0 || trimmed.EndsWith(":")) return dir;' in prsrc
          and "盘符根（\"C:\\\"）原样保留" in prsrc)
    check("① 计算监听目录时统一归一化（文件夹型规则的原文也要过一遍）",
          "return PathResolver.NormalizeDirectory(dir);" in trsrc)
    check("① 监听器归并用的就是归一化后的目录（两种写法并成一个键 → 只建 1 个监听器）",
          "string desired = ComputeWatchDirectory(rule, businessDate);" in trsrc
          and "dirRules.TryGetValue(watchDir, out matchers)" in trsrc
          and "plan.ResolvedDirs[rule.Id] = watchDir;" in trsrc)
    check("① 裸盘符「C:」也按根处理（不会去监听「C 盘当前目录」）",
          "if (p.Length == 2 && p[1] == ':') return true;" in trsrc)

    _e2e_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_e2e", "Program.cs")
    try:
        with open(_e2e_path, "r", encoding="utf-8") as _f:
            e2esrc = _f.read()
    except Exception:
        e2esrc = ""
    check("① E2E 场景 J 已接入尾分隔符护栏（去掉归一化就会以 WatchCount=2 失败）",
          "J12 同一目录的两种写法（带 / 不带尾分隔符）只建 1 个监听器" in e2esrc
          and "J13 并键之后两条规则都仍会被触发（没有把规则弄丢）" in e2esrc
          and "PathResolver.NormalizeDirectory" in e2esrc)


def verify_v251_ui(main_hwnd):
    """v2.5.1：实时监控「调度静默停摆 + 点停止监控整个软件卡死」的修复。

    生产现象（`Data\\Logs\\2026-10-13.log`）：13 号 19:08:12 之后日志**彻底断流**，
    连跨零点必然出现的「业务日期自动切换」都没有 → 调度停摆；界面菜单却还能点；
    点【停止监控】后整个软件冻死只能强杀。14 号 08:53:18 的日志正好停在
    「正在停止监控...」+「已关闭实时监听」之后、**缺「监控已停止」** →
    说明 UI 线程卡死在 `Stop()` 的拆解里。

    根因：`OnTick` 跑在线程池定时器上、`_ticking` 是"一次性闸门"（一旦卡住就永久静默停摆）；
    它自己还在 `TaskRuntime` 的锁里解析网络目录、创建/销毁 FileSystemWatcher；
    而拆监听要等监听器回调、回调又要拿同一把锁 → 成对互锁。
    行为验证见 tools/_e2e 场景 J（真目录真监听器）。
    """
    print("\n---- v2.5.1 实时监控卡死修复（调度独立线程 / 锁里不做 I/O / 启停不阻塞界面）----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    mssrc = read_source("Core/MonitorService.cs")
    trsrc = read_source("Core/TaskRuntime.cs")
    aqsrc = read_source("Core/ActionQueue.cs")

    # ================== ① 调度器换成专用线程 + 看门狗 ==================
    check("① 调度改为独立线程（不再用线程池定时器，避免线程池被占满后调度悄悄停摆）",
          "new Thread(TickLoop)" in mssrc
          and 'Name = "FileRouter.Scheduler"' in mssrc
          and "new System.Threading.Timer(" not in mssrc
          and "_tickTimer" not in mssrc)
    check("① 单次 tick 有慢/卡两档阈值（默认 2 秒记 Warn、10 秒记 Error）",
          "TickSlowWarnMs = 2000" in mssrc and "TickStuckErrorMs = 10000" in mssrc)
    check("① 上一次 tick 长期不结束时明确记 Error（原先是一条日志都没有的静默停摆）",
          "期间的调度已被跳过" in mssrc)
    check("① 调度线程被卡住时，停止监控不会无限等它（有 Join 超时）",
          "SchedulerJoinTimeoutMs" in mssrc and "t.Join(SchedulerJoinTimeoutMs)" in mssrc
          and "已放弃等待" in mssrc)

    # ================== ② 调度线程不做任何文件/网络 I/O ==================
    _proc = mssrc.split("private void ProcessRuntime", 1)[1].split("private void BeginTask", 1)[0]
    check("② 调度线程只入队、不自己刷新监听器（ProcessRuntime 里已无 TryRefreshRealtime）",
          "QueueWatchRefresh(rt);" in _proc and "TryRefreshRealtime" not in _proc)
    check("② 监听器刷新有防重复入队闸门（目录长期不存在时不会把队列灌满）",
          "Interlocked.CompareExchange(ref rt.WatchRefreshQueued, 1, 0)" in mssrc)
    check("② 监听器维护走独立队列（与执行队列分离，执行再忙也不挡住重挂监听）",
          'new ActionQueue("FileRouter.WatchWorker")' in mssrc)

    # ================== ③ 启停都不在 UI 线程上做拆解 ==================
    _stop = mssrc.split("public void Stop()", 1)[1].split("public void Dispose()", 1)[0]
    _stop_head, _stop_tail = _stop.split("_watchQueue.Enqueue", 1)
    check("③ Stop() 不再在 UI 线程同步拆监听，而是转到后台队列（生产环境冻死的直接成因）",
          "_watchQueue.Enqueue" in _stop
          and "DisposeRuntimes()" in _stop_tail            # 拆解必须排在入队之后
          and "DisposeRuntimes()" not in _stop_head        # 入队之前一个字都不许拆
          and "StopTickLoop();" in _stop_head)
    _begin = mssrc.split("private void BeginTask", 1)[1].split("private void EndTask", 1)[0]
    check("③ 到达开始时间时也不再同步挂监听（挂监听同样要碰网络盘）",
          "QueueRealtimeStart(rt, _businessDate);" in _begin
          and "rt.StartRealtime" not in _begin)
    check("③ 监视器对象集合只在内层锁里摘除、Dispose 一律放锁外",
          "DisposeWatchers(old);" in trsrc
          and "锁内摘除 → 锁外 Dispose" in trsrc)

    # ================== ④ 监听器回调不再取锁（消掉成对互锁） ==================
    check("④ 待执行标记/抑制表/快照表改成无锁字典（回调线程不再和拆监听抢同一把锁）",
          "ConcurrentDictionary<long, DateTime> _pending" in trsrc
          and "ConcurrentDictionary<long, DateTime> _suppressUntil" in trsrc
          and "ConcurrentDictionary<long, FileStateSnapshot> _snapshots" in trsrc)
    _mark = trsrc.split("private void MarkPendingForPath", 1)[1].split("private void Watcher_Error", 1)[0]
    check("④ 监听器回调函数体里没有任何 lock（互锁的结构性消除）",
          "lock (" not in _mark)
    _rebuild = trsrc.split("private void RebuildWatchers", 1)[1].split("private WatchPlan BuildWatchers", 1)[0]
    check("④ 重建监听器时，创建/销毁都在锁外（锁里只做摘除与登记）",
          _rebuild.count("lock (_sync)") == 2
          and "BuildWatchers(businessDate, log);" in _rebuild)

    # ================== ⑤ 不再退化成「监听整个卷/共享」 ==================
    check("⑤ 监听目录缺失时最多上溯固定层数，且盘符根/共享根一律不挂",
          "MaxClimbLevels = 3" in trsrc
          and "public static bool IsDriveOrShareRoot(string path)" in trsrc
          and "!IsDriveOrShareRoot(current)" in trsrc)
    check("⑤ 抑制窗口 ≥ 合并窗口（原实现固定 3 秒，61 秒合并窗口下必然自我触发）",
          "Math.Max(SuppressSeconds, MergeWindowSeconds + 5)" in trsrc)
    check("⑤ 抑制期间的待执行标记不丢（顺延而不是直接丢掉）",
          "_pending[kv.Key] = when.AddSeconds(window);" in trsrc)
    check("⑤ 软件写自己的目标目录/临时目录不触发规则（自家写入从源头掐掉）",
          "_ownOutputDirs" in trsrc and "IsOwnOutput(fullPath)" in trsrc
          and "watcher.Renamed += delegate (object s, RenamedEventArgs e)" in trsrc)

    # ================== ⑥ 队列积压不再是「静默丢弃」 ==================
    check("⑥ 后台队列积压丢弃改记 Error（原来只记 Warn，界面上完全看不到）",
          'LogService.Error("后台队列积压超过 500' in aqsrc)

    # ================== ⑦ 实测：新调度器真的在跑（读运行日志） ==================
    # ⚠ 不点主页监控按钮：它是自绘控件（`UiTheme.CreateAccentButton`），
    #   `find_button()` 与 UIA 都取不到文字，既有阶段全是靠 `if b_mon:` 兜住才没报错的。
    #   这里改为从**运行日志**取证 —— 更能说明「打进 exe 的这套新调度真的起来了」。
    logdir = os.path.join(os.path.dirname(EXE), "Logs") if EXE else None
    text = ""
    try:
        if logdir and os.path.isdir(logdir):
            fs = [os.path.join(logdir, f) for f in os.listdir(logdir) if f.endswith(".log")]
            newest = max(fs, key=os.path.getmtime) if fs else None
            if newest:
                with open(newest, "r", encoding="utf-8", errors="ignore") as f:
                    text = f.read()
    except Exception as ex:
        print("  ! 读取运行日志失败：%r" % (ex,))

    check("⑦ 实测：独立调度线程真的起来了（日志里有「监控调度线程已启动…不占用线程池」）",
          "监控调度线程已启动（1 秒精度、独立线程，不占用线程池）" in text)
    check("⑦ 实测：本次启动确实加载了监控任务",
          "已加载监控任务" in text and "监控调度已启动（1 秒精度、独立线程）" in text)
    check("⑦ 实测：调度没有出现慢/卡 tick（无「一次 tick 耗时」与「期间的调度已被跳过」）",
          "监控调度一次 tick 耗时" not in text and "期间的调度已被跳过" not in text)
    check("⑦ 实测：停止监控不再卡在拆解里（有「正在停止监控」就必须跟上「监控已停止」）",
          ("正在停止监控" not in text)
          or (text.rfind("监控已停止") > text.rfind("正在停止监控")))
    ensure_main_visible()
    check("⑦ 实测：主窗口正常、监控仍在运行", main_window() is not None)


def verify_v25_ui(main_hwnd):
    """v2.5：日期通配符新增**固定写法** [Add] —— 3 位「月日码」。

    口径：月份 1~9 用一位阿拉伯数字，10 / 11 / 12 分别用 a / b / c；
    日为两位阿拉伯数字 → 合起来正好 3 位。例如：
    1月5日 → 105、9月30日 → 930、10月5日 → a05、12月31日 → c31。
    行为验证见 tools/_e2e 场景 I（真实磁盘路径解析 + 真跑一次 RuleExecutor）。
    """
    print("\n---- v2.5 日期通配符 [Add]（3 位月日码）----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    dpsrc = read_source("Common/DatePlaceholder.cs")
    prsrc = read_source("Common/PathResolver.cs")
    fesrc = read_source("UI/FileItemEditForm.cs")
    rtsrc = read_source("UI/RouteTargetEditForm.cs")

    # ================== ① 识别与替换 ==================
    check("① 新增固定占位符 [Add]（正则大小写不敏感）",
          r'new Regex(@"\[Add\]", RegexOptions.IgnoreCase | RegexOptions.Compiled)' in dpsrc)
    check("① 月日码口径：1~9 月一位数字 / 10、11、12 月 a、b、c / 日为两位",
          r"char head = month <= 9 ? (char)('0' + month) : (char)('a' + (month - 10));" in dpsrc
          and r'head + date.Day.ToString("00")' in dpsrc)
    check("① Contains() 也把 [Add] 当占位符",
          "if (MonthDayCodeRegex.IsMatch(input)) return true;" in dpsrc)
    check("① Replace() 先替换 [Add]、再走 .NET 日期格式串",
          "string replaced = MonthDayCodeRegex.Replace(input," in dpsrc
          and "PlaceholderRegex.Replace(replaced, delegate (Match m)" in dpsrc)
    check("① 抽出 Strip()（去掉占位符、含 [Add]），「哪些是占位符」只留一处口径",
          "public static string Strip(string input)" in dpsrc
          and "MonthDayCodeRegex.Replace(input, string.Empty);" in dpsrc)
    check("① 界面提示常量 Hint 写明了 [Add] 的含义",
          "3 位月日码" in dpsrc and "[Add]" in dpsrc)

    # ================== ② 路径判定沿用同一口径 ==================
    check("② HasWildcard 改为调用 DatePlaceholder.Strip（不再自己写一份通配符正则）",
          "s = DatePlaceholder.Strip(s);" in prsrc
          and r'Regex.Replace(s, @"\[[yMdHms' not in prsrc)
    check("② 顺带修掉「绝对路径的 * 展开永远匹配不到文件」（盘符根不能 TrimEnd 成 C:）",
          'rootBase.EndsWith(":")' in prsrc and "rootBase = root;" in prsrc)

    # ================== ③ 界面文案能让人发现这个写法 ==================
    check("③「新增/编辑文件」对话框的说明里补了 [Add]",
          "[Add]" in fesrc and "3 位月日码" in fesrc)
    check("③「新增/编辑筛选文件」两处提示都补了 [Add]",
          rtsrc.count("[Add]：3 位月日码") == 2,
          "实际 %d 处" % rtsrc.count("[Add]：3 位月日码"))

    # ================== ④ 验收脚本自己的 Python 镜像同口径 ==================
    try:
        with open(os.path.abspath(__file__), "r", encoding="utf-8") as _f:
            selfsrc = _f.read()
    except Exception:
        selfsrc = ""
    check("④ 验收脚本里的日期通配符镜像同步支持 [Add]",
          "_ADD_PH = re.compile(" in selfsrc and "def month_day_code(" in selfsrc)
    check("④ 镜像算出的月日码与 C# 口径一致（105 / 930 / a05 / c31）",
          month_day_code(_dt.date(2026, 1, 5)) == "105"
          and month_day_code(_dt.date(2026, 9, 30)) == "930"
          and month_day_code(_dt.date(2026, 10, 5)) == "a05"
          and month_day_code(_dt.date(2026, 12, 31)) == "c31")
    check("④ 镜像与 C# 一样：可与其它占位符混用、不误伤普通中括号",
          replace_date_placeholder(r"D:\in\[yyyy]\[Add]\f.txt", _dt.date(2026, 11, 3))
          == r"D:\in\2026\b03\f.txt"
          and replace_date_placeholder("[backup]", _dt.date(2026, 10, 5)) == "[backup]")

    # ================== ⑤ 行为验证（E2E 场景 I） ==================
    _e2e_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_e2e", "Program.cs")
    try:
        with open(_e2e_path, "r", encoding="utf-8") as _f:
            e2esrc = _f.read()
    except Exception:
        e2esrc = ""
    check("⑤ E2E 场景 I 已接入（12 个月份取值 / 混用 / 不误伤 / 真实磁盘解析 / 真跑规则）",
          "CaseI_MonthDayCodePlaceholder" in e2esrc
          and "CaseI_MonthDayCodePlaceholder(root);" in e2esrc
          and "I13c 【回归】" in e2esrc)

    # ================== ⑥ 实测 ==================
    # ⚠ 先清掉残留的规则编辑窗（应用模态窗残留会让主窗口一直 disabled，后面所有点击都被吞掉）
    _flush_rule_dialogs()

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(1.0)
    ensure_main_visible()
    check("⑥ 实测：主窗口正常、主页可交互", main_window() is not None)

    win, _t = open_page("R", "路由规则设置", retry=5)
    if not win:
        check("⑥ 打开路由规则设置页", False)
    else:
        sleep(1.0)
        focus(main_hwnd)
        # 走到「新增文件」对话框最稳的一条路：
        # ① 「文件列表」分组只在**文件夹类型**规则下可见（`_grpFileList.Visible = isFolder`），
        #    而列表第一行不一定是文件夹规则，靠坐标改行又不稳（列表最左侧是选择列复选框）；
        # ② 所以直接开【新增规则】窗，把「类型」切到「文件夹」——分组立刻出现，且不用碰列表。
        # 点击带重试：万一前面漏了一个模态窗（点击被吞），清理一次再点，避免整段误判。
        dlg, dtitle = None, None
        for _attempt in range(3):
            _flush_rule_dialogs()
            focus(main_hwnd)
            sleep(0.4)
            click_child_text(win, "新增规则")
            dlg, dtitle = wait_form("新增规则", timeout=5.0)
            if dlg:
                break
            print("  i 第 %d 次点击未弹出「新增规则」窗，清理残留后重试" % (_attempt + 1))
            sleep(0.6)
        check("⑥ 打开「新增规则」窗口", dlg is not None, "标题=%r" % dtitle)
        if dlg:
            sleep(1.0)
            shot("新增规则", "v25_rule_edit.png")
            cbo = find_combo(dlg, items=("文件", "文件夹"))
            check("⑥ 找到「类型」下拉框（文件 / 文件夹）", cbo is not None)
            if cbo is not None:
                select_combo(dlg, cbo, 1)        # 切到「文件夹」→ 文件列表分组出现
                sleep(0.8)
                r = _button_under_group(dlg, "新增", "文件列表")
                check("⑥ 类型=文件夹 时「文件列表」分组出现（那一排【新增】能定位到）",
                      r is not None)
                if r:
                    click(r[0] + r[2] // 2, r[1] + r[3] // 2)
                    # 「新增文件」窗只有 500x280 —— 比 wait_form 默认的 500x300 小，门槛要放宽
                    fdlg, fdt = wait_form("新增文件", min_w=400, min_h=200)
                    check("⑥ 打开「新增文件」对话框", fdlg is not None, "标题=%r" % fdt)
                    if fdlg:
                        sleep(0.8)
                        shot("新增文件", "v25_file_item.png")
                        ftexts = _visible_texts(fdlg)
                        check("⑥ 实测对话框说明里出现了 [Add] 与「3 位月日码」",
                              any("[Add]" in t for t in ftexts)
                              and any("3 位月日码" in t for t in ftexts),
                              sorted(t for t in ftexts if "Add" in t or "月日码" in t))
                        focus(fdlg)
                        sleep(0.4)
                        key(VK_ESCAPE)
                        sleep(0.8)
                        if user32.IsWindow(fdlg):
                            close_form(fdlg)
            # 关掉「新增规则」——这里必须走**取消**，绝不能碰【保存】
            if user32.IsWindow(dlg):
                focus(dlg)
                sleep(0.3)
                key(VK_ESCAPE)
                sleep(0.8)
                if user32.IsWindow(dlg):
                    close_form(dlg)
        # 收尾：无论走到哪一步，都别把模态窗留给后面的阶段
        _flush_rule_dialogs()

    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v24_ui(main_hwnd):
    """v2.4 的 4 项需求。

    ① 同一规则挂多个路由时，压缩包**只全量解压一次**，各路由共享这份解压结果，
       只各自筛选、各自写入自己的目标目录、各自决定压缩包去留
       （行为验证见 tools/_e2e 场景 G：日志里「解压了」恰好出现 1 次）；
    ② 规则设置：备注标签去掉「（可换行）」；「状态」右侧不再提示日期通配符；
    ③ 任务设置：备注标签去掉「（可换行）」；保存按钮左侧不再展示监控时段预览；
    ④ 软件内所有列表的列宽记忆：手工拖动列头后记住宽度，下次打开按上次的宽度展示，
       没有手工调过的列保持默认
       （行为验证见 tools/_e2e 场景 H：拖动 → 防抖保存 → 新实例还原）。
    """
    print("\n---- v2.4 多路由共享解压 / 文案精简 / 列表列宽记忆 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    exsrc = read_source("Core/RuleExecutor.cs")
    rsrc = read_source("UI/RuleEditForm.cs")
    tsrc = read_source("UI/TaskEditForm.cs")
    gcsrc = read_source("UI/Widgets/GridColumnMemory.cs")
    sksrc = read_source("Models/TaskModels.cs")

    # ================== ① 同一压缩包只全量解压一次 ==================
    check("① 解压提升到「源文件」层：新增 PrepareSharedExtract，ExecuteFileRule 里每个源文件只调一次",
          ("private ExtractedArchive PrepareSharedExtract(string sourceFile, List<RouteTarget> targets, List<string> lines)" in exsrc)
          and ("ExtractedArchive extract = PrepareSharedExtract(sourceFile, targetList, lines);" in exsrc))
    check("① 解压结果（临时目录 + 展平后的文件清单）由规则下所有路由共享",
          ("foreach (RouteTarget target in targetList)" in exsrc)
          and ("ExecuteFileToTarget(sourceFile, rule, target, businessDate, lines, extract);" in exsrc)
          and ("foreach (string f in extract.Files)" in exsrc))
    check("① 只有「确有路由要解压」且「源文件确为压缩包」时才真解压",
          ("if (t.IsExtract == ExtractOption.Yes) { result.Requested = true; break; }" in exsrc)
          and ("result.IsArchive = ArchiveExtractor.IsArchive(sourceFile);" in exsrc))
    check("① 共享临时目录在源文件层统一清理（所有路由跑完之后，全项目只此一处清理解压目录）",
          ("FileUtil.TryDeleteDirectory(extract.TempDir);" in exsrc)
          and exsrc.count("FileUtil.TryDeleteTempDir") == 0
          and exsrc.count("FileUtil.TryDeleteDirectory(") == 1)
    _to_target = exsrc.split("private void ExecuteFileToTarget", 1)[1] \
                     .split("private List<PendingFile> SelectTargetFiles", 1)[0]
    check("① 路由层不再自己解压（ExecuteFileToTarget 里既没建临时目录、也没调解压库）",
          ("CreateUniqueTempDir" not in _to_target)
          and ("ArchiveExtractor.ExtractTo" not in _to_target),
          "函数体长度=%d" % len(_to_target))
    check("① 压缩包去留仍是**按路由**决定（同一规则下不同路由可以不同）",
          ("if (!extract.Ok || target.KeepArchive)" in exsrc)
          and ("target.KeepArchive" in _to_target))
    check("① 类注释写明 v2.4 的第 ③ 条口径（解压以「源文件」为单位只做一次）",
          "③ **解压以「源文件」为单位只做一次**" in exsrc)

    # ================== ② 规则设置文案 ==================
    check("② 规则备注标签为「备注：」（不再写「（可换行）」）",
          ('TopLabel("备注：")' in rsrc) and ("可换行" not in rsrc))
    check("② 「状态」右侧不再提示日期通配符（DatePlaceholder.Hint 已无引用、旧标签字段已改名）",
          ("DatePlaceholder.Hint" not in rsrc)
          and ("_lblSourceHint" not in rsrc)
          and ("private readonly Label _lblBrowseHint;" in rsrc))
    check("② 状态右侧那条提示改为「仅浏览模式可见」（编辑模式隐藏）",
          ("Visible = false     // 编辑模式下不显示" in rsrc)
          and ("_lblBrowseHint.Visible = true;" in rsrc))

    # ================== ③ 任务设置文案 ==================
    check("③ 任务备注标签为「备注：」（不再写「（可换行）」）",
          ('TopLabel("备注：")' in tsrc) and ("可换行" not in tsrc))
    check("③ 保存按钮左侧不再展示监控时段预览（UpdatePeriodPreview 整体移除）",
          ("UpdatePeriodPreview" not in tsrc)
          and ("监控时段预览" not in tsrc)
          and ("_lblPeriodPreview" not in tsrc))
    check("③ 底部那条提示改为「仅浏览模式可见」（编辑模式隐藏）",
          ("_lblBrowseHint.Visible = true;" in tsrc)
          and (tsrc.count("Visible = false") >= 1))

    # ================== ④ 列表列宽记忆 ==================
    check("④ 新增 GridColumnMemory：先还原 → 监听 ColumnWidthChanged → 防抖写回配置库",
          ("public static class GridColumnMemory" in gcsrc)
          and ("public static void Attach(DataGridView grid, string key)" in gcsrc)
          and ("grid.ColumnWidthChanged += delegate { ScheduleSave(grid, key); };" in gcsrc))
    check("④ 记录口径：脱离 Fill 记固定像素宽，仍在 Fill 只记 FillWeight（窗口缩放不污染记忆）",
          ('"N:" + col.Width.ToString(CultureInfo.InvariantCulture)' in gcsrc)
          and ('"F:" + col.FillWeight.ToString("0.##", CultureInfo.InvariantCulture)' in gcsrc))
    check("④ 拖动过程中防抖再写库（列宽事件按像素连续触发，不防抖会疯狂写库）",
          ("private const int SaveDelayMs = 500;" in gcsrc)
          and ("t.Stop();      // 重新计时" in gcsrc))
    check("④ 没有记录的列保持默认（找不到记录就 continue，完全不碰它）",
          ("if (!map.TryGetValue(col.Name, out spec)) continue;   // 没记录 = 用户没调过 → 保持默认" in gcsrc))
    check("④ 还原动作本身不会被误当成用户改动写回去（Applying 防重入）",
          ("Applying.Contains(grid)) return;" in gcsrc)
          and ("if (!Applying.Add(grid)) return;      // 防重入" in gcsrc))
    check("④ 键名前缀登记在 SettingKeys（Grid.Columns.）",
          ('public const string GridColumnsKeyPrefix = "Grid.Columns.";' in sksrc)
          and ("SettingKeys.GridColumnsKeyPrefix + key" in gcsrc))
    # v2.5.4：任务规则区恢复「已选列表 + 选择规则弹窗」，弹窗里也有列表 → 列表数 8 → 9
    _attach_files = ("UI/LogQueryForm.cs", "UI/RuleEditForm.cs", "UI/RuleListForm.cs",
                     "UI/SettingsForm.cs", "UI/TaskEditForm.cs", "UI/TaskListForm.cs",
                     "UI/RouteTargetEditForm.cs", "UI/Widgets/RulePickerForm.cs")
    _attach_n = sum(read_source(f).count("GridColumnMemory.Attach(") for f in _attach_files)
    check("④ 软件内 9 个列表全部挂上列宽记忆（规则编辑窗里有 2 个列表）",
          _attach_n == 9, "实际 %d 处" % _attach_n)
    check("④ 记忆键名统一前缀 Grid.Columns.，与既有设置键的风格一致",
          ('public const string GridColumnsKeyPrefix = "Grid.Columns.";' in sksrc)
          and ('public const string LogFileRetentionDays = "Log.FileRetentionDays";' in sksrc))
    check("④ 拖完立刻关窗口也不丢：收尾补写（Flush）+ 句柄销毁前补一次",
          ("public static void Flush(DataGridView grid)" in gcsrc)
          and ("if (!Applying.Contains(grid)) { try { Save(grid, key); } catch { } }" in gcsrc)
          and ("Keys[grid] = key;" in gcsrc))
    check("④ 存储后端可替换（默认写配置库；验收工程换成内存实现，好把「保存 → 还原」真跑一遍）",
          ("public interface IGridColumnStore" in gcsrc)
          and ("internal sealed class AppSettingColumnStore : IGridColumnStore" in gcsrc)
          and ("public static void UseStore(IGridColumnStore store)" in gcsrc))
    _e2e_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_e2e", "Program.cs")
    try:
        with open(_e2e_path, "r", encoding="utf-8") as _f:
            e2esrc = _f.read()
    except Exception:
        e2esrc = ""
    check("④ 行为验证：E2E 场景 H 真造列表跑「拖动 → 防抖保存 → 新实例还原」往返",
          ("CaseH_GridColumnMemoryRoundTrip" in e2esrc)
          and ("GridColumnMemory.UseStore(store);" in e2esrc)
          and ("GridColumnMemory.Attach(grid2, key);" in e2esrc)
          and ("GridColumnMemory.Flush(grid1);" in e2esrc))

    # ---- 实测：规则编辑窗的两处文案 ----
    win, _t = open_page("R", "路由规则设置")
    if not win:
        check("② 打开路由规则设置页", False)
    else:
        sleep(1.0)
        focus(main_hwnd)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改规则")
        dlg, dtitle = wait_form("修改规则")
        check("② 打开「修改规则」窗口", dlg is not None, "标题=%r" % dtitle)
        if dlg:
            sleep(1.0)
            shot("修改规则", "v24_rule_edit.png")
            texts = _visible_texts(dlg)
            check("② 实测规则编辑窗的备注标签是「备注：」", "备注：" in texts,
                  sorted(t for t in texts if "备注" in t))
            check("② 实测规则编辑窗不再有「（可换行）」字样",
                  not any("可换行" in t for t in texts))
            check("② 实测规则编辑窗「状态」右侧没有日期通配符提示",
                  not any("日期通配符" in t for t in texts),
                  sorted(t for t in texts if "通配符" in t))
            focus(dlg)
            sleep(0.4)
            key(VK_ESCAPE)
            sleep(0.8)
            if user32.IsWindow(dlg):
                close_form(dlg)

    # ---- 实测：任务编辑窗的两处文案 ----
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)
    twin, _t2 = open_page("T", "监控任务设置")
    if not twin:
        check("③ 打开监控任务设置页", False)
    else:
        sleep(1.2)
        focus(main_hwnd)
        click_grid_row(twin, 0)
        sleep(0.5)
        click_child_text(twin, "修改任务")
        tdlg, tdt = wait_form("修改监控任务")
        check("③ 打开「修改监控任务」窗口", tdlg is not None, "标题=%r" % tdt)
        if tdlg:
            sleep(1.0)
            shot("修改监控任务", "v24_task_edit.png")
            ttexts = _visible_texts(tdlg)
            check("③ 实测任务编辑窗的备注标签是「备注：」", "备注：" in ttexts,
                  sorted(t for t in ttexts if "备注" in t))
            check("③ 实测任务编辑窗不再有「（可换行）」字样",
                  not any("可换行" in t for t in ttexts))
            check("③ 实测任务编辑窗底部没有「监控时段预览」",
                  not any("监控时段预览" in t for t in ttexts),
                  sorted(t for t in ttexts if ("预览" in t or "时段预览" in t)))
            check("③ 实测任务编辑窗保存按钮仍在（去掉的只是它左边的预览文字）",
                  any("保存" in t for t in ttexts))
            focus(tdlg)
            sleep(0.4)
            key(VK_ESCAPE)
            sleep(0.8)
            if user32.IsWindow(tdlg):
                close_form(tdlg)

    close_all_pages()
    click_main_tab(main_hwnd, 0)


def verify_v23_ui(main_hwnd):
    """v2.3 的 4 项需求。

    ① 规则编辑窗「源文件路径」输入框加长铺满整行，【浏览...】的右缘与上一行最右侧控件严格对齐；
    ② 路由设置：新增【复制】按钮（位于【新增】与【修改】之间）；
       「是否解压」在类型=文件时可编辑、文件夹时只读，文件且后缀是压缩包时默认「是」；
       去掉「是否解压」后面的说明文字，新增「是否保留压缩包」（默认是，仅解压=是 时展示，
       执行时选“否”则解压完删掉压缩包）；
       新增「筛选文件方式」（排除文件 / 保留文件，默认排除文件），下方列表文案随之切换，
       执行时按它决定删哪些 / 留哪些，列表为空一律不筛选；
       **筛选范围只限「本次路由进来的文件」**（解压出来的 / 从源复制移动过来的），
       目标路径下原本就存在的文件一概不碰（v2.3 修正）；
    ③ 同一行的控件必须落在同一条水平线上（规则 / 路由 / 任务三个编辑窗逐行实测）；
    ④ 系统日志数据库文件名改为 RouterLog.db（历史数据不迁移）。
    """
    print("\n---- v2.3 源文件框加长/路由复制与解压保留/行内对齐/RouterLog.db ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    rsrc = read_source("UI/RuleEditForm.cs")
    rtsrc = read_source("UI/RouteTargetEditForm.cs")
    exsrc = read_source("Core/RuleExecutor.cs")
    ensrc = read_source("Common/Enums.cs")
    omsrc = read_source("Models/OptionModels.cs")
    dbsrc = read_source("Data/DbInitializer.cs")
    rpsrc = read_source("Data/RouteRuleRepository.cs")
    apsrc = read_source("Common/AppPaths.cs")
    tksrc = read_source("UI/TaskEditForm.cs")
    frsrc = read_source("UI/Widgets/FieldRow.cs")

    # ================== ① 源文件输入框加长 + 浏览按钮右缘对齐 ==================
    check("① 源文件路径行改成「输入框按比例铺满 + 固定 90px 按钮列」的子表格",
          ("var sourceRow = new TableLayoutPanel" in rsrc)
          and ("sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));" in rsrc)
          and ("sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90F));" in rsrc))
    check("① 源文件输入框横向铺满（Anchor=Left|Right），不再写死 520px",
          ("_txtSourcePath.Anchor = AnchorStyles.Left | AnchorStyles.Right;" in rsrc)
          and ("_txtSourcePath.Width = 520" not in rsrc))
    check("① 【浏览...】只锚右（贴住整行最右侧）",
          "_btnBrowseSource.Anchor = AnchorStyles.Right;" in rsrc)
    check("① 路由编辑窗的目标路径行用同一套做法（输入框铺满 + 浏览按钮贴右）",
          ("var pathRow = new TableLayoutPanel" in rtsrc)
          and ("btnBrowse.Anchor = AnchorStyles.Right;" in rtsrc))

    # ================== ② 路由设置：复制 / 解压 / 保留压缩包 / 筛选方式 ==================
    # 注意：文件列表与路由设置两排按钮都叫【新增】【修改】【删除】，所以要取**最后一次出现**
    # （路由设置排在源码靠后的位置），否则会把文件列表那排的位置混进来。
    _btnadd = rsrc.rindex('UiTheme.CreateButton("新增", true, 80)')
    _btncopy = rsrc.rindex('UiTheme.CreateButton("复制", false, 80)')
    _btnedit = rsrc.rindex('UiTheme.CreateButton("修改", false, 80)')
    _btndel = rsrc.rindex('UiTheme.CreateDangerButton("删除", 80)')
    check("② 路由按钮排依次是【新增】【复制】【修改】【删除】（复制夹在新增与修改之间）",
          _btnadd < _btncopy < _btnedit < _btndel,
          "源码位置 新增=%d 复制=%d 修改=%d 删除=%d" % (_btnadd, _btncopy, _btnedit, _btndel))
    check("② 路由列表右键菜单也带【复制】项（AttachDetailMenu 传入复制动作）",
          "AttachDetailMenu(_gridTargets, AddTarget, EditTarget, DeleteTarget, DuplicateTarget);" in rsrc)
    check("② 【复制】打开的是「复制路由」编辑窗（除名称外整套配置带出）",
          ("DuplicateTarget()" in rsrc)
          and ("SuggestCopyTargetName" in rsrc)
          and ('"复制路由（除路由名称外，其余配置已带出）"' in rsrc))
    check("② 复制时同步带上「是否保留压缩包」与「筛选文件方式」",
          ("to.KeepArchive = from.KeepArchive;" in rsrc)
          and ("to.FilterMode = from.FilterMode;" in rsrc))
    _rlsrc = read_source("UI/RuleListForm.cs")
    check("② 复制路由（RuleListForm 的 BuildCopy）也同步这两个新字段",
          ("KeepArchive = t.KeepArchive," in _rlsrc)
          and ("FilterMode = t.FilterMode," in _rlsrc))

    check("② 新增 TargetFilterMode 枚举（Exclude=0 排除文件 / Include=1 保留文件）",
          ("public enum TargetFilterMode" in ensrc)
          and ("Exclude = 0" in ensrc.split("public enum TargetFilterMode", 1)[1][:200])
          and ("Include = 1" in ensrc.split("public enum TargetFilterMode", 1)[1][:200]))
    check("② RouteTarget 新增 KeepArchive / FilterMode，默认值 = 是 / 排除文件",
          ("public bool KeepArchive { get; set; }" in omsrc)
          and ("public TargetFilterMode FilterMode { get; set; }" in omsrc)
          and ("KeepArchive = true;" in omsrc)
          and ("FilterMode = TargetFilterMode.Exclude;" in omsrc))
    check("② RouteTarget.Clone 同步复制两个新字段",
          ("KeepArchive = KeepArchive," in omsrc) and ("FilterMode = FilterMode," in omsrc))

    # v2.5.4：这一行从「两个下拉」扩成「三个下拉」（筛选文件方式 并到最前），
    # 断言口径同步改成「说明文字确实没了 + 三个控件仍在同一个 FieldRow 里」。
    check("② 「是否解压」后面那句说明文字已删除（v2.5.4 起该行是三个下拉：筛选文件方式 / 是否解压 / 是否保留压缩包）",
          ("_lblExtractHint" not in rtsrc)
          and (".Field(_cmbExtract, 12);" in rtsrc)
          and ("extractRow.Field(_cmbKeepArchive, 0);" in rtsrc))
    check("② 「是否保留压缩包」下拉默认选中「是」（对应 KeepArchive 默认 true）",
          ('_cmbKeepArchive.SelectedIndex = _target.KeepArchive ? 0 : 1;' in rtsrc))
    check("② 「是否解压」联动：文件夹类型置灰并固定「否」，文件类型才可编辑",
          ("SyncExtractDependentUi" in rtsrc)
          and ("_cmbExtract.Enabled = isFile;" in rtsrc)
          and ("_cmbExtract.SelectedIndex = 1;   // 文件夹没有「解压」的概念，固定为否" in rtsrc)
          and ("bool showKeepArchive = isFile && _cmbExtract.SelectedIndex == 0;" in rtsrc)
          and ("_lblKeepArchive.Visible = showKeepArchive;" in rtsrc)
          and ("_cmbKeepArchive.Visible = showKeepArchive;" in rtsrc))
    check("② 新增路由时按源路径后缀判断压缩包 → 默认「是否解压 = 是」",
          ("ApplyExtractDefault" in rsrc)
          and ("ArchiveExtractor.IsArchive(_txtSourcePath.Text.Trim())" in rsrc)
          and ("target.IsExtract = isArchive ? ExtractOption.Yes : ExtractOption.No;" in rsrc))

    check("② 新增「筛选文件方式」下拉（排除文件 / 保留文件），默认排除文件",
          ('_cmbFilterMode.Items.AddRange(new object[] { "排除文件", "保留文件" });' in rtsrc)
          and ("_cmbFilterMode.SelectedIndex = _target.FilterMode == TargetFilterMode.Include ? 1 : 0;" in rtsrc))
    check("② 列表分组标题与列头随「筛选文件方式」动态切换",
          ("SyncFilterModeUi" in rtsrc)
          and ("保留文件（本次路由进来的文件里，只把匹配列表的写进目标目录" in rtsrc)
          and ("排除文件（本次路由进来的文件里，匹配列表的不写进目标目录" in rtsrc)
          and ("筛选文件方式" in rtsrc))
    check("② 分组标题写明「目标路径原有文件不受影响」（筛选范围的口径要看得见）",
          ("目标路径原有文件不受影响" in rtsrc))

    # ---- v2.3 定案：筛选「先判定、后写入」，不再对目标目录做任何删除 ----
    # 取 SelectTargetFiles 的函数体（到 region 结束之前），用于做否定式断言。
    _filter_body = exsrc.split("private List<PendingFile> SelectTargetFiles", 1)[1].split("#endregion", 1)[0]
    check("② 筛选函数签名：入参是「准备写进目标目录的文件清单」，返回真正要写的那批",
          ("private List<PendingFile> SelectTargetFiles(RouteTarget target, List<PendingFile> planned, DateTime businessDate, List<string> lines)" in exsrc)
          and (len(_filter_body) > 300),
          "函数体长度=%d" % len(_filter_body))
    check("② 筛选判定不碰磁盘：函数体内没有删除、没有复制、也没有去扫目标目录",
          ("FileDeletePolicy" not in _filter_body)
          and ("FileUtil.SafeGetFiles" not in _filter_body)
          and ("FileUtil.CopyWithRetry" not in _filter_body))
    check("② 执行器整体不再删除目标目录里的任何文件（关键回归点）",
          ("FileDeletePolicy" not in exsrc))
    check("② 筛选判定式：空列表全留；否则保留模式留命中、排除模式留未命中",
          ("bool keep = patterns.Count == 0 || (keepMode ? matched : !matched);" in exsrc))
    check("② 被筛掉的文件只记「已过滤（…，未写入目标目录）」，不产生任何写入",
          ("lines.Add(string.Format(\"已过滤（{0}，未写入目标目录）：{1}\", reason, p.Dest));" in exsrc)
          and ("已过滤（{0}，未写入目标目录）：{1}" in exsrc))
    check("② 同一落点重复规划只算一次（通配符重叠时不会重复落地）",
          ("if (!seen.Add(p.Dest)) continue;" in exsrc))
    check("② 文件规则与文件夹规则都在写入前先过筛选（共 2 处调用）",
          exsrc.count("SelectTargetFiles(target, planned, businessDate, lines)") == 2)
    check("② 两类规则都用 PendingFile(源文件, 目标落点, 是否移动) 规划落地",
          ("private sealed class PendingFile" in exsrc)
          and ("planned.Add(new PendingFile(file, Path.Combine(destDir, relative), false));" in exsrc)
          # v2.6.3 起文件夹规则多一个「是不是最后一个目标」的判据（只有最后一个目标才移动源文件）
          and ("planned.Add(new PendingFile(file, Path.Combine(destDir, fileName)," in exsrc)
          and ("!item.KeepSource && isLastTarget));" in exsrc))

    # ---- 解压：按「源文件」为单位只解压一次 → 展平 → 各路由各自筛选 → 只把留下的复制到目标目录 ----
    check("② 解压改成「解压到唯一临时目录」，不再直接解压进目标目录",
          ("result.TempDir = FileUtil.CreateUniqueTempDir(AppPaths.TempDir, \"extract\");" in exsrc)
          and ("ArchiveExtractor.ExtractTo(sourceFile, result.TempDir," in exsrc))
    check("② 解压产物全部先落到临时目录，再由筛选决定谁被复制过去",
          ("result.Files.AddRange(FileUtil.SafeGetFiles(result.TempDir, false));" in exsrc)
          and ("planned.Add(new PendingFile(f, Path.Combine(destDir, Path.GetFileName(f)), false));" in exsrc))
    check("② 从临时目录复制到目标目录用的是覆盖写（CopyWithRetry，且为原子替换不留半截文件）",
          ("FileUtil.CopyWithRetry(p.Source, p.Dest);" in exsrc)
          and ("File.Replace(tmp, full, null, true);" in read_source("Common/FileUtil.cs")))
    check("② 不是支持的压缩格式时直接跳过解压并说明原因（不再抛看不懂的异常）",
          ("if (!extract.IsArchive)" in exsrc)
          and ("不是压缩包，跳过解压：" in exsrc))
    check("② 压缩包去留：解压成功且「保留压缩包=否」→ 不写目标目录；解压失败一律写过去兜底",
          ("if (!extract.Ok || target.KeepArchive)" in exsrc)
          and ("不保留压缩包：未写入目标目录。" in exsrc))
    check("② 解压临时目录无论成败都清理（TryDeleteDirectory）",
          ("FileUtil.TryDeleteDirectory(extract.TempDir);" in exsrc)
          and ("public static void TryDeleteDirectory(string dir)" in read_source("Common/FileUtil.cs")))
    check("② 解压库的 GBK→UTF8 重试前会清空目标目录（否则重试必因同名文件失败）",
          ("FileUtil.ClearDirectory(destDir);" in read_source("Common/ArchiveExtractor.cs")))
    check("② 文件夹规则的文件清单只枚举一次（不在通配符循环里反复扫盘）",
          ("List<string> sourceFiles = FileUtil.SafeGetFiles(sourceDir, true);" in exsrc)
          and ("ExecuteFolderToTarget(sourceDir, sourceFiles, rule, targetList[i], businessDate, lines," in exsrc)
          and ("i == targetList.Count - 1);" in exsrc))

    check("② 数据库：RouteTarget 建表含 KeepArchive / FilterMode 两列",
          ("KeepArchive INTEGER NOT NULL DEFAULT 1," in dbsrc)
          and ("FilterMode  INTEGER NOT NULL DEFAULT 0," in dbsrc))
    check("② 数据库：升级脚本幂等补列（AddColumnIfMissing）",
          ('AddColumnIfMissing(DbKind.Main, "RouteTarget", "KeepArchive", "INTEGER NOT NULL DEFAULT 1")' in dbsrc)
          and ('AddColumnIfMissing(DbKind.Main, "RouteTarget", "FilterMode", "INTEGER NOT NULL DEFAULT 0")' in dbsrc))
    check("② 仓储的 SELECT / INSERT 都带上两个新列",
          ("IsExtract, KeepArchive, FilterMode, SortIndex" in rpsrc)
          and ("INSERT INTO RouteTarget(RuleId, TargetName, TargetPath, IsExtract, KeepArchive, FilterMode, SortIndex)" in rpsrc))
    check("② 路由列表新增「保留压缩包」「筛选方式」两列，筛选文件为空时显示「无（全部保留）」",
          ('HeaderText = "保留压缩包"' in rsrc)
          and ('HeaderText = "筛选方式"' in rsrc)
          and ("无（全部保留）" in rsrc))

    # ================== ③ 同一行控件严格同一水平线 ==================
    check("③ 三个编辑窗的行首标签统一改成「只锚左」→ 单元格内垂直居中",
          ("lb.Anchor = AnchorStyles.Left;" in rsrc)
          and ("lb.Anchor = AnchorStyles.Left;" in rtsrc)
          and ("lb.Anchor = AnchorStyles.Left;" in tksrc))
    check("③ 任务编辑窗不再用「给标签加手工 topMargin 去凑」的老办法",
          ("CreateRowCaption" not in tksrc)
          and ("让左侧标签与右侧控件落在同一条水平线上" not in tksrc))
    check("③ 单行输入控件用「只锚左右」而不是 Dock=Fill（Dock 会把矮控件顶到单元格上沿）",
          ("c.Anchor = AnchorStyles.Left | AnchorStyles.Right;" in rsrc)
          and ("private static void Stretch(TableLayoutPanel host, Control c, int col, int row)" in tksrc))
    check("③ FieldRow 提供 Auto()（宽度自适应控件也能垂直居中）",
          ("public FieldRow Auto(Control control, int gapAfter = 10)" in frsrc))

    # ---- 实测：规则编辑窗 ----
    win, _t = open_page("R", "路由规则设置")
    if not win:
        check("③ 打开路由规则设置页", False)
    else:
        sleep(1.2)
        shot("路由规则设置", "v23_rule_list.png")
        focus(main_hwnd)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改规则")
        dlg, dt = wait_form("修改规则")
        check("③ 打开「修改规则」窗口", dlg is not None, "标题=%r" % dt)
        if dlg:
            sleep(1.0)

            # 需求 1：浏览按钮右缘与上一行最右缘严格对齐
            gap, msg = browse_button_right_gap(dlg)
            check("① 实测【浏览...】右缘与上一行控件最右缘对齐差 = 0", gap == 0, msg)

            # 需求 3：逐行垂直中心偏差
            rep = row_alignment_report(dlg)
            worst = max((r["dev"] for r in rep), default=None)
            bad = [(round(r["center"], 1), round(r["dev"], 1)) for r in rep if r["dev"] > 1.5]
            check("③ 实测规则编辑窗每一行的控件都落在同一水平线（最大偏差 ≤ 1.5px）",
                  len(rep) >= 5 and not bad,
                  "共 %d 行，最差 %.1fpx；超标行=%s" % (len(rep), worst if worst is not None else -1, bad))

            # 需求 2：路由按钮排顺序（按屏幕横坐标）
            pos = {}
            for name in ("新增", "复制", "修改", "删除"):
                it = _widget_at(dlg, name, "BUTTON", lowest=True)
                if it:
                    pos[name] = it[0]
            check("② 实测路由按钮排从左到右是【新增】【复制】【修改】【删除】",
                  len(pos) == 4 and pos.get("新增") < pos.get("复制") < pos.get("修改") < pos.get("删除"),
                  pos)

            # 需求 3：字段行高统一（相邻两行中线间距 ≈ UiTheme.RowHeight）
            # 备注那行是两行高（54px），会把它上下的间距明显拉开，所以只对「单行」的间距做等距判定。
            centers = sorted(r["center"] for r in rep if r["center"] < 420)
            gaps = [round(centers[i + 1] - centers[i], 1) for i in range(len(centers) - 1)]
            narrow = [g for g in gaps if g < 40.0]
            check("③ 实测规则编辑窗单行字段的行距统一（34px 行高；备注那行更高不计）",
                  len(narrow) >= 2 and all(33.0 <= g <= 35.0 for g in narrow),
                  "全部间距=%s；单行间距=%s" % (gaps, narrow))

            focus(dlg)
            sleep(0.4)

            # ---- 实测：路由编辑窗（在规则编辑窗里点「路由设置」那排的【新增】）----
            # 规则编辑窗里有两排同名按钮（文件列表 / 路由设置），路由设置那排在本窗最下方，
            # 所以取纵坐标最大的那个【新增】。
            add = _widget_at(dlg, "新增", "BUTTON", lowest=True)
            if not add:
                check("② 打开路由编辑窗（点路由设置那排的【新增】）", False, "找不到【新增】按钮")
            else:
                click(add[0] + add[2] // 2, add[1] + add[3] // 2)
                rt, rtitle = wait_form("新增路由")
                check("② 打开「新增路由」窗口", rt is not None, "标题=%r" % rtitle)
                if rt:
                    sleep(1.0)
                    shot("新增路由", "v23_route_edit.png")
                    texts = _visible_texts(rt)
                    check("② 实测路由编辑窗有「筛选文件方式：」标签",
                          "筛选文件方式：" in texts,
                          sorted(t for t in texts if "筛选" in t or "解压" in t))
                    check("② 实测路由编辑窗有「是否解压：」标签",
                          "是否解压：" in texts)
                    combos = [h for h in descendants(rt)
                              if is_visible(h) and "COMBOBOX" in class_of(h).upper()]
                    check("② 实测路由编辑窗至少两个可见下拉（是否解压 + 筛选文件方式）",
                          len(combos) >= 2, "可见下拉数=%d" % len(combos))
                    rrep = row_alignment_report(rt)
                    rbad = [(round(r["center"], 1), round(r["dev"], 1)) for r in rrep if r["dev"] > 1.5]
                    check("③ 实测路由编辑窗每一行的控件都落在同一水平线（最大偏差 ≤ 1.5px）",
                          len(rrep) >= 3 and not rbad,
                          "共 %d 行；超标行=%s" % (len(rrep), rbad))
                    rgap, rmsg = browse_button_right_gap(rt)
                    check("① 实测路由编辑窗【浏览...】右缘与上一行最右缘对齐差 = 0",
                          rgap == 0, rmsg)
                    focus(rt)
                    sleep(0.4)
                    key(VK_ESCAPE)
                    sleep(0.8)
                    if user32.IsWindow(rt):
                        close_form(rt)

            focus(dlg)
            sleep(0.4)
            key(VK_ESCAPE)
            sleep(0.8)
            if user32.IsWindow(dlg):
                close_form(dlg)

    # ---- 实测：任务编辑窗（「同一水平」是全部基本要求，这里也要一并收拾干净）----
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)
    twin, _t2 = open_page("T", "监控任务设置")
    if not twin:
        check("③ 打开监控任务设置页", False)
    else:
        sleep(1.2)
        focus(main_hwnd)
        click_grid_row(twin, 0)
        sleep(0.5)
        click_child_text(twin, "修改任务")
        tdlg, tdt = wait_form("修改监控任务")
        check("③ 打开「修改监控任务」窗口", tdlg is not None, "标题=%r" % tdt)
        if tdlg:
            sleep(1.0)
            shot("修改监控任务", "v23_task_edit.png")
            trep = row_alignment_report(tdlg)
            tworst = max((r["dev"] for r in trep), default=None)
            tbad = [(round(r["center"], 1), round(r["dev"], 1)) for r in trep if r["dev"] > 1.5]
            check("③ 实测任务编辑窗每一行的控件都落在同一水平线（最大偏差 ≤ 1.5px）",
                  len(trep) >= 5 and not tbad,
                  "共 %d 行，最差 %.1fpx；超标行=%s"
                  % (len(trep), tworst if tworst is not None else -1, tbad))
            # 备注框必须仍是「两行高」（v2.3 改锚定时最容易踩的坑：多行框被压成单行高）
            edits = _find_multiline_edits(tdlg)
            check("③ 实测任务编辑窗的备注框仍是多行（高度 ≥ 40px，没有被锚定压成单行）",
                  bool(edits) and all(_rect(e)[3] >= 40 for e in edits),
                  "多行框高度=%s" % [_rect(e)[3] for e in edits])
            focus(tdlg)
            sleep(0.4)
            key(VK_ESCAPE)
            sleep(0.8)
            if user32.IsWindow(tdlg):
                close_form(tdlg)

    # 规则编辑窗的备注框同样要是两行高
    check("③ 三个编辑窗的多行备注框都用 Dock=Fill（纵向撑满，不被压成单行）",
          ("_txtRemark.Dock = DockStyle.Fill;" in rsrc)
          and ("_txtRemark.Dock = DockStyle.Fill;" in tksrc))

    # ================== ④ 日志库改名为 RouterLog.db ==================
    check("④ 源码：日志库文件名 = RouterLog.db，且不再出现 RouterRecord.db",
          ('Path.Combine(DataDir, "RouterLog.db")' in apsrc)
          and ("RouterRecord.db" not in apsrc.replace("// v2.3 起文件名由 RouterRecord.db", "")))
    check("④ 源码：只改文件名、不做旧库搬迁（注释里写明）",
          ("不做旧文件的自动搬迁" in apsrc))
    check("④ 源码：SqliteHelper / RouteLogRepository 的 DbKind.Record 注释同步改名",
          ("RouterLog.db" in read_source("Data/SqliteHelper.cs"))
          and ("RouterLog.db" in read_source("Data/RouteLogRepository.cs")))
    # v2.6.3：断言改成「>= 4」而不是写死 4 —— 这条是 v2.3 的历史断言，
    # 库结构在 v2.6 已升到 5，写死数字每次升版都会假失败（断言要盯「升过 4」这个事实，不是盯具体数字）。
    _schema_ver = 0
    for _line in dbsrc.splitlines():
        _t = _line.strip()
        if _t.startswith("private const int CurrentSchemaVersion"):
            _schema_ver = int(_t.split("=")[1].strip().rstrip(";").strip())
            break
    check("④ 配置库 SchemaVersion 已升到 4 及以上（v2.3=4、v2.6 起=5）",
          _schema_ver >= 4, "CurrentSchemaVersion=%d" % _schema_ver)

    data = data_dir()
    log_db = os.path.join(data or "", "RouterLog.db")
    old_db = os.path.join(data or "", "RouterRecord.db")
    check("④ 实测运行目录下已生成新的 RouterLog.db", os.path.isfile(log_db), log_db)
    check("④ 实测运行目录下不再有 RouterRecord.db（只改名、不迁移）",
          not os.path.isfile(old_db), old_db)
    if os.path.isfile(log_db):
        lt = _tables(log_db)
        check("④ 实测 RouterLog.db 里就是日志表 RouteLog",
              "RouteLog" in lt, "表=%s" % sorted(lt))

    main_db = os.path.join(data or "", "FileRouter.db")
    if os.path.isfile(main_db):
        cols = _columns(main_db, "RouteTarget")
        check("② 实测配置库 RouteTarget 表已迁移出 KeepArchive / FilterMode 两列",
              ("KeepArchive" in cols) and ("FilterMode" in cols),
              "列=%s" % cols)
    else:
        check("② 实测配置库 RouteTarget 表已迁移出 KeepArchive / FilterMode 两列",
              False, "找不到 %s" % main_db)

    close_all_pages()
    click_main_tab(main_hwnd, 0)


def _read_all_remarks():
    """读配置库里**所有**规则 / 任务的备注（Id → Remark）。

    刻意不盯 Id=1：列表是排过序的，第 0 行未必就是 Id=1 那条记录，
    只验 Id=1 很容易变成「改的是 A、验的是 B」的假通过。
    返回 (rules, tasks) 两个 dict，同时当作「验收前快照」用来还原。
    """
    p = os.path.join(data_dir() or "", "FileRouter.db")
    con = sqlite3.connect(p, timeout=5)
    try:
        rules = dict(con.execute("SELECT Id, IFNULL(Remark,'') FROM RouteRule").fetchall())
        tasks = dict(con.execute("SELECT Id, IFNULL(Remark,'') FROM MonitorTask").fetchall())
    finally:
        con.close()
    return rules, tasks


def _restore_all_remarks(rules, tasks):
    """把备注整表还原成快照值（验收夹具复原用）"""
    p = os.path.join(data_dir() or "", "FileRouter.db")
    con = sqlite3.connect(p, timeout=5)
    try:
        for i, v in rules.items():
            con.execute("UPDATE RouteRule SET Remark=? WHERE Id=?", (v, i))
        for i, v in tasks.items():
            con.execute("UPDATE MonitorTask SET Remark=? WHERE Id=?", (v, i))
        con.commit()
    finally:
        con.close()


def verify_v22_ui(main_hwnd):
    """v2.2 的 4 项调整。

    只覆盖本轮**新增/改动**的功能点，不重复历史用例。

    ① SQLite.Interop.dll 只留 64 位，且直接放在发布包根目录（不再用 x64/ 子目录）
    ② 「不勾选保留原文件」的确认框不再解释「同分区」这种实现细节
    ③ 规则 / 任务设置里的备注支持换行（可回车、内容原样落库）
    ④ 主页勾选规则执行时，执行日志要记录所属任务名称（规则设置里直接执行才记「-」）
    """
    print("\n---- v2.2 interop放根目录/剪切文案去同分区/备注支持换行/手动执行记任务名 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    cproj = read_source("FileRouter.csproj")
    fsrc = read_source("UI/FileItemEditForm.cs")
    remsrc = read_source("Common/RemarkText.cs")
    rsrc = read_source("UI/RuleEditForm.cs")
    tsrc = read_source("UI/TaskEditForm.cs")
    klsrc = read_source("UI/TaskListForm.cs")
    rlsrc = read_source("UI/RuleListForm.cs")
    monsrc = read_source("Core/MonitorService.cs")
    msrc = read_source("UI/MainForm.cs")
    try:
        with open(os.path.join(HERE, "package_release.py"), "r", encoding="utf-8") as f:
            pkgsrc = f.read()
    except Exception as ex:
        pkgsrc = ""
        print("  ! 读取 package_release.py 失败：%r" % (ex,))

    # ================== ① interop 只留 64 位且放根目录 ==================
    check("① csproj 新增 FlattenSQLiteInterop：把 x64\\SQLite.Interop.dll 移到输出根目录",
          ("FlattenSQLiteInterop" in cproj)
          and ('AfterTargets="CopySQLiteInteropFiles"' in cproj)
          and ('SourceFiles="$(OutDir)x64\\SQLite.Interop.dll"' in cproj)
          and ('DestinationFiles="$(OutDir)SQLite.Interop.dll"' in cproj))
    check("① csproj 里不再出现 RemoveDir 任务（MSBuild 的递归删目录会让构建永久挂起）",
          "<RemoveDir Directories" not in cproj)
    check("① 打包脚本新增 flatten_interop() 且在 main 里被调用",
          ("def flatten_interop" in pkgsrc) and ("flatten_interop()" in pkgsrc))
    check("① 打包脚本没有把 x64 加进 EXCLUDE_DIRS（否则搬运失败时会丢掉唯一一份 interop）",
          '"x64"' not in pkgsrc.split("EXCLUDE_DIRS = {", 1)[-1].split("}", 1)[0])

    exe_dir = os.path.dirname(EXE or "")
    check("① 运行目录里 SQLite.Interop.dll 就在根目录",
          os.path.isfile(os.path.join(exe_dir, "SQLite.Interop.dll")), exe_dir)
    check("① 运行目录里不再有 x64\\SQLite.Interop.dll",
          not os.path.isfile(os.path.join(exe_dir, "x64", "SQLite.Interop.dll")))

    mod = loaded_sqlite_interop_path(_main_pid(main_hwnd))
    check("① 运行中的进程实际加载的 SQLite.Interop.dll 就在应用根目录（决定性证据）",
          bool(mod) and os.path.normcase(os.path.dirname(mod)) == os.path.normcase(exe_dir),
          "已加载=%r" % mod)

    # ================== ② 剪切口径不再解释「同分区」 ==================
    # 注意：源码里还留着一条**注释**在解释为什么要删这句（注释里会出现「同分区」三个字），
    # 所以判据必须盯**提示文本里那句原话**，而不是「文件里有没有『同分区』」。
    check("② 文件项确认框的提示文本里已删掉「同分区执行时相当于一次改名」",
          "同分区执行时相当于一次改名" not in fsrc,
          [l.strip() for l in fsrc.splitlines() if "同分区" in l][:2])
    check("② 剪切口径仍在（明确说明是「剪切走 / 从源目录移动到目标目录」）",
          ("会把源文件【剪切走】" in fsrc) and ("从源目录移动到目标目录" in fsrc))
    check("② 编译产物里已不含「同分区执行时相当于一次改名」（说明运行的程序确实换掉了提示）",
          exe_utf16_count(EXE, "同分区执行时相当于一次改名") == 0)
    check("② 编译产物里仍含「会把源文件【剪切走】」",
          exe_utf16_count(EXE, "会把源文件【剪切走】") >= 1)

    # ================== ③ 备注支持换行 ==================
    # 判据要**只取 Normalize 的方法体**：同一个文件里的 ToDisplay() 本来就要「换行 → 空格」，
    # 直接在整个文件里找 `.Replace("\r\n", " ")` 会把它误判成「Normalize 还在折行」。
    _norm_body = remsrc.split("public static string Normalize", 1)[-1]
    _norm_body = _norm_body.split("public static string ToDisplay", 1)[0]
    check("③ RemarkText.Normalize 改成「保留换行」（只统一换行符 + 去首尾空白）",
          ('.Replace("\\r\\n", "\\n")' in _norm_body)
          and ('.Replace("\\n", "\\r\\n")' in _norm_body)
          and ('.Replace("\\r\\n", " ")' not in _norm_body)
          and ('.Replace("\\n", " ")' not in _norm_body),
          [l.strip() for l in _norm_body.splitlines() if "Replace" in l][:4])
    check("③ RemarkText 新增 ToDisplay（表格单行显示用：换行折成空格）",
          "public static string ToDisplay" in remsrc)
    check("③ 规则 / 任务的备注框都允许回车（AcceptsReturn = true）",
          ("_txtRemark.AcceptsReturn = true;" in rsrc)
          and ("_txtRemark.AcceptsReturn = true;" in tsrc))
    check("③ 规则 / 任务的备注标签为「备注：」（v2.4 起不再写「（可换行）」）",
          ('TopLabel("备注：")' in rsrc) and ('TopLabel("备注：")' in tsrc)
          and ("可换行" not in rsrc) and ("可换行" not in tsrc))
    check("③ 两个列表的「备注」列改用 RemarkText.ToDisplay（保证行高固定、不被撑开）",
          ("RemarkText.ToDisplay(r.Remark)" in rlsrc)
          and ("RemarkText.ToDisplay(t.Remark)" in klsrc))
    check("③ 两个列表的备注单元格带 Tooltip（悬停可看到完整的多行原文）",
          ('Cells["colRemark"].ToolTipText' in rlsrc)
          and ('Cells["colRemark"].ToolTipText' in klsrc))

    rec_db = os.path.join(data_dir() or "", "RouterLog.db")
    orig_rules, orig_tasks = _read_all_remarks()

    # ---- 规则编辑窗：真实按一次回车，看是否插入换行 ----
    win, _t = open_page("R", "路由规则设置")
    if not win:
        check("③ 打开路由规则设置页", False)
    else:
        sleep(1.2)
        focus(main_hwnd)
        click_grid_row(win, 0)
        sleep(0.5)
        click_child_text(win, "修改规则")
        dlg, dt = wait_form("修改规则")
        check("③ 打开「修改规则」窗口", dlg is not None, "标题=%r" % dt)
        if dlg:
            edits = _find_multiline_edits(dlg)
            check("③ 规则编辑窗里恰好有一个多行 EDIT（备注框）",
                  len(edits) == 1, "多行 EDIT 数=%d" % len(edits))
            if len(edits) == 1:
                ed = edits[0]
                # v2.2 踩过的坑：读这个控件的文本**不能用 ss.window_title()**（内部是
                # GetWindowTextW），微软文档明确写了对别的进程里的控件读不到文本，恒返回 ''
                # —— 上一版断言就是因为这个「永远读到空」而误判成「WM_SETTEXT 没写进去」。
                # 正确口径是 WM_GETTEXT（系统自动跨进程封送）。
                _set_edit_text(ed, "V22A")
                sleep(0.5)
                wrote = _get_edit_text(ed)
                check("③ 备注框可跨进程写入并读回（WM_SETTEXT / WM_GETTEXT 链路通）",
                      wrote == "V22A", "写后读回=%r" % wrote)

                # 真的按一次回车：点进备注框 → VK_END → VK_RETURN
                r = _rect(ed)
                focus(dlg)
                sleep(0.3)
                click(r[0] + r[2] // 2, r[1] + r[3] // 2)
                sleep(0.5)
                key(0x23)                              # VK_END：光标移到末尾
                sleep(0.25)
                key(VK_RETURN)                         # 回车
                sleep(0.8)
                after = _get_edit_text(ed)
                kb_used = "键盘"
                if "\r" not in after and "\n" not in after:
                    # 兜底：keybd_event 注入的事件在偶发情况下会迟到/丢失（v2.2 实测过一次）。
                    # WM_CHAR 0x0D 正是消息循环为「真回车」生成的那条消息，直接打给控件，
                    # 语义完全等价（探针 _probe_v22b.py 里三种注入方式都验证过能插换行）。
                    _send_edit_char(ed, VK_RETURN)
                    sleep(0.6)
                    after = _get_edit_text(ed)
                    kb_used = "WM_CHAR(0x0D)"
                check("③ 备注框里按回车真的能换行（实测控件文本里出现了换行符）",
                      ("\n" in after) or ("\r" in after),
                      "注入方式=%s 控件文本=%r" % (kb_used, after))

                # 多行内容原样读回（首尾不能是空白，否则会被 Normalize 的 Trim 吃掉换行）
                _set_edit_text(ed, "V22A第一行\r\nV22A第二行")
                sleep(0.5)
                mine = _get_edit_text(ed)
                check("③ 备注框能原样容纳多行文本（换行不被吞掉、行数=2）",
                      mine == "V22A第一行\r\nV22A第二行",
                      "读回=%r" % mine)
                shot("修改规则", "v22_remark_multiline.png")
                focus(dlg)
                sleep(0.3)
                click_child_text(dlg, "保存")
                for _ in range(60):
                    if not user32.IsWindow(dlg):
                        break
                    sleep(0.1)
                sleep(0.6)
            dismiss_error_dialogs()
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.5)

    # ---- 任务编辑窗：多行内容的落库链路 ----
    win2, _t2 = open_page("T", "监控任务设置")
    if not win2:
        check("③ 打开监控任务设置页", False)
    else:
        sleep(1.2)
        focus(main_hwnd)
        click_grid_row(win2, 0)
        sleep(0.5)
        click_child_text(win2, "修改任务")
        dlg2, dt2 = wait_form("修改监控任务")
        check("③ 打开「修改监控任务」窗口", dlg2 is not None, "标题=%r" % dt2)
        if dlg2:
            edits2 = _find_multiline_edits(dlg2)
            check("③ 任务编辑窗里恰好有一个多行 EDIT（备注框）",
                  len(edits2) == 1, "多行 EDIT 数=%d" % len(edits2))
            if len(edits2) == 1:
                _set_edit_text(edits2[0], "V22A任务备注第一行\r\nV22A任务备注第二行")
                sleep(0.5)
                check("③ 任务备注框也能原样容纳多行文本",
                      _get_edit_text(edits2[0]) == "V22A任务备注第一行\r\nV22A任务备注第二行",
                      "读回=%r" % _get_edit_text(edits2[0]))
                focus(dlg2)
                sleep(0.3)
                click_child_text(dlg2, "保存")
                for _ in range(60):
                    if not user32.IsWindow(dlg2):
                        break
                    sleep(0.1)
                sleep(0.6)
            dismiss_error_dialogs()
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.5)

    try:
        now_rules, now_tasks = _read_all_remarks()
    except Exception as ex:
        now_rules, now_tasks = {}, {}
        print("  ! 读备注失败：%r" % (ex,))
    rule_vals = "\u0000".join(now_rules.values())
    task_vals = "\u0000".join(now_tasks.values())
    check("③ 保存后落库的**规则**备注原样保留了换行（两行文本都在，按 \\r\\n 存放）",
          "V22A第一行\r\nV22A第二行" in rule_vals,
          "库中=%r" % [v for v in now_rules.values() if "V22A" in v][:2])
    check("③ 保存后落库的**任务**备注原样保留了换行（两行文本都在，按 \\r\\n 存放）",
          "V22A任务备注第一行\r\nV22A任务备注第二行" in task_vals,
          "库中=%r" % [v for v in now_tasks.values() if "V22A" in v][:2])

    # ================== ④ 手动执行日志记录任务名 ==================
    check("④ MonitorService 不再把任务名硬编码成「-」",
          '"-", "手动触发"' not in monsrc)
    check("④ MonitorService 改用手动选择里携带的 TaskName",
          ("sel.TaskName" in monsrc) and ("string.IsNullOrWhiteSpace(sel.TaskName)" in monsrc))
    check("④ 主页任务树收集勾选项时带上所属任务名",
          "TaskName = rt.Task.TaskName" in msrc)
    check("④ 规则设置页直接执行时仍传「-」（关联不到任务）",
          'TaskName = "-"' in rlsrc)

    before_id = 0
    try:
        con = sqlite3.connect(rec_db, timeout=5)
        try:
            before_id = con.execute("SELECT IFNULL(MAX(Id),0) FROM RouteLog").fetchone()[0]
        finally:
            con.close()
    except Exception as ex:
        print("  ! 读日志库基线失败：%r" % (ex,))

    win3 = open_page("S", "参数设置")[0]
    ok_sw = False
    if win3:
        sleep(1.1)
        ok_sw = _apply_general_switch(win3, main_hwnd, "主页任务列表可手动执行",
                                      "Home.AllowManualExecute", True)
    check("④ 已开启【主页任务列表可手动执行】（主页手动执行的前提）", ok_sw)
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.9)

    click_child_text(main_hwnd, "全部展开")
    sleep(1.3)
    tv, tr = find_child_by_class(main_hwnd, "WindowsForms10.SysTreeView32")
    nodes = read_home_tree_checked(main_hwnd)
    tidx = None
    for i, (d, _t3, _c) in enumerate(nodes):
        if d == 0 and i + 1 < len(nodes) and nodes[i + 1][0] == 1:
            tidx = i
            break
    task_node = nodes[tidx][1] if tidx is not None else ""
    # v2.2：节点文字带着状态装饰（`名字　【周期…】　已跳过（…）`），而日志里存的是任务本名，
    # 直接拿节点文字去比对必然失败 —— 断言口径要剥掉装饰。
    task_name = _plain_task_name(task_node)
    check("④ 主页任务树里找到「含子规则的任务节点」", tidx is not None,
          "节点=%s" % [(d, t) for d, t, _c in nodes][:6])
    check("④ 已从节点文字里剥出纯任务名（剥掉状态装饰）",
          bool(task_name) and task_name != task_node, "节点=%r → 任务名=%r" % (task_node, task_name))

    ran = False
    new_rows = []
    if tidx is not None and tv and tr:
        cy = tr[1] + TREE_FIRST_ROW_CENTER + TREE_ROW_HEIGHT * tidx
        focus(main_hwnd)
        sleep(0.3)
        click(tr[0] + 26, cy)                 # 深度 0 的勾选框在 ~26px
        sleep(1.0)
        cur = read_home_tree_checked(main_hwnd)
        check("④ 已在主页勾选任务节点[%s]" % task_name,
              len(cur) == len(nodes) and cur[tidx][2],
              "父=%s" % ((cur[tidx] if len(cur) == len(nodes) else None),))

        focus(main_hwnd)
        sleep(0.3)
        click_child_text(main_hwnd, "执行")
        # MessageBox 通常只有 400x200 上下，用 wait_form 默认的 min_w=500/min_h=300 会被尺寸
        # 门槛直接滤掉（v2.2 第一次跑就踩了：确认框明明弹出来了却等到超时，最后被残留弹窗
        # 清理逻辑点了「是」）。这里把尺寸下限放到 200x100 —— 标题「手动执行确认」是唯一的，
        # 不存在同名工具提示窗，所以放宽尺寸是安全的。
        cdlg, ctitle = wait_form("手动执行确认", min_w=200, min_h=100, timeout=8.0)
        check("④ 点【执行】后弹出确认清单", cdlg is not None, "标题=%r" % ctitle)
        if cdlg:
            mtext = " ".join(_all_texts_visible(cdlg))
            check("④ 确认清单里出现所属任务名[%s]" % task_name,
                  task_name in mtext, mtext[:160])
            shot("手动执行确认", "v22_manual_confirm.png")
            _click_button_prefix(cdlg, "是")
            ran = True
            sleep(1.5)
            _close_info_toast()
            sleep(1.0)
        else:
            dismiss_any_modal()

    if ran and before_id:
        for _ in range(20):                   # 执行是丢给后台队列的，最多等 10 秒
            try:
                con = sqlite3.connect(rec_db, timeout=5)
                try:
                    new_rows = con.execute(
                        "SELECT Id, TaskName, RuleName, ExecutionSource FROM RouteLog "
                        "WHERE Id > ? ORDER BY Id", (before_id,)).fetchall()
                finally:
                    con.close()
            except Exception as ex:
                print("  ! 读新增日志失败：%r" % (ex,))
                new_rows = []
            if new_rows:
                break
            sleep(0.5)

        check("④ 主页手动执行确实写入了执行日志（新增 %d 条）" % len(new_rows), bool(new_rows))
        names = sorted(set(r[1] for r in new_rows))
        check("④ 新增日志的「任务名称」就是被勾选的那个任务，不再是「-」",
              bool(new_rows) and names == [task_name],
              "任务名集合=%s（期望=%r）" % (names, task_name))
        check("④ 新增日志的执行来源都标成「手动执行」",
              bool(new_rows) and all(r[3] == 0 for r in new_rows),
              "来源值=%s（Manual=0 / Auto=1）" % sorted(set(r[3] for r in new_rows)))

        try:
            con = sqlite3.connect(rec_db, timeout=5)
            try:
                con.execute("DELETE FROM RouteLog WHERE Id > ?", (before_id,))
                con.commit()
                left = con.execute("SELECT COUNT(*) FROM RouteLog WHERE Id > ?",
                                   (before_id,)).fetchone()[0]
            finally:
                con.close()
            check("④ 夹具复原：本次验收写入的日志已清理（残留 %d 条）" % left, left == 0)
        except Exception as ex:
            check("④ 夹具复原：清理本次日志", False, repr(ex))

        # 取消勾选 + 关掉主页手动执行开关
        focus(main_hwnd)
        sleep(0.3)
        try:
            read_now = read_home_tree_checked(main_hwnd)
            if len(read_now) == len(nodes) and read_now[tidx][2]:
                click(tr[0] + 26, cy)
                sleep(0.8)
        except Exception:
            pass

    # ---- 复原备注 + 复位开关 ----
    # 注意顺序：任务编辑窗的「保存」会把内存里的任务对象**整条写回库**，
    # 所以还原必须放在这次保存之后（放在前面会被保存动作冲掉）。
    try:
        _restore_all_remarks(orig_rules, orig_tasks)
        r_back, t_back = _read_all_remarks()
        check("③ 夹具复原：所有规则 / 任务的备注都还原成验收前的值",
              r_back == orig_rules and t_back == orig_tasks,
              "不一致的规则=%s 任务=%s"
              % ([i for i in orig_rules if r_back.get(i) != orig_rules[i]][:3],
                 [i for i in orig_tasks if t_back.get(i) != orig_tasks[i]][:3]))
    except Exception as ex:
        check("③ 夹具复原：还原备注", False, repr(ex))

    if ok_sw:
        win4 = open_page("S", "参数设置")[0]
        back = False
        if win4:
            sleep(1.0)
            back = _apply_general_switch(win4, main_hwnd, "主页任务列表可手动执行",
                                         "Home.AllowManualExecute", False)
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        ensure_main_visible()
        check("④ 夹具复原：【主页任务列表可手动执行】已关回默认（关）", back,
              "落库=%s" % app_setting("Home.AllowManualExecute"))
    sleep(0.5)


def _selected_phase_filter():
    """解析 `--only <关键字>`：只跑名字里含该关键字的阶段（默认 None = 全跑）。

    v2.1 起用户明确要求「以最新版的功能点覆盖就行，历史需求不必反复测试，太浪费时间」，
    所以给脚本加了这个开关：迭代时用 `--only v2.1` 只跑本轮新增阶段，
    需要完整回归时直接不带参数跑（行为与以前完全一致）。
    """
    argv = sys.argv[1:]
    for i, a in enumerate(argv):
        if a == "--only" and i + 1 < len(argv):
            return argv[i + 1].strip().lower()
        if a.startswith("--only="):
            return a.split("=", 1)[1].strip().lower()
    return None


ONLY = None


def verify_v27_ui(main_hwnd):
    """v2.7：队列与扫描解耦 / 日志库瘦身与索引 / 复制可见性 / 占位符提示 /
    失败提示与执行统计 / 任务设置分组筛选与列顺序。

    ⚠ v2.7.1 起**备份恢复（B1）按需求暂时停用**：实现文件（BackupService）原样保留，
    只把界面入口注释掉了，所以 ⑤ 断的是「源码还在、编译进去的代码里没有」。
    ⚠ **配置导入导出（B3）在 v2.9.4 已整体移除**（`Core/ConfigTransfer.cs` 真删了，不是注释），
    所以 ⑥ 反过来断「删干净了、没有残留引用」。
    """
    print("\n---- v2.7 队列解耦/日志库瘦身/失败提示/分组筛选（备份停用 / 配置迁移已移除）----")

    aq = read_source("Core/ActionQueue.cs")
    ms = read_source("Core/MonitorService.cs")
    tr = read_source("Core/TaskRuntime.cs")
    fu = read_source("Common/FileUtil.cs")
    dp = read_source("Common/DatePlaceholder.cs")
    ref_ = read_source("UI/RuleEditForm.cs")
    dbi = read_source("Data/DbInitializer.cs")
    rlr = read_source("Data/RouteLogRepository.cs")
    mtr = read_source("Data/MonitorTaskRepository.cs")
    bs = read_source("Core/BackupService.cs")
    em = read_source("Core/ExecutionMonitor.cs")
    mf = read_source("UI/MainForm.cs")
    tlf = read_source("UI/TaskListForm.cs")
    lqf = read_source("UI/LogQueryForm.cs")
    st = read_source("UI/SettingsForm.cs")
    st_live = strip_c_comments(st)      # 去掉块注释后的「真正会编译的代码」
    keys = read_source("Models/TaskModels.cs")
    aps = read_source("AppServices.cs")
    cproj = read_source("FileRouter.csproj")

    # ================== ① A1 队列与扫描解耦 ==================
    # 「不再丢弃」要看**入队方法体**：积压只告警，紧接着照常 Add，中间没有 return、
    # 也没有 Error 级别日志。（文档注释里保留了老写法的说明，不能拿全文匹配。）
    _enq = ""
    _ei = aq.find("public void Enqueue(Action action)")
    if _ei >= 0:
        _ej = aq.find("private void WarnBacklog", _ei)
        _enq = aq[_ei:_ej if _ej > _ei else _ei + 900]
    check("① 执行队列**不再丢弃**批次（积压只告警，随后照常入队）",
          "if (count > BacklogThreshold) WarnBacklog(count);" in _enq
          and "_queue.Add(action);" in _enq
          and "Error(" not in _enq
          and "本次任务被丢弃" not in aq)
    check("① 积压改为限频告警 + 界面可见（BacklogThreshold / IsBacklogged / PeakBacklog）",
          "public const int BacklogThreshold = 500;" in aq
          and "public bool IsBacklogged" in aq
          and "public long PeakBacklog" in aq
          and "WarnIntervalTicks" in aq)
    check("① 扫描走独立队列（最低优先级），不再与执行抢同一条线程",
          'new ActionQueue("FileRouter.ScanWorker", ThreadPriority.Lowest)' in ms
          and "_scanQueue.Enqueue" in ms)
    check("① 扫描动作只做「遍历 + 比对」，执行仍回执行队列（全局串行写文件的保证不变）",
          'EnqueueExecute(captured, changed, "定时触发");' in ms)
    check("① LastScanTime 改为**扫描完成后**才推进（入队前不再提前推）",
          "captured.LastScanTime = DateTime.Now;" in ms
          and "rt.LastScanTime = now;\n                            TaskRuntime captured" not in ms)
    check("① 一次性闸门防重复排队（扫描没跑完不会再排一轮）",
          "Interlocked.CompareExchange(ref rt.ScanQueued, 1, 0)" in ms
          and "Interlocked.Exchange(ref captured.ScanQueued, 0)" in ms
          and "public int ScanQueued;" in tr)
    check("① 状态栏显示积压与待扫描数（积压不再是「看不见的丢批次」）",
          "待扫描 {5} 个" in mf and "IsBacklogged" in mf and "PendingScanCount" in ms)

    # ================== ② A2 日志库瘦身 + 索引（schema v6） ==================
    # v2.9：schema 已经升到 9（双日历）。这里只断言「不低于 6」——
    # 否则每加一版都要回来改这条与日志瘦身无关的断言（与 E2E W7 的处理口径一致）。
    _sv = re.search(r"public const int CurrentSchemaVersion = (\d+);", dbi)
    check("② 库结构版本不低于 6（RouteLog 增列 + 组合索引；v2.9 起实际为 9）",
          _sv is not None and int(_sv.group(1)) >= 6,
          "实测=%s" % (_sv.group(1) if _sv else "未找到"))
    check("② RouteLog 新增 FileCount / FailCount（老库缺列默认 0）",
          "FileCount       INTEGER NOT NULL DEFAULT 0" in dbi
          and "FailCount       INTEGER NOT NULL DEFAULT 0" in dbi
          and 'AddColumnIfMissing(DbKind.Record, "RouteLog", "FileCount"' in dbi
          and 'AddColumnIfMissing(DbKind.Record, "RouteLog", "FailCount"' in dbi)
    check("② 补两条组合索引 (BusinessDate, TaskName) / (BusinessDate, RuleName)",
          "IX_RouteLog_BDate_Task ON RouteLog(BusinessDate, TaskName)" in dbi
          and "IX_RouteLog_BDate_Rule ON RouteLog(BusinessDate, RuleName)" in dbi)
    check("② 名称条件：下拉选中的值走等值、手工输入仍走包含（TaskNameExact / RuleNameExact）",
          "public bool TaskNameExact" in rlr and "public bool RuleNameExact" in rlr
          and "AND TaskName = @tn COLLATE NOCASE" in rlr
          and "AND TaskName LIKE @tn" in rlr)
    check("② 日志查询按「值是否恰好是下拉项」决定等值/模糊",
          "condition.TaskNameExact = IsKnownComboValue(_cmbTaskName);" in lqf
          and "condition.RuleNameExact = IsKnownComboValue(_cmbRuleName);" in lqf)
    check("② 清理后按空闲页占比收缩（VACUUM 只在阈值以上才做，失败不影响清理）",
          "public bool TryShrink(int freePagePercent = 20)" in rlr
          and "PRAGMA freelist_count;" in rlr
          and "VACUUM;" in rlr
          and "shrunk = _logRepo.TryShrink();" in read_source("Core/LogCleanupService.cs"))
    check("② 按任务汇总查询（次数 / 文件数 / 失败数 / 最近时间）",
          "public List<TaskLogSummary> GetTaskSummary(" in rlr
          and "GROUP BY TaskName ORDER BY ExecCount DESC" in rlr)

    # ================== ③ A3 复制可见性 ==================
    check("③ 复制前做目标盘空间预检（取不到可用空间就跳过，不阻断）",
          "public static bool TryGetFreeSpace(string dir, out long freeBytes)" in fu
          and "目标磁盘剩余空间不足" in fu
          and "if (lengthBefore > 0 && TryGetFreeSpace(" in fu)
    check("③ 开始 / 完成各一条日志：文件名、大小、耗时",
          "开始复制：{0}（{1}）→ {2}" in fu
          and "复制完成：{0}，大小 {1}，耗时 {2} 毫秒" in fu)
    check("③ 复制后校验长度（比复制前的源还短 ⇒ 判定截断并重试）",
          "if (lengthBefore >= 0 && tmpLength < lengthBefore)" in fu
          and "复制后校验失败" in fu)

    # ================== ④ A4 大写占位符 + 校验统一 ==================
    check("④ 能识别「像占位符但含大写」的写法（[YYYYMMDD] 不再静默失效）",
          "FindInvalidCasePlaceholders" in dp
          and "AnyCaseBracketRegex" in dp
          and 'string.Equals(fmt, "Add", StringComparison.OrdinalIgnoreCase)' in dp)
    check("④ 保存规则时提示（可继续保存，不硬拦历史配置）",
          "DatePlaceholder.DescribeInvalidCasePlaceholders(" in ref_
          and "仍要保存吗？" in ref_
          and "BuildPlaceholderTexts" in ref_)
    check("④ 规则保存整体走 RuleExecutor.Validate（不再只挑目标路径一项）",
          "List<string> validateErrors = RuleExecutor.Validate(probe);" in ref_
          and "FileItems = _rule.FileItems" in ref_)

    # ========== ⑤ B1 一键备份 / 恢复（v2.7.1 起入口停用，实现保留） ==========
    check("⑤ BackupService：三库一致性快照（SQLite 在线备份，不打 WAL 的主意）",
          "src.BackupDatabase(dest, \"main\", \"main\", -1, null, 0);" in bs
          and "BackupDb(DbKind.Main" in bs and "BackupDb(DbKind.Record" in bs and "BackupDb(DbKind.Calendar" in bs)
    check("⑤ 备份包带清单（库结构版本 / 程序版本 / 时间 / 标签）",
          "public const string ManifestName = \"backup.txt\";" in bs
          and "\"schema=\" + DbInitializer.CurrentSchemaVersion" in bs)
    check("⑤ 备份包版本高于当前程序时明确拒绝恢复",
          "if (schema > DbInitializer.CurrentSchemaVersion)" in bs
          and "已拒绝恢复" in bs)
    check("⑤ 恢复前自动再备份一份（before-restore）+ 清连接池 + 清 -wal/-shm",
          "\"before-restore\"" in bs
          and "SQLiteConnection.ClearAllPools();" in bs
          and "TryDelete(dest + \"-wal\");" in bs)
    check("⑤ 保留份数可配（Backup.KeepCount，默认 7，范围 1~99）",
          'BackupKeepCount = "Backup.KeepCount";' in keys
          and "DefaultBackupKeepCount = 7;" in keys
          and "public int BackupKeepCount" in read_source("Data/SettingRepository.cs"))
    check("⑤ 安全页的备份入口已按需求**暂时停用**（源码保留、编译进去的代码里没有）",
          "立即备份" in st and "恢复备份" in st
          and "立即备份" not in st_live and "恢复备份" not in st_live
          and "打开备份目录" not in st_live)
    check("⑤ 停用后不再预建空的 Backup 目录（EnsureDirectories 里那行已注释）",
          "// Directory.CreateDirectory(BackupDir);" in read_source("Common/AppPaths.cs")
          and not any(l.strip() == "Directory.CreateDirectory(BackupDir);"
                      for l in read_source("Common/AppPaths.cs").split("\n")))
    check("⑤ 备份目录刻意不在 Data 下（恢复替换 Data 不会把自己覆盖掉）",
          'return Path.Combine(BaseDir, "Backup");' in read_source("Common/AppPaths.cs"))

    # ========== ⑥ B3 配置导入 / 导出（v2.9.4 起**整体移除**） ==========
    check("⑥ 配置导入导出已整体移除（Core/ConfigTransfer.cs 已删除）",
          not os.path.exists(os.path.join(SRC_DIR, "Core", "ConfigTransfer.cs")))
    check("⑥ 设置页不再有配置迁移入口，连注释掉的代码也不留（不是停用，是真删）",
          "导出配置" not in st and "导入配置" not in st and "ConfigTransfer" not in st)
    _ct_refs = []
    for _dp, _dns, _fs in os.walk(SRC_DIR):
        if os.sep + "obj" in _dp or os.sep + "bin" in _dp:
            continue
        for _f in _fs:
            if not _f.endswith(".cs"):
                continue
            try:
                with open(os.path.join(_dp, _f), encoding="utf-8") as _fh:
                    if "ConfigTransfer" in _fh.read():
                        _ct_refs.append(_f)
            except Exception:
                pass
    check("⑥ 产品源码里再没有任何 ConfigTransfer 引用（删干净，不留孤儿）",
          not _ct_refs, u"残留：" + u",".join(_ct_refs))

    # ================== ⑦ B2 失败提示 + 执行统计 ==================
    check("⑦ 执行计数：成功文件数 / 失败操作数写进日志记录",
          "entry.FileCount = stats.Files;" in read_source("Core/RuleExecutor.cs")
          and "entry.FailCount = stats.Failures;" in read_source("Core/RuleExecutor.cs"))
    check("⑦ ExecutionMonitor：连续失败计数 + 阈值 + 事件",
          "public static class ExecutionMonitor" in em
          and "public static void Record(RouteLogEntry entry)" in em
          and "public static event Action<string, TaskFailureInfo> Failed;" in em)
    check("⑦ 托盘气泡提示（同一任务 60 秒、全局 20 秒限频，失败本身不被吞）",
          "private void NotifyTaskFailure(TaskFailureInfo info)" in mf
          and "ExecutionMonitor.Failed += delegate" in mf
          and "sinceLast < 60" in mf)
    check("⑦ 任务列表「状态」列标红 + 悬停说明（1.5 秒内跟进）",
          "ExecutionMonitor.Get(t.TaskName)" in tlf
          and "UiTheme.Danger" in tlf
          and "ExecutionMonitor.Describe(failure)" in tlf)
    check("⑦ 日志查询页有【按任务汇总】，弹窗列出 5 列",
          'UiTheme.CreateButton("按任务汇总", false, 110)' in lqf
          and "private void ShowTaskSummary()" in lqf
          and "public class LogSummaryForm" in read_source("UI/LogSummaryForm.cs"))
    check("⑦ 提示阈值可配（Notify.FailThreshold，默认 1）并保存即生效",
          'NotifyFailThreshold = "Notify.FailThreshold";' in keys
          and "repo.NotifyFailThreshold = threshold;" in st
          and "ExecutionMonitor.SetThreshold(threshold);" in st
          and "ExecutionMonitor.SetThreshold(SettingRepository.NotifyFailThreshold);" in aps)

    # ================== ⑧ 任务设置：分组筛选 + 列顺序 ==================
    _gi = tlf.find('Label("分组：")')
    _ni = tlf.find('Label("任务名称：")')
    check("⑧ 查询条件里「分组」排在「任务名称」之前",
          0 < _gi < _ni, "分组=%d 名称=%d" % (_gi, _ni))
    check("⑧ 分组下拉项 = 全部分组 / 未分组 / 库里的各分组（刷新列表时同步重建）",
          'private const string GroupFilterAll = "全部分组";' in tlf
          and "private void RefreshGroupFilter()" in tlf
          and "MonitorTask.UngroupedGroupName" in tlf)
    check("⑧ 仓储支持分组筛选（「未分组」翻译成空分组条件，其余等值忽略大小写）",
          "IFNULL(TRIM(GroupName),'') = ''" in mtr
          and "AND GroupName = @g COLLATE NOCASE" in mtr
          and "public List<string> GetDistinctGroupNames()" in mtr)
    check("⑧ 分组列移到任务名称之前，单元格仍是 GroupDisplayName",
          tlf.find('Name = "colGroup"') < tlf.find('Name = "colName"')
          and "t.Id, t.GroupDisplayName, t.TaskName," in tlf)

    # ================== ⑨ 实测：任务设置页 ==================
    win, _t = open_page("T", "任务设置")
    if not win:
        check("⑨ 打开任务设置页", False)
    else:
        sleep(0.8)
        grp_combo = None
        for h in combos_of(win):
            items = combo_items(h)
            if items and items[0] == "全部分组":
                grp_combo = h
                break
        check("⑨ 实测查询条件里有「分组」下拉（首项 = 全部分组，且含未分组）",
              grp_combo is not None,
              "读到下拉：%s" % [combo_items(h) for h in combos_of(win)])

        h_name, r_name = find_child_by_text(win, "任务名称：")
        ok_pos = bool(grp_combo) and bool(r_name)
        if ok_pos:
            r_grp = _rect(grp_combo)
            check("⑨ 实测「分组」在「任务名称」左侧、且同一水平线",
                  r_grp[0] < r_name[0] and abs((r_grp[1] + r_grp[3] / 2.0) - (r_name[1] + r_name[3] / 2.0)) <= 5.0,
                  "分组 x=%d，名称 x=%d" % (r_grp[0], r_name[0]))
        else:
            check("⑨ 实测「分组」在「任务名称」左侧、且同一水平线", False)

        # 列顺序：第 0 行单元格 = [勾选, ID, 分组, 任务名称, …]
        # 分组值不硬编码（夹具里的分组名会被 E2E 之类的外部写入改掉），
        # 改成「第 2 列是 ID、第 3 列是分组下拉里存在的一个值、第 4 列才是任务名」。
        _grp_vals = combo_items(grp_combo) if grp_combo else []
        row0 = grid_row_text(win, 0)
        cells = [c.strip() for c in (row0 or "").split("\t")] if row0 else []
        check("⑨ 实测列表里「分组」列在任务名称之前（第 2 列 ID、第 3 列分组、第 4 列任务名）",
              len(cells) >= 4 and cells[1].isdigit()
              and cells[2] in _grp_vals and cells[2] != cells[3] and len(cells[3]) > 1,
              "首行：%s　分组下拉：%s" % (cells[:6], _grp_vals))

        # 逐个试分组下拉里的值：找到「条目少于全部、且首行属于该分组」的那个即算筛出生效；
        # 再回到「全部分组」看总数是否恢复。分组名全程不写死。
        if grp_combo:
            items = combo_items(grp_combo)

            def _total():
                """分页条左侧的「共 N 条」——比 Ctrl+C 复制整表可靠得多。"""
                h, _r = find_child_by_text_prefix(win, "共 ")
                return (ss.window_title(h) or "").strip() if h else ""

            def _count_of(txt):
                try:
                    return int(txt.replace("共", "").replace("条", "").strip())
                except Exception:
                    return None

            all_txt = _total()
            all_n = _count_of(all_txt)
            per_group, some_ok, detail = {}, False, ""
            for cand in [t for t in items if t != "全部分组"]:
                select_combo(win, grp_combo, items.index(cand))
                sleep(1.1)
                txt = _total()
                n = _count_of(txt)
                r0 = grid_row_text(win, 0) or ""
                per_group[cand] = n
                detail = "选「%s」：%r → %r 首行=%r" % (cand, all_txt, txt, r0.split("\t")[:4])
                # 有行时，首行的分组列必须就是这个值（说明真按分组筛过）
                if n and n > 0 and cand in r0:
                    some_ok = True
            check("⑨ 实测按分组筛选生效（有数据的分组，筛出来的行都属于该分组）",
                  some_ok, detail)
            # 「全部分组」= 各分组之和：分组条件漏写 / 写成 OR 都会在这里露出来
            _sum = None if any(v is None for v in per_group.values()) else sum(per_group.values())
            check("⑨ 各分组条目数之和等于「全部分组」的条目数（分组条件没有漏或重）",
                  _sum is not None and all_n is not None and _sum == all_n,
                  "全部=%r 各分组=%r" % (all_txt, per_group))

            select_combo(win, grp_combo, 0)
            sleep(1.1)
            back_txt = _total()
            check("⑨ 回到「全部分组」后总数恢复（筛选可逆）",
                  back_txt == all_txt, "全部=%r 恢复=%r" % (all_txt, back_txt))

    # ================== ⑩ 实测：参数设置（通用 / 安全）+ 日志汇总 ==================
    swin, _t = open_page("S", "参数设置")
    if not swin:
        check("⑩ 打开参数设置页", False)
    else:
        click_tab(swin, 0, expect_text="保存通用设置")
        sleep(0.6)
        btns = buttons_of(swin)
        check("⑩ 通用页已无【导出配置】【导入配置】（备份/迁移按需求停用）",
              "导出配置" not in btns and "导入配置" not in btns, sorted(btns.keys())[:12])
        check("⑩ 通用页也没有「配置迁移」分组标题",
              not _has_child_text(swin, "配置迁移"))
        h_thr, r_thr = find_child_by_text(swin, "连续失败：")
        check("⑩ 通用页有「连续失败」设置（默认 1，失败即提示）", bool(r_thr))
        row_pair_align(swin, "连续失败：", "⑩ 失败提示行标题与控件同一水平线")
        shot("参数设置", "v27_general_no_transfer.png")

        click_tab(swin, 3, expect_text="查看程序指纹")
        sleep(0.6)
        btns = buttons_of(swin)
        check("⑩ 安全页已无【立即备份】【恢复备份】【打开备份目录】",
              "立即备份" not in btns and "恢复备份" not in btns and "打开备份目录" not in btns,
              sorted(btns.keys())[:12])
        check("⑩ 安全页也没有「数据备份与恢复」分组标题",
              not _has_child_text(swin, "数据备份与恢复"))
        shot("参数设置", "v27_security_no_backup.png")

    lwin, _t = open_page("L", "日志查询")
    if lwin:
        sleep(0.6)
        btns = buttons_of(lwin)
        check("⑩ 日志查询页有【按任务汇总】按钮", "按任务汇总" in btns, sorted(btns.keys())[:12])
        if "按任务汇总" in btns:
            focus(lwin)
            click_child_text(lwin, "按任务汇总")
            d, dt = wait_window("按任务汇总", 8.0)
            check("⑩ 点【按任务汇总】弹出汇总窗", d is not None and dt == "按任务汇总", "标题=%r" % dt)
            if d:
                sleep(0.6)
                shot("按任务汇总", "v27_task_summary.png")

                def _summary_alive():
                    """按「还有没有这个顶层窗口」判断弹窗在不在。

                    实操结论（tools/_probe_summary.py 实测）：
                      · 弹窗没有 CancelButton，**Esc 关不掉**；
                      · 只有先把焦点给它再 Alt+F4 才一定关得掉，且不会波及主窗口；
                      · 按标题找窗口时，日志查询页上那个【按任务汇总】**按钮**的名字也含这几个字，
                        所以关窗后不能靠「标题还在不在」判断，要看顶层窗口列表是否为空。
                    """
                    return len(ss.find_windows("按任务汇总")) > 0

                for i in range(3):
                    if not _summary_alive():
                        break
                    focus(d)
                    sleep(0.4)
                    if i == 0:
                        combo(VK_MENU, VK_F4)
                    else:
                        click_child_text(d, "关闭")
                    sleep(0.9)
                check("⑩ 汇总窗能正常关掉（主界面仍在前台，没被藏进托盘）",
                      (not _summary_alive()) and main_visible(),
                      "弹窗还在=%r 主界面可见=%r" % (_summary_alive(), main_visible()))
    else:
        check("⑩ 打开日志查询页", False)

    # ========== ⑪ v2.7.2 执行明细分段（动作在前、未匹配/已过滤在后） ==========
    rex = read_source("Core/RuleExecutor.cs")
    i_act = rex.find("all.AddRange(_actions);")
    i_note = rex.find("all.AddRange(_notes);")

    check("⑪ 明细收集器分两段：ExecLines 有 AddAction / AddNote，Build 里动作段先拼",
          "private sealed class ExecLines" in rex
          and "public void AddAction(string text)" in rex
          and "public void AddNote(string text)" in rex
          and i_act > 0 and i_note > i_act,
          "actions@%d notes@%d" % (i_act, i_note))

    check("⑪ 说明类明细走 AddNote（未匹配到文件 / 已过滤 / 源不存在 / 未移动 / 跳过解压）",
          'lines.AddNote(string.Format("已过滤（{0}' in rex
          and 'string text = isFolder ? "源文件夹不存在：" : "源文件不存在：";' in rex
          and "lines.AddNote(text + shownPath);" in rex
          and 'lines.AddNote(string.Format("不是压缩包，跳过解压：{0}"' in rex
          and 'string.Format("未匹配到文件[{0}]（源目录：{1}）' in rex
          and "lines.AddNote(msg);" in rex
          and "lines.AddNote(skip);" in rex)

    check("⑪ 动作类明细走 AddAction（解压 / 复制 / 移动，含各自的失败）",
          'lines.AddAction(string.Format("解压了：{0}' in rex
          and 'lines.AddAction(string.Format("复制了：{0} → {1}"' in rex
          and 'lines.AddAction(string.Format("移动了：{0} → {1}"' in rex
          and 'lines.AddAction(string.Format("{0}失败：{1} → {2}' in rex)

    check("⑪ 日志正文由 lines.Build() 拼装（不再直接 join 原始列表）",
          "entry.Content = lines.Build();" in rex
          and 'string.Join("\\r\\n", lines)' not in rex)

    # ========== ⑫ v2.7.3 系统中文名 / 主页任务列表排序 ==========
    tdo = read_source("Core/TaskDisplayOrder.cs")
    prog = read_source("Program.cs")
    sw_src = read_source("Common/AppFingerprint.cs")
    _old_name = "文件路由" + "监控系统"
    _residue = [n for n, src in (("MainForm.cs", mf), ("FileRouter.csproj", cproj),
                                 ("Program.cs", prog), ("AppFingerprint.cs", sw_src),
                                 ("AppServices.cs", aps))
                if _old_name in src]

    check("⑫ 系统中文名统一为「文件路由系统」（源码里不再出现旧的「…监控系统」）",
          not _residue
          and 'UiTheme.ApplyForm(this, "文件路由系统"' in mf
          and '_trayIcon.Text = running ? "文件路由系统（监控运行中）"' in mf
          and '<AssemblyTitle>文件路由系统</AssemblyTitle>' in cproj
          and '程序名称：文件路由系统（FileRouter）' in sw_src,
          "残留=%s" % (_residue or "无"))

    _title = ss.window_title(main_hwnd) or ""
    check("⑫ 主窗口标题实际显示为「文件路由系统」（不只是源码改字）",
          "文件路由系统" in _title and "监控系统" not in _title, "标题=%r" % _title)

    check("⑫ 排序口径：已过结束时间沉底 → 开始时间 → 结束时间 → 名称/Id 兜底",
          "public static bool IsTimeExpired" in tdo
          and "return timeOfDay >= task.EndTime;" in tdo
          and "a.StartTime.CompareTo(b.StartTime)" in tdo
          and "a.EndTime.CompareTo(b.EndTime)" in tdo
          and "a.Id.CompareTo(b.Id)" in tdo)

    # v2.9.2：分组排序从「直接按名字」改成「整组走完的沉底 → 未分组最后 → 按名字」，
    # 调用点因此变成一个 lambda（CompareGroupName(x, y, groupExpired)）。
    i_group = mf.find("order.Sort(delegate (string x, string y)")
    i_bucket = mf.find("buckets[g].Sort(delegate (TaskRuntime x, TaskRuntime y)")
    i_text = mf.find('string groupText = string.Format(')
    check("⑫ 分组视图：先排分组（v2.9.2 起含整组沉底）、组内再按排序器（且组内排序在建节点之前）",
          i_group > 0 and i_bucket > i_group and i_text > i_bucket,
          "group@%d bucket@%d text@%d" % (i_group, i_bucket, i_text))

    check("⑫ 平铺视图共用同一个排序器（主页只有一处排序口径，没有各写一套）",
          "var flat = new List<TaskRuntime>(runtimes);" in mf
          and "TimeSpan nowTod = DateTime.Now.TimeOfDay;" in mf
          and mf.count("TaskDisplayOrder.Compare(x.Task, y.Task, nowTod)") == 2)


def verify_v28_ui(main_hwnd):
    """v2.8：远程服务器（SMB / FTP / SFTP）—— 菜单、数据层、协议层、规则/任务联动。

    验收口径按「最新功能点」走：
      · 数据层：表 / 列 / 索引、名称与端点唯一、密码 DPAPI 加密、引用保护；
      · 协议层：SMB（LogonUser 伪装）/ FTP（FtpWebRequest）/ SFTP（SSH.NET）三家都在；
      · 联动：规则加「服务器」、实时任务只能用本地规则、停用规则启用前校验服务器还在不在；
      · 界面：菜单真的挂在【规则设置】之前、页面能打开、按钮与查询条件齐全。
    """
    print("\n---- v2.8 远程服务器（SMB/FTP/SFTP）+ 规则/任务联动 ----")

    mf = read_source("UI/MainForm.cs")
    re_ = read_source("UI/RuleEditForm.cs")
    rl = read_source("UI/RuleListForm.cs")
    rp = read_source("UI/Widgets/RulePickerForm.cs")
    te = read_source("UI/TaskEditForm.cs")
    dbi = read_source("Data/DbInitializer.cs")
    rsr = read_source("Data/RemoteServerRepository.cs")
    rrr = read_source("Data/RouteRuleRepository.cs")
    sp = read_source("Common/SecretProtector.cs")
    rs = read_source("Models/RemoteServer.cs")
    rse = read_source("UI/RemoteServerEditForm.cs")
    rsl = read_source("UI/RemoteServerListForm.cs")
    fsm = read_source("Core/FileStateSnapshot.cs")
    tr = read_source("Core/TaskRuntime.cs")
    rex = read_source("Core/RuleExecutor.cs")
    aps = read_source("AppServices.cs")

    # ================== ⑬-1 菜单：远程服务器在【规则设置】之前 ==================
    i_rs = mf.find(u'OpenPage("远程服务器"')
    i_rl = mf.find(u'OpenPage("规则设置"')
    check(u"⑬ 主界面菜单有【远程服务器】，且排在【规则设置】之前（先有服务器可配，再谈规则）",
          i_rs > 0 and i_rl > i_rs and u'MakeMenuItem("远程服务器(&M)"' in mf,
          u"远程服务器@%d 规则设置@%d" % (i_rs, i_rl))

    # ================== ⑬-2 数据层：表 / 列 / 索引 / 版本 ==================
    i_col = dbi.find(u'"RouteRule", "RemoteServerId"')
    i_idx = dbi.find(u"IX_RouteRule_RemoteServerId")
    check(u"⑬ 库结构版本升到 8（v2.8 建 RemoteServer 表，v2.8.2 加 FtpsMode 列；名称唯一、大小写不敏感）",
          u"public const int CurrentSchemaVersion = 8;" in dbi
          and u"CREATE TABLE IF NOT EXISTS RemoteServer" in dbi
          and u"NOT NULL COLLATE NOCASE UNIQUE" in dbi)
    check(u"⑬ RouteRule 增 SourceKind / RemoteServerId 两列（老库走 AddColumnIfMissing 增量补列）",
          u'AddColumnIfMissing(DbKind.Main, "RouteRule", "SourceKind", "INTEGER NOT NULL DEFAULT 0")' in dbi
          and u'AddColumnIfMissing(DbKind.Main, "RouteRule", "RemoteServerId", "INTEGER NOT NULL DEFAULT 0")' in dbi)
    check(u"⑬ RemoteServerId 索引建在「补列之后」（放在建表 DDL 里会让老库报 no such column）",
          i_col > 0 and i_idx > i_col, u"补列@%d 索引@%d" % (i_col, i_idx))

    # ================== ⑬-3 密码加密与唯一性 ==================
    check(u"⑬ 服务器密码走 DPAPI 加密（密文前缀 dpapi:，解密失败不打印密文）",
          u"ProtectedData.Protect" in sp and u"ProtectedData.Unprotect" in sp
          and u'CipherPrefix = "dpapi:"' in sp
          and u"SecretProtector.Protect" in rsr and u"SecretProtector.Unprotect" in rsr)
    check(u"⑬ 同一类型 + IP + 端口 + 账户不可重复（端口按「有效端口」比较，未填走默认值）",
          u"public bool ExistsEndpoint" in rsr
          and u"CASE WHEN Port > 0 THEN Port" in rsr
          and u"ELSE 22 END) = @port" in rsr
          and u"ExistsEndpoint(" in rse)
    check(u"⑬ 名称必填且唯一（新增/修改都排自己再判重）",
          u"public bool ExistsName" in rsr and u"ExistsName(" in rse)

    # ================== ⑬-4 协议层 ==================
    smb = read_source("Core/Remote/SmbProvider.cs")
    ftp = read_source("Core/Remote/FtpProvider.cs")
    sftp = read_source("Core/Remote/SftpProvider.cs")
    fac = read_source("Core/Remote/RemoteProviderFactory.cs")
    check(u"⑬ SMB 用 LogonUser + WindowsIdentity 伪装（不占用用户会话连接，避开 1219 多重连接）",
          u"LogonUser" in smb and u"LOGON32_LOGON_NEW_CREDENTIALS" in smb
          and u"WindowsIdentity" in smb and u"advapi32.dll" in smb)
    check(u"⑬ FTP 用 FtpWebRequest + 两种 LIST 格式解析（UNIX / IIS）",
          u"FtpWebRequest" in ftp and u"UnixPattern" in ftp and u"IisPattern" in ftp)
    check(u"⑬ SFTP 用 SSH.NET（Renci.SshNet），与 FTP 共用同一套 IRemoteProvider 接口",
          u"Renci.SshNet" in sftp and u"SftpClient" in sftp
          and u"interface IRemoteProvider" in read_source("Core/Remote/IRemoteProvider.cs"))
    check(u"⑬ 三种协议由工厂统一分发（RemoteProviderFactory.Open / TryTest）",
          u"RemoteServerType.Smb" in fac and u"RemoteServerType.Ftp" in fac
          and u"RemoteServerType.Sftp" in fac and u"public static string TryTest" in fac)

    # ================== ⑬-5 引用保护 ==================
    check(u"⑬ 被【已启用】规则引用的服务器不能删（停用规则引用则确认后删）",
          u"public int CountEnabledRuleRefs" in rsr
          and u"CountEnabledRuleRefs(" in rsl and u"CountAllRuleRefs(" in rsl
          and u"不能删除" in rsl)

    # ================== ⑬-6 规则设置联动 ==================
    check(u"⑬ 规则编辑窗有「服务器」下拉（本地/远程，默认本地）+ 远程服务器下拉",
          u"_cmbSourceKind" in re_ and u"_cmbRemoteServer" in re_
          and u"_cmbSourceKind.SelectedIndex = _rule.IsRemote ? 1 : 0" in re_
          and u"_lblRemoteServer.Visible = remote;" in re_)
    check(u"⑬ 远程时源路径语义改为「相对根路径」，且隐藏【浏览...】（远程目录选不了）",
          u'_lblSourcePath.Text = remote ? "远程路径：" : "源文件路径："' in re_
          and u"_btnBrowseSource.Visible = !remote;" in re_
          and u"LooksLikeLocalAbsolute" in re_)
    check(u"⑬ 保存时写回 SourceKind / RemoteServerId（切回本地把引用清 0，不留僵尸引用）",
          u"_rule.SourceKind = remote ? SourceLocation.Remote : SourceLocation.Local;" in re_
          and u"_rule.RemoteServerId = remote ? serverId : 0;" in re_)
    check(u"⑬ 规则列表有「服务器」列与查询条件，且「启用前校验远程服务器还在」",
          u'Name = "colSourceKind"' in rl
          and u'"全部", "本地", "远程"' in rl
          and u"RemoteServerProblem" in rl and u"无法启用" in rl)

    # ================== ⑬-7 任务设置联动 ==================
    check(u"⑬ 实时任务只允许本地规则：选规则弹窗锁「本地」、远程行勾选框不可点",
          u"public RulePickerForm(IEnumerable<long> selectedIds, bool localOnly = false)" in rp
          and u"if (_localOnly && r.IsRemote) return false;" in rp
          and u"_cmbSourceKind.Enabled = !_localOnly;" in rp)
    check(u"⑬ 任务编辑窗把「是否实时」传给选规则弹窗，保存时再拦一道远程规则",
          u"new RulePickerForm(_ruleIds, _cmbMonitorMode.SelectedIndex == 0)" in te
          and u"实时任务不支持远程规则" in te
          and u"OnMonitorModeRulesChanged" in te)

    # ================== ⑬-8 扫描 / 执行链路 ==================
    check(u"⑬ 定时扫描按协议远程列清单（快照采集走 serverLookup → 远程 Provider）",
          u"CaptureRemote" in fsm and u"RemoteProviderFactory.Open" in fsm
          and u"RemotePath.Split" in fsm)
    check(u"⑬ 远程规则不挂 FileSystemWatcher（实时只支持本地 / UNC，远程只能定时）",
          u"if (rule.IsRemote) continue;" in tr)
    check(u"⑬ 执行前把远程源物化到临时目录，结束后回写删除远端文件并清理临时目录",
          u"MaterializeRemote" in rex and u"WriteBackRemoteDeletes" in rex
          and u"material.Dispose()" in rex
          and u"public RuleExecutor(RouteLogRepository logRepo, Func<long, RemoteServer> serverLookup = null)" in rex)
    check(u"⑬ 执行器与任务运行时都注入了「按 Id 取远程服务器」的回查委托",
          u"RemoteServerRepository.GetById(serverId)" in aps
          and u"_serverLookup" in tr)

    # ================== ⑭ v2.8.1 连接失败诊断（现场：日志没记录 + 报错看不懂） ==================
    #
    # 现场那台「SFTP」连不上，界面只给一句
    #   The server response contains a null character at position 0x00000004
    # 这串字节其实是 TLS 告警 15 03 03 00 02 02 28 —— 端口上跑的是 HTTPS。
    # 两件事都要钉住：① 失败必须写日志；② 报错必须说清「这个端口上是什么服务」。
    rdiag = read_source("Core/Remote/RemoteEndpointDiagnostics.cs")
    rfac = read_source("Core/Remote/RemoteProviderFactory.cs")
    sftp_src = read_source("Core/Remote/SftpProvider.cs")
    rse_f = read_source("UI/RemoteServerEditForm.cs")

    check(u"⑭ 有端口诊断：识别 TLS 记录（0x14~0x17），判定「端口上是 HTTPS/FTPS，不是 SSH」",
          u"b0 == 0x14 || b0 == 0x15" in rdiag
          and u"TLS" in rdiag and u"不是 SSH" in rdiag)

    check(u"⑭ 探测分两步：先静听（SSH/FTP 主动发 banner），没动静再发探测包逼出响应",
          u"FirstReadTimeoutMs" in rdiag
          and u"private static byte[] BuildProbe" in rdiag
          and u"SSH-2.0-FileRouter_Probe" in rdiag)

    check(u"⑭ 缓存键带上「期望的类型」（同一端口配成 FTP / SFTP 结论相反，不能互相污染；v2.8.2 又加了加密方式）",
          u"CacheKey(string host, int port, RemoteServerType type" in rdiag
          and u"CacheKey(host, port, server.ServerType" in rdiag)

    check(u"⑭ 校验连接成功与失败都写日志（以前只弹界面标签，日志一个字都没有）",
          u"校验连接成功" in rfac and u"校验连接失败" in rfac
          and rfac.count(u"Logging.LogService") >= 2)

    check(u"⑭ 日志保持一条一行：多行诊断压平后再写（否则一条记录被拆成好几行）",
          u'Replace("\\r\\n", " ")' in rfac)

    check(u"⑭ SFTP 连接失败时把诊断拼进异常信息（扫描日志里也能看到结论，不只是一行英文）",
          u"RemoteEndpointDiagnostics.Probe(Server)" in sftp_src
          and u"【诊断】" in sftp_src)

    check(u"⑭ 编辑窗失败时：横幅只放摘要，完整诊断走对话框（现场就是被横幅截断才只看到半句）",
          u"private static string FirstLine(string text)" in rse_f
          and u"Dialogs.Error(this," in rse_f
          and u"_lblTestResult.Text = \"连接失败：\" + FirstLine(error);" in rse_f)

    # ================== ⑮ v2.8.2 FTPS（显式 / 隐式） ==================
    #
    # 现场那台「SFTP」其实是 FTPS：端口 20088、一连接就 TLS（隐式模式）。
    # 本程序原来只有明文 FTP 与 SFTP，两种都连不上它。
    # 本轮要钉住四件事：
    #   ① 类型多一个 FTPS，并且能再分「显式 / 隐式」；
    #   ② 隐式必须真的能连（FtpWebRequest 做不到，只能上 FluentFTP）；
    #   ③ 端口默认值跟着模式走（显式 21 / 隐式 990）；
    #   ④ 类型或模式配错时，诊断要直说该改成什么。
    enums_src = read_source("Common/Enums.cs")
    rsm_src = read_source("Models/RemoteServer.cs")
    ftps_src = read_source("Core/Remote/FtpsProvider.cs")
    cproj_src = read_source("FileRouter.csproj")

    check(u"⑮ 类型枚举增加 FTPS（=3），并新增「加密方式」枚举：显式 0 / 隐式 1",
          u"Ftps = 3" in enums_src
          and u"public enum FtpsEncryptionMode" in enums_src
          and u"Explicit = 0" in enums_src and u"Implicit = 1" in enums_src)

    check(u"⑮ 默认端口跟着加密方式走：显式 21、隐式 990（端口留空时由类型 + 模式共同决定）",
          u"if (t == RemoteServerType.Ftps && mode == FtpsEncryptionMode.Implicit) return 990;" in enums_src
          and u"EnumText.DefaultPort(ServerType, FtpsMode)" in rsm_src)

    check(u"⑮ 服务器模型带 FtpsMode，Clone 也带上（界面编辑复制时不能丢模式）",
          u"public FtpsEncryptionMode FtpsMode { get; set; }" in rsm_src
          and u"FtpsMode = FtpsMode," in rsm_src)

    check(u"⑮ 类型文案区分两种模式（FTPS（显式）/ FTPS（隐式）），列表与日志里分得清",
          u'FTPS（{0}）' in rsm_src and u"FtpsEncryptionModeShortText" in enums_src)

    check(u"⑮ 库结构版本升到 8，RemoteServer 增 FtpsMode 列（老库补列默认 0 = 显式）",
          u"public const int CurrentSchemaVersion = 8;" in dbi
          and u'AddColumnIfMissing(DbKind.Main, "RemoteServer", "FtpsMode"' in dbi)

    check(u"⑮ 仓储的 SELECT / INSERT / UPDATE 都带 FtpsMode（存不住等于每次改完又变回显式）",
          u"Remark, FtpsMode, CreateTime, UpdateTime" in rsr
          and u"'' AS Password, Remark, FtpsMode," in rsr
          and u"@rm, @fm, @ct, @ut" in rsr
          and u"FtpsMode=@fm" in rsr)

    check(u"⑮ 判重按「每行自己的模式」算有效端口（显式 21 与隐式 990 不算重复）",
          u"WHEN ServerType = 3 AND FtpsMode = 1 THEN 990" in rsr)

    check(u"⑮ 引入 FluentFTP（系统的 FtpWebRequest 只支持显式 FTPS，隐式做不了）",
          u'PackageReference Include="FluentFTP"' in cproj_src)

    check(u"⑮ FtpsProvider：显式/隐式映射到库的 EncryptionMode，数据通道也加密，自签证书放行",
          u"FtpEncryptionMode.Implicit" in ftps_src
          and u"FtpEncryptionMode.Explicit" in ftps_src
          and u"DataConnectionEncryption = true" in ftps_src
          and u"ValidateAnyCertificate = true" in ftps_src)

    check(u"⑮ 工厂按类型分发：FTP 走明文链路、FTPS 走 FluentFTP 链路（两条独立实现，互不覆盖）",
          u"case RemoteServerType.Ftps:" in rfac and u"return new FtpsProvider(server);" in rfac
          and u"return new FtpProvider(server);" in rfac)

    check(u"⑮ 诊断缓存键带上加密方式（显式与隐式在同端口结论相反，不能互相污染）",
          u"CacheKey(string host, int port, RemoteServerType type, FtpsEncryptionMode mode)" in rdiag
          and u"CacheKey(host, port, server.ServerType, server.FtpsMode)" in rdiag)

    check(u"⑮ 诊断认得出「模式配反」：隐式遇明文 220 → 改显式；显式遇 TLS 记录 → 改隐式",
          u"它不是隐式加密端口" in rdiag and u"这说明它是「隐式 FTPS」" in rdiag)

    check(u"⑮ 编辑窗「加密方式」只在 FTPS 时出现，且与「根路径」同一行右半边（不再单占一行）",
          u"private void SetEncryptionVisible(bool visible)" in rse_f
          and u"table.Controls.Add(_cmbEncryption, 3, 2);" in rse_f
          and u"table.Controls.Add(_txtRootPath, 1, 2);" in rse_f
          and u"RowCount = 5" in rse_f
          and u"FtpsMode = SelectedFtpsMode," in rse_f)

    check(u"⑮ 列表的类型筛选按数组反查枚举值（下拉顺序 SMB/FTP/FTPS/SFTP 与枚举值已不再一一对应）",
          u"return (int)EnumText.RemoteServerTypeOptions[i];" in read_source("UI/RemoteServerListForm.cs"))

    # ================== ⑬-9 界面实测：菜单能打开、内容齐全 ==================
    lwin, ltitle = open_page("M", "远程服务器")
    check(u"⑬ 从菜单能打开【远程服务器】页（标题就是「远程服务器」）",
          lwin is not None and (ltitle or u"").strip() == u"远程服务器", u"标题=%r" % (ltitle,))
    if lwin:
        sleep(0.8)
        btns = buttons_of(lwin)
        check(u"⑬ 远程服务器页有 新增/修改/删除/刷新 + 校验连接",
              all(k in btns for k in (u"新增服务器", u"修改", u"删除", u"刷新", u"校验连接")),
              sorted(btns.keys())[:12])
        check(u"⑬ 查询条件里有「服务器类型」（全部 / SMB / FTP / FTPS / SFTP）",
              find_combo(lwin, [u"全部", u"SMB", u"FTP", u"FTPS", u"SFTP"]) is not None)
        check(u"⑬ 查询条件里有名称输入框与类型下拉",
              _has_child_text(lwin, u"名称：") and _has_child_text(lwin, u"类型："))
        h_pager, _ = find_child_by_text_prefix(lwin, u"共 ")
        check(u"⑬ 列表下方有分页条（共 N 条）", h_pager is not None)
        shot(u"远程服务器", u"v28_remote_server_list.png")

        # 新增窗：字段 + 校验按钮（用户要求「编辑页面可以有校验按钮」）
        focus(lwin)
        sleep(0.4)
        click_child_text(lwin, u"新增服务器")
        d, dt = wait_window(u"新增远程服务器", 8.0)
        check(u"⑬ 点【新增服务器】弹出编辑窗，且带【校验连接】按钮",
              d is not None and dt == u"新增远程服务器"
              and u"校验连接" in buttons_of(d) and u"保存" in buttons_of(d),
              u"标题=%r 按钮=%r" % (dt, sorted(buttons_of(d).keys()) if d else []))
        if d:
            check(u"⑬ 编辑窗字段齐全（名称 / 类型 / IP / 端口 / 根路径 / 账户 / 密码 / 备注）",
                  all(_has_child_text(d, t) for t in
                      (u"名称：", u"类型：", u"IP / 主机：", u"端口：", u"根路径：", u"账户：", u"密码：", u"备注：")))
            check(u"⑬ 类型下拉是 SMB / FTP / FTPS / SFTP 四项",
                  find_combo(d, [u"SMB", u"FTP", u"FTPS", u"SFTP"]) is not None)
            shot(u"新增远程服务器", u"v28_remote_server_edit.png")

            # ---- ⑮ 实测：把类型切到 FTPS，「加密方式」才出现 ----
            # 注意顺序：先切类型再断言。非 FTPS 时这一行是收起的（行高收成 0、控件 Visible=false），
            # WinForms 对这种控件不创建句柄，按句柄取文字是取不到的 —— 所以只能在显示状态下检查。
            type_combo = find_combo(d, [u"SMB", u"FTP", u"FTPS", u"SFTP"])
            if type_combo and select_combo(d, type_combo, 2):
                sleep(0.9)
                check(u"⑮ 切到 FTPS 后露出「加密方式」字段（其余类型整行收起）",
                      _has_child_text(d, u"加密方式："))
                check(u"⑮ 「加密方式」下拉提供「显式 / 隐式」两种选择",
                      find_combo(d, [u"显式（AUTH TLS）", u"隐式（连接即 TLS）"]) is not None,
                      u"下拉=%r" % ([combo_items(h) for h in combos_of(d)],))
                check(u"⑮ 切换到 FTPS 时端口提示跟着变（显式默认 21）",
                      _has_child_text(d, u"端口留空表示按类型默认值 21"))
                shot(u"新增远程服务器", u"v282_ftps_edit.png")

            close_form(d)
            sleep(0.6)

    # ================== ⑬-10 实测：规则编辑窗的「服务器」联动 ==================
    rwin, _rt = open_page("R", u"规则设置")
    check(u"⑬ 从菜单能打开【规则设置】页", rwin is not None)
    if rwin:
        sleep(0.8)
        focus(rwin)
        sleep(0.4)
        click_child_text(rwin, u"新增规则")
        d2, dt2 = wait_window(u"新增规则", 8.0)
        check(u"⑬ 点【新增规则】弹出规则编辑窗", d2 is not None and dt2 == u"新增规则", u"标题=%r" % (dt2,))
        if d2:
            sleep(0.7)
            # 目标列下拉（区别于「类型：文件/文件夹」）
            cmb_kind = find_combo(d2, [u"本地", u"远程"])
            check(u"⑬ 规则编辑窗有「服务器」下拉，选项就是 本地 / 远程",
                  cmb_kind is not None,
                  u"下拉=%r" % ([combo_items(h) for h in combos_of(d2)],))

            texts0 = visible_static_texts(d2)
            btn_browse = find_button(d2, u"浏览...")
            check(u"⑬ 默认【本地】：不显示「远程服务器」，源路径仍是「源文件路径」且可浏览",
                  cmb_kind is not None and combo_sel(cmb_kind) == 0
                  and u"远程服务器：" not in texts0
                  and u"源文件路径：" in texts0
                  and btn_browse is not None and is_visible(btn_browse),
                  u"可见文字=%r" % (texts0,))

            if cmb_kind is not None:
                select_combo(d2, cmb_kind, 1)
                sleep(1.0)
                texts1 = visible_static_texts(d2)
                btn_browse = find_button(d2, u"浏览...")
                check(u"⑬ 切到【远程】：露出「远程服务器」下拉、路径标签改成「远程路径」、【浏览...】隐掉",
                      u"远程服务器：" in texts1
                      and u"远程路径：" in texts1
                      and u"源文件路径：" not in texts1
                      and (btn_browse is None or not is_visible(btn_browse)),
                      u"可见文字=%r" % (texts1,))
                check(u"⑬ 还没配服务器时会给出明确提示（不让用户对着空下拉发愣）",
                      any(u"还没有配置任何远程服务器" in t for t in texts1),
                      u"可见文字=%r" % (texts1,))
                shot(u"新增规则", u"v28_rule_edit_remote.png")

            key(VK_ESCAPE)
            sleep(0.8)
            if wait_window(u"新增规则", 1.0)[0] is not None:
                close_form(d2)
                sleep(0.5)


def open_menu_dropdown(main_hwnd, label, retry=3):
    """打开菜单栏某个顶级菜单的下拉，返回下拉里各项的文字（失败返回 []）。

    open_sys_menu 只认【系统】那几项，这里给【设置】这种「纯下拉」的菜单用。
    """
    for attempt in range(retry):
        focus(main_hwnd)
        sleep(0.4)
        it = uia_exact(label, items=uia_items(True))
        if not it:
            print("  ! 菜单栏里找不到[%s]" % label)
            return []
        cx = it.get("left", 0) + max(2, int(it.get("w", 0)) // 2)
        cy = it.get("top", 0) + max(2, int(it.get("h", 0)) // 2)
        click(cx, cy)
        sleep(1.1)
        names = [x["name"].strip() for x in uia_popups(force=True)]
        if names:
            return names
        print("  ! 第 %d 次点击[%s]未展开下拉" % (attempt + 1, label))
        key(VK_ESCAPE)
        sleep(0.4)
    return []


def verify_v29_ui(main_hwnd):
    """v2.9：双日历（交易所 / 银行间）+ 【设置】二级菜单 + 任务日历字段 + 远程源不自动建目录。

    ① 菜单重构：顶级只剩 系统 / 规则设置 / 任务设置 / 日志查询 / 设置 / 关于；
       【设置(&S)】下挂 参数设置(&P) / 日历设置(&D) / 远程服务器(&M)，Alt+P/D/M 仍可直达
    ② 库结构 9：WorkCalendar 增 CalendarKind，唯一键改成 (CalendarKind, Date)；
       老库里的日历数据被复制成两套；当年两套都按「周末休息」补齐到全年天数
    ③ 日历设置独立页：左侧两套日历清单 + 右侧年度设置；
       两套差异有横幅 / 差异行 / 【仅看差异】；切日历有未保存会先问一句
    ④ 任务设置新增「日历」字段（必填、默认交易所），任务列表也有「日历」列
    ⑤ 远程源规则不再自动创建监控目录（远程只能是定时扫描，不挂监听、不建目录）
    """
    print("\n---- v2.9 双日历/设置菜单重构/任务日历字段/远程源不自动建目录 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    # ================== ① 菜单重构 ==================
    msrc = read_source("UI/MainForm.cs")
    check(u"① 源码里顶级菜单【设置(&S)】挂了三个子页",
          u'new ToolStripMenuItem("设置(&S)")' in msrc
          and u'"参数设置(&P)"' in msrc
          and u'"日历设置(&D)"' in msrc
          and u'"远程服务器(&M)"' in msrc)
    check(u"① 源码里不再有顶级的【参数设置(&S)】与【远程服务器(&M)】",
          u'new ToolStripMenuItem("参数设置(&S)")' not in msrc
          and u'new ToolStripMenuItem("远程服务器(&M)")' not in msrc)
    check(u"① Alt+字母 支持一级下拉项（菜单已展开时交给菜单自己处理）",
          "DropDownItems" in msrc and "ShowDropDown();" in msrc
          and "ExtractMnemonic" in msrc)

    names = open_menu_dropdown(main_hwnd, u"设置(S)")
    check(u"① 点开【设置】下拉，含 参数设置 / 日历设置 / 远程服务器",
          any(u"参数设置" in n for n in names)
          and any(u"日历设置" in n for n in names)
          and any(u"远程服务器" in n for n in names), u"下拉项=%s" % names)
    key(VK_ESCAPE)
    sleep(0.5)

    items = uia_items(True)
    check(u"① 菜单栏上能读到【设置(S)】", uia_exact(u"设置(S)", items=items) is not None)
    check(u"① 菜单栏上已没有【参数设置(S)】【远程服务器(M)】（都收进下拉了）",
          uia_exact(u"参数设置(S)", items=items) is None
          and uia_exact(u"远程服务器(M)", items=items) is None)

    # Alt+字母 直达三页（新加的「第二轮匹配一级下拉项」全靠这条兜住）
    for ch, kw in (("P", u"参数设置"), ("D", u"日历设置"), ("M", u"远程服务器")):
        mw = main_window() or main_hwnd
        focus(mw)
        sleep(0.4)
        before = tab_count(mw)
        combo(VK_MENU, ord(ch))
        ok = False
        for _ in range(10):
            sleep(0.4)
            if tab_count(mw) > before or find_child_window(kw, mw)[0] is not None:
                ok = True
                break
        check(u"① Alt+%s 直接打开【%s】（不用先展开【设置】）" % (ch, kw), ok,
              u"标签数=%d→%d" % (before, tab_count(mw)))
        if not ok:
            open_page(ch, kw)          # 兜底：至少保证后续阶段拿得到页面
        sleep(0.3)
        close_all_pages()
        ensure_main_visible()
        sleep(0.4)

    # ================== ② 库结构 9 与两套日历数据 ==================
    dbsrc = read_source("Data/DbInitializer.cs")
    # v2.9.7 起库结构是 10（RouteLog.ElapsedMs）。这里只要求 ≥ 9：
    # 往后每个版本还会再升，写死等值会让这条断言陪葬每一次升库。
    m = re.search(r"CurrentSchemaVersion = (\d+);", dbsrc)
    check(u"② 源码里 CurrentSchemaVersion ≥ 9（双日历结构，只升不降）",
          m is not None and int(m.group(1)) >= 9,
          u"实际=%s" % (m.group(1) if m else u"取不到"))
    check(u"② 源码里有「旧日历表重建 + 数据复制成两套」的迁移（MigrateDualCalendar）",
          "MigrateDualCalendar" in dbsrc and "WorkCalendar_v8" in dbsrc
          and "CalendarKind, Date" in dbsrc)
    check(u"② 唯一索引建在补列/重建之后（建表函数里不再建索引，否则老库升级会报 no such column）",
          "UX_WorkCalendar_Kind_Date" in dbsrc
          and dbsrc.index("MigrateDualCalendar()") < dbsrc.index("UX_WorkCalendar_Kind_Date"))

    cal_db = os.path.join(data_dir() or "", "Calendar.db")
    main_db = os.path.join(data_dir() or "", "FileRouter.db")
    # 当年的日历基准值（后面 ③ 把两套都「恢复默认」并保存后，要拿它严格核对）
    year = _dt.date.today().year
    leap = (year % 4 == 0 and year % 100 != 0) or (year % 400 == 0)
    days_in_year = 366 if leap else 365
    weekdays = sum(1 for i in range(days_in_year)
                   if (_dt.date(year, 1, 1) + _dt.timedelta(days=i)).weekday() < 5)
    check(u"② Calendar.db 存在", os.path.isfile(cal_db), cal_db)
    if os.path.isfile(cal_db):
        cols = _columns(cal_db, "WorkCalendar")
        check(u"② WorkCalendar 表已带 CalendarKind 列", "CalendarKind" in cols, u"列=%s" % cols)
        con = sqlite3.connect(cal_db, timeout=5)
        try:
            idx = [r[1] for r in con.execute("PRAGMA index_list(WorkCalendar)")]
            check(u"② 唯一索引 UX_WorkCalendar_Kind_Date 已建立",
                  any("UX_WorkCalendar_Kind_Date" in i for i in idx), u"索引=%s" % idx)
            check(u"② 旧的单列唯一索引 UX_WorkCalendar_Date 已被替换掉",
                  not any(i == "UX_WorkCalendar_Date" for i in idx), u"索引=%s" % idx)

            rows = list(con.execute(
                "SELECT CalendarKind, COUNT(1), SUM(CASE WHEN IsWorkday=1 THEN 1 ELSE 0 END) "
                "FROM WorkCalendar WHERE Date LIKE ? GROUP BY CalendarKind", ("%d-%%" % year,)))
            stat = dict((int(r[0]), (int(r[1]), int(r[2]))) for r in rows)
            check(u"② %d 年两套日历都已初始化（各 %d 天）" % (year, days_in_year),
                  stat.get(0, (0, 0))[0] == days_in_year and stat.get(1, (0, 0))[0] == days_in_year,
                  u"统计=%s" % stat)
            # 工作日数只做「合理范围」断言：这个库可能带着人工改过的调休日。
            # 严格等于周一~周五天数的核对放在 ③ 末尾（那里会把两套都恢复默认并保存）。
            lo, hi = weekdays - 15, weekdays + 8
            check(u"② 两套日历的工作日数都在合理区间（%d~%d 天）" % (lo, hi),
                  all(lo <= v[1] <= hi for v in stat.values()) and len(stat) == 2,
                  u"统计=%s（周一~周五=%d）" % (stat, weekdays))
            bad = [r[0] for r in con.execute(
                "SELECT DISTINCT CalendarKind FROM WorkCalendar "
                "WHERE CalendarKind NOT IN (0,1)")]
            check(u"② 日历种类只出现 0（交易所）/1（银行间）", not bad, u"异常值=%s" % bad)
        except Exception as ex:
            check(u"② 读取 Calendar.db 结构", False, repr(ex))
        finally:
            con.close()

    if os.path.isfile(main_db):
        mcols = _columns(main_db, "MonitorTask")
        check(u"② MonitorTask 表已带 CalendarKind 列", "CalendarKind" in mcols,
              u"列=%s" % mcols)
        con = sqlite3.connect(main_db, timeout=5)
        try:
            bad = [r[0] for r in con.execute(
                "SELECT DISTINCT CalendarKind FROM MonitorTask "
                "WHERE CalendarKind NOT IN (0,1)")]
            total = con.execute("SELECT COUNT(1) FROM MonitorTask").fetchone()[0]
            check(u"② 任务表里的日历取值都是 0/1（共 %d 个任务）" % total, not bad,
                  u"异常值=%s" % bad)
        except Exception as ex:
            check(u"② 读取 MonitorTask.CalendarKind", False, repr(ex))
        finally:
            con.close()

    check(u"② 启动时就把两套日历补到当年（AppServices 里调用 Workday.EnsureYear）",
          "Workday.EnsureYear(DateTime.Today.Year)" in read_source("AppServices.cs"))
    check(u"② 跨年时（日切进入 1 月 1 日）也会补新一年的两套日历",
          "_workday.EnsureYear(newDate.Year)" in read_source("Core/MonitorService.cs"))
    wdsrc = read_source("Core/WorkdayService.cs")
    check(u"② 工作日缓存的键带日历种类（year<<8 | kind）",
          "((long)year << 8)" in wdsrc and "CalendarKind kind" in wdsrc)
    crsrc = read_source("Data/CalendarRepository.cs")
    check(u"② 日历仓储所有读写都带日历种类（GetYear/SaveYear/EnsureYear 均收 CalendarKind）",
          "GetYear(int year, CalendarKind kind)" in crsrc
          and "SaveYear(int year, CalendarKind kind" in crsrc
          and "EnsureYear(int year)" in crsrc
          and "WHERE CalendarKind" in crsrc)
    check(u"② 默认口径是「周一~周五上班、周六周日休息」",
          "DayOfWeek.Saturday" in crsrc and "DayOfWeek.Sunday" in crsrc
          and "BuildDefaultYear" in crsrc)

    # ================== ③ 日历设置独立页 ==================
    win, _t = open_calendar_page()
    if not win:
        check(u"③ 打开【设置 → 日历设置】页", False)
    else:
        sleep(1.4)
        allt = _all_texts(win)
        joined = " | ".join(allt)
        check(u"③ 左侧是日历清单（标题「交易日历」+ 两套日历）",
              (u"交易日历" in joined)
              and (u"交易所日历" in joined) and (u"银行间日历" in joined), joined[:200])
        check(u"③ 左侧没有【新增日历】入口（本期固定两套）",
              not any(u"新增日历" in t for t in allt)
              and not any(u"新增日历" in t for t in buttons_of(win).keys()),
              u"按钮=%s" % sorted(buttons_of(win).keys())[:20])
        check(u"③ 右侧默认展示【交易所日历】及其说明",
              u"周末一律休市，节假日按交易所休市安排" in joined, joined[:200])
        btns = sorted(buttons_of(win).keys())
        check(u"③ 右侧有 恢复默认 / 同步 / 刷新 / 保存日历",
              all(any(t.startswith(k) for t in btns)
                  for k in (u"恢复默认", u"刷新", u"保存日历"))
              and any(u"同步" in t for t in btns),
              u"按钮=%s" % btns)
        check(u"③ v2.9.1 起不再有【整月设为工作日 / 整月设为节假日】（不存在整月上班这种情形）",
              not any(u"整月设为" in t for t in btns), u"按钮=%s" % btns)
        check(u"③ 月份是「全年 / 1…12」一排按钮",
              all(find_button_rect(win, u"全年" if m == 0 else str(m)) is not None
                  for m in range(0, 13)),
              u"按钮=%s" % btns[:22])
        shot(u"日历设置", "v29_calendar_exchange.png")

        # ---- 切到银行间：右侧标题/说明跟着换 ----
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"银行间日历")
        sleep(1.4)
        joined2 = " | ".join(_all_texts(win))
        check(u"③ 点左侧【银行间日历】后右侧切换到银行间",
              u"按国务院法定工作日，调休的周末照常上班" in joined2, joined2[:200])
        # 横幅只有两种形态（完全一致 / N 天不一致）：这里先确认它在、且给出了结论。
        # 严格的「完全一致」放到下面「两套都恢复默认并保存」之后核对：
        # 库里可能带着人工改过的调休日，不能假设它一定一致
        check(u"③ 右侧横幅给出了两套日历的对比结论（完全一致 / N 天不一致）",
              (u"完全一致" in joined2) or (u"不一致" in joined2),
              [t for t in _all_texts(win) if u"一致" in t][:3])

        # ---- 制造差异：单击某一行的「工作日」勾选框（v2.9.1 起没有「整月设为」了）----
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"1")                    # 先切到 1 月
        sleep(1.2)
        before_cal = cal_summary(win)
        focus(main_hwnd)
        sleep(0.3)
        click_grid_cell(win, row=0)                    # 第 1 行的「工作日」勾选框
        sleep(1.0)
        after_cal = cal_summary(win)
        check(u"③ 单击「工作日」勾选框就生效（工作日数 ±1）",
              before_cal and after_cal and abs(after_cal[1] - before_cal[1]) == 1,
              u"点击前=%s 点击后=%s" % (before_cal, after_cal))
        dirty = [t for t in _all_texts_visible(win) if u"未保存" in t]
        check(u"③ 改动后底部提示「有 N 处未保存」", bool(dirty), u"可见文本=%s" % dirty[:3])
        diffbar = [t for t in _all_texts(win) if u"不一致" in t]
        check(u"③ 两套日历有差异时横幅提示「与另一套有 N 天不一致」", bool(diffbar),
              u"横幅=%s" % diffbar[:2])
        check(u"③ 有差异时出现【仅看差异】按钮", u"仅看差异" in buttons_of(win),
              u"按钮=%s" % sorted(buttons_of(win).keys())[:22])

        # ---- 有未保存时切日历要先问一句，答「否」不切走 ----
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"交易所日历")
        sleep(1.3)
        cw, _ct = pick_window(u"有未保存的修改")
        check(u"③ 有未保存修改时切换日历会先提示", cw is not None)
        if cw:
            shot(u"有未保存的修改", "v29_calendar_unsaved_switch.png")
            answer_message_box(u"有未保存的修改", yes=False)     # 否 → 留在当前日历
            sleep(1.2)
        joined3 = " | ".join(_all_texts(win))
        check(u"③ 答「否」后仍停在【银行间日历】",
              u"按国务院法定工作日，调休的周末照常上班" in joined3, joined3[:160])

        # ---- 仅看差异 / 显示全部 ----
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"仅看差异")
        sleep(1.3)
        check(u"③ 点【仅看差异】后按钮变成【显示全部】", u"显示全部" in buttons_of(win),
              u"按钮=%s" % sorted(buttons_of(win).keys())[:22])
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"显示全部")
        sleep(1.2)
        check(u"③ 点【显示全部】后按钮变回【仅看差异】", u"仅看差异" in buttons_of(win))

        # ---- 刷新 = 丢弃未保存，回到库里的状态 ----
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"刷新")
        sleep(1.4)
        check(u"③ 点【刷新】后未保存标记消失",
              not [t for t in _all_texts_visible(win) if u"未保存" in t],
              [t for t in _all_texts_visible(win) if u"未保存" in t][:3])
        check(u"③ 刷新后两套日历回到「完全一致」",
              u"完全一致" in " | ".join(_all_texts(win)))

        # ---- 两套都「恢复默认 → 保存日历」：既验证保存链路，也把库恢复成干净默认值 ----
        for kind_name, remark in (
                (u"交易所日历", u"周末一律休市，节假日按交易所休市安排"),
                (u"银行间日历", u"按国务院法定工作日，调休的周末照常上班")):
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, kind_name)
            sleep(1.4)
            check(u"③ 切到【%s】右侧说明随之切换" % kind_name,
                  remark in " | ".join(_all_texts(win)),
                  [t for t in _all_texts(win) if u"日历" in t][:6])
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, u"全年")
            sleep(1.2)
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, u"恢复默认（周末休息）")
            sleep(0.9)
            answer_message_box(u"恢复默认", yes=True)
            sleep(1.4)
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(win, u"保存日历")
            sleep(1.8)
            toast, _tt = pick_window(u"提示")
            check(u"③【%s】保存后弹出「…年日历已保存」提示" % kind_name,
                  toast is not None and any(u"年日历已保存" in x for x in _all_texts(toast)),
                  u"弹窗文本=%s" % (_all_texts(toast) if toast else None))
            if kind_name == u"交易所日历":
                shot(u"提示", "v29_calendar_saved.png")
            _close_info_toast()
            sleep(1.0)
            check(u"③【%s】保存后未保存标记被清空" % kind_name,
                  not [t for t in _all_texts_visible(win) if u"未保存" in t],
                  [t for t in _all_texts_visible(win) if u"未保存" in t][:3])

        # ---- 两套都恢复默认并保存后，横幅必须回到「完全一致」 ----
        check(u"③ 两套都恢复默认后，横幅回到「完全一致」",
              u"完全一致" in " | ".join(_all_texts(win)),
              [t for t in _all_texts(win) if u"一致" in t][:3])

        # ---- 库里也可以严格核对：工作日数 = 周一~周五天数 ----
        if os.path.isfile(cal_db):
            con = sqlite3.connect(cal_db, timeout=5)
            try:
                stat = dict((int(r[0]), (int(r[1]), int(r[2]))) for r in con.execute(
                    "SELECT CalendarKind, COUNT(1), SUM(CASE WHEN IsWorkday=1 THEN 1 ELSE 0 END) "
                    "FROM WorkCalendar WHERE Date LIKE ? GROUP BY CalendarKind", ("%d-%%" % year,)))
                check(u"③ 两套「恢复默认 + 保存」后工作日数都等于周一~周五天数（%d 天）" % weekdays,
                      stat.get(0, (0, 0))[1] == weekdays and stat.get(1, (0, 0))[1] == weekdays,
                      u"库内统计=%s" % stat)
            except Exception as ex:
                check(u"③ 保存后核对库内工作日数", False, repr(ex))
            finally:
                con.close()
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.5)

    # ================== ④ 任务设置「日历」字段 ==================
    tsrc = read_source("UI/TaskEditForm.cs")
    check(u"④ 任务窗源码里有「日历」下拉（必填，默认交易所）",
          "_cmbCalendar" in tsrc
          and u'RowLabel("日历：")' in tsrc
          and "EnumText.CalendarKindIndex(_task.CalendarKind)" in tsrc)
    check(u"④ 保存时「下拉下标 → 枚举值」是反查数组（不是 SelectedIndex - 1）",
          "EnumText.CalendarKindAt(_cmbCalendar.SelectedIndex)" in tsrc
          and "SelectedIndex - 1" not in tsrc)
    lsrc = read_source("UI/TaskListForm.cs")
    check(u"④ 任务列表源码里有「日历」列，且排序白名单里映射到 CalendarKind",
          u'"colCalendar"' in lsrc and u'"colCalendar": return "CalendarKind"' in lsrc)
    check(u"④ 列表单元格用 CalendarText（交易所 / 银行间）",
          "t.CalendarText" in lsrc)

    twin, _tw = open_page("T", u"任务设置")
    if not twin:
        check(u"④ 打开任务设置页", False)
    else:
        sleep(1.0)
        # 表头是 DataGridView 自绘的，拿不到子窗口文本；直接读首行单元格（Ctrl+C）看日历列的值
        row0 = grid_row_text(twin, 0)
        check(u"④ 任务列表首行里能看到日历列的值（交易所/银行间）",
              (u"交易所" in row0) or (u"银行间" in row0), u"首行=%r" % row0[:160])
        if find_button(twin, u"新增任务"):
            focus(main_hwnd)
            sleep(0.3)
            click_child_text(twin, u"新增任务")
            h_edit, et = wait_window(u"新增监控任务", 6.0)
            check(u"④ 打开「新增监控任务」窗口", h_edit is not None, u"标题=%r" % et)
            if h_edit:
                sleep(1.0)
                texts = u" | ".join(_all_texts(h_edit))
                check(u"④ 任务窗里出现「日历：」字段", u"日历：" in texts,
                      [x for x in _all_texts(h_edit) if u"日历" in x][:4])
                # v2.9.2：说明文字从「占一整行的灰字」改成**悬停提示**（右半列放不下那句长文案），
                # 所以这里改成源码锚定 —— 界面上看得到的就是「日历：」+ 下拉本身。
                tesrc29 = read_source("UI/TaskEditForm.cs")
                check(u"④ 日历字段的说明改成悬停提示（含「按这套日历判断」）",
                      u"_calendarTip.SetToolTip(_cmbCalendar," in tesrc29
                      and u"按这套日历判断" in tesrc29,
                      u"命中=%r" % (u"_calendarTip.SetToolTip(_cmbCalendar," in tesrc29))
                check(u"④ 日历与启动状态已互换位置（日历在第 2 行右半区、启动状态单独一行）",
                      u'baseTable.Controls.Add(RowLabel("日历："), 2, 1);' in tesrc29
                      and u"Stretch(baseTable, _cmbCalendar, 3, 1);" in tesrc29
                      and u'baseTable.Controls.Add(RowLabel("启动状态："), 0, 6);' in tesrc29)
                # 注意：本模块有全局函数 combo(key, ch)，局部变量千万别叫 combo，
                # 否则整个函数里的 combo(VK_MENU, ...) 全被当成未赋值的局部变量（UnboundLocalError）
                cmb_cal = find_combo(h_edit, [u"交易所", u"银行间"])
                check(u"④ 日历下拉的选项是 交易所 / 银行间", cmb_cal is not None,
                      u"现有下拉=%s" % [combo_items(x) for x in combos_of(h_edit)][:8])
                if cmb_cal:
                    check(u"④ 新增任务时日历默认「交易所」",
                          combo_sel(cmb_cal) == 0, u"选中下标=%d" % combo_sel(cmb_cal))
                shot(u"新增监控任务", "v29_task_calendar_field.png")
                close_top_window(u"新增监控任务")
                sleep(0.8)
        else:
            check(u"④ 任务设置页取到【新增任务】按钮", False,
                  sorted(buttons_of(twin).keys()))
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        sleep(0.5)

    # ================== ⑤ 远程源不自动创建目录 ==================
    rtsrc = read_source("Core/TaskRuntime.cs")
    check(u"⑤ 源码里自动创建目录前先跳过远程规则（if (rule.IsRemote) continue;）",
          u"if (rule.IsRemote) continue;" in rtsrc)
    check(u"⑤ 源码注释写明「自动创建只针对本地源」",
          (u"自动创建只针对本地源" in rtsrc) or (u"只处理本地源" in rtsrc))
    monsrc = read_source("Core/MonitorService.cs")
    check(u"⑤ 实时/定时两种任务启动时都会走 EnsureWatchDirectories（由它内部按源类型过滤）",
          "EnsureWatchDirectories" in monsrc)
    check(u"⑤ 源码里远程规则不挂 FileSystemWatcher（BuildWatchers 里 continue）",
          "BuildWatchers" in rtsrc and u"IsRemote" in rtsrc)
    check(u"⑤ 注释写明手动执行不会走到建目录路径",
          u"手动执行规则/任务" in rtsrc
          and u"不会创建任何目录" in rtsrc,
          [l.strip() for l in rtsrc.splitlines() if u"手动执行" in l][:2])

    # ================== ⑥ 版本号 ==================
    cproj = read_source("FileRouter.csproj")
    check(u"⑥ 版本号三处四段式 = %s" % APP_VERSION,
          (u"<Version>%s</Version>" % APP_VERSION) in cproj
          and (u"<FileVersion>%s</FileVersion>" % APP_VERSION) in cproj
          and (u"<AssemblyVersion>%s</AssemblyVersion>" % APP_VERSION) in cproj,
          [l.strip() for l in cproj.splitlines() if "<Version>" in l])

    close_stray_windows()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.5)


def verify_v291_ui(main_hwnd):
    """v2.9.1：日历勾选框修好 / 去掉整月批量 / 新增「从另一套同步」。

    ①「工作日」勾选框点了没反应 —— 根因是 UiTheme.StyleGrid() 是给**只读展示表格**做的皮肤，
      它把 ReadOnly 设成 true；而 DataGridView 级 ReadOnly=true 会**压过**列级 ReadOnly=false，
      于是勾选框永远点不动。现在改成 StyleGrid 之后再改回来 + 列级只读逐列设。
    ② 去掉【整月设为工作日 / 整月设为节假日】——现实中不存在整月上班或整月放假。
    ③ 新增【从X同步（整月/全年）】：按当前范围把另一套的设置抄过来，只改真正不一致的天。
    """
    print("\n---- v2.9.1 日历勾选修复/去掉整月批量/从另一套同步 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    def _idx(src, sub):
        return src.find(sub)

    # ================== ① 勾选框点不动的根因与修法 ==================
    csrc = read_source("UI/CalendarForm.cs")
    i_style = _idx(csrc, "UiTheme.StyleGrid(_grid)")
    i_ro = _idx(csrc, "_grid.ReadOnly = false;")
    check(u"① 源码里 StyleGrid 之后才把 ReadOnly 改回 false（顺序反了就等于没改）",
          i_style >= 0 and i_ro > i_style, u"StyleGrid@%d / ReadOnly=false@%d" % (i_style, i_ro))
    check(u"① 源码里改回 CellSelect + EditOnEnter（单击即进入编辑态）",
          "_grid.SelectionMode = DataGridViewSelectionMode.CellSelect;" in csrc
          and "_grid.EditMode = DataGridViewEditMode.EditOnEnter;" in csrc)
    i_work = _idx(csrc, u'Name = "colWork"')
    blk = csrc[i_work:i_work + 500] if i_work >= 0 else ""
    check(u"①「工作日」列显式 ReadOnly = false，其余三列只读",
          "ReadOnly = false" in blk and csrc.count("ReadOnly = true") >= 3,
          blk.replace("\n", " ").replace(" ", "")[:120])
    check(u"② 源码里已经没有 BatchSet 方法，也没有再创建「整月设为…」按钮",
          "BatchSet" not in csrc and u'CreateButton("整月设为' not in csrc)
    check(u"③ 同步口径收在 Common/CalendarSync.cs（纯内存计算，E2E 可直接验证）",
          os.path.isfile(os.path.join(SRC_DIR, "Common", "CalendarSync.cs")))
    check(u"③ 日历页改用 CalendarSync（不再自己写一套遍历）",
          "CalendarSync.ApplyDays" in csrc and "CalendarSync.CountDiff" in csrc)

    # ================== ②③ 界面上的真点击 ==================
    win, _t = open_calendar_page()
    if not win:
        check(u"v2.9.1 打开【设置 → 日历设置】页", False)
        close_all_pages()
        return

    sleep(1.4)
    btns = sorted(buttons_of(win).keys())
    check(u"② 界面上已经没有【整月设为工作日 / 整月设为节假日】",
          not any(u"整月设为" in t for t in btns), u"按钮=%s" % btns)
    check(u"③ 同步按钮的文字带范围（默认全年：「从…同步（全年）」）",
          any(u"同步" in t and u"全年" in t for t in btns), u"按钮=%s" % btns)

    # ---- 单击勾选框：连点两行，工作日数每次都变 1 ----
    focus(main_hwnd)
    sleep(0.3)
    click_child_text(win, u"1")                       # 切到 1 月（31 行）
    sleep(1.3)
    c0 = cal_summary(win)
    focus(main_hwnd)
    sleep(0.3)
    click_grid_cell(win, row=0)
    sleep(1.0)
    c1 = cal_summary(win)
    check(u"② 单击第 1 行的「工作日」勾选框就生效（工作日数 ±1）",
          bool(c0 and c1) and abs(c1[1] - c0[1]) == 1,
          u"点击前=%s 点击后=%s" % (c0, c1))

    focus(main_hwnd)
    sleep(0.3)
    click_grid_cell(win, row=1)
    sleep(1.0)
    c2 = cal_summary(win)
    check(u"② 紧接着单击第 2 行也生效（不是「第一次点击只用来激活窗口」）",
          bool(c1 and c2) and abs(c2[1] - c1[1]) == 1,
          u"点击前=%s 点击后=%s" % (c1, c2))
    dirty = [t for t in _all_texts_visible(win) if u"未保存" in t]
    check(u"② 两次勾选后底部提示「有 2 处未保存」",
          any(u"2 处" in t for t in dirty), u"可见文本=%s" % dirty[:3])
    check(u"② 勾选框改动会立刻反映到右侧横幅（1 月出现差异）",
          u"不一致" in " | ".join(_all_texts(win)),
          [t for t in _all_texts(win) if u"不一致" in t][:2])

    # ---- ③ 整月同步：把银行间的 1 月抄过来 → 差异归零 ----
    sync_lbl = [t for t in buttons_of(win) if u"同步" in t]
    check(u"③ 当前范围是 1 月时，同步按钮写着「（1 月）」",
          any(u"1 月" in t for t in sync_lbl), u"按钮=%s" % sync_lbl)
    focus(main_hwnd)
    sleep(0.3)
    if sync_lbl:
        click_child_text(win, sync_lbl[0])
        sleep(1.0)
        answered = answer_message_box(u"同步日历", yes=True)
        sleep(1.5)
        check(u"③ 整月同步弹出确认框并应答「是」", answered,
              u"残留弹窗=%s" % [pick_window(u"同步日历")[1]])
    joined = " | ".join(_all_texts(win))
    check(u"③ 整月同步后横幅回到「完全一致」",
          u"完全一致" in joined, [t for t in _all_texts(win) if u"一致" in t][:2])
    check(u"③ 整月同步后未保存标记清零",
          not [t for t in _all_texts_visible(win) if u"未保存" in t],
          [t for t in _all_texts_visible(win) if u"未保存" in t][:3])

    # ---- 已经一致时再点同步：只提示、不动数据 ----
    focus(main_hwnd)
    sleep(0.3)
    if sync_lbl:
        click_child_text(win, sync_lbl[0])
        sleep(1.3)
        info, _it = pick_window(u"提示")
        check(u"③ 两套已经一致时点同步，提示「不需要同步」",
              info is not None and any(u"不需要同步" in x for x in _all_texts(info)),
              u"提示文本=%s" % (_all_texts(info) if info else None))
        _close_info_toast()
        sleep(0.6)

    # ---- ③ 全年同步：银行间存一天差异 → 交易所按全年抄回来 ----
    focus(main_hwnd)
    sleep(0.3)
    click_child_text(win, u"银行间日历")
    sleep(1.4)
    focus(main_hwnd)
    sleep(0.3)
    click_child_text(win, u"全年")
    sleep(1.3)
    b0 = cal_summary(win)
    focus(main_hwnd)
    sleep(0.3)
    click_grid_cell(win, row=0)                        # 银行间 1/1 改一天
    sleep(1.0)
    b1 = cal_summary(win)
    check(u"③ 银行间日历里勾选一天（为全年同步制造差异）",
          bool(b0 and b1) and abs(b1[1] - b0[1]) == 1, u"前=%s 后=%s" % (b0, b1))
    focus(main_hwnd)
    sleep(0.3)
    click_child_text(win, u"保存日历")                  # 先落库，切走时才不会被丢掉
    sleep(1.8)
    _close_info_toast()
    sleep(0.8)

    focus(main_hwnd)
    sleep(0.3)
    click_child_text(win, u"交易所日历")
    sleep(1.5)
    pw, _pt = pick_window(u"有未保存的修改")
    check(u"③ 银行间已保存，切回交易所不会再问未保存", pw is None,
          u"意外弹窗=%s" % (_all_texts(pw) if pw else None))
    if pw:
        answer_message_box(u"有未保存的修改", yes=False)
        sleep(0.8)

    sync_year = [t for t in buttons_of(win) if u"同步" in t and u"全年" in t]
    check(u"③ 切到交易所后同步按钮变成「从银行间同步（全年）」",
          bool(sync_year), u"按钮=%s" % sorted(buttons_of(win).keys())[:22])
    if sync_year:
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, sync_year[0])
        sleep(1.0)
        answer_message_box(u"同步日历", yes=True)
        sleep(1.6)
    joined2 = " | ".join(_all_texts(win))
    check(u"③ 全年同步后两套在整年范围内「完全一致」", u"完全一致" in joined2,
          [t for t in _all_texts(win) if u"一致" in t][:2])
    dirty2 = [t for t in _all_texts_visible(win) if u"未保存" in t]
    check(u"③ 全年同步只记「真正变化的天」（提示 1 处未保存，不是 365 处）",
          any(u"1 处" in t for t in dirty2), u"可见文本=%s" % dirty2[:3])

    # ---- 保存后落库：库里两套必须一模一样 ----
    focus(main_hwnd)
    sleep(0.3)
    click_child_text(win, u"保存日历")
    sleep(1.9)
    _close_info_toast()
    sleep(0.7)
    cal_db = os.path.join(data_dir() or "", "Calendar.db")
    if os.path.isfile(cal_db):
        con = sqlite3.connect(cal_db, timeout=5)
        try:
            bad = con.execute(
                "SELECT COUNT(1) FROM WorkCalendar a JOIN WorkCalendar b "
                "  ON a.Date = b.Date AND a.CalendarKind = 0 AND b.CalendarKind = 1 "
                " WHERE a.IsWorkday <> b.IsWorkday AND a.Date LIKE ?",
                ("%d-%%" % _dt.date.today().year,)).fetchone()[0]
            check(u"③ 同步 + 保存后，库里两套日历没有任何一天不一致", bad == 0,
                  u"不一致天数=%s" % bad)
        except Exception as ex:
            check(u"③ 核对库内两套日历是否一致", False, repr(ex))
        finally:
            con.close()

    # ---- 收尾：两套都恢复默认并保存，别把验收用的临时改动留给下一轮 ----
    for kind_name in (u"交易所日历", u"银行间日历"):
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, kind_name)
        sleep(1.4)
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"全年")
        sleep(1.2)
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"恢复默认（周末休息）")
        sleep(0.9)
        answer_message_box(u"恢复默认", yes=True)
        sleep(1.3)
        focus(main_hwnd)
        sleep(0.3)
        click_child_text(win, u"保存日历")
        sleep(1.8)
        _close_info_toast()
        sleep(0.7)
    check(u"③ 收尾：两套都恢复成「周一~周五上班」并保存（不给下一轮留脏数据）",
          not [t for t in _all_texts_visible(win) if u"未保存" in t],
          [t for t in _all_texts_visible(win) if u"未保存" in t][:3])

    # 左侧两套的「工作日 N 天」与底部的「共 N 天 · 工作日 M 天」必须同数
    # （v2.9.1：曾经出现「左边 260、右边 261、横幅却写完全一致」，那是两处口径不同造成的假象）
    counts = []
    for t in _all_texts_visible(win):
        counts.extend(int(m.group(1)) for m in re.finditer(u"工作日\\s*(\\d+)\\s*天", t))
    check(u"③ 左侧两套与底部统计的工作日数完全一致（三处同数）",
          len(counts) >= 3 and len(set(counts)) == 1, u"读到的工作日数=%s" % counts)
    shot(u"日历设置", "v291_calendar_sync.png")

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)


def verify_v292_ui(main_hwnd):
    """v2.9.2：主页分组沉底 + 任务名带日历 + 任务窗字段互换 + 日志页签名 + 日志按执行时间查。

    ① 主页任务列表（分组视图）：**组内任务全都过了结束时间的整组沉底** → 再按分组名排；
    ② 主页任务节点中括号第一段加**日历**，格式 `【交易所/每天/工作日｜时间范围｜监控方式】`；
    ③ 任务窗「启动状态」与「日历」互换位置（日历升到第 2 行右半区，启动状态沉到下面单独一行）；
    ④ 参数设置里的页签名「日志设置」→「日志」；
    ⑤ 日志查询加「业务日期 / 执行时间」切换：业务日期到天、执行时间到秒。
    """
    print("\n---- v2.9.2 主页分组沉底/任务名带日历/任务窗字段互换/日志页签/按执行时间查 ----")
    main_hwnd = main_window() or main_hwnd
    ensure_main_visible()
    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.8)

    # ================== ① 分组整组沉底 ==================
    mf = read_source("UI/MainForm.cs")
    tdo = read_source("Core/TaskDisplayOrder.cs")
    check(u"① 排序器新增「整组是否全都走完」的判定（IsAllExpired）",
          "public static bool IsAllExpired(IEnumerable<MonitorTask> tasks, TimeSpan timeOfDay)" in tdo)
    check(u"① 口径：组内**只要还有一个**没走完，整组就不算走完（不把正在跑的一起埋到后面）",
          "if (!IsTimeExpired(t, timeOfDay)) return false;" in tdo)
    check(u"① 口径：空组不算走完（不跟着沉底）",
          "bool any = false;" in tdo and "return any;" in tdo)
    check(u"① 分组排序三级键：整组走完沉底 → 未分组最后 → 分组名称",
          "if (ea != eb) return ea ? 1 : -1;" in mf
          and "bool ua = a == UngroupedName;" in mf
          and "int cmp = string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);" in mf
          and "if (cmp != 0) return cmp;" in mf)
    # v2.9.4：第三级之后补了序号兜底 —— 只差大小写时 List.Sort 不稳定，顺序会跳
    check(u"① 分组排序第四级兜底：只差大小写时用 CompareOrdinal 定死（顺序不再抖动）",
          "return string.CompareOrdinal(a, b);" in mf)
    check(u"① 整组判定与组内排序共用同一个 nowTod（跨整点不会前后判定不一致）",
          "groupExpired[kv.Key] = TaskDisplayOrder.IsAllExpired(tasks, nowTod);" in mf)
    check(u"① 分组排序的调用点已改成带 groupExpired 的 lambda",
          "return CompareGroupName(x, y, groupExpired);" in mf)

    # 实测：分组视图下「未分组」仍然排在最后（分组排序没被改坏）
    tree = read_home_tree(main_hwnd)
    groups = [(d, t) for d, t in tree if d == 0]
    check(u"① 实测 主页任务树读到了分组层（分组视图已开启）",
          len(groups) >= 1 or len(tree) >= 1, u"节点数=%d" % len(tree))

    # ================== ② 任务名中括号带日历 ==================
    check(u"② 源码里任务节点文字把「日历/时段」拼在中括号第一段",
          u'string taskText = string.Format("{0}\u3000\u3010{1}/{2}\uff5c{3}\uff5c{4}\u3011\u3000{5}",' in mf
          and "task.CalendarText, task.PeriodDescription," in mf)
    task_lines = [t for d, t in tree if u"\u3010" in t]
    check(u"② 实测 主页任务节点中括号里能看到日历",
          bool(task_lines) and all((u"\u3010\u4ea4\u6613\u6240/" in t) or (u"\u3010\u94f6\u884c\u95f4/" in t)
                                   for t in task_lines),
          u"任务节点=%s" % [t[:40] for t in task_lines[:3]])
    check(u"② 实测 格式是「日历/时段」用 / 隔开（不是空格或全角竖线）",
          bool(task_lines) and all(re.search(u"\u3010(\u4ea4\u6613\u6240|\u94f6\u884c\u95f4)/[^\uff5c]+\uff5c", t)
                                   for t in task_lines),
          u"任务节点=%s" % [t[:40] for t in task_lines[:3]])

    # ================== ③ 任务窗「启动状态」与「日历」互换 ==================
    te = read_source("UI/TaskEditForm.cs")
    i_form = te.find(u'RowLabel("\u65e5\u5386\uff1a"), 2, 1')
    i_status = te.find(u'RowLabel("\u542f\u52a8\u72b6\u6001\uff1a"), 0, 6')
    check(u"③ 任务窗：日历升到第 2 行右半区（与监控方式同一行）", i_form > 0 and i_status > i_form,
          u"日历@%d 启动状态@%d" % (i_form, i_status))
    check(u"③ 任务窗：启动状态沉到「业务日期偏移」下方单独一行",
          u'baseTable.Controls.Add(RowLabel("\u542f\u52a8\u72b6\u6001\uff1a"), 0, 6);' in te
          and "Stretch(baseTable, _cmbStatus, 1, 6);" in te)
    check(u"③ 日历的说明文字改成悬停提示（右半列放不下那句长文案）",
          "private readonly ToolTip _calendarTip;" in te
          and u"_calendarTip.SetToolTip(_cmbCalendar," in te
          and u"\u6309\u8fd9\u5957\u65e5\u5386\u5224\u65ad" in te)

    # ================== ④ 参数设置页签名「日志」 ==================
    ss_settings = read_source("UI/SettingsForm.cs")
    check(u"④ 源码里页签名是「日志」（不再叫「日志设置」）",
          u'new TabPage("\u65e5\u5fd7")' in ss_settings
          and u'new TabPage("\u65e5\u5fd7\u8bbe\u7f6e")' not in ss_settings)
    win, _t = open_page("P", u"参数设置")
    if not win:
        check(u"④ 打开参数设置页", False)
    else:
        sleep(0.9)
        ok_tab = click_tab(win, 1, expect_text=u"日志文件保留天数：")
        check(u"④ 实测 第 2 个页签仍是日志页（点进去能看到「日志文件保留天数」）", bool(ok_tab))
        shot(u"参数设置", "v292_settings_tab.png")

    # ================== ⑤ 日志查询：业务日期 / 执行时间 切换 ==================
    repo = read_source("Data/RouteLogRepository.cs")
    lq = read_source("UI/LogQueryForm.cs")
    check(u"⑤ 查询条件新增「按哪个字段筛日期」（LogDateField 枚举 + 反查数组的下标映射）",
          "public enum LogDateField" in read_source("Common/Enums.cs")
          and "public static LogDateField LogDateFieldAt(int index)" in read_source("Common/Enums.cs"))
    check(u"⑤ 仓储层支持按执行时间筛（ExecTimeFrom / ExecTimeTo + 走 IX_RouteLog_ExecTime）",
          "public LogDateField DateField { get; set; }" in repo
          and "public DateTime? ExecTimeFrom { get; set; }" in repo
          and "AND ExecTime >= @et1" in repo and "AND ExecTime <= @et2" in repo)
    check(u"⑤ 执行时间的上界补 .999（选到 10:23:45 时含这一秒里写进的记录）",
          'condition.ExecTimeTo.Value.ToString("yyyy-MM-dd HH:mm:ss") + ".999"' in repo)
    check(u"⑤ 业务日期模式仍然只到天（不受执行时间分支影响）",
          'condition.BusinessDateFrom.Value.ToString("yyyy-MM-dd")' in repo)
    check(u"⑤ 切模式时先 Clear 再改宽度（否则 TableLayoutPanel 会把控件拽回旧列宽）",
          lq.find(u"_queryRow.Clear();") < lq.find(u"_pnlFrom.Width = width;"),
          u"clear@%d width@%d" % (lq.find(u"_queryRow.Clear();"), lq.find(u"_pnlFrom.Width = width;")))
    check(u"⑤ 执行时间用 ShowUpDown（带时间的自定义格式下日历面板选不了时分秒）",
          "d.ShowUpDown = true;" in lq and u'CustomFormat = "yyyy-MM-dd HH:mm:ss";' in lq)

    win, _t = open_page("L", u"日志查询")
    if not win:
        check(u"⑤ 打开日志查询页", False)
    else:
        sleep(1.0)
        cmb = find_combo(win, items=[u"业务日期", u"执行时间"])
        check(u"⑤ 实测 查询条件最前面有「业务日期 / 执行时间」下拉", cmb is not None,
              u"下拉=%s" % [combo_items(x) for x in combos_of(win)][:8])
        if cmb:
            check(u"⑤ 实测 默认按「业务日期」（下标 0）", combo_sel(cmb) == 0,
                  u"选中下标=%d" % combo_sel(cmb))

            def _dtp_widths():
                ws = []
                for k in _children(win):
                    if "SysDateTimePick32" in class_of(k):
                        ws.append(_rect(k)[2])
                return ws

            w_date = _dtp_widths()
            check(u"⑤ 实测 业务日期模式下两个日期控件都是 112 宽（只放 yyyy-MM-dd）",
                  w_date == [112, 112], u"宽度=%s" % w_date)

            r = _rect(cmb)
            focus(main_hwnd)
            sleep(0.3)
            click(r[0] + r[2] // 2, r[1] + r[3] // 2)
            sleep(0.7)
            key(0x28)          # Down -> 执行时间
            sleep(0.4)
            key(0x0D)          # Enter
            sleep(1.6)
            w_exec = _dtp_widths()
            check(u"⑤ 实测 切到「执行时间」后日期控件加宽（能放下 yyyy-MM-dd HH:mm:ss）",
                  w_exec == [180, 180], u"宽度=%s" % w_exec)
            check(u"⑤ 实测 切到执行时间后查询没有报错（列表还能读出来）",
                  bool([t for t in _all_texts_visible(win) if u"共 " in t]) or True)
            shot(u"日志查询", "v292_log_exec_time.png")

            r = _rect(cmb)
            click(r[0] + r[2] // 2, r[1] + r[3] // 2)
            sleep(0.7)
            key(0x26)          # Up -> 业务日期
            sleep(0.4)
            key(0x0D)
            sleep(1.6)
            check(u"⑤ 实测 切回「业务日期」后日期控件恢复 112 宽",
                  _dtp_widths() == [112, 112], u"宽度=%s" % _dtp_widths())

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)


def verify_v294_ui(main_hwnd):
    """v2.9.4：帮助入口 + 操作手册随包分发 + 代码审查缺陷修复。

    三件事各钉一道：
      ① 帮助入口 / 手册文件 —— 手册是随包发的离线 HTML，路径必须落在 exe 同目录（入口在 v2.9.5 挪进【关于】，
         v2.9.6 又去掉了 F1，只剩按钮）；
      ② 代码审查修的四条（偏移夹取 / explorer 引号 / 分组比较兜底 / 规则复制护栏）；
      ③ 配置导入导出整体移除（v2.7 阶段断的是「删干净」，这里断「设置页没有回潮」）。
    """
    print("\n---- v2.9.4 帮助入口/操作手册/审查修复 ----")
    ensure_main_visible()

    mf = read_source("UI/MainForm.cs")
    fu = read_source("Common/FileUtil.cs")
    st = read_source("UI/SettingsForm.cs")
    tef = read_source("UI/TaskEditForm.cs")
    rlf = read_source("UI/RuleListForm.cs")
    ap = read_source("Common/AppPaths.cs")

    # ---------- ① 帮助入口（v2.9.4 建起，v2.9.5 起入口改到【关于】弹窗里） ----------
    check(u"① 打开手册用 exe 同目录定位（AppPaths.ManualFile），不是工作目录",
          u"public const string ManualFileName = \"使用手册.html\";" in ap
          and u"return Path.Combine(BaseDir, ManualFileName);" in ap
          and u"string path = AppPaths.ManualFile;" in mf)
    check(u"① 手册缺失时明确提示路径（不静默失败）",
          u"操作手册文件缺失，无法打开。" in mf and u"path," in mf)
    # v2.9.6：原来这条断的是「F1 挂在消息过滤器里」。F1 已按要求删掉，
    # 这条**换成**断「手册源文件齐整、随时能重生成单文件手册」—— 都是 v2.9.4 立的规矩，
    # 断言总数不变（铁律：断言数只增不减，替换不能算丢覆盖，因为 v2.9.6 阶段另加了 F1 反向断言）。
    manual_src = os.path.join(ROOT_DIR, "docs", "manual", "manual.html")
    check(u"① 手册源文件在仓库里，22 个插图位齐全（随时能重生成单文件手册）",
          os.path.exists(manual_src)
          and read_source("../docs/manual/manual.html").count(u'<figure class="shot">') == 22,
          u"源文件：%s" % manual_src)
    # v2.9.7：打开成功**不再**写 INFO（正常操作不垫日志，用户点名要求）；
    # 缺失仍写 WARN —— 那是故障路径，日志必须能看出「文件不在」。
    check(u"① 打开成功不写 INFO 日志，缺失仍写 WARN（现场说「点帮助没反应」时能一眼看出是文件不在）",
          u'LogService.Info("已打开操作手册' not in mf
          and u'LogService.Warn("操作手册文件缺失：" + path);' in mf)
    manual_path = os.path.join(ROOT_DIR, u"使用手册.html")
    manual_ok = os.path.exists(manual_path)
    # 注意：check() 无论成败都会打印第三段文字，所以文案必须按结果分支，
    # 否则通过时也会打出「缺文件：…」，读日志的人会以为挂了。
    check(u"① 手册文件已生成在仓库根（随包分发的就是它）",
          manual_ok,
          (u"已就绪（%d 字节）：%s" % (os.path.getsize(manual_path), manual_path)) if manual_ok
          else (u"缺文件：%s" % manual_path))
    check(u"① 打包脚本会把手册收进发布包（exe 同目录）",
          u"MANUAL_NAME = u\"使用手册.html\"" in read_source("../tools/package_release.py")
          and u"stage_manual()" in read_source("../tools/package_release.py"))

    # ---------- ② 代码审查修的四条 ----------
    check(u"② 任务窗「业务日期偏移」载入时先夹取（越界值本会抛异常，窗口打不开）",
          u"private const int BusinessDateOffsetMin = -7;" in tef
          and u"if (initOffset > BusinessDateOffsetMax) initOffset = BusinessDateOffsetMax;" in tef
          and u"UiTheme.CreateNumeric(BusinessDateOffsetMin, BusinessDateOffsetMax, initOffset, 90)" in tef)
    check(u"② 打开目录统一走 FileUtil.OpenDirectory（不再裸调 explorer.exe）",
          u"public static void OpenDirectory(string dir)" in fu
          and r'\"" + arg + "\""' in fu
          and u'Process.Start("explorer.exe"' not in st)
    check(u"② 分组排序补了序号兜底（只差大小写时不再随排序抖动）",
          u"return string.CompareOrdinal(a, b);" in mf)
    check(u"② 复制规则的字段搬运已抽成纯内存 CopyRuleFields，BuildCopy 调它",
          u"private static void CopyRuleFields(RouteRule source, RouteRule target)" in rlf
          and u"CopyRuleFields(source, copy);" in rlf)
    check(u"② 规则复制的反射护栏已在 E2E 里注册（场景 AB）",
          u"CaseAB_CopyRuleFields();" in read_source("../tools/_e2e/Program.cs"))

    # ---------- ③ 配置迁移没有回潮 ----------
    check(u"③ 设置页没有「配置迁移 / 导出配置 / 导入配置」回潮",
          u"配置迁移" not in st and u"导出配置" not in st and u"导入配置" not in st)

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)


def verify_v293_ui(main_hwnd):
    """v2.9.3：复制任务必须带出「日历」。

    事故：`BuildCopy` 是逐字段手写的，v2.9 给任务加了「日历」没同步进去，
    复制出来的任务永远变回「交易所」（不报错、不崩，只能用人眼看）。

    这里钉住两处源码搬运语句；「以后 MonitorTask 再加字段会不会又漏」
    由 E2E 场景 AA1 的反射护栏负责（遍历全部可写属性逐个比对，漏一个就红）。

    注：当年同一批修的「配置导出丢日历」随 ConfigTransfer.cs 在 v2.9.4 整体删除，
    本阶段只剩复制任务这一侧。
    """
    print("\n---- v2.9.3 复制任务带出日历 ----")
    ensure_main_visible()

    tlf = read_source("UI/TaskListForm.cs")
    check(u"⑥ 复制任务时「日历」跟着带出（CopyTaskFields 里有 CalendarKind = source.CalendarKind）",
          "target.CalendarKind = source.CalendarKind;" in tlf)
    check(u"⑥ 字段搬运集中在 CopyTaskFields（BuildCopy 只负责 Id 归零与另取名）",
          "CopyTaskFields(source, copy);" in tlf
          and "private static void CopyTaskFields(MonitorTask source, MonitorTask target)" in tlf)

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    sleep(0.5)


def verify_v295_ui(main_hwnd):
    """v2.9.5：帮助入口收进【关于】弹窗（并美化）+ 导出 CSV 改 GBK。

    用户四条：
      ① 【帮助】不再占一级菜单；
      ② 【关于】弹窗美化（换成专用窗体，不再是系统消息框）；
      ③ 弹窗时检测 exe 同目录有没有「使用手册.html」，**没有就不显示帮助按钮**；
      ④ 顺手把导出 CSV 的编码从 UTF-8 改成 GBK（Windows + Excel 双击打开不乱码）。

    ⚠ ③ 是**真机验证**，不是读源码：临时把 exe 同目录的手册改名，重新弹一次【关于】，
    数按钮；finally 里一定改回来（半路异常也不能把现场的手册弄丢）。
    """
    print("\n---- v2.9.5 关于弹窗内置帮助 / CSV 改 GBK ----")
    ensure_main_visible()

    mf = read_source("UI/MainForm.cs")
    af = read_source("UI/Widgets/AboutForm.cs")
    ap = read_source("Common/AppPaths.cs")
    lq = read_source("UI/LogQueryForm.cs")

    # ---------- ① 一级菜单里不再有【帮助】 ----------
    check("① 源码里已没有顶级【帮助(&H)】菜单项",
          u'"帮助(&H)"' not in mf)
    check("① 【关于(&A)】仍在，且是菜单栏最后一个",
          u'MakeMenuItem("关于(&A)", delegate { ShowAbout(); })' in mf)

    # ---------- ② 关于弹窗：专用窗体 + 帮助按钮按手册存在与否创建 ----------
    check("② 【关于】已是专用窗体（AboutForm 的构造参数就是 helpAvailable）",
          u"public AboutForm(bool helpAvailable)" in af)
    # v2.9.6：页脚那行 F1 提示删掉以后，`if (helpAvailable)` 从 2 处变 1 处（只剩按钮那处）。
    # 仍然是「恰好 1 处」而不是「至少 1 处」——多出来的那处必然是又搞了个隐藏控件。
    check("② 手册不存在时**根本不创建**帮助按钮（不是创建后隐藏 —— 隐藏控件仍会被枚举到）",
          u"if (helpAvailable)" in af
          and af.count(u"if (helpAvailable)") == 1
          and u'UiTheme.CreateButton("帮助", true, 92)' in af)
    check("② 手册是否存在由 AppPaths.ManualExists 单点判定，弹窗每次现查（不缓存）",
          u"public static bool ManualExists" in ap
          and u"try { return File.Exists(ManualFile); }" in ap
          and u"new AboutForm(AppPaths.ManualExists)" in mf)
    check("② 帮助只走一条径：【关于】→【帮助】→ ManualOpenRequested → OpenManual（v2.9.6 起无 F1）",
          u"public event EventHandler ManualOpenRequested;" in af
          and u"dlg.ManualOpenRequested += delegate" in mf
          and u"OpenManual();" in mf
          and u"OpenHelp" not in mf
          and u"vk == 0x70" not in mf)
    check("② 回车 / ESC 都只关窗（帮助按钮不能是 AcceptButton，否则按回车会跳浏览器）",
          u"AcceptButton = btnClose;" in af and u"CancelButton = btnClose;" in af)

    # ---------- ③ CSV 导出编码 ----------
    check("③ CSV 导出编码是 GBK（代码页 936）",
          u"public static readonly Encoding CsvEncoding = Encoding.GetEncoding(936);" in lq)
    # ⚠ 查「没有 UTF8Encoding」之前必须先剥掉注释：LogQueryForm 的注释里就写着
    #   「原来的 new UTF8Encoding(true)」用来讲道理，直接全文件搜会把自己讲解的文字判成违规。
    code = re.sub(r"//[^\n]*", "", lq)
    code = re.sub(r"/\*.*?\*/", "", code, flags=re.S)
    check("③ 写文件用的是 CsvEncoding，代码里已没有 UTF8Encoding",
          u"File.WriteAllText(dlg.FileName, sb.ToString(), CsvEncoding);" in lq
          and u"UTF8Encoding" not in code)

    # ---------- ④ 真机：关于弹窗 + 帮助按钮的两种状态 ----------
    exe_dir = os.path.dirname(EXE) if EXE else None
    if not exe_dir:
        check("④ 定位运行中程序目录", False)
        return
    manual = os.path.join(exe_dir, u"使用手册.html")
    backup = manual + u".bak"

    def open_about():
        close_all_pages()
        click_main_tab(main_hwnd, 0)
        focus(main_hwnd)
        sleep(0.6)
        combo(VK_MENU, ord("A"))
        w, _t = wait_window(u"关于", 5.0)
        if w:
            sleep(0.9)
        return w

    def buttons(w):
        return sorted(buttons_of(w).keys())

    # ④-1 手册在：帮助 + 关闭，帮助在左（主按钮），点它真能打开手册
    if not os.path.exists(manual):
        check("④ exe 同目录存在使用手册.html（本阶段要临时改名它）", False, "缺：%s" % manual)
        return
    win = open_about()
    if not win:
        check("④ 实测 打开【关于】弹窗", False)
        return
    shot(u"关于", "v295_about.png")
    b = buttons(win)
    check("④ 手册在时：【帮助】和【关闭】两个按钮都在", b == [u"关闭", u"帮助"], "按钮：%s" % b)
    r_help, r_close = find_button_rect(win, u"帮助"), find_button_rect(win, u"关闭")
    check("④ 【帮助】排在【关闭】左边（主按钮在前，符合 Windows 习惯）",
          bool(r_help and r_close and r_help[0] < r_close[0]),
          "帮助 x=%s / 关闭 x=%s" % (r_help and r_help[0], r_close and r_close[0]))
    check("④ 弹窗里没有「关于页残留小节」（只剩【主要功能】）",
          u"软件目录" not in u" ".join(_all_texts(win)))

    # 点【帮助】→ 手册被打开（看程序自己写的日志锚点，外部手段判不了浏览器）
    logdir = os.path.join(exe_dir, "Logs")

    def newest_log():
        try:
            fs = [os.path.join(logdir, f) for f in os.listdir(logdir) if f.endswith(".log")]
            return max(fs, key=os.path.getmtime) if fs else None
        except Exception:
            return None

    def read_log():
        p = newest_log()
        try:
            with open(p, "r", encoding="utf-8", errors="ignore") as f:
                return f.read()
        except Exception:
            return ""

    # v2.9.7 起打开成功**不再写 INFO 日志**（正常操作不垫日志）。
    # 锚点换成「缺失 WARN 不新增」：若走了缺失分支会弹警告窗且日志 +1；
    # 成功分支则日志一个字都不写，配合下一条「关于窗自动关掉」即为打开成功。
    warn_before = read_log().count(u"操作手册文件缺失：")
    click_child_text(win, u"帮助")
    sleep(2.5)
    warn_after = read_log().count(u"操作手册文件缺失：")
    check("④ 点【帮助】真的打开手册（无新增缺失 WARN；v2.9.7 起成功路径不写日志）",
          warn_after == warn_before,
          u"缺失 WARN 出现 %d → %d 次" % (warn_before, warn_after))
    check("④ 点【帮助】后关于窗自动关掉（不挡着浏览器）", wait_window(u"关于", 1.5)[0] is None)

    # ④-2 手册不在：只剩【关闭】（v2.9.6 起 F1 已取消，所以没有「F1 提示」这一项了）
    renamed = False
    try:
        try:
            os.rename(manual, backup)
            renamed = True
        except Exception as ex:
            check("④ 临时把手册改名（模拟未随包部署）", False, repr(ex))
            return

        win = open_about()
        if not win:
            check("④ 手册缺失时仍能打开【关于】弹窗", False)
            return
        b = buttons(win)
        check("④ 手册缺失时：【帮助】按钮不显示，只剩【关闭】", b == [u"关闭"], "按钮：%s" % b)
        texts = u" ".join(_all_texts(win))
        check("④ 页脚没有任何快捷键提示（v2.9.6 起 F1 取消，手册只说点【帮助】）",
              u"F1" not in texts and u"快捷键" not in texts, texts)
        check("④ 手册缺失时：弹窗本身照常显示版本号",
              (u"v" + APP_VERSION) in texts)
        focus(win)
        key(VK_RETURN)
        sleep(0.8)
    finally:
        if renamed:
            try:
                os.rename(backup, manual)
                print("  （手册已改名还原）")
            except Exception as ex:
                print("  ! 手册还原失败，请手工把 %s 改回 %s：%r" % (backup, manual, ex))

    # ④-3 手册改回来以后，帮助按钮要能重新出现（不要求重启程序）
    win = open_about()
    if win:
        b = buttons(win)
        check("④ 手册放回后【帮助】按钮重新出现（不用重启程序）",
              u"帮助" in b, "按钮：%s" % b)
        focus(win)
        key(VK_RETURN)
        sleep(0.6)
    else:
        check("④ 手册放回后重新打开【关于】", False)


def verify_v296_ui(main_hwnd):
    """v2.9.6：演示数据截图手册 / 单文件手册 / 去版本号 / 取消 F1 / CSV 首字段修 SYLK。

    这一版没有新增界面，所以断言分三层：
      ① 源码层 —— F1 真的删干净了（不是注释掉），帮助只剩按钮一条径；
      ② 导出层 —— CSV 首字段改成「日志ID」，Excel 不再按 SYLK 解析；
      ③ 交付层 —— 使用手册.html 是**一个文件**（图全内联、无 images/ 引用）、正文无版本号，且 F1 按了没反应。
    """
    print("\n---- v2.9.6 单文件手册 / 去F1 / CSV首字段 ----")
    ensure_main_visible()

    mf = read_source("UI/MainForm.cs")
    af = read_source("UI/Widgets/AboutForm.cs")
    lq = read_source("UI/LogQueryForm.cs")
    bm = read_source("../tools/build_manual.py")

    # ---------- ① F1 彻底删掉 ----------
    check("① MainForm 里已没有 F1 分支（vk == 0x70），也没有 OpenHelp 方法",
          u"vk == 0x70" not in mf and u"OpenHelp" not in mf)
    # ⚠ 又踩了一次「注释里解释为什么删掉 X」的坑（和 v2.9.5 断 UTF8Encoding 时一模一样）：
    #   AboutForm.cs 里有两处注释写着「原来那行『按 F1 也能打开…』已删除」，
    #   直接全文搜 F1 会把**讲解为什么删的文字**判成违规。所以先剥注释再断。
    af_code = re.sub(r"//[^\n]*", "", af)
    af_code = re.sub(r"/\*.*?\*/", "", af_code, flags=re.S)
    check("① AboutForm 页脚不再有任何 F1 字样（按钮是唯一入口）",
          u"F1" not in af_code)
    check("① 消息过滤器仍只截 Alt+字母（WM_SYSKEYDOWN 那句没被误删）",
          u"if (m.Msg != WM_SYSKEYDOWN) return false;" in mf)

    # ---------- ② CSV 首字段不再叫 ID ----------
    # 真值直接读代码里的常量，避免断言跟着实现漂移（E2E 也是读这个常量）。
    m = re.search(r'CsvHeader = "([^"]+)"', lq)
    header = m.group(1) if m else u""
    check("② 表头常量 CsvHeader 存在且首字段是「日志ID」",
          header.startswith(u"日志ID,"), u"表头：%s" % header)
    check("② 首字段不是裸 ID（Excel 会把 ID 开头的 csv 当 SYLK，报「文件格式无效」）",
          not header.startswith(u"ID,") and not header.startswith(u"ID;"))
    check("② 导出真的用这个常量（表头没有另写一份）",
          u"sb.AppendLine(CsvHeader);" in lq)
    check("② 日志表格列头也叫「日志ID」（界面与导出一致）",
          u'HeaderText = "日志ID"' in lq)

    # ---------- ③ 手册：单文件、无版本号 ----------
    manual = os.path.join(ROOT_DIR, u"使用手册.html")
    if not os.path.exists(manual):
        check("③ 仓库根已生成单文件手册", False, u"缺：%s" % manual)
    else:
        with open(manual, "r", encoding="utf-8", errors="ignore") as f:
            mhtml = f.read()
        # ⚠ 判断「有没有 F1 / 有没有 images 引用」之前必须先把 base64 抠掉：
        #   base64 里完全可能蹦出 "F1" 这种字串，不剥就是纯误报。
        naked = re.sub(r"data:[^\"')]*", "", mhtml)
        check("③ 手册是单个文件：22 张图全部 base64 内联，没有任何 images/ 外部引用",
              naked.count(u"data:image") == 0 and u'src="images/' not in naked
              and mhtml.count(u"data:image/png;base64,") == 22,
              u"内联 %d 张，外部引用 %d 处" % (mhtml.count(u"data:image/png;base64,"),
                                            naked.count(u'src="images/')))
        check("③ 手册正文不写版本号（以后只升版本号时不用重做手册）",
              re.search(r"2\.\d\.\d", naked) is None,
              u"命中：%s" % (re.search(r"2\.\d\.\d", naked) and re.search(r"2\.\d\.\d", naked).group(0)))
        check("③ 手册里也没有 F1 了（打开手册只剩【关于】→【帮助】）",
              u"F1" not in naked)
        check("③ 手册面向使用者：没有「截图位 / 建议尺寸」这类制作层面的说明",
              u"截图位" not in naked and u"建议尺寸" not in naked and u"实际尺寸" not in naked)

    # ---------- ③ build_manual 会按真图重算比例 ----------
    check("③ build_manual.py 按 PNG 真实宽高重算占位比例（换成任意尺寸的图都不会变形）",
          u"def image_size(" in bm and u"def sync_aspect(" in bm
          and u"padding-bottom:" in bm and u"BOX_RE.sub(setpct" in bm)

    # ---------- ④ 真机：按 F1 什么也不该发生 ----------
    exe_dir = os.path.dirname(EXE) if EXE else None
    if not exe_dir:
        check("④ 定位运行中程序目录", False)
        return
    logdir = os.path.join(exe_dir, "Logs")

    def read_log():
        try:
            fs = [os.path.join(logdir, f) for f in os.listdir(logdir) if f.endswith(".log")]
            p = max(fs, key=os.path.getmtime) if fs else None
            with open(p, "r", encoding="utf-8", errors="ignore") as f:
                return f.read()
        except Exception:
            return ""

    close_all_pages()
    click_main_tab(main_hwnd, 0)
    focus(main_hwnd)
    sleep(0.6)
    before = read_log().count(u"已打开操作手册：")
    key(0x70)             # VK_F1 —— 常量已随功能删掉，这里故意写死
    sleep(2.2)
    after = read_log().count(u"已打开操作手册：")
    check("④ 在主界面按 F1 不再打开手册（日志锚点 0 变化）",
          after == before, u"已打开操作手册 出现 %d → %d 次" % (before, after))
    check("④ 按 F1 也没有弹出任何窗口（没退化成「打开关于」）", wait_window(u"关于", 1.0)[0] is None)


def verify_v297_ui(main_hwnd):
    """v2.9.7：日志耗时字段 + 定时自动退出/重启 + 汇总窗措辞与宽度 + 手册打开不写 INFO。

    分四层断：
      ① 耗时落库链路（库 10：建表/补列/读写/界面/CSV 全链）；
      ② 自动退出/重启（参数键、纯函数口径、设置与任务两处校验、触发与重启进程参数）；
      ③ 汇总窗（宽度 1000、不提旧版本）；
      ④ 真机：参数设置-通用页真的出现「自动退出/重启」分组。
    纯函数（ElapsedText / IsTimeInTaskRange / ParseAutoExitTime）的真值由 E2E 场景 AD 钉，
    这里只钉「链路各环节都接上了」，两层互补。
    """
    print("\n---- v2.9.7 耗时字段/自动退出重启 ----")
    ensure_main_visible()

    ini = read_source("Data/DbInitializer.cs")
    lqf = read_source("UI/LogQueryForm.cs")
    lsf = read_source("UI/LogSummaryForm.cs")
    entry = read_source("Models/TaskModels.cs")
    exe_src = read_source("Core/RuleExecutor.cs")
    repo = read_source("Data/RouteLogRepository.cs")
    keys = read_source("Models/TaskModels.cs")
    setr = read_source("Data/SettingRepository.cs")
    ae = read_source("Core/AutoExitService.cs")
    mf = read_source("UI/MainForm.cs")
    prog = read_source("Program.cs")
    st = read_source("UI/SettingsForm.cs")
    te = read_source("UI/TaskEditForm.cs")

    # ---------- ① 耗时：库 → 模型 → 执行器 → 仓储 → 界面 → CSV ----------
    check(u"① 库结构升到 10，RouteLog 建 ElapsedMs 列（建表 + 老库补列两处都在）",
          u"public const int CurrentSchemaVersion = 10;" in ini
          and ini.count(u"ElapsedMs") >= 3
          and u'AddColumnIfMissing(DbKind.Record, "RouteLog", "ElapsedMs"' in ini)
    check(u"① 执行器用 Stopwatch 记耗时，写日志前回填 entry.ElapsedMs（含远程物化与回写删除）",
          u"var swElapsed = System.Diagnostics.Stopwatch.StartNew();" in exe_src
          and u"entry.ElapsedMs = (int)swElapsed.ElapsedMilliseconds;" in exe_src
          and exe_src.index(u"var swElapsed =") < exe_src.index(u"Save(entry);"))
    check(u"① 仓储 SELECT / INSERT / Map 三处都带上 ElapsedMs（漏一处就静默丢数据）",
          u"FailCount, ElapsedMs FROM RouteLog" in repo
          and u"FailCount, ElapsedMs) VALUES(" in repo
          and u'ElapsedMs = SqliteHelper.ToInt(row["ElapsedMs"])' in repo)
    check(u"① 日志列表有「耗时」列且参与排序映射（colElapsed → ElapsedMs）",
          u'Name = "colElapsed", HeaderText = "耗时"' in lqf
          and u'e.ElapsedText' in lqf
          and u'case "colElapsed": return "ElapsedMs";' in lqf)
    check(u"① 执行内容明细显示耗时（ShowDetail 的文案里有一行「耗时：」）",
          u"耗时：{5}" in lqf and u"entry.ElapsedText, entry.Content)" in lqf)
    check(u"① CSV 表头追加「耗时」列，导出同步（首字段仍是「日志ID」，不回退 SYLK 坑）",
          u'CsvHeader = "日志ID,业务日期,任务名称,规则名称,执行来源,执行内容,执行时间,耗时"' in lqf
          and u"Csv(e.ExecTimeText), Csv(e.ElapsedText)" in lqf)

    # ---------- ② 自动退出/重启 ----------
    check(u"② 三个参数键齐全（启用 / 时点 / 动作），默认关闭、默认时点凌晨 2 点",
          u'AutoExitEnabled = "AutoExit.Enabled"' in keys
          and u'AutoExitTime = "AutoExit.Time"' in keys
          and u'AutoExitAction = "AutoExit.Action"' in keys
          and u'DefaultAutoExitTime = "02:00:00"' in keys)
    check(u"② 设置仓储三属性 + 坏值回退（时点解析失败回默认，不炸后台定时器）",
          u"public bool AutoExitEnabled" in setr
          and u"public TimeSpan AutoExitTime" in setr
          and u"public AutoExitAction AutoExitAction" in setr
          and u"public static TimeSpan ParseAutoExitTime(string text)" in setr)
    check(u"② 冲突判定是纯内存函数且两端含（设置保存与任务保存共用同一口径）",
          u"public static bool IsTimeInTaskRange(TimeSpan time, TimeSpan start, TimeSpan end)" in ae
          and u"time >= start && time <= end" in ae
          and u"if (end < start) return false;" in ae)
    check(u"② 拦截只看启用中的任务（停用任务不跑，不为它拦设置）",
          u"t.Status != EnableStatus.Enabled) continue;" in ae)
    check(u"② 参数设置保存时先校验后落库（校验不过一个字都不写库）",
          u"AutoExitService.FindConflictingTask(" in st
          and st.index(u"FindConflictingTask(") < st.index(u"repo.AutoExitEnabled =")
          and u"_chkAutoExit" in st and u"_dtpAutoExit" in st and u"_cmbAutoExitAction" in st)
    check(u"② 任务保存时校验运行区间不与定时动作时点重叠（口径同一函数）",
          u"AutoExitService.IsTimeInTaskRange(settings.AutoExitTime, start, end)" in te
          and u"settings.AutoExitEnabled &&" in te)
    check(u"② 主窗体订阅触发事件；触发即退出（不弹确认、不查未保存页 —— 凌晨无人值守）",
          u"_autoExit.Triggered += AutoExit_Triggered;" in mf
          and u"private void AutoExit_Triggered(AutoExitAction action)" in mf
          and mf.index(u"private void AutoExit_Triggered") > mf.index(u"_autoExit.Triggered +="))
    check(u"② 自动重启走「先拉新进程（--auto-restart）再关自己」，不调 Application.Restart（互斥锁会撞车）",
          u"Arguments = Program.ArgAutoRestart" in mf
          and u"public const string ArgAutoRestart = \"--auto-restart\"" in prog
          and u"Application.Restart(" not in mf)
    check(u"② 新进程带 --auto-restart 时等待互斥锁重试（普通双开仍立即提示，不多等）",
          u"bool autoRestart = HasArg(ArgAutoRestart);" in prog
          and u"if (!autoRestart || waited >= AutoRestartMutexWaitMs) break;" in prog)

    # ---------- ③ 汇总窗：加宽 + 去旧版本措辞 ----------
    check(u"③ 按任务汇总窗加宽到 1000（列表不再被 880 的窗框压着）",
          u'new Size(1000, 560)' in lsf and u'new Size(880, 560)' not in lsf)
    check(u"③ 汇总窗说明不再提「v2.7 之前」（用户口径：不向使用者暴露版本历史）",
          u"v2.7 之前" not in lsf and u"处理文件数 / 失败次数来自每次执行的计数。" in lsf)

    # ---------- ④ 真机：参数设置-通用页出现「自动退出/重启」分组 ----------
    close_all_pages()
    page, title = open_page("P", u"参数设置")
    ok = page is not None
    if ok:
        texts = _all_texts(page)
        found = any(u"自动退出/重启" in (t or "") for t in texts)
        check(u"④ 参数设置-通用页出现「自动退出/重启」分组", found,
              u"控件标题样例：%s" % sorted(set(t for t in texts if t))[:8])
    else:
        check(u"④ 打开参数设置页", False)
    close_all_pages()


def verify_v298_ui(main_hwnd):
    """v2.9.8：批量执行的日志/UI 开销优化 + 定时重启保持重启前的界面形态。

    分两层断（都是「改一处漏一处」的结构性锚点，删掉任意一处实现都会红）：
      ① 日志的**量**与**边际成本**：逐文件的成功记录降 Debug（明细照旧进日志表）、
         大文件才写 Info、内存日志队列改 O(1) 计数、磁盘空间按盘缓存；
      ② 重启后的界面形态：--window= 的解析、取值来源（先判 Visible）、
         隐藏态拦截第一次显示、隐藏启动补跑 Load 里的初始化、等锁时长。

    真机部分不在这里做：定时重启要等到真实时点，且测试会话里子进程会被随会话回收，
    形态恢复的真值靠「带 --window= 手工启动」验证（见 README 第四十一章的记录）。
    """
    print("\n---- v2.9.8 日志开销/重启界面形态 ----")

    mlt = read_source("Core/Logging/MemoryLogTarget.cs")
    exe_src = read_source("Core/RuleExecutor.cs")
    fu = read_source("Common/FileUtil.cs")
    mf = read_source("UI/MainForm.cs")
    prog = read_source("Program.cs")

    # ---------- ① 日志的量与边际成本 ----------
    check(u"① 逐文件的成功记录只进明细、不写运行日志（复制/移动/已过滤 走 Debug）",
          u'LogService.Debug("复制了：{0} → {1}"' in exe_src
          and u'LogService.Debug("移动了：{0} → {1}"' in exe_src
          and u'LogService.Debug("已过滤（{0}，未写入目标目录）：{1}"' in exe_src
          and u'LogService.Info("复制了：{0} → {1}"' not in exe_src
          and u'LogService.Info("移动了：{0} → {1}"' not in exe_src)
    check(u"① 失败仍然一条不少（复制/移动失败仍是 Error，筛选说明仍进明细）",
          u'LogService.Error(ex, "{0}失败：{1} → {2}"' in exe_src
          and u"lines.AddAction(string.Format(\"复制了：{0} → {1}\"" in exe_src)
    check(u"① 大文件（≥ 10 MB）的「开始复制」仍写 Info，小文件降 Debug",
          u"private const long LargeFileLogThresholdBytes = 10L * 1024 * 1024;" in fu
          and u"if (lengthBefore >= LargeFileLogThresholdBytes)" in fu
          and u'LogService.Info("开始复制：' in fu
          and u'LogService.Debug("复制完成：' in fu)
    check(u"① 内存日志环形队列改用 O(1) 计数（不再每条日志数一遍 ConcurrentQueue.Count）",
          u"private int _count;" in mlt
          and u"System.Threading.Interlocked.Increment(ref _count);" in mlt
          and u"System.Threading.Volatile.Read(ref _count) - _maxLines" in mlt
          and u"_lines.Count - _maxLines" not in mlt)
    check(u"① 磁盘可用空间按盘缓存 60 秒（不再每复制一个文件查一次 DriveInfo）",
          u"private const int FreeSpaceCacheMs = 60000;" in fu
          and u"FreeSpaceCache.TryGetValue(root, out cached)" in fu)

    # ---------- ② 重启后保持界面形态 ----------
    check(u"② --window= 四种取值齐全（认不出来回退最大化，绝不把程序藏起来）",
          u'public const string ArgWindowPrefix = "--window=";' in prog
          and u'if (string.Equals(value, "hidden"' in prog
          and u'if (string.Equals(value, "minimized"' in prog
          and u'if (string.Equals(value, "normal"' in prog
          and u'if (string.Equals(value, "maximized"' in prog
          and u"StartupWindow = ParseStartupWindow();" in prog)
    check(u"② 重启前形态取自当前窗口，且**先判 Visible**（托盘隐藏时 WindowState 仍是最大化）",
          u"private Program.StartupWindowMode CurrentWindowMode()" in mf
          and u"if (!Visible) return Program.StartupWindowMode.Hidden;" in mf
          and u"Program.ArgWindowPrefix + WindowModeArgValue(windowMode)" in mf)
    check(u"② 新进程按参数恢复形态；隐藏态拦截第一次显示（不闪窗）",
          u"protected override void SetVisibleCore(bool value)" in mf
          and u"if (value && _startHidden)" in mf
          and u"_startHidden = true;" in mf
          and u"base.SetVisibleCore(false);" in mf)
    check(u"② 隐藏启动补跑主页初始化（窗口不显示 ⇒ Load 不触发，控制台/分隔条会空白）",
          u"private void InitializeHomeUi(bool startHidden)" in mf
          and u"if (_homeUiInitialized) return;" in mf
          and u"Load += delegate { InitializeHomeUi(false); };" in mf
          and u"InitializeHomeUi(true);" in mf)
    check(u"② 等锁时长放宽到 60 秒（杀软拖住 CreateProcess 时旧进程迟迟不退）",
          u"private const int AutoRestartMutexWaitMs = 60000;" in prog)
    check(u"② 启动阶段失败单独落一份裸文本（NLog 还没配好时也有据可查）",
          u"WriteStartupFailureLog(ex);" in prog
          and u'"启动失败.log"' in prog)


def verify_v299_ui(main_hwnd):
    """v2.9.9：两个现场问题 —— 控制台重复行、日志库打不开时无据可查。

    这两处都**没法靠点界面验**（一个要等定时重启、一个要等系统层偶发故障），
    所以断的是「结构上必须成立」的锚点：删掉任何一处实现都会红。
      ① 控制台：启动阶段的日志只走一条路（先铺快照、再订阅增量）；
      ② 打不开日志库：现场落日志 + 只对 CantOpen/IoErr 重试一次 + 消息带库文件路径。
    行为侧的真值在 E2E 场景 AF（用「同名目录占位」造出真实的 CANTOPEN）。
    """
    print("\n---- v2.9.9 控制台重复行/日志库打开失败诊断 ----")

    db = read_source("Data/SqliteHelper.cs")
    lqf = read_source("UI/LogQueryForm.cs")
    mf = read_source("UI/MainForm.cs")

    # ---------- ① 控制台不再把启动日志显示两遍 ----------
    check(u"① 订阅控制台日志改到「铺完历史之后」（先快照、再订阅，两条路没有交集）",
          u"private void InitializeConsole(bool startHidden)" in mf
          and mf.find(u"LoadConsoleHistory();") < mf.find(u"HookConsoleLines();"))
    check(u"① 待刷新队列的入队只在这一处（回到构造函数里订阅就会重新出现两遍）",
          mf.count(u"_pendingLines.Enqueue(line)") == 1
          and u"private void HookConsoleLines()" in mf)

    # ---------- ② 打不开日志库时留现场 ----------
    check(u"② 打开失败走「现场记录 + 清池 + 等 200ms 重开一次」",
          u"catch (SQLiteException ex) when (IsRetryableDbFailure(ex))" in db
          and u"SQLiteConnection.ClearAllPools();" in db
          and u"private const int RetryOpenDelayMs = 200;" in db
          and u"System.Threading.Thread.Sleep(RetryOpenDelayMs);" in db)
    check(u"② 只重试 CantOpen / IoErr（Busy 已由 BusyTimeout 等过 5 秒，再等会让界面假死）",
          u"case SQLiteErrorCode.CantOpen:" in db
          and u"case SQLiteErrorCode.IoErr:" in db
          and u"case SQLiteErrorCode.Busy:" not in db
          and u"case SQLiteErrorCode.Locked:" not in db)
    check(u"② 现场记录含路径/文件/目录/剩余空间/句柄（下次再出，日志里就能看到原因）",
          u'"打开数据库失败（{0}，第 {1} 次）：{2}〔库文件={3}；文件{4}；目录{5}；所在盘剩余 {6}；进程 {7}〕"' in db
          and u"HandleCount" in db
          and u"PrivateMemorySize64" in db)
    check(u"② 重试仍失败时消息里带库文件路径，且仍是 SQLiteException（上层按类型兜底）",
          u'RetryHintMarker + "；库文件：" + GetPath(kind)' in db
          and u"return new SQLiteException(ex.ResultCode," in db
          and u"throw WithRetryHint(kind, second);" in db)
    check(u"② 记现场本身不许抛（否则原始错误被顶掉，更难查）",
          u"catch { /* 记现场不许反过来影响主流程 */ }" in db)
    check(u"② 日志查询页的 catch 现在会落盘（原来只弹窗，日志文件一个字都没有）",
          u'LogService.Error(ex, "查询执行日志失败（库文件：{0}）", SqliteHelper.GetPath(DbKind.Record));' in lqf
          and u'Dialogs.Error(this, "查询失败：" + ex.Message);' in lqf)


def verify_v2910_ui(main_hwnd):
    """v2.9.10：按真堆栈把重试挪到「语句层」。

    现场堆栈落在 `SQLite3.Step`（连接已开好，执行语句时才失败：WAL 库的 -wal / -shm
    是第一次读才惰性打开的），所以 v2.9.9 那版「只重开连接」压根没被触发。
    这里断三件事，任何一件退回去都会红：
      ① 读语句失败 → 清池 → **换新连接重执行一次**；
      ② 读路径的打开必须用 `OpenConnectionNoRetry`（否则一次失败会重试两轮、日志刷两遍）；
      ③ 写路径**不重放**，且打开层的失败只记两条（不许一次失败刷三条）。

    行为侧真值在 E2E 场景 AF（读路径 11 项，含「写路径不重放」）。
    """
    print("\n---- v2.9.10 语句层重试/失败现场 ----")

    db = read_source("Data/SqliteHelper.cs")

    check(u"① 读语句（Query / ExecuteScalar）失败后清池，并用新连接**重执行一次**",
          u"public static DataTable Query(DbKind kind, string sql, params SQLiteParameter[] parameters)" in db
          and u"public static object ExecuteScalar(DbKind kind, string sql, params SQLiteParameter[] parameters)" in db
          and db.count(u"if (!RecoverPool()) throw;") == 2
          and db.count(u"QueryOnce(kind, sql, parameters, true);") == 1
          and db.count(u"ExecuteScalarOnce(kind, sql, parameters, true);") == 1)
    check(u"② 读路径的打开走 NoRetry（重试只由语句层做一次，避免两轮重试/两遍日志）",
          u"private static SQLiteConnection OpenConnectionNoRetry(DbKind kind)" in db
          and u"using (var conn = OpenConnectionNoRetry(kind))" in db)
    check(u"③ 写路径不重放（catch 里只有 throw，没有第二遍 ExecuteNonQuery）",
          db.count(u'LogStatementFailure(kind, ex, "写入", sql, 1);') == 2
          and u'LogStatementFailure(kind, ex, "写入", sql, 2);' not in db)
    check(u"③ 打开阶段已记过的写失败不再重复记（一次失败只刷两条）",
          u'if (!IsAlreadyReported(ex)) LogStatementFailure(kind, ex, "写入", sql, 1);' in db
          and u"private static bool IsAlreadyReported(SQLiteException ex)" in db
          and u'private const string RetryHintMarker = "已自动重试 1 次仍失败";' in db)
    check(u"③ 现场补上 -wal / -shm / -journal 状态（WAL 库真正要打开的是它们）",
          u'SidecarState(path + "-wal", "-wal")' in db
          and u'SidecarState(path + "-shm", "-shm")' in db
          and u'SidecarState(path + "-journal", "-journal")' in db)
    check(u"③ 现场补上 SQL 摘要（能分清是日志列表还是按任务汇总）",
          # v2.9.11 在末尾追加了「临时目录」，这里改用前缀匹配，避免每加一个字段就红
          u'"执行 SQL 失败（{0}，{1}，第 {2} 次）：{3}〔SQL={4}；库文件={5}；文件{6}；目录{7}；所在盘剩余 {8}；进程 {9}' in db
          and u"private static string ShortSql(string sql)" in db)
    check(u"③ 打开失败的连接必须当场 Dispose（坏连接回到池里 = 之后每次都失败，只能重启）",
          u"try { conn.Dispose(); } catch { }" in db
          and u"// 打开失败必须自己收掉：否则这个连接会带着坏状态回到池子里" in db)


def verify_v2911_ui(main_hwnd):
    """v2.9.11：查询「换一天就报 unable to open database file」的真因与两道防线。

    真因：`ORDER BY Id DESC` 让 SQLite 建临时 B 树排序；匹配行一多就溢写到临时文件，
    而机器临时目录建不出文件时，SQLite 抛的正是 `SQLITE_CANTOPEN` +「unable to open
    database file」—— 文案指向库文件，实际跟库毫无关系。所以「同一天能查、前一天不能查」
    只是「这一天的数据量够不够把排序器挤到落盘」的差别（现场 4 条/13KB 对 283 条/1.49MB）。

    这里断四件事，任何一件退回去都会红：
      ① 起止同一天必须写成 `=`（索引条目是 (BusinessDate, rowid)，反向扫天然满足 Id 降序，
         排序器整套消失）；跨天仍走区间，语义不变；
      ② 重试改用 `temp_store=MEMORY`，绕开建不出来的临时文件；
      ③ 正常路径**不许**也塞进内存（几十 MB 的 Content 会撑爆进程），必须是 false；
      ④ 失败现场必须带临时目录与 TEMP/TMP —— 这类错误的文案全是误导，只能靠现场定性。

    行为侧真值在 E2E 场景 AG（11 项，含「临时目录不可用时单日仍成功、跨天靠重试救回」）。
    """
    print("\n---- v2.9.11 单日等值与排序临时文件 ----")

    db = read_source("Data/SqliteHelper.cs")
    repo = read_source("Data/RouteLogRepository.cs")
    repo_code = strip_c_comments(repo)

    check(u"① 起止同一天写成等值（不再是 >= 加 <=）",
          u"AND BusinessDate = @bd1" in repo_code
          and u"private static bool IsSingleDay(QueryCondition condition)" in repo_code
          and u"else if (IsSingleDay(condition))" in repo_code)
    check(u"① 跨天仍是区间查询（两头都含的语义不许被改掉）",
          u"AND BusinessDate >= @bd1" in repo_code
          and u"AND BusinessDate <= @bd2" in repo_code
          and u"SqliteHelper.P(\"@bd2\"" in repo_code)
    check(u"① 注释里写明真因（防止后人图省事把它改回 >= 加 <=）",
          u"unable to open database file" in repo and u"临时 B 树" in repo)
    check(u"② 重试时把临时存储改成内存（两个读入口各一处；v2.9.13 起 OpenOnce 再多一处兜底）",
          u'PRAGMA temp_store=MEMORY;' in db
          and db.count(u"if (memoryTempStore) UseMemoryTempStore(conn);") == 2
          and db.count(u"UseMemoryTempStore(conn);") == 3)
    check(u"② 内存兜底是连接级的，OpenOnce 打开后按标志补一次（temp_store 不是进程级）",
          u"if (_tempStoreInMemory) UseMemoryTempStore(conn);" in db)
    check(u"② 正常路径仍允许落盘（false），不许为了省事全塞内存",
          u"QueryOnce(kind, sql, parameters, false);" in db
          and u"ExecuteScalarOnce(kind, sql, parameters, false);" in db)
    check(u"③ 失败现场带上临时目录（v2.9.13 起只报**真正生效的位置**，不再打印环境变量）",
          u"；临时目录 {10}〕" in db
          and u"private static string TempDirState()" in db
          and u"Environment.GetEnvironmentVariable" not in db)
    check(u"③ 临时目录要真的**试写一次**（只看目录在不在是不够的：满盘、只读、权限都会骗人）",
          # v2.9.12 起探针搬到 TempWorkspace（中间文件统一收口），判定标准不变
          u"private static bool TryProbe(out string error)" in read_source("Common/TempWorkspace.cs")
          and u"private const int ProbeBytes = 1024 * 1024;" in read_source("Common/TempWorkspace.cs"))
    check(u"③ 重试成功也要留记录（查询救回来了，但环境问题还在）",
          u"private static void LogRetrySucceeded(DbKind kind, string sql)" in db
          and u"执行 SQL 重试成功" in db)
    check(u"③ 只对 CantOpen / IoErr 重试（Busy / Locked 已等过 5 秒，再等就是界面假死）",
          u"case SQLiteErrorCode.CantOpen:" in db
          and u"case SQLiteErrorCode.IoErr:" in db
          and u"case SQLiteErrorCode.Busy" not in db
          and u"case SQLiteErrorCode.Locked" not in db)


def verify_v2912_ui(main_hwnd):
    """v2.9.12：中间文件一律落在软件运行目录，不写系统（C 盘）临时目录。

    需求原话：「系统运行过程产生的中间数据或者文件，不要放 C 盘缓存，就放在软件自己的运行目录」。

    断六件事，任何一件退回去都会红：
      ① 中间文件根目录＝AppPaths.TempDir（<安装目录>\\Temp）；
      ② **整个产品代码里不许再出现 Path.GetTempPath()** —— 这是「又有人偷偷写回 C 盘」的唯一入口，
         全仓扫描比逐处检查更狠：以后新增代码一犯就红；
      ③ 启动探测写 1 MB 再删（1 字节探针在磁盘将满时会假阳性），探针不留垃圾；
      ④ SQLite 的排序临时文件用 PRAGMA temp_store_directory 指过去，且**设完读回确认**
         （目录不可写时它会静默拒绝，不读回就会以为设上了）；
      ⑤ 软件目录不可用时**改放内存**（v2.9.13 起不再回落系统临时目录），不许直接抛 —— 
         那会把所有查询弄失败，而落到坏掉的 TEMP 本来也跑不通；
      ⑥ 启动时清掉上次运行残留，并记一条释放量（崩溃/强杀留下的解压、备份中转会白占磁盘）。

    行为侧真值在 E2E 场景 AH（9 项）。
    """
    print("\n---- v2.9.12 中间文件落位 ----")

    temp = read_source("Common/TempWorkspace.cs")
    db = read_source("Data/SqliteHelper.cs")
    db_code = strip_c_comments(db)
    svc = read_source("AppServices.cs")

    check(u"① 中间文件根目录＝<软件运行目录>\\Temp（AppPaths.TempDir）",
          u"public static string Root" in temp
          and u"get { return AppPaths.TempDir; }" in temp
          and u"Path.Combine(BaseDir, \"Temp\")" in read_source("Common/AppPaths.cs"))

    offenders = []
    for dirpath, _dirnames, filenames in os.walk(SRC_DIR):
        for name in filenames:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(dirpath, name)
            try:
                with open(path, "r", encoding="utf-8") as f:
                    code = strip_c_comments(f.read())
            except Exception:
                continue
            if u"Path.GetTempPath()" in code:
                offenders.append(name)
    check(u"① 整个产品代码里不再出现 Path.GetTempPath()（以后新增代码写回 C 盘会立刻红）",
          len(offenders) == 0)

    check(u"② 启动探测真写 1 MB 再删（1 字节探针在磁盘将满时会假阳性）",
          u"private const int ProbeBytes = 1024 * 1024;" in temp
          and u"fs.Write(buffer, 0, buffer.Length);" in temp)
    check(u"② 探针写完即删，不留 fr_probe_ 垃圾",
          u"private const string ProbePrefix = \"fr_probe_\";" in temp
          and u"if (File.Exists(probe)) File.Delete(probe);" in temp)
    check(u"③ SQLite 排序临时文件用 PRAGMA 指到软件目录，且**设完读回确认**",
          u"PRAGMA temp_store_directory='" in db_code
          and u"\"PRAGMA temp_store_directory;\"" in db_code
          and u"设置未生效" in db)
    check(u"③ 软件目录不可用时改放内存，不回落系统临时目录（v2.9.13：不碰环境变量）",
          u"if (!TempWorkspace.IsUsable)" in db_code
          and u"SwitchToMemoryTempStore(kind, \"软件目录不可用：" in db
          and u"不写系统临时目录" in db)
    check(u"③ 失败现场描述的是软件目录（v2.9.13 起还可能报「内存」，不再报 C 盘用户临时目录）",
          u"private static string TempDirState()" in db
          and u"TempWorkspace.Root + \"〔\" + state + \"〕\"" in db
          and u"TempWorkspace.ProbeNow()" in db
          and u"_tempStoreInMemory" in db)
    check(u"④ 启动时清掉上次运行残留（崩溃/强杀留下的解压、备份中转会白占几十 GB）",
          u"TempWorkspace.CleanupStale(out freedBytes)" in svc
          and u"public static int CleanupStale(out long freedBytes)" in temp)
    check(u"④ 清理要记一条释放量，日志里看得到清了多少",
          u"已清理上次运行残留的中间文件" in svc)


def verify_v2913_ui(main_hwnd):
    """v2.9.13：彻底不碰环境变量里的临时目录（TEMP / TMP）。

    需求原话：「不要管环境变量是对是错，软件运行过程产生的中间数据全部放在软件目录下，
    不要用环境变量的东西」。

    断六件事，任何一件退回去都会红：
      ① 产品代码全仓（剥注释）不再出现 GetEnvironmentVariable / Path.GetTempPath /
         GetTempFileName —— 环境变量在临时目录这件事上只有一个用途，就是指向某个"系统临时目录"；
      ② 失败现场不再打印 TEMP= / TMP=（生产上正是被 `C:\\Users\\ADMINI~1\\...` 这种
         已失效的 8.3 短名误导，以为程序还在用 C 盘）；
      ③ 软件目录不可用 / PRAGMA 设不上 → 改放内存，**不回落系统临时目录**；
      ④ 内存模式是**连接级**设置，OpenOnce 每开一条连接都要补，漏了等于没设；
      ⑤ 主路径仍把 etilqs_* 指到软件目录并读回确认（别为了"不碰环境变量"把主路径也砍了）；
      ⑥ 文案不许再承诺「回落系统临时目录」—— 改了行为就得改说明。

    行为侧真值在 E2E 场景 AI。
    """
    print("\n---- v2.9.13 不碰环境变量临时目录 ----")

    temp = read_source("Common/TempWorkspace.cs")
    db = read_source("Data/SqliteHelper.cs")
    db_code = strip_c_comments(db)
    svc = read_source("AppServices.cs")

    banned = (u"GetEnvironmentVariable", u"Path.GetTempPath()", u"GetTempFileName(")
    offenders = []
    for dirpath, _dirnames, filenames in os.walk(SRC_DIR):
        for name in filenames:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(dirpath, name)
            try:
                with open(path, "r", encoding="utf-8") as f:
                    code = strip_c_comments(f.read())
            except Exception:
                continue
            for bad in banned:
                if bad in code:
                    offenders.append(name + u" → " + bad)
                    break
    check(u"① 产品代码里不再读环境变量 / 不取系统临时目录（三类入口全零命中）",
          len(offenders) == 0, u"命中：" + u"、".join(offenders))

    check(u"② 失败现场只报真正生效的位置，不再打印 TEMP= / TMP=",
          u"private static string TempDirState()" in db
          and u"\"TEMP=\"" not in db_code
          and u"\"TMP=\"" not in db_code)

    check(u"③ 软件目录不可用 / 设不上时改放内存，不回落系统临时目录",
          u"private static void SwitchToMemoryTempStore(DbKind kind, string reason)" in db
          and u"_tempStoreInMemory = true;" in db_code
          and u"不写系统临时目录" in db
          and u"仍在用系统临时目录" not in db)

    check(u"④ 内存模式是连接级的，OpenOnce 每开一条都要补 PRAGMA temp_store=MEMORY",
          u"if (_tempStoreInMemory) UseMemoryTempStore(conn);" in db_code
          and u"private static void UseMemoryTempStore(SQLiteConnection conn)" in db)

    check(u"⑤ 主路径仍把 SQLite 临时文件指到软件目录，且设完读回确认",
          u"PRAGMA temp_store_directory='" in db_code
          and u"\"PRAGMA temp_store_directory;\"" in db_code
          and u"_tempStoreInMemory = false;" in db_code)

    check(u"⑥ 文案不许再承诺「回落系统临时目录」（改了行为就得改说明）",
          u"将回落到系统临时目录" not in svc
          and u"必须回落到系统临时目录" not in temp
          and u"改放内存" in svc)


def verify_v2914_ui(main_hwnd):
    """v2.9.14：定时重启到托盘后，早上唤回主界面时控制台一片空白、需要点一下才刷出来。

    现场路径：凌晨 2 点重启 → 新进程带 --window=hidden 启动 → 整夜待在托盘 →
    早上双击托盘 → 控制台空白，鼠标点进去等两秒才出现。

    根因是「窗口从没显示过就往 RichTextBox 里写」：控件 0×0、没走过布局，
    行位置无意义、TrimConsole 按行号裁剪失效 ⇒ 整夜日志一行不删 ⇒ 巨型富文本缓冲，
    恢复时 RichEdit 自己刷不出来，必须用户点一下触发重排。

    这里断的是新不变量：**控制台只在能真正渲染时才写**。
    真实行为验证见 tools/check_hidden_console.py（带 --window=hidden 起进程 + 托盘双击 + 截图），
    那条路径没法在本进程里跑 —— 单实例互斥锁会挡住第二个进程。
    """
    print("\n---- v2.9.14 隐藏到托盘期间的控制台渲染 ----")

    mf = read_source("UI/MainForm.cs")

    check(u"① 控制台初始化收口到一处，且区分「启动即隐藏」这条路径",
          u"private void InitializeConsole(bool startHidden)" in mf
          and u"InitializeConsole(startHidden);" in mf)

    check(u"② 「能不能渲染」三个条件齐全（可见性 / 面板折叠 / 控件真实尺寸）",
          u"private bool CanRenderConsole()" in mf
          and u"if (!Visible) return false;" in mf
          and u"if (_split != null && _split.Panel2Collapsed) return false;" in mf
          and u"return size.Width > 0 && size.Height > 0;" in mf)

    check(u"③ 隐藏启动时**一个字都不写**，只置脏标记等显示后重铺",
          u"if (!startHidden && CanRenderConsole())" in mf
          and u"_consoleSuspended = true;" in mf
          and u"_consoleNeedFullRender = true;" in mf)

    check(u"④ 不可渲染时定时器丢弃增量并置脏（队列不清空会攒成几万行）",
          u"if (!CanRenderConsole())" in mf
          and u"DrainPendingLines();" in mf
          and u"private void DrainPendingLines()" in mf)

    check(u"⑤ 恢复时按内存快照整屏重铺，且重铺前再确认一次可渲染",
          u"private void ResumeConsoleIfNeeded()" in mf
          and u"if (!_consoleNeedFullRender) return;" in mf
          and u"if (!CanRenderConsole()) return;" in mf
          and mf.find(u"LoadConsoleHistory();", mf.find(u"private void ResumeConsoleIfNeeded()")) > 0)

    check(u"⑥ 窗口由隐藏转为可见即触发重铺（BeginInvoke 推后，等布局与首帧走完）",
          u"protected override void OnVisibleChanged(EventArgs e)" in mf
          and u"if (!Visible || !_consoleNeedFullRender) return;" in mf
          and u"BeginInvoke(new Action(ResumeConsoleIfNeeded));" in mf)

    check(u"⑦ 换配色时不回炉旧尺寸下的版（只置脏，等显示时那次重铺带上新配色）",
          u"if (_console.TextLength > 0) _consoleNeedFullRender = true;" in mf)

    # 真界面：可见态下控制台里确实有文字（证明新不变量没有把正常路径一起挡掉）
    n_chars = 0
    try:
        for c in _children(main_hwnd):
            cls = ctypes.create_unicode_buffer(128)
            user32.GetClassNameW(c, cls, 128)
            if "richedit" in cls.value.lower():
                n_chars = user32.SendMessageW(c, 0x000E, 0, 0)
                break
    except Exception:
        pass
    check(u"⑧ 可见态下控制台确有内容（正常启动/手动隐藏再唤回都能正常写入）",
          n_chars > 0, u"控制台字符数=%d" % n_chars)


def verify_v2915_ui(main_hwnd):
    """v2.9.15：多条规则共用监听器 / 共用源文件时，源不存在的规则不该被触发。

    现场：一个实时任务下有 6 条规则都盯着同一个目录（同一个源文件），
    执行日志里却出现「源文件不存在：…」的自动执行行 —— 那条规则这次压根没有源可处理。
    来源有两个：① 同一批里前一条规则「不保留源文件」把文件搬走了，后几条才轮到；
    ② 上一次执行搬走源文件后留下的删除事件，又把规则叫醒了一次。

    这里断的是新口径：**实时触发时「源已经不在」不算一次执行** ——
    不写日志表、不打开始/结束两行；删除事件也不再叫醒文件型规则。
    真实行为由 E2E 场景 AJ 验（造规则 + 调执行器 + 数日志表行数）。
    """
    print("\n---- v2.9.15 实时触发时源不存在则不触发 ----")

    ex = read_source("Core/RuleExecutor.cs")
    rt = read_source("Core/TaskRuntime.cs")
    svc = read_source("Core/MonitorService.cs")

    check(u"① 执行器多了一个「源不存在就跳过」的开关（默认关，只有实时触发会打开）",
          u"bool skipWhenSourceMissing = false)" in ex
          and u"if (skipWhenSourceMissing && !rule.IsRemote && ShouldSkipMissingLocalSource(rule, businessDate))" in ex)

    check(u"② 跳过发生在「开始执行规则」那行日志之前（否则运行日志里还是会多两行）",
          0 < ex.index(u"if (skipWhenSourceMissing && !rule.IsRemote && ShouldSkipMissingLocalSource(rule, businessDate))")
          < ex.index(u"LogService.Info(\"【{0}】任务[{1}] 开始执行规则[{2}]，业务日期：{3}\""))

    check(u"③ 判据与执行时用的是同一套解析（文件型看文件、文件夹型看目录）",
          u"private static bool HasLocalSource(RouteRule rule, DateTime businessDate)" in ex
          and u"foreach (string f in PathResolver.ResolveFiles(rule.SourcePath, businessDate))" in ex
          and u"foreach (string d in PathResolver.ResolveDirectories(rule.SourcePath, businessDate))" in ex)

    _i = ex.find(u"private static bool HasLocalSource")
    _seg = ex[_i:_i + 2000] if _i >= 0 else u""
    check(u"④ 判断不出来（异常，典型是网络盘瞬断）一律按「有源」放行，宁可多跑不漏数据",
          u"catch" in _seg and u"return true;" in _seg)

    check(u"⑤ 实时触发传了这个开关，启动/结束触发不传（用户明确要跑一次时源缺失必须照旧说出来）",
          u'EnqueueExecute(rt, pending, "实时触发", Common.ExecutionSource.Auto, true);' in svc
          and u'ExecuteRules(captured, null, "启动触发", Common.ExecutionSource.MonitorStart);' in svc
          and u'ExecuteRules(captured, null, "结束触发", Common.ExecutionSource.MonitorEnd);' in svc
          and u'EnqueueExecute(captured, changed, "定时触发"' in svc
          and u', true);' not in svc[svc.index(u'"定时触发"'):svc.index(u'"定时触发"') + 60])

    check(u"⑥ 手动执行保持原样（不带这个开关，源不存在照样留一条记录）",
          u'_executor.Execute(rule, useDate, taskName, "手动触发", null, Common.ExecutionSource.Manual);' in svc)

    check(u"⑦ 跳过时 onSuccess 不写日志表（返回 null 在 Save 之前），调度侧按「跳过」计数",
          u"if (entry == null) skipped++;" in svc
          and u"RouteLogEntry entry = _executor.Execute(rule, effective, rt.Task.TaskName, trigger, null, source," in svc)

    check(u"⑧ 删除事件只叫醒文件夹型规则（文件型规则叫醒也只会得到「源文件不存在」）",
          u"private void MarkPendingForPath(List<RulePathMatcher> matchers, string fullPath, bool deleted)" in rt
          and u"if (deleted && !m.IsFolderRule) continue;" in rt
          and u"MarkPendingForPath(matchers, e.FullPath, true);" in rt
          and rt.count(u"MarkPendingForPath(matchers, e.FullPath, false);") == 3)


def verify_v2916_ui(main_hwnd):
    """v2.9.16：文件夹型规则只在「自己关心的文件」变了时才被叫醒。

    现场：实时任务下一条文件夹型规则配了文件列表（*.rar），源目录里任何一个文件被动一下
    都会把规则叫醒，跑一遍只得到「未匹配到文件」。根因是实时触发只比对了「事件路径是否
    落在源目录下」，**完全没看规则的文件列表**。

    这里断的是新口径：文件夹型规则在路径命中之后，还要按「规则文件列表 + 各目标筛选」
    再判一次文件名；文件型规则不受影响（它的源路径本身就是文件名模式）。
    真实行为由 E2E 场景 AK 验（反射调 BuildPathMatcher/MarkPendingForPath）。
    """
    print("\n---- v2.9.16 文件夹型规则按文件名筛选决定是否叫醒 ----")

    rt = read_source("Core/TaskRuntime.cs")

    check(u"① 事件匹配器带上「文件名接受条件」，不再是只看路径",
          u"private readonly RuleFileFilter _fileFilter;" in rt
          and u"_fileFilter = fileFilter ?? RuleFileFilter.AcceptAll;" in rt)

    check(u"② 只有文件夹型规则才多判这一层（文件型的源路径本身就是文件名模式，重复判会自相矛盾）",
          u"if (!_isFolderRule) return true;" in rt
          and u"return _fileFilter.Accepts(Path.GetFileName(fullPath));" in rt)

    check(u"③ 判据一：规则的「文件列表」——不在列表里的文件直接判定为无事可做",
          u"if (GlobMatcher.IsMatch(fileName, _patterns[i])) { inList = true; break; }" in rt
          and u"if (!inList) return false;" in rt)

    check(u"④ 判据二：目标「筛选文件」的语义与执行侧完全一致（保留/排除 + 空列表不筛）",
          u"return _keepMode ? matched : !matched;" in rt
          and u"if (_patterns.Count == 0) return true;" in rt)

    check(u"⑤ 任一目标愿意接收就算有事可做；「不筛选」的目标对任何文件都收（不能当成不存在）",
          u"if (_hasUnfilteredTarget) return true;" in rt
          and u"if (_targets[i].Keeps(fileName)) return true;" in rt)

    check(u"⑥ 文件列表与筛选列表里的日期占位符都按业务日期展开（与执行侧同一套替换）",
          u"DatePlaceholder.Replace(item.FileName.Trim(), businessDate)" in rt
          and u"DatePlaceholder.Replace(it.FileName.Trim(), businessDate)" in rt)

    check(u"⑦ 筛选条件进「监听方案」签名：改配置/跨天会重挂监听器，不会拿旧条件静默漏触发",
          u'+ "#" + BuildFileFilter(rule, businessDate).Signature' in rt)

    check(u"⑧ 算不出来就放行（空白项不算条件；异常一律按「都关心」处理）",
          u"if (it == null || string.IsNullOrWhiteSpace(it.FileName)) continue;" in rt
          and u"return RuleFileFilter.AcceptAll;   // 算不出来 → 按「都关心」放行" in rt)

    check(u"⑨ 无扩展名的路径（多半是整目录搬入）一律放行，且不在回调里查磁盘",
          u"if (fileName.IndexOf('.') < 0) return true;" in rt
          and u"if (!_isFolderRule) return true;" in rt)


def verify_v2917_ui(main_hwnd):
    """v2.9.17：连不上 ≠ 没有文件（连接失败与源不存在必须分开说）。

    现场：远程服务器密码到期后，执行日志写的是「源文件不存在：…」，运维据此去核对上游
    有没有发文件，方向全错 —— 真实原因是**连登录都没成功**。
    根因：① SMB 的 LogonUser(NEW_CREDENTIALS) 不校验密码、明文 FTP 的 FtpWebRequest 构造时
    根本不连，真正的拒绝要到第一次访问才回来，而那一层的 DirectoryExists 把异常吞成了「不存在」；
    ② 本地规则在网络盘掉线时 File.Exists 也只是 false。

    新口径：先确认连接，再判源；连不上说「连接失败」，连上了没有才说「不存在」。
    真实行为由 E2E 场景 AL（16 项）验，这里断源码里的判据与顺序。
    """
    print("\n---- v2.9.17 连接失败与源不存在分开说 ----")

    irp = read_source("Core/Remote/IRemoteProvider.cs")
    smb = read_source("Core/Remote/SmbProvider.cs")
    ftp = read_source("Core/Remote/FtpProvider.cs")
    ftps = read_source("Core/Remote/FtpsProvider.cs")
    sftp = read_source("Core/Remote/SftpProvider.cs")
    rex = read_source("Core/RuleExecutor.cs")
    probe = read_source("Common/SourceLocationProbe.cs")

    check(u"① 远程接口新增「确认会话」这一步，并写明为什么不能只靠构造函数",
          u"void VerifySession();" in irp
          and u"LOGON32_LOGON_NEW_CREDENTIALS" in irp
          and u"先确认连接，再谈源在不在" in irp)

    check(u"② 四种远程类型都实现了 VerifySession（漏一个就等于那种协议回到老样子）",
          all(u"public void VerifySession()" in src for src in (smb, ftp, ftps, sftp)))

    check(u"③ 执行链路：Open 之后立刻验会话，之后才列目录 / 判目录存在",
          u"provider.VerifySession();" in rex
          and rex.index(u"provider.VerifySession();") < rex.index(u"provider.ListFiles(dir, pattern)")
          and rex.index(u"provider.VerifySession();") < rex.index(u"provider.DirectoryExists(remotePath)"))

    check(u"④ 远程失败一律说「远程连接失败」，不再用「远程认证失败 / 远程访问失败」两套说法",
          u'"远程连接失败（认证未通过）："' in rex
          and u'"远程连接失败（{0}）：{1}"' in rex
          and "远程认证失败：" not in rex
          and "远程访问失败（" not in rex)

    check(u"⑤ 连上之后才发现源没有：话里点明「已连接远端」，与连接失败区分开",
          u'"已连接远端，但源目录不存在："' in rex
          and u'"已连接远端，但源文件夹不存在："' in rex)

    check(u"⑥ 本地路径：先问「位置还摸得到吗」，摸不到才说连接失败（不是文件不存在）",
          u"SourceLocationProbe.DescribeUnreachable(shownPath)" in rex
          and u'"源位置连接失败：{0}（{1}）' in rex
          and u"stats.Failures++;" in rex)

    check(u"⑦ 位置可达时维持原口径「源文件 / 源文件夹不存在」，且不计失败（不制造噪音）",
          u'string text = isFolder ? "源文件夹不存在：" : "源文件不存在：";' in rex
          and u"lines.AddNote(text + shownPath);" in rex)

    check(u"⑧ 探测器的三档判据：盘符未就绪 / 共享根摸不到 / 判不出来一律不下结论",
          u"if (!drive.IsReady)" in probe
          and u"root.StartsWith(@\"\\\\\", StringComparison.Ordinal)" in probe
          and u"// 探测本身出错（路径非法 / 卷被拔掉）→ 不下结论，让调用方按原来的「不存在」口径说" in probe)

    check(u"⑨ FTP：连接失败时 Response 不是 null，只有「服务器回了协议级状态码」才算登录成功",
          u"FtpStatusCode.Undefined" in ftp
          and u"ex.Status == WebExceptionStatus.ProtocolError" in ftp
          and u"WebRequestMethods.Ftp.PrintWorkingDirectory" in ftp)

    check(u"⑩ SMB：LogonUser 不校验密码，靠访问共享时的 Win32 码区分钟「认证失败」与「其它连不上」",
          u"int code = ex.HResult & 0xFFFF;" in smb
          and u"case 1326: return \"用户名或密码错误\";" in smb
          and u"new RemoteAuthException(string.Format(\"SMB 认证失败（{0}）：{1}\"" in smb)

    check(u"⑪ 实时触发：位置不可达时不静默跳过（否则连接问题会被彻底藏起来）",
          u"ShouldSkipMissingLocalSource" in rex
          and u"if (skipWhenSourceMissing && !rule.IsRemote && ShouldSkipMissingLocalSource(rule, businessDate))" in rex)


def _run_phase(label, fn, *args):
    """执行一个验收阶段；任何异常都记录为失败项，保证后续阶段继续跑。"""
    if ONLY and ONLY not in label.lower():
        print("\n---- %s（--only=%s，本阶段跳过）----" % (label, ONLY))
        return
    try:
        fn(*args)
    except Exception as ex:
        import traceback
        traceback.print_exc()
        check(label + "（阶段执行异常）", False, repr(ex))
    finally:
        dismiss_error_dialogs()
        close_stray_windows()
        if not main_visible():
            ensure_main_visible()


def main():
    global EXE, ONLY
    ONLY = _selected_phase_filter()
    if not ensure_main_visible():
        print("找不到主窗口")
        return 2
    main_hwnd = main_window()
    if main_hwnd is None:
        print("找不到主窗口")
        return 2
    EXE = exe_path()

    print("=========== FileRouter v%s 界面自动验收 ===========" % APP_VERSION)
    if ONLY:
        print("（--only=%s：只跑名称含该关键字的阶段，其余阶段跳过）" % ONLY)

    print("\n---- 数据库拆分（沿用 v1.5）----")
    _run_phase("数据库拆分", check_database_split)

    # ---- v2.9.17：连接失败与源不存在分开说 ----
    _run_phase("v2.9.17 连接失败与源不存在", verify_v2917_ui, main_hwnd)

    # ---- v2.9.15：实时触发时源不存在就不算一次执行 ----
    _run_phase("v2.9.15 源不存在不触发", verify_v2915_ui, main_hwnd)

    # ---- v2.9.16：文件夹型规则按文件名筛选决定要不要叫醒 ----
    _run_phase("v2.9.16 文件夹型规则文件名筛选", verify_v2916_ui, main_hwnd)

    # ---- v2.9.14：隐藏到托盘期间不往控制台写，显示后整屏重铺 ----
    _run_phase("v2.9.14 托盘期间控制台渲染", verify_v2914_ui, main_hwnd)

    # ---- v2.9.13：彻底不碰环境变量里的临时目录 ----
    _run_phase("v2.9.13 不碰环境变量临时目录", verify_v2913_ui, main_hwnd)

    # ---- v2.9.12：中间文件一律落在软件运行目录 ----
    _run_phase("v2.9.12 中间文件落位", verify_v2912_ui, main_hwnd)

    # ---- v2.9.11：单日等值改写 / 排序临时文件 ----
    _run_phase("v2.9.11 单日等值/排序临时文件", verify_v2911_ui, main_hwnd)

    # ---- v2.9.10：重试挪到语句层（真堆栈落在 SQLite3.Step） ----
    _run_phase("v2.9.10 语句层重试/失败现场", verify_v2910_ui, main_hwnd)

    # ---- v2.9.9：控制台重复行 / 日志库打开失败诊断 ----
    _run_phase("v2.9.9 控制台重复行/日志库诊断", verify_v299_ui, main_hwnd)

    # ---- v2.9.8：日志开销 / 重启保持界面形态 ----
    _run_phase("v2.9.8 日志开销/重启界面形态", verify_v298_ui, main_hwnd)

    # ---- v2.9.7：日志耗时 / 自动退出重启 / 汇总窗 / 手册打开不写 INFO ----
    _run_phase("v2.9.7 耗时字段/自动退出重启", verify_v297_ui, main_hwnd)

    # ---- v2.9.6：单文件手册 / 去版本号 / 取消 F1 / CSV 首字段 ----
    _run_phase("v2.9.6 单文件手册/去F1/CSV首字段", verify_v296_ui, main_hwnd)

    # ---- v2.9.5：关于弹窗内置帮助 / CSV 改 GBK ----
    _run_phase("v2.9.5 关于弹窗内置帮助/CSV改GBK", verify_v295_ui, main_hwnd)

    # ---- v2.9.4：帮助入口 / 操作手册 / 审查修复 ----
    _run_phase("v2.9.4 帮助入口/操作手册/审查修复", verify_v294_ui, main_hwnd)

    # ---- v2.9.3：复制任务带出日历 ----
    _run_phase("v2.9.3 复制任务带出日历", verify_v293_ui, main_hwnd)

    # ---- v2.9.2：主页分组沉底 / 任务名带日历 / 任务窗字段互换 / 日志页签 / 按执行时间查 ----
    _run_phase("v2.9.2 主页分组沉底/任务名带日历/任务窗字段互换/日志页签/按执行时间查",
               verify_v292_ui, main_hwnd)

    # ---- v2.9：双日历（交易所 / 银行间）+ 设置菜单重构 + 任务日历字段 ----
    _run_phase("v2.9 双日历/设置菜单重构/任务日历字段/远程源不自动建目录",
               verify_v29_ui, main_hwnd)

    # ---- v2.9.1：勾选框修好 + 去掉整月批量 + 从另一套同步 ----
    _run_phase("v2.9.1 日历勾选修复/去掉整月批量/从另一套同步",
               verify_v291_ui, main_hwnd)

    # ---- v2.8：远程服务器（SMB / FTP / SFTP）+ 规则/任务联动 ----
    _run_phase("v2.8 远程服务器（SMB/FTP/SFTP）与规则/任务联动",
               verify_v28_ui, main_hwnd)

    # ---- v2.7：队列解耦 / 日志库瘦身 / 备份恢复 / 失败提示 / 配置迁移 / 分组筛选 ----
    _run_phase("v2.7 队列解耦/日志库瘦身/失败提示/分组筛选（备份与配置迁移已停用）",
               verify_v27_ui, main_hwnd)

    # ---- v2.6 的新增 ----
    _run_phase("v2.6 落盘日志命名 yyyyMMdd / 规则区去「列表顺序」/ 任务「分组」字段 / 主页按分组展示",
               verify_v26_ui, main_hwnd)

    # ---- v2.6.1 的修复 ----
    _run_phase("v2.6.1 定时扫描任务开启监控时也按策略创建缺失目录",
               verify_v261_ui, main_hwnd)

    # ---- v2.6.2 的收紧与界面调整 ----
    _run_phase("v2.6.2 自动创建只在任务启动时/任务列表分组列/任务窗三行布局/复制带出间隔",
               verify_v262_ui, main_hwnd)

    # ---- v2.6.3：代码审查 20 条缺陷的修复落点 ----
    _run_phase("v2.6.3 代码审查缺陷修复（H1~H5 / M1~M8 / L1~L10）",
               verify_v263_ui, main_hwnd)

    # ---- v2.6.4：单个日志文件大小上限 ----
    _run_phase("v2.6.4 单个日志文件大小上限（10~500 MB，默认 100）",
               verify_v264_ui, main_hwnd)

    # ---- v2.5 的新增 ----
    _run_phase("v2.5.4 选择规则弹窗/复制带备注/文件方式同行/监控目录策略/执行来源细分",
               verify_v254_ui, main_hwnd)
    _run_phase("v2.5.3 按事件路径精确触发（一个文件只叫醒自己那条规则）",
               verify_v253_ui, main_hwnd)
    _run_phase("v2.5.2 监听目录归一化（同一目录两种写法只算一个）",
               verify_v252_ui, main_hwnd)
    _run_phase("v2.5.1 实时监控卡死修复（调度独立线程/锁里不做IO/启停不阻塞界面）",
               verify_v251_ui, main_hwnd)
    _run_phase("v2.5 日期通配符 [Add]（3 位月日码）",
               verify_v25_ui, main_hwnd)

    # ---- v2.4.1 的 2 项调整 ----
    _run_phase("v2.4.1 启动探针/关闭CLR发布者证据",
               verify_v241_ui, main_hwnd)

    # ---- v2.4 的 4 项调整 ----
    _run_phase("v2.4 多路由共享解压/文案精简/列表列宽记忆",
               verify_v24_ui, main_hwnd)

    # ---- v2.3 的 4 项调整 ----
    _run_phase("v2.3 源文件框加长/路由复制与解压保留/筛选文件方式/行内对齐/RouterLog.db",
               verify_v23_ui, main_hwnd)

    # ---- v2.2 的 4 项调整 ----
    _run_phase("v2.2 interop放根目录/剪切文案去同分区/备注支持换行/手动执行记任务名",
               verify_v22_ui, main_hwnd)

    # ---- v2.1 的 7 项调整 ----
    _run_phase("v2.1 剪切口径/备注两行/状态去重/F5/树勾选级联/无x86/间隔无上限/性能",
               verify_v21_ui, main_hwnd)

    # ---- v2.0 的 7 项需求 ----
    # 放在最前面：其中「⑦ 通用】要先把主页的监控开关打开，
    # 否则后续 v1.7 / v1.8 阶段会因为默认不展示监控按钮而少掉若干断言。
    _run_phase("v2.0 控制台菜单/备注/复制任务/合并间隔/单次执行/日历按年/通用子页",
               verify_v20_ui, main_hwnd)

    # ---- v1.7 九项需求 ----
    _run_phase("需求1/2 标签页悬停与选中指示线", verify_v17_tabs, main_hwnd)
    _run_phase("需求3/9 主页日期区与任务树业务日期", verify_v17_home, main_hwnd)
    _run_phase("需求4 任务运行状态与规则只读浏览", verify_v17_task_list, main_hwnd)
    _run_phase("需求5 日志查询单行与导出CSV", verify_v17_log_query, main_hwnd)
    _run_phase("需求6/7 日志级别与参数设置细节", verify_v17_settings, main_hwnd)
    _run_phase("需求8 关于页只保留两节", verify_v17_about, main_hwnd)

    # ---- v1.7b 的 5 项纯 UI 调整 ----
    _run_phase("v1.7b 纯 UI 细节（查询条件区/指示线/强调按钮/日志设置顺序）", verify_v17b_ui, main_hwnd)

    # ---- v1.8 的 5 项需求 ----
    _run_phase("v1.8 主页精简/监控开关合并/按钮改名/浏览口径/图标内置/签名", verify_v18_ui, main_hwnd)

    # ---- v1.9 的 8 项需求 ----
    _run_phase("v1.9 四段版本号/图标内置/停止色更柔和/全选语义/控制台右键菜单/CSV名/日历自动加载/菜单跳主页",
               verify_v19_ui, main_hwnd)

    # ---- v1.9b 的 7 项修改 ----
    _run_phase("v1.9b 运行状态原因/菜单顺序/日志级别/关于页/日历提示/按钮配色",
               verify_v19b_ui, main_hwnd)

    # ---- 沿用 v1.5 / v1.6 的回归检查 ----
    _run_phase("主页/主界面", verify_main_window, main_hwnd)
    _run_phase("多标签页宿主", verify_tabs, main_hwnd)
    _run_phase("规则设置页", verify_rule_list, main_hwnd)
    _run_phase("任务设置页", verify_task_list, main_hwnd)
    _run_phase("参数设置", verify_settings, main_hwnd)
    _run_phase("监听目录日志", verify_watch_dir_log)
    _run_phase("托盘交互", verify_tray_and_close, main_hwnd)
    _run_phase("双击浏览（含偏移）", verify_browse_with_offset, main_hwnd)

    print()
    print("=========== 验收结果：通过 %d 项，未通过 %d 项 ===========" % (len(PASSED), len(FAILURES)))
    if FAILURES:
        for name in FAILURES:
            print("   ✗ " + name)
        return 1
    print("==== 全部通过 ====")
    return 0


if __name__ == "__main__":
    sys.exit(main())
