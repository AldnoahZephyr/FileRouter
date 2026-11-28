# -*- coding: utf-8 -*-
"""校验「不保留原文件 = 直接移动」的执行结果（仅用于验证，可删除）。

判定依据（全部为客观事实）：
  1) 源目录中 b.txt 已不存在（若仍是「先复制再删除」也会这样，故需结合第 2、3 条）
  2) 目标目录 b.txt 内容已被新的源内容覆盖（说明确实是移动/覆盖，而不是跳过）
  3) *.tmp 排除文件已被删除
  4) 数据库 RouteLog 最新一条执行内容里出现「移动了：」，且**不再出现**「删除源文件」
"""
import os
import re
import sqlite3
import sys
from datetime import datetime

SRC_ROOT = r"D:\上游\对账"
DST = r"D:\下游\清算"
DB = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..",
                  "FileRouter", "bin", "Release", "net48", "Data", "FileRouter.db")
DB = os.path.abspath(DB)

today = datetime.today().strftime("%Y-%m-%d")
SRC = os.path.join(SRC_ROOT, today)

ok = True


def check(name, cond, extra=""):
    global ok
    print(("  [%s] %s %s" % ("PASS" if cond else "FAIL", name, extra)).rstrip())
    if not cond:
        ok = False


print("=== 1. 文件系统 ===")
src_a = os.path.join(SRC, "a.csv")
src_b = os.path.join(SRC, "b.txt")
dst_a = os.path.join(DST, "a.csv")
dst_b = os.path.join(DST, "b.txt")
dst_tmp = os.path.join(DST, "d.tmp")

check("源目录 a.csv 保留（勾选了保留原文件）", os.path.exists(src_a), src_a)
check("源目录 b.txt 已移动走（未勾选保留原文件）", not os.path.exists(src_b), src_b)
check("目标目录 a.csv 已复制", os.path.exists(dst_a), dst_a)
check("目标目录 b.txt 存在", os.path.exists(dst_b), dst_b)

if os.path.exists(dst_b):
    with open(dst_b, encoding="utf-8") as f:
        content = f.read().strip()
    check("目标 b.txt 内容 = 源文件内容（覆盖成功）",
          content == "this-file-should-be-moved", "内容=%r" % content)

check("目标目录 d.tmp 已被作为排除文件删除", not os.path.exists(dst_tmp), dst_tmp)

print("=== 2. 执行日志（RouteLog）===")
print("  说明：手动执行会依次跑多条规则，最新一条未必是「清算」规则，")
print("        因此检查最近 30 条执行记录，只要出现「移动了：」即视为通过。")
conn = sqlite3.connect(DB)
cur = conn.cursor()
cur.execute("SELECT BusinessDate, TaskName, RuleName, Content, ExecTime "
            "FROM RouteLog ORDER BY Id DESC LIMIT 30")
rows = cur.fetchall()
conn.close()
if not rows:
    check("RouteLog 有记录", False)
else:
    move_rows = [r for r in rows if "移动了：" in (r[3] or "")]
    del_rows = [r for r in rows if "删除源文件" in (r[3] or "")]
    if move_rows:
        bd, task, rule, content, et = move_rows[0]
        print("  命中移动记录：%s | %s | %s | %s" % (bd, task, rule, et))
        for line in (content or "").splitlines():
            print("      " + line)
    else:
        bd, task, rule, content, et = rows[0]
        print("  最近一条记录：%s | %s | %s | %s" % (bd, task, rule, et))
        for line in (content or "").splitlines():
            print("      " + line)
    check("最近 30 条执行里包含「移动了：」(需求 8)", bool(move_rows))
    check("最近 30 条执行里不再包含「删除源文件」", not del_rows)

print()
print("总体结果：", "全部通过" if ok else "存在失败项")
sys.exit(0 if ok else 1)
