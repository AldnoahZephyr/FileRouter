# -*- coding: utf-8 -*-
"""生成《使用手册》用的**演示数据**（不碰任何生产库）。

为什么要有这个东西：手册里的截图不能出现真实客户名、内网地址、真实目录结构。
所以拍图前先造一套「像真的、但全是假的」数据：演示用的目录、规则、任务、远程服务器，
再让程序自己跑一遍，日志也就是真的（不是硬写进库的假记录）。

用法：
    python tools/make_demo_data.py <演示目录>          # 例如 %TEMP%\\fr_demo
    python tools/make_demo_data.py <演示目录> --reset  # 连 Data 一起清掉重来

流程（脚本会自动做）：
    1. 建 D:\\Demo 下的收发目录与示例文件；
    2. 若 <演示目录>\\Data 不存在，先短暂启动一次 exe 让它建库建表（schema 由程序自己保证）；
    3. 往库里写演示用的远程服务器 / 规则 / 任务；
    4. 打印一份清单，接着自己启动 exe 拍手册图。
"""

from __future__ import print_function

import os
import sqlite3
import subprocess
import sys
import time

# 演示数据的根目录：刻意用「Demo」这种一眼假的路径
DEMO_ROOT = r"D:\Demo"

INBOX = os.path.join(DEMO_ROOT, "收件")
OUTBOX = os.path.join(DEMO_ROOT, "下游")


def ensure_dirs():
    dirs = [
        os.path.join(INBOX, "行情", "日终"),
        os.path.join(INBOX, "估值", "SEND"),
        os.path.join(INBOX, "清算"),
        os.path.join(INBOX, "资讯", "20261026"),
        os.path.join(INBOX, "对账"),
        os.path.join(INBOX, "监管"),
        os.path.join(OUTBOX, "数据中心"),
        os.path.join(OUTBOX, "报表平台"),
        os.path.join(OUTBOX, "估值系统"),
        os.path.join(OUTBOX, "归档"),
        os.path.join(OUTBOX, "对账平台"),
    ]
    for d in dirs:
        if not os.path.isdir(d):
            os.makedirs(d)


def write_files():
    """放几个样例文件，让「启动扫描」能真的执行出日志。"""
    samples = [
        (os.path.join(INBOX, "行情", "日终"), "行情快照_20261026.csv"),
        (os.path.join(INBOX, "行情", "日终"), "盘后成交_20261026.csv"),
        (os.path.join(INBOX, "估值", "SEND"), "估值表_20261026.xml"),
        (os.path.join(INBOX, "清算"), "清算明细_20261026.txt"),
        (os.path.join(INBOX, "资讯", "20261026"), "资讯摘要_20261026.csv"),
        (os.path.join(INBOX, "监管"), "监管报表_202610.xlsx"),
    ]
    for d, name in samples:
        p = os.path.join(d, name)
        if not os.path.exists(p):
            with open(p, "wb") as f:
                f.write(b"demo\r\n")


def wait_schema(exe, workdir, seconds=40):
    """短暂启动一次程序，等它把三个库建出来，然后关掉。"""
    p = subprocess.Popen([exe], cwd=workdir)
    data = os.path.join(workdir, "Data")
    for _ in range(seconds * 2):
        time.sleep(0.5)
        if os.path.exists(os.path.join(data, "FileRouter.db")):
            time.sleep(2.5)
            break
    p.kill()
    p.wait()
    time.sleep(1.0)


