using System;
using System.Collections.Generic;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AD（v2.9.7）：日志「耗时」字段 + 定时自动退出/重启。
    ///
    /// 这三块都是**纯内存逻辑**，直接调函数验真值，比 grep 源码可靠：
    /// ① <see cref="RouteLogEntry.ElapsedText"/>：耗时文案的三档展示（0 → 「-」、
    ///    一秒内 → 毫秒、其余 → 秒），列表、明细、CSV 三处共用这一个属性，钉住它就钉住了三处；
    /// ② <see cref="AutoExitService.IsTimeInTaskRange"/> / <see cref="FindConflictingTask"/>：
    ///    设置保存与任务保存共用的冲突口径 —— 两端含、end&lt;start 放过、只认启用中的任务；
    /// ③ <see cref="SettingRepository.ParseAutoExitTime"/>：库里被手工写脏时回退默认值，
    ///    绝不让后台定时器读到坏值。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAD_ElapsedAndAutoExit()
        {
            Console.WriteLine("---- 场景 AD：日志耗时字段 / 定时自动退出与重启（v2.9.7）----");

            // ---------- ① 耗时文案 ----------
            var e = new RouteLogEntry();
            Check("AD1 耗时默认 0，展示为「-」（老记录没有该数据）",
                  e.ElapsedMs == 0 && e.ElapsedText == "-", "实际=" + e.ElapsedText);

            e.ElapsedMs = 850;
            Check("AD2 一秒内显示毫秒", e.ElapsedText == "850 毫秒", "实际=" + e.ElapsedText);

            e.ElapsedMs = 1250;
            Check("AD3 一秒以上显示到百分之一秒", e.ElapsedText == "1.25 秒", "实际=" + e.ElapsedText);

            e.ElapsedMs = 65000;
            Check("AD4 整秒不带多余的 .0", e.ElapsedText == "65 秒", "实际=" + e.ElapsedText);

            e.ElapsedMs = -5;
            Check("AD5 负数（写脏数据）也按「-」展示", e.ElapsedText == "-", "实际=" + e.ElapsedText);

            // ---------- ② 时点冲突判定（设置保存 / 任务保存共用） ----------
            var s = new TimeSpan(9, 0, 0);
            var t = new TimeSpan(17, 0, 0);

            Check("AD6 区间中间算冲突", AutoExitService.IsTimeInTaskRange(new TimeSpan(12, 0, 0), s, t));
            Check("AD7 恰好压住开始时间也算冲突（会和开始触发抢窗口）",
                  AutoExitService.IsTimeInTaskRange(s, s, t));
            Check("AD8 恰好压住结束时间也算冲突（会和结束触发抢窗口）",
                  AutoExitService.IsTimeInTaskRange(t, s, t));
            Check("AD9 区间外不算冲突",
                  !AutoExitService.IsTimeInTaskRange(new TimeSpan(8, 59, 59), s, t)
                  && !AutoExitService.IsTimeInTaskRange(new TimeSpan(17, 0, 1), s, t));
            Check("AD10 end<start 属数据异常，按不冲突放过（不扩大拦截面）",
                  !AutoExitService.IsTimeInTaskRange(new TimeSpan(12, 0, 0), t, s));
            Check("AD11 单次执行（start==end）只有恰好相等才算冲突",
                  AutoExitService.IsTimeInTaskRange(new TimeSpan(20, 0, 0), new TimeSpan(20, 0, 0), new TimeSpan(20, 0, 0))
                  && !AutoExitService.IsTimeInTaskRange(new TimeSpan(20, 0, 1), new TimeSpan(20, 0, 0), new TimeSpan(20, 0, 0)));

            var tasks = new List<MonitorTask>
            {
                new MonitorTask { TaskName = "停用任务", StartTime = new TimeSpan(1, 0, 0), EndTime = new TimeSpan(3, 0, 0), Status = EnableStatus.Disabled },
                new MonitorTask { TaskName = "日终任务", StartTime = new TimeSpan(17, 30, 0), EndTime = new TimeSpan(23, 0, 0), Status = EnableStatus.Enabled },
                new MonitorTask { TaskName = "盘中任务", StartTime = new TimeSpan(8, 30, 0), EndTime = new TimeSpan(15, 0, 0), Status = EnableStatus.Enabled }
            };
            Check("AD12 落在启用中任务区间内 → 报出任务名",
                  AutoExitService.FindConflictingTask(tasks, new TimeSpan(20, 0, 0)) == "日终任务",
                  "实际=" + (AutoExitService.FindConflictingTask(tasks, new TimeSpan(20, 0, 0)) ?? "null"));
            Check("AD13 停用任务不参与拦截",
                  AutoExitService.FindConflictingTask(tasks, new TimeSpan(2, 0, 0)) == null,
                  "实际=" + (AutoExitService.FindConflictingTask(tasks, new TimeSpan(2, 0, 0)) ?? "null"));
            Check("AD14 空表 / null 都不拦",
                  AutoExitService.FindConflictingTask(new List<MonitorTask>(), new TimeSpan(12, 0, 0)) == null
                  && AutoExitService.FindConflictingTask(null, new TimeSpan(12, 0, 0)) == null);

            // ---------- ③ 时点解析（库值被写脏时回退默认，不抛异常） ----------
            Check("AD15 标准格式 HH:mm:ss 能解析", SettingRepository.ParseAutoExitTime("02:30:00") == new TimeSpan(2, 30, 0));
            Check("AD16 容忍 HH:mm（手工改库）", SettingRepository.ParseAutoExitTime("03:05") == new TimeSpan(3, 5, 0));
            Check("AD17 坏值回退默认 " + SettingKeys.DefaultAutoExitTime,
                  SettingRepository.ParseAutoExitTime("not-a-time") == TimeSpan.Parse(SettingKeys.DefaultAutoExitTime)
                  && SettingRepository.ParseAutoExitTime("") == TimeSpan.Parse(SettingKeys.DefaultAutoExitTime)
                  && SettingRepository.ParseAutoExitTime(null) == TimeSpan.Parse(SettingKeys.DefaultAutoExitTime));

            // ---------- ④ 库结构版本 ----------
            Check("AD18 库结构版本已升到 10（RouteLog.ElapsedMs 由 UpgradeSchema 补列，老库启动即迁移）",
                  DbInitializer.CurrentSchemaVersion == 10,
                  "实际=" + DbInitializer.CurrentSchemaVersion);
        }
    }
}
