# -*- coding: utf-8 -*-
"""为界面验收准备演示数据（写入软件运行目录下的 SQLite 配置库）。

用法：
    python tools/seed_demo_data.py                # 默认写入 Debug 输出目录
    python tools/seed_demo_data.py <db文件路径>    # 指定数据库
"""

import os
import sqlite3
import sys
from datetime import datetime, timedelta

if len(sys.argv) > 1:
    DB = os.path.abspath(sys.argv[1])
else:
    DB = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..",
                      "FileRouter", "bin", "Debug", "net48", "Data", "FileRouter.db")
    DB = os.path.abspath(DB)

# ⚠ v2.3 起数据库**三库拆分**：RouteLog 搬到同目录的 RouterLog.db（FileRouter.db 里已经没这张表）。
#   老脚本还在往 FileRouter.db 写 RouteLog，会直接报 "no such table: RouteLog"。
#   这里按同目录推导日志库；万一还是单库布局（RouterLog.db 不存在）再退回主库。
LOG_DB = os.path.join(os.path.dirname(DB), "RouterLog.db")
LOG_HAS_OWN_FILE = os.path.isfile(LOG_DB)
if not LOG_HAS_OWN_FILE:
    LOG_DB = DB
print("目标数据库：", DB)
print("日志数据库：", LOG_DB, "" if LOG_HAS_OWN_FILE else "（无独立日志库，回落主库）")
now = datetime.now().strftime("%Y-%m-%d %H:%M:%S")

c = sqlite3.connect(DB)
cur = c.cursor()

for t in ("TargetExcludeItem", "RouteTarget", "RuleFileItem", "TaskRuleRef", "MonitorTask", "RouteRule"):
    if t == "RouteLog":
        continue
    cur.execute("DELETE FROM " + t)

cl = sqlite3.connect(LOG_DB)
curl = cl.cursor()
curl.execute("DELETE FROM RouteLog")

# ⚠ 清表不会重置 AUTOINCREMENT ⇒ 第二次之后任务/规则的 Id 就飘成 6、7… 了，
#   而 `ui_auto.py` 里有**硬编码的任务 Id**（`TASKS_WITH_OFFSET_TEST = (1, 2)` 等），
#   于是「临时改任务偏移」会 UPDATE 到不存在的行、静默不生效（整段偏移断言全部失败）。
#   所以这里显式把自增计数器归零，保证每次演示数据的 Id 都是 1..N。
for _t in ("RouteRule", "RuleFileItem", "RouteTarget", "TargetExcludeItem",
           "MonitorTask", "TaskRuleRef"):
    cur.execute("DELETE FROM sqlite_sequence WHERE name = ?", (_t,))

# ⚠ 演示数据把实时任务的间隔写成**旧默认值 60 秒**（见下方 tasks 表），
#   而 v2.0 的「实时合并间隔 60 → 5」是一次性迁移（`DbInitializer` 里 `if (v < 3)`）。
#   库里 SchemaVersion 已经是 4 时，这条迁移不会再跑 ⇒ 验收里
#   「⑤ 升级迁移把 60 归一为 5」必然失败。
#   把版本号退回 0（等价于「刚升级上来的旧库」），程序下次启动就会真的跑一遍这条迁移，
#   这样这条断言每次验收都在**真的验证迁移**，而不是只读一个碰巧正确的状态。
cur.execute("INSERT OR REPLACE INTO AppSetting(Key, Value) VALUES('SchemaVersion', '0')")

# ---------------- 路由规则 ----------------
rules = [
    # (分类一, 分类二, 名称, 类型(0文件/1文件夹), 源路径, 状态(1启用/0停用))
    ("财务", "发票", "电子发票转发", 0, r"D:\上游\发票\[yyyyMMdd]\invoice.zip", 1),
    ("财务", "对账", "对账文件分发", 1, r"D:\上游\对账\[yyyy-MM-dd]", 1),
    ("运营", "报表", "日报表转发", 0, r"D:\上游\报表\report_[MMdd].zip", 1),
    ("财务", "发票", "电子发票转发(旧)", 0, r"D:\上游\发票\旧\invoice.zip", 0),
    ("运营", "", "月度归档(暂停)", 1, r"D:\上游\归档\[yyyyMM]", 0),
]
rule_ids = []
for c1, c2, name, rtype, src, st in rules:
    cur.execute(
        "INSERT INTO RouteRule(Category1,Category2,RuleName,RuleType,SourcePath,Status,CreateTime,UpdateTime)"
        " VALUES(?,?,?,?,?,?,?,?)", (c1, c2, name, rtype, src, st, now, now))
    rule_ids.append(cur.lastrowid)