def insert_demo(db):
    c = sqlite3.connect(db)
    cur = c.cursor()
    for t in ("TaskRuleRef", "RuleFileItem", "TargetExcludeItem", "RouteTarget",
              "RouteRule", "MonitorTask", "RemoteServer"):
        cur.execute("DELETE FROM %s" % t)

    now = "2026-10-26 09:00:00"

    # ---- 远程服务器：两条，一条 FTP 一条 FTPS（演示用域名，不对应任何真实主机）----
    servers = [
        (u"演示-行情FTP", 1, u"ftp.example.com", 21, u"/pub/quotes", u"demo", "",
         u"行情文件下行（演示）", 0),
        (u"演示-估值FTPS", 3, u"ftps.example.com", 990, u"/data/valuation", u"demo", "",
         u"估值表上行，隐式加密（演示）", 1),
        (u"演示-清算SFTP", 2, u"sftp.example.com", 22, u"/out/settle", u"demo", "",
         u"清算文件下行（演示）", 0),
    ]
    for s in servers:
        cur.execute(
            "INSERT INTO RemoteServer(Name,ServerType,Host,Port,RootPath,Account,Password,"
            "Remark,FtpsMode,CreateTime,UpdateTime) VALUES(?,?,?,?,?,?,?,?,?,?,?)",
            s + (now, now))

    # ---- 规则：6 条，覆盖「带通配符 / 带筛选文件 / 远程源 / 已停用」四种形态 ----
    rules = [
        # (分类1, 分类2, 名称, 备注, 类型, 源路径, SourceKind, RemoteId, 状态)
        (u"行情", u"日终", u"行情日终文件分发", u"收盘后把行情快照分发给数据中心与报表平台",
         1, os.path.join(INBOX, "行情", "日终"), 0, 0, 1),
        (u"估值", u"日终", u"估值数据转发", u"估值表与完成标记一起送下游",
         1, os.path.join(INBOX, "估值", "SEND"), 0, 0, 1),
        (u"清算", u"日终", u"清算文件归档", u"解压后归档到归档目录",
         1, os.path.join(INBOX, "清算"), 0, 0, 1),
        (u"资讯", u"实时", u"资讯文件同步", u"源目录按业务日期分天，用日期占位符",
         1, os.path.join(INBOX, "资讯", "[yyyyMMdd]"), 0, 0, 1),
        (u"结算", u"日终", u"对账文件推送", u"已停用：等对端确认格式后再开",
         1, os.path.join(INBOX, "对账"), 0, 0, 0),
        (u"监管", u"月报", u"监管报表报送", u"按月报送，从远程服务器取件",
         1, u"/out/report", 1, 3, 1),
    ]
    rule_ids = {}
    for r in rules:
        cur.execute(
            "INSERT INTO RouteRule(Category1,Category2,RuleName,Remark,RuleType,SourcePath,"
            "SourceKind,RemoteServerId,Status,CreateTime,UpdateTime) VALUES(?,?,?,?,?,?,?,?,?,?,?)",
            r + (now, now))
        rule_ids[r[2]] = cur.lastrowid

    # 列表按「更新时间倒序」排，所以「谁排第一」靠更新时间控制。
    # 手册要拍一条带两个筛选文件的规则 —— 估值数据转发（*.xml + *.xml.ok），让它排第一。
    rule_order = [u"估值数据转发", u"行情日终文件分发", u"清算文件归档",
                  u"资讯文件同步", u"监管报表报送", u"对账文件推送"]
    for i, name in enumerate(rule_order):
        cur.execute("UPDATE RouteRule SET UpdateTime=? WHERE Id=?",
                    ("2026-10-26 %02d:00:00" % (11 - i), rule_ids[name]))

    # ---- 每条规则的文件项（筛选文件）----
    items = {
        u"行情日终文件分发": [(u"*.csv", 1)],
        u"估值数据转发": [(u"*.xml", 1), (u"*.xml.ok", 0)],
        u"清算文件归档": [(u"*.txt", 1)],
        u"资讯文件同步": [(u"*.csv", 1)],
        u"对账文件推送": [(u"*.xlsx", 1)],
        u"监管报表报送": [(u"*.xlsx", 1)],
    }
    for name, lst in items.items():
        for fn, keep in lst:
            cur.execute("INSERT INTO RuleFileItem(RuleId,FileName,KeepSource) VALUES(?,?,?)",
                        (rule_ids[name], fn, keep))

    # ---- 每条规则的路由（目标位置）----
    targets = {
        u"行情日终文件分发": [
            (u"数据中心", os.path.join(OUTBOX, "数据中心"), 0, 1, 0),
            (u"报表平台", os.path.join(OUTBOX, "报表平台"), 0, 1, 1),
        ],
        u"估值数据转发": [
            (u"估值系统", os.path.join(OUTBOX, "估值系统"), 0, 1, 0),
        ],
        u"清算文件归档": [
            (u"归档", os.path.join(OUTBOX, "归档"), 1, 0, 0),
        ],
        u"资讯文件同步": [
            (u"数据中心", os.path.join(OUTBOX, "数据中心"), 0, 1, 0),
        ],
        u"对账文件推送": [
            (u"对账平台", os.path.join(OUTBOX, "对账平台"), 0, 1, 0),
        ],
        u"监管报表报送": [
            (u"报表平台", os.path.join(OUTBOX, "报表平台"), 0, 1, 0),
        ],
    }
    for name, lst in targets.items():
        for i, (tn, tp, extr, keepa, filt) in enumerate(lst):
            cur.execute(
                "INSERT INTO RouteTarget(RuleId,TargetName,TargetPath,IsExtract,KeepArchive,"
                "FilterMode,SortIndex) VALUES(?,?,?,?,?,?,?)",
                (rule_ids[name], tn, tp, extr, keepa, filt, i))

    # ---- 任务：4 条，分组 + 日历 + 偏移都用到 ----
    # (名称, 备注, 分组, PeriodType, DayMode, 开始, 结束, MonitorMode, 间隔, 状态,
    #  启动时自动跑, 结束时自动跑, 偏移, 偏移模式, 日历)
    # 任务列表按 Id 排，所以**插入顺序就是显示顺序**。
    # 把「月报-监管报送」放第一条：它的日历是「银行间」，编辑窗截图里这个字段才有内容可看。
    tasks = [
        (u"月报-监管报送", u"每月末跑一次，日历用银行间", u"监管", 0, 0,
         "20:00:00", "23:00:00", 0, 60, 1, 0, 0, 0, 0, 1),
        (u"交易日-行情分发", u"盘中实时盯，收盘后再补一轮", u"行情", 0, 1,
         "08:30:00", "23:59:00", 0, 60, 1, 1, 1, 0, 0, 0),
        (u"日终-估值转发", u"估值表出来就送", u"结算", 0, 0,
         "17:30:00", "23:59:00", 1, 300, 1, 1, 1, 0, 0, 0),
        (u"日终-清算归档", u"", u"结算", 0, 1,
         "18:00:00", "23:59:00", 1, 600, 1, 0, 1, -1, 0, 0),
    ]
    task_ids = {}
    for t in tasks:
        cur.execute(
            "INSERT INTO MonitorTask(TaskName,Remark,GroupName,PeriodType,DayMode,"
            "WeekOptionCodes,MonthOptionCodes,StartTime,EndTime,MonitorMode,IntervalSeconds,"
            "Status,AutoRunOnStart,AutoRunOnEnd,BusinessDateOffset,BusinessDateOffsetMode,"
            "CalendarKind) VALUES(?,?,?,?,?,'','',?,?,?,?,?,?,?,?,?,?)", t)
        task_ids[t[0]] = cur.lastrowid

    rel = {
        u"交易日-行情分发": [u"行情日终文件分发", u"资讯文件同步"],
        u"日终-估值转发": [u"估值数据转发"],
        u"日终-清算归档": [u"清算文件归档"],
        u"月报-监管报送": [u"监管报表报送"],
    }
    for tname, rnames in rel.items():
        for rn in rnames:
            cur.execute("INSERT INTO TaskRuleRef(TaskId,RuleId) VALUES(?,?)",
                        (task_ids[tname], rule_ids[rn]))

    # 拍图需要的两个开关：允许手动执行（否则【执行】按钮不可用）、主页先按任务平铺
    for k, v in ((u"Home.AllowManualExecute", u"1"), (u"Home.GroupTasks", u"0")):
        cur.execute("INSERT INTO AppSetting(Key,Value) VALUES(?,?) "
                    "ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value", (k, v))

    c.commit()
    c.close()
    print(u"  演示数据：远程服务器 %d 条 / 规则 %d 条 / 任务 %d 条"
          % (len(servers), len(rules), len(tasks)))


def main(argv):
    if not argv:
        print(__doc__)
        return 1
    workdir = os.path.abspath(argv[0])
    exe = os.path.join(workdir, "FileRouter.exe")
    if not os.path.exists(exe):
        print(u"找不到 %s" % exe)
        return 1

    data = os.path.join(workdir, "Data")
    if "--reset" in argv and os.path.isdir(data):
        import shutil
        shutil.rmtree(data)
        print(u"  已清空 %s" % data)

    ensure_dirs()
    write_files()
    print(u"  已建演示目录：%s" % DEMO_ROOT)

    if not os.path.exists(os.path.join(data, "FileRouter.db")):
        print(u"  首次运行，先让程序自己建库…")
        wait_schema(exe, workdir)
    insert_demo(os.path.join(data, "FileRouter.db"))
    print(u"完成。接着启动 %s 拍图即可。" % exe)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
