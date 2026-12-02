# -*- coding: utf-8 -*-
"""统计 ui_auto.py 验收日志里各阶段的断言数（[PASS] / [FAIL]）。

用途：README 里凡出现「N 项断言」「全量 N 项」这类数字，都必须以本脚本的实测结果为准，
避免手工估数导致文档与验收日志对不上。

用法：
    python tools/count_checks.py                       # 默认读 tools/acceptance_v2917.log
    python tools/count_checks.py <日志路径>
"""

import io
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_LOG = os.path.join(HERE, "acceptance_v2917.log")

# README 里要引用的阶段关键字。注意 key 之间可能是前缀关系（v2.4 是 v2.4.1 的前缀，
# v2.5 又是 v2.5.1 的前缀，v2.6 又是 v2.6.1 的前缀），而阶段名形如「v2.4.1 启动探针/…」
# 同时含两个 key，所以匹配时要跳过「被更长 key 命中」的阶段。
KEYS = ("v2.9.17", "v2.9.16", "v2.9.15", "v2.9.14", "v2.9.13", "v2.9.12", "v2.9.11", "v2.9.10", "v2.9.9", "v2.9.8", "v2.9.7", "v2.9.6", "v2.9.5", "v2.9.4", "v2.9.3", "v2.9.2", "v2.9.1", "v2.9", "v2.8", "v2.7", "v1.7b", "v1.8", "v1.9", "v1.9b", "v2.0", "v2.1", "v2.2", "v2.3", "v2.4", "v2.4.1",
        "v2.6.4", "v2.6.3",
        "v2.6.2", "v2.6.1", "v2.6", "v2.5.4", "v2.5.3", "v2.5.2", "v2.5.1", "v2.5")

# 阶段分隔行形如：---- v1.9 四段版本号/... ----
SEP = re.compile(r"^-{3,}\s*(.+?)\s*-{3,}$")
LINE = re.compile(r"^\s*\[(PASS|FAIL)\]")


def main():
    path = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_LOG
    if not os.path.isfile(path):
        print("找不到日志：%s" % path)
        return 2

    with io.open(path, "r", encoding="utf-8", errors="replace") as f:
        lines = f.read().splitlines()

    stage = "(脚本启动与前置检查)"
    order, stat = [], {}

    def bump(st, key):
        if st not in stat:
            stat[st] = {"pass": 0, "fail": 0}
            order.append(st)
        stat[st][key] += 1

    for ln in lines:
        m = SEP.match(ln.strip())
        if m and ("----" in ln):
            stage = m.group(1)
            continue
        m2 = LINE.match(ln)
        if m2:
            bump(stage, "pass" if m2.group(1) == "PASS" else "fail")

    total_p = sum(v["pass"] for v in stat.values())
    total_f = sum(v["fail"] for v in stat.values())

    print("日志：%s" % path)
    print("-" * 78)
    w = max(len(s) for s in order)
    for s in order:
        v = stat[s]
        mark = "" if v["fail"] == 0 else "   <== 有失败"
        print("  %-*s  通过 %3d  失败 %3d%s" % (w, s, v["pass"], v["fail"], mark))
    print("-" * 78)
    print("合计：通过 %d 项，失败 %d 项，共 %d 项" % (total_p, total_f, total_p + total_f))

    # README 常用片段：便于直接复制
    for key in KEYS:
        for s in order:
            if key not in s:
                continue
            if any(len(k) > len(key) and k in s for k in KEYS):
                continue
            v = stat[s]
            print("  [%s] 阶段「%s」= 通过 %d / 失败 %d" % (key, s, v["pass"], v["fail"]))
            break
    return 0 if total_f == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