# 文件列表（文件夹类型）
for rid, fname, keep in ((rule_ids[1], "*.csv", 1), (rule_ids[1], "*.txt", 0), (rule_ids[4], "*.xls", 1)):
    cur.execute("INSERT INTO RuleFileItem(RuleId,FileName,KeepSource) VALUES(?,?,?)", (rid, fname, keep))

# 路由目标
targets = [
    (rule_ids[0], "下游A-影像系统", r"D:\下游\影像\[yyyyMMdd]", 1, ["*.log", "readme.txt"]),
    (rule_ids[0], "下游B-财务系统", r"D:\下游\财务\[yyyy-MM-dd]", 1, []),
    (rule_ids[1], "下游C-清算系统", r"D:\下游\清算", 0, ["*.tmp"]),
    (rule_ids[2], "下游A-影像系统", r"D:\下游\影像\报表\[MMdd]", 1, []),
    (rule_ids[4], "下游D-归档库", r"\\NAS\归档\[yyyyMM]", 0, []),
]
for rid, tn, tp, ex, excludes in targets:
    cur.execute("INSERT INTO RouteTarget(RuleId,TargetName,TargetPath,IsExtract,SortIndex) VALUES(?,?,?,?,0)",
                (rid, tn, tp, ex))
    tid = cur.lastrowid
    for e in excludes:
        cur.execute("INSERT INTO TargetExcludeItem(TargetId,FileName) VALUES(?,?)", (tid, e))

# ---------------- 监控任务 ----------------
# v2.6 起带「分组」（可空）：留两条同组便于验证分组视图，最后一条留空 = 未分组
tasks = [
    ("每日发票转发任务", "财务", 0, 0, "", "", "06:00:00", "22:00:00", 0, 60, 1, [rule_ids[0], rule_ids[2]]),
    ("工作日对账分发任务", "财务", 0, 1, "", "", "08:30:00", "18:00:00", 1, 300, 1, [rule_ids[1]]),
    ("每月首日归档任务", "归档", 2, 0, "", "1,3", "00:00:00", "00:00:00", 0, 60, 1, [rule_ids[4]]),
    ("每周一报表任务", "归档", 1, 0, "1,3,5", "", "07:00:00", "12:00:00", 1, 120, 1, [rule_ids[2]]),
    ("停用示例任务", "", 0, 0, "", "", "09:00:00", "17:00:00", 0, 60, 0, [rule_ids[3]]),
]
for name, grp, pt, dm, wo, mo, st, et, mm, iv, status, rids in tasks:
    cur.execute("INSERT INTO MonitorTask(TaskName,GroupName,PeriodType,DayMode,WeekOptionCodes,MonthOptionCodes,"
                "StartTime,EndTime,MonitorMode,IntervalSeconds,Status) VALUES(?,?,?,?,?,?,?,?,?,?,?)",
                (name, grp, pt, dm, wo, mo, st, et, mm, iv, status))
    tid = cur.lastrowid
    for r in rids:
        cur.execute("INSERT INTO TaskRuleRef(TaskId,RuleId) VALUES(?,?)", (tid, r))

