# -*- coding: utf-8 -*-
"""验证需求 4：修改日历工作日后点【保存日历】立即生效，无需重启软件。

判定依据（全部取自软件自身日志）：
  1) 每次保存都出现「已保存 <年> 年工作日历…监控任务已按新日历立即重新计算」
  2) 每次保存都出现「监控任务重新加载完成，当前监控任务 N 个」
  3) 两次不同日历配置下 N 不同 —— 证明新日历当场生效
     （恢复默认周末休息时，10-02 是工作日，「工作日对账分发任务」参与监控；
       把 10 月全设为节假日后，该任务退出监控，任务数应变少）
  4) 全程没有重启软件（日志中没有新的「应用程序启动」）

用法：python tools/verify_calendar_effective.py
"""

import glob
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import ui_auto as u  # noqa: E402

LOG_DIR = os.path.join(HERE, "..", "FileRouter", "bin", "Release", "net48", "Logs")


def log_lines():
    files = sorted(glob.glob(os.path.join(LOG_DIR, "*.log")))
    if not files:
        return []
    with open(files[-1], "r", encoding="utf-8", errors="replace") as f:
        return f.read().splitlines()


def pick(lines, *keys):
    return [ln for ln in lines if all(k in ln for k in keys)]


def last(lines, *keys):
    hits = pick(lines, *keys)
    return hits[-1] if hits else None


def count_of(line):
    """从「…当前监控任务 3 个」里取出 3"""
    if not line:
        return None
    seg = line.split("当前监控任务")
    if len(seg) < 2:
        return None
    num = ""
    for ch in seg[1].strip():
        if ch.isdigit():
            num += ch
        else:
            break
    return int(num) if num else None


def do_save(win, preset_button, shot_name):
    """点某个预设按钮 -> 保存日历 -> 确认提示框，返回本次重载日志行"""
    print("    点【%s】" % preset_button)
    u.click_child_text(win, preset_button)
    u.sleep(0.8)

    print("    点【保存日历】")
    u.click_child_text(win, "保存日历")

    dlg, title = u.wait_window("保存成功", 8.0)
    if dlg is None:
        print("    ! 未出现「保存成功」提示框")
        return None
    u.sleep(0.5)
    u.shot("保存成功", shot_name)
    u.key(0x0D)                            # 回车确认
    u.sleep(1.2)

    line = last(log_lines(), "监控任务重新加载完成")
    print("    重载日志：%s" % (line or "(无)"))
    return line


def main():
    hwnd = u.main_window()
    if not hwnd:
        print("找不到主窗口")
        return 2

    before_boot = len(pick(log_lines(), "应用程序启动"))
    print("启动次数（前）：%d" % before_boot)

    u.dismiss_error_dialogs()
    u.focus(hwnd)
    u.shot("文件路由系统", "18_calendar_before.png")

    # 清掉可能残留的「保存成功」提示框
    leftover, _lt = u.pick_window("保存成功")
    if leftover is not None:
        print("    发现残留的「保存成功」提示框，先确认关闭")
        u.focus(leftover)
        u.key(0x0D)
        u.sleep(0.8)

    stale, _st = u.pick_window("参数设置")
    if stale is not None:
        u.focus(stale)
        u.key(0x1B)
        u.sleep(0.8)

    print("--- 打开 参数设置 -> 日历设置 ---")
    win, _t = u.open_menu("S", "参数设置")
    if not win:
        print("! 打不开参数设置")
        return 1
    u.focus(win)
    u.sleep(0.8)
    u.click_tab(win, 0)
    u.sleep(0.8)
    u.shot("参数设置", "18a_settings_calendar.png")

    print("--- 第 1 次：恢复默认（周末休息）+ 保存 ---")
    line_a = do_save(win, "恢复默认(周末休息)", "19a_tip_restore.png")
    count_a = count_of(line_a)

    print("--- 第 2 次：全部设为节假日 + 保存 ---")
    line_b = do_save(win, "全部设为节假日", "19b_tip_all_holiday.png")
    count_b = count_of(line_b)

    u.close_active()                       # 关闭参数设置
    u.sleep(1.5)
    u.focus(hwnd)
    u.sleep(1.0)
    u.shot("文件路由系统", "20_main_after_calendar.png")

    after_all = log_lines()
    after_boot = len(pick(after_all, "应用程序启动"))
    saved_hits = pick(after_all, "已保存", "工作日历")

    print("\n--- 汇总 ---")
    print("    已保存日志条数：%d" % len(saved_hits))
    print("    第 1 次（恢复默认）监控任务数：%s" % count_a)
    print("    第 2 次（全设节假日）监控任务数：%s" % count_b)
    print("    启动次数（后）：%d" % after_boot)

    ok1 = len(saved_hits) >= 2
    ok2 = count_a is not None and count_b is not None and count_a != count_b
    ok3 = after_boot == before_boot

    print("\n结论：")
    print("    [%s] 两次保存均已写入日历" % ("OK" if ok1 else "FAIL"))
    print("    [%s] 新日历当场生效（监控任务数 %s -> %s，未重启）"
          % ("OK" if ok2 else "FAIL", count_a, count_b))
    print("    [%s] 全程未重启软件（启动次数 %d -> %d）"
          % ("OK" if ok3 else "FAIL", before_boot, after_boot))
    return 0 if (ok1 and ok2 and ok3) else 1


if __name__ == "__main__":
    sys.exit(main())
