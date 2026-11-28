# -*- coding: utf-8 -*-
"""FileRouter 端到端测试数据准备脚本（仅用于验证，可删除）"""
import os, sqlite3, zipfile, shutil, sys

BASE = r"D:\FRTest"
SRC = os.path.join(BASE, "src")
DST1 = os.path.join(BASE, "dst1")
DST2 = os.path.join(BASE, "dst2")
# 数据库取自本仓库的 Debug 输出目录：<仓库根>/FileRouter/bin/Debug/net48/Data/FileRouter.db
REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DB = os.path.join(REPO_ROOT, "FileRouter", "bin", "Debug", "net48", "Data", "FileRouter.db")

# 1) 清理并建立目录
for d in (BASE,):
    if os.path.exists(d):
        shutil.rmtree(d, ignore_errors=True)
for d in (SRC, DST1, DST2):
    os.makedirs(d, exist_ok=True)

# 2) 生成待解压的 zip（含子文件夹，用于验证递归展平）
zip_path = os.path.join(SRC, "payload.zip")
with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("inner/a.txt", "hello a")
    z.writestr("inner/b.log", "log content")
    z.writestr("inner/sub/readme.md", "readme")
    z.writestr("skip.tmp", "temp")
print("zip created:", zip_path, os.path.getsize(zip_path), "bytes")

# 3) 写入规则与任务
conn = sqlite3.connect(DB)
cur = conn.cursor()
cur.execute("DELETE FROM TaskRuleRef")
cur.execute("DELETE FROM TargetExcludeItem")
cur.execute("DELETE FROM RouteTarget")
cur.execute("DELETE FROM RuleFileItem")
cur.execute("DELETE FROM RouteRule")
cur.execute("DELETE FROM MonitorTask")
cur.execute("DELETE FROM RouteLog")

cur.execute(
    "INSERT INTO RouteRule(Category1,Category2,RuleName,RuleType,SourcePath,Status,CreateTime,UpdateTime) "
    "VALUES('测试','上游A','测试规则-文件解压','0',?,1,'2026-10-01 00:00:00','2026-10-01 00:00:00')",
    (os.path.join(SRC, "payload.zip"),))
rule_id = cur.lastrowid

cur.execute(
    "INSERT INTO RouteTarget(RuleId,TargetName,TargetPath,IsExtract,SortIndex) VALUES(?,?,?,1,0)",
    (rule_id, "下游系统A", DST1))
t1 = cur.lastrowid
cur.execute("INSERT INTO TargetExcludeItem(TargetId,FileName) VALUES(?,?)", (t1, "*.log"))

cur.execute(
    "INSERT INTO RouteTarget(RuleId,TargetName,TargetPath,IsExtract,SortIndex) VALUES(?,?,?,0,1)",
    (rule_id, "下游系统B", DST2))
t2 = cur.lastrowid

cur.execute(
    "INSERT INTO MonitorTask(TaskName,PeriodType,DayMode,WeekOptionCodes,MonthOptionCodes,StartTime,EndTime,MonitorMode,IntervalSeconds,Status) "
    "VALUES('测试任务-定时扫描',0,0,'','','00:00:00','23:59:59',1,10,1)")
task_id = cur.lastrowid

cur.execute("INSERT INTO TaskRuleRef(TaskId,RuleId) VALUES(?,?)", (task_id, rule_id))

conn.commit()
print("rule_id=%s target1=%s target2=%s task_id=%s" % (rule_id, t1, t2, task_id))
conn.close()