# ---------------- 路由日志 ----------------
# 执行来源（v2.5.4 起细分）：0=手动执行 1=自动执行（文件变化）2=开启监控 3=结束监控
SRC_MANUAL, SRC_AUTO, SRC_START, SRC_END = 0, 1, 2, 3
rule_names = {r[0]: r[1] for r in zip(rule_ids, [r[2] for r in rules])}
logs = [
    (0, "每日发票转发任务", rule_names[rule_ids[0]],
     "复制了：D:\\上游\\发票\\20260930\\invoice.zip → D:\\下游\\影像\\20260930\\invoice.zip\r\n"
     "解压了：D:\\下游\\影像\\20260930\\invoice.zip，共 15 个文件\r\n"
     "删除了：D:\\下游\\影像\\20260930\\readme.txt",
     "2026-10-01 06:00:00.123", SRC_START),
    (0, "每日发票转发任务", rule_names[rule_ids[2]],
     "复制了：D:\\上游\\报表\\report_1001.zip → D:\\下游\\影像\\报表\\1001\\report_1001.zip\r\n"
     "解压了：D:\\下游\\影像\\报表\\1001\\report_1001.zip，共 3 个文件",
     "2026-10-01 06:00:01.456", SRC_START),
    (0, "工作日对账分发任务", rule_names[rule_ids[1]],
     "复制了：D:\\上游\\对账\\2026-10-01\\a.csv → D:\\下游\\清算\\a.csv\r\n"
     "移动了：D:\\上游\\对账\\2026-10-01\\b.txt → D:\\下游\\清算\\b.txt",
     "2026-10-01 08:30:00.789", SRC_AUTO),
    (0, "每日发票转发任务", rule_names[rule_ids[0]],
     "源文件不存在：D:\\上游\\发票\\20261001\\invoice.zip",
     "2026-10-01 22:00:00.012", SRC_END),
    (1, "每日发票转发任务", rule_names[rule_ids[0]],
     "复制了：D:\\上游\\发票\\20260930\\invoice.zip → D:\\下游\\财务\\2026-09-30\\invoice.zip",
     "2026-09-30 06:00:00.345", SRC_START),
    (1, "工作日对账分发任务", rule_names[rule_ids[1]],
     "复制了：D:\\上游\\对账\\2026-09-30\\a.csv → D:\\下游\\清算\\a.csv",
     "2026-09-30 08:30:00.678", SRC_AUTO),
]
for off, tn, rn, content, et, src in logs:
    bd = (datetime.today() - timedelta(days=off)).strftime("%Y-%m-%d")
    curl.execute("INSERT INTO RouteLog(BusinessDate,TaskName,RuleName,Content,ExecTime,ExecutionSource)"
                 " VALUES(?,?,?,?,?,?)", (bd, tn, rn, content, et, src))

# ---------------- 追加批量日志（用于验证分页） ----------------
# 当天 130 条 + 前 5 天每天 12 条，便于查看多页效果
extra = 0
for i in range(130):
    bd = datetime.today().strftime("%Y-%m-%d")
    et = datetime.today().strftime("%Y-%m-%d ") + "%02d:%02d:00.000" % (i // 60, i % 60)
    curl.execute("INSERT INTO RouteLog(BusinessDate,TaskName,RuleName,Content,ExecTime,ExecutionSource)"
                 " VALUES(?,?,?,?,?,?)",
                 (bd, "每日发票转发任务", rule_names[rule_ids[0]],
                  "复制了：D:\\上游\\发票\\%s\\batch_%03d.zip → D:\\下游\\影像\\%s\\batch_%03d.zip" % (
                      datetime.today().strftime("%Y%m%d"), i,
                      datetime.today().strftime("%Y%m%d"), i), et, SRC_AUTO))
    extra += 1
for d in range(1, 6):
    day = datetime.today() - timedelta(days=d)
    for i in range(12):
        curl.execute("INSERT INTO RouteLog(BusinessDate,TaskName,RuleName,Content,ExecTime,ExecutionSource)"
                     " VALUES(?,?,?,?,?,?)",
                     (day.strftime("%Y-%m-%d"), "每周一报表任务", rule_names[rule_ids[2]],
                      "复制了：D:\\上游\\报表\\report_%s_%02d.zip → D:\\下游\\影像\\报表\\%s\\" % (
                          day.strftime("%m%d"), i, day.strftime("%m%d")),
                      day.strftime("%Y-%m-%d ") + "07:%02d:00.000" % i, SRC_AUTO))
        extra += 1

c.commit()
cl.commit()
print("规则 %d 条，任务 %d 个，日志 %d 条（其中批量 %d 条）" % (len(rules), len(tasks), len(logs) + extra, extra))
c.close()
cl.close()
