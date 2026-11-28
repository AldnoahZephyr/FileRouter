using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Data;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AJ（v2.9.15）：实时触发时「源已经不在」不算一次执行。
    ///
    /// 现场：一个实时任务下 6 条规则，源文件都在同一个目录（同一个源文件），
    /// 执行日志里却出现「源文件不存在：…」的自动执行行 —— 而那条规则这次根本没有源。
    ///
    /// 两个来源，各钉一遍：
    ///   ① **执行时刻**才判源**：事件是按路径精确匹配叫醒规则的，但真正执行要等合并窗口，
    ///      到那一刻源可能已经被同批的前一条规则搬走了（「不保留源文件」）。
    ///      → 执行器在实时触发下先看源还在不在，不在就直接返回，不写执行日志。
    ///   ② **删除事件**本身：文件型规则被删除事件叫醒毫无意义（源都删了，无从复制/移动），
    ///      最常见的来源就是它自己 —— 规则把源搬走 → 删除事件 → 又叫醒自己一次。
    ///      → 删除事件只叫醒文件夹型规则。
    ///
    /// 为什么要在 E2E 里做：这两条都发生在「执行/事件」这一层，界面上根本看不出来 ——
    /// 只看界面的话，跳过与「悄悄漏执行」完全一样。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAJ_RealtimeSkipWhenSourceMissing(string root)
        {
            Console.WriteLine();
            Console.WriteLine("=== 场景 AJ：实时触发时源不存在就不算一次执行（v2.9.15） ===");

            string originalRecord = SqliteHelper.GetPath(DbKind.Record);
            string originalMain = SqliteHelper.GetPath(DbKind.Main);
            string originalCalendar = SqliteHelper.GetPath(DbKind.Calendar);

            string dir = Path.Combine(root, "aj");
            Directory.CreateDirectory(dir);
            string srcDir = Path.Combine(dir, "src");
            string outDir = Path.Combine(dir, "out");
            string recvDir = Path.Combine(dir, "src", "recv");
            Directory.CreateDirectory(srcDir);
            Directory.CreateDirectory(outDir);

            DateTime day = new DateTime(2026, 11, 20);

            try
            {
                // 独立三库：本场景要往 RouteLog 里数行数，不能和其它场景混在一起
                SqliteHelper.Initialize(DbKind.Main, Path.Combine(dir, "FileRouter.db"));
                SqliteHelper.Initialize(DbKind.Record, Path.Combine(dir, "RouterLog.db"));
                SqliteHelper.Initialize(DbKind.Calendar, Path.Combine(dir, "Calendar.db"));
                DbInitializer.EnsureCreated();

                var executor = new RuleExecutor(new RouteLogRepository());

                RouteRule fileRule = NewRule(9101, "AJ-文件规则", RuleType.File,
                    Path.Combine(srcDir, "清算_[yyyyMMdd].rar"), outDir);
                RouteRule folderRule = NewRule(9102, "AJ-文件夹规则", RuleType.Folder, recvDir, outDir);

                int baseline = CountRouteLogs();

                // ---------- ① 源不存在 + 实时触发 ----------
                RouteLogEntry skipped = executor.Execute(fileRule, day, "AJ任务", "实时触发",
                    null, ExecutionSource.Auto, true);

                Check("AJ1 源文件不存在时，实时触发直接跳过（返回 null，连「开始执行」都不打）",
                      skipped == null, "返回值=" + (skipped == null ? "null" : "有日志"));

                Check("AJ2 跳过时不往执行日志表插空记录（界面上不会再多一条「源文件不存在」）",
                      CountRouteLogs() == baseline, "日志行数=" + CountRouteLogs() + " 基线=" + baseline);

                // ---------- ② 同一规则的其它触发方式不受影响 ----------
                RouteLogEntry started = executor.Execute(fileRule, day, "AJ任务", "启动触发",
                    null, ExecutionSource.MonitorStart);

                Check("AJ3 启动触发/手动执行不受影响：源不存在仍然明确记一条（这是用户要求跑的一次）",
                      started != null && started.Content != null && started.Content.Contains("源文件不存在"),
                      started == null ? "(没返回)" : started.Content);

                Check("AJ4 这一条确实写进了日志表（查询界面能看到）",
                      CountRouteLogs() == baseline + 1, "日志行数=" + CountRouteLogs());

                // ---------- ③ 源真的在 → 实时触发照常执行 ----------
                string realFile = Path.Combine(srcDir, "清算_20261120.rar");
                File.WriteAllText(realFile, "not-a-zip-but-copy-only");

                int beforeRun = CountRouteLogs();
                RouteLogEntry ran = executor.Execute(fileRule, day, "AJ任务", "实时触发",
                    null, ExecutionSource.Auto, true);
                string[] landed = Directory.GetFiles(outDir);

                Check("AJ5 源存在时实时触发照常执行（这个开关不会把正常路径一起挡掉）",
                      ran != null && CountRouteLogs() == beforeRun + 1 && landed.Length == 1,
                      ran == null ? "返回值=null" : ("日志行数=" + CountRouteLogs() + " 目标文件=" + landed.Length));

                // ---------- ④ 文件夹型规则同样适用 ----------
                int beforeFolder = CountRouteLogs();
                RouteLogEntry folderSkipped = executor.Execute(folderRule, day, "AJ任务", "实时触发",
                    null, ExecutionSource.Auto, true);

                Check("AJ6 文件夹型规则的源目录不存在时也跳过（不是只管文件型）",
                      folderSkipped == null && CountRouteLogs() == beforeFolder,
                      "返回值=" + (folderSkipped == null ? "null" : "有日志") + " 日志行数=" + CountRouteLogs());

                Directory.CreateDirectory(recvDir);
                File.WriteAllText(Path.Combine(recvDir, "a.txt"), "hello");
                int beforeFolderRun = CountRouteLogs();
                RouteLogEntry folderRan = executor.Execute(folderRule, day, "AJ任务", "实时触发",
                    null, ExecutionSource.Auto, true);

                Check("AJ7 源目录存在时文件夹型规则照常执行",
                      folderRan != null && CountRouteLogs() == beforeFolderRun + 1,
                      folderRan == null ? "返回值=null" : ("日志行数=" + CountRouteLogs()));

                CheckDeletedEventOnlyWakesFolderRule(srcDir);
            }
            finally
            {
                try
                {
                    if (!string.IsNullOrEmpty(originalMain)) SqliteHelper.Initialize(DbKind.Main, originalMain);
                    if (!string.IsNullOrEmpty(originalRecord)) SqliteHelper.Initialize(DbKind.Record, originalRecord);
                    if (!string.IsNullOrEmpty(originalCalendar)) SqliteHelper.Initialize(DbKind.Calendar, originalCalendar);
                }
                catch { }
            }
        }

        /// <summary>
        /// 删除事件该不该叫醒规则（v2.9.15）。
        ///
        /// 这里直接反射调私有的 `MarkPendingForPath`：它做的全是内存运算，不碰磁盘，
        /// 因此可以脱离真实的 FileSystemWatcher 验证 —— 而真实监听器什么时候投递事件、
        /// 投递几条，在测试里根本无法稳定复现。
        /// </summary>
        private static void CheckDeletedEventOnlyWakesFolderRule(string srcDir)
        {
            Type rtType = typeof(TaskRuntime);
            MethodInfo build = rtType.GetMethod("BuildPathMatcher", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo mark = rtType.GetMethod("MarkPendingForPath", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo pendingField = rtType.GetField("_pending", BindingFlags.NonPublic | BindingFlags.Instance);

            if (build == null || mark == null || pendingField == null)
            {
                Check("AJ8 反射拿不到 RulePathMatcher/MarkPendingForPath/_pending", false, "签名变了就得同步改本用例");
                return;
            }

            var fileRule = new RouteRule
            {
                Id = 9201,
                RuleName = "AJ-删除事件-文件规则",
                RuleType = RuleType.File,
                SourcePath = Path.Combine(srcDir, "清算_[yyyyMMdd].rar")
            };
            var folderRule = new RouteRule
            {
                Id = 9202,
                RuleName = "AJ-删除事件-文件夹规则",
                RuleType = RuleType.Folder,
                SourcePath = srcDir
            };

            var rules = new List<RouteRule> { fileRule, folderRule };
            var matcherList = (IList)Activator.CreateInstance(
                typeof(List<>).MakeGenericType(build.ReturnType));
            // v2.9.16：BuildPathMatcher 多了业务日期参数（文件名筛选条件要按业务日期展开占位符）
            foreach (RouteRule r in rules) matcherList.Add(build.Invoke(null, new object[] { r, DateTime.Today }));

            string eventPath = Path.Combine(srcDir, "清算_20261120.rar");

            // 删除事件
            var onDelete = NewRuntime(rules);
            mark.Invoke(onDelete, new object[] { matcherList, eventPath, true });
            var pendingOnDelete = (IDictionary)pendingField.GetValue(onDelete);

            Check("AJ8 删除事件只叫醒文件夹型规则（文件型规则叫醒也只会得到「源文件不存在」）",
                  pendingOnDelete != null && !pendingOnDelete.Contains(fileRule.Id) && pendingOnDelete.Contains(folderRule.Id),
                  "被叫醒的规则=" + Keys(pendingOnDelete));

            // 新建/修改事件：两类规则都该叫醒（别把正常触发一起改没了）
            var onWrite = NewRuntime(rules);
            mark.Invoke(onWrite, new object[] { matcherList, eventPath, false });
            var pendingOnWrite = (IDictionary)pendingField.GetValue(onWrite);

            Check("AJ9 新建/修改事件仍然叫醒两类规则（只收窄了删除事件，没伤到正常触发）",
                  pendingOnWrite != null && pendingOnWrite.Contains(fileRule.Id) && pendingOnWrite.Contains(folderRule.Id),
                  "被叫醒的规则=" + Keys(pendingOnWrite));
        }

        private static TaskRuntime NewRuntime(List<RouteRule> rules)
        {
            var task = new MonitorTask
            {
                Id = 9300,
                TaskName = "AJ任务",
                MonitorMode = MonitorMode.Realtime,
                AutoRunOnStart = false,
                AutoRunOnEnd = false
            };
            return new TaskRuntime(task, rules, MissingDirStrategy.ClimbToParent, null);
        }

        private static RouteRule NewRule(long id, string name, RuleType type, string source, string targetDir)
        {
            var rule = new RouteRule
            {
                Id = id,
                RuleName = name,
                RuleType = type,
                SourcePath = source,
                SourceKind = SourceLocation.Local,
                Status = EnableStatus.Enabled
            };
            rule.Targets.Add(new RouteTarget
            {
                RuleId = id,
                TargetName = "AJ-目标",
                TargetPath = targetDir,
                IsExtract = ExtractOption.No,
                KeepArchive = true
            });
            return rule;
        }

        private static int CountRouteLogs()
        {
            object v = SqliteHelper.ExecuteScalar(DbKind.Record, "SELECT COUNT(*) FROM RouteLog;");
            return v == null ? -1 : Convert.ToInt32(v);
        }

        private static string Keys(IDictionary dict)
        {
            if (dict == null) return "(空)";
            var parts = new List<string>();
            foreach (object k in dict.Keys) parts.Add(Convert.ToString(k));
            return parts.Count == 0 ? "(空)" : string.Join(",", parts.ToArray());
        }
    }
}
