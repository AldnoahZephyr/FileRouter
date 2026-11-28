# -*- coding: utf-8 -*-
"""为「不保留原文件 = 直接移动」功能准备测试文件（仅用于验证，可删除）。

布局与 seed_demo_data.py 中「对账文件分发」规则一致：
    源目录：D:\\上游\\对账\\<今天>
    目标目录：D:\\下游\\清算        （该路由配置了排除文件 *.tmp）
  · a.csv  → 文件列表中 *.csv 勾选了「保留原文件」→ 应复制，源文件保留
  · b.txt  → 文件列表中 *.txt 未勾选「保留原文件」→ 应移动，源文件消失
  · 目标目录预置一个旧的 b.txt 与一个 d.tmp（*.tmp 应被作为排除文件删除）
"""
import os
import shutil
import sys
from datetime import datetime

SRC_ROOT = r"D:\上游\对账"
DST = r"D:\下游\清算"

today = datetime.today().strftime("%Y-%m-%d")
SRC = os.path.join(SRC_ROOT, today)

# 1) 清理上一次的测试痕迹
shutil.rmtree(SRC, ignore_errors=True)
shutil.rmtree(DST, ignore_errors=True)

os.makedirs(SRC, exist_ok=True)
os.makedirs(DST, exist_ok=True)

# 2) 源文件
with open(os.path.join(SRC, "a.csv"), "w", encoding="utf-8") as f:
    f.write("id,name\n1,Alice\n")
with open(os.path.join(SRC, "b.txt"), "w", encoding="utf-8") as f:
    f.write("this-file-should-be-moved\n")

# 3) 目标目录预置：旧 b.txt（验证覆盖）+ d.tmp（验证排除文件删除）
with open(os.path.join(DST, "b.txt"), "w", encoding="utf-8") as f:
    f.write("STALE-CONTENT-SHOULD-BE-OVERWRITTEN\n")
with open(os.path.join(DST, "d.tmp"), "w", encoding="utf-8") as f:
    f.write("temp")

print("源目录  :", SRC)
for n in sorted(os.listdir(SRC)):
    print("   -", n)
print("目标目录:", DST)
for n in sorted(os.listdir(DST)):
    print("   -", n)
sys.exit(0)
