using System;
using System.Diagnostics;
using System.IO;
using FileRouter.Core.Logging;
using FileRouter.Data;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AF（v2.9.9 / v2.9.10）：数据库打不开时的「现场记录 + 一次重试」。
    ///
    /// 背景：生产上偶发「查询历史日志 → 查询失败：unable to open database file」，重启后即恢复，
    /// 而日志文件里一个字都没有。v2.9.9 先补了「打开连接失败」这条路；
    /// v2.9.10 拿到真堆栈后发现失败点在 **`SQLite3.Step`**（连接已开好，是执行语句时才失败，
    /// 因为 WAL 库的 `-wal`/`-shm` 是第一次读才惰性打开），所以重试必须发生在**语句层**，
    /// 只重开连接不重执行语句是没用的。
    ///
    /// 本场景分两条路各钉一遍：
    ///   路 A（读）`Query`：失败 → 记「执行 SQL 失败」→ 清池 → 换新连接**重执行一次** → 仍失败才抛；
    ///   路 B（写）`ExecuteNonQuery`：**不重放**（INSERT/DELETE 重放代价比报错大），
    ///         打开阶段的失败由 OpenConnection 那层重试并记录，且不许把同一次失败记三遍。
    ///
    /// 造故障的办法：把 `RouterLog.db` 换成**同名目录**。文件在、目录在、盘没满，
    /// 但 SQLite 一定打不开 —— 不牵扯权限与磁盘，跑在哪台机器上都一样。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAF_DbOpenFailureDiagnostics()
        {
            Console.WriteLine("---- 场景 AF：数据库失败的现场记录与重试（v2.9.9 / v2.9.10）----");

            string logDir = Path.Combine(Path.GetTempPath(), "fr_e2e_af_log_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            LogService.Initialize(logDir, 0, 500, null, 10);

            string originalPath = SqliteHelper.GetPath(DbKind.Record);
            bool hadOriginal = !string.IsNullOrEmpty(originalPath);

            string dir = Path.Combine(Path.GetTempPath(), "fr_e2e_af_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string badPath = Path.Combine(dir, "RouterLog.db");

            try
            {
                SqliteHelper.Initialize(DbKind.Record, badPath);   // 先让它建出真文件
                File.Delete(badPath);
                Directory.CreateDirectory(badPath);                // 再用同名目录占位 → 必然打不开

                // ---------- 路 A：读语句（生产堆栈走的就是这条） ----------
                Exception caught = null;
                var sw = Stopwatch.StartNew();
                try { SqliteHelper.Query(DbKind.Record, "SELECT Id FROM RouteLog LIMIT 1;"); }
                catch (Exception ex) { caught = ex; }
                sw.Stop();

                Check("AF1 读语句失败时抛出异常（而不是静默返回空表）", caught != null,
                      caught == null ? "没有异常" : caught.GetType().Name);
                Check("AF2 异常类型仍是 SQLiteException（上层按类型兜底的代码不能漏接）",
                      caught is System.Data.SQLite.SQLiteException,
                      caught == null ? "(无异常)" : caught.GetType().FullName);

                string message = caught == null ? string.Empty : caught.Message;
                Check("AF3 消息里带上「已自动重试 1 次」，说明语句真的被重执行过",
                      message.Contains("已自动重试 1 次"), "message=" + message);
                Check("AF4 消息里带完整库文件路径（原来只有一句 unable to open database file）",
                      message.Contains(badPath), "message=" + message);
                Check("AF5 重试前等了约 200ms（耗时 >= 150ms）", sw.ElapsedMilliseconds >= 150,
                      "耗时=" + sw.ElapsedMilliseconds + "ms");

                string readLog = string.Join("\n", LogService.Memory.Snapshot().ToArray());
                Check("AF6 读路径的现场记录是「执行 SQL 失败」（能和「打开失败」区分开）",
                      readLog.Contains("执行 SQL 失败"), "日志片段=" + Tail(readLog, 400));
                Check("AF7 现场里有 SQL 摘要 + 库文件 + -wal/-shm 状态 + 进程句柄",
                      readLog.Contains("SQL=") && readLog.Contains("库文件=") &&
                      readLog.Contains("-wal") && readLog.Contains("-shm") && readLog.Contains("句柄"),
                      "日志片段=" + Tail(readLog, 500));
                Check("AF8 两次失败各记一条：第一次 WARN、第二次 ERROR",
                      CountOf(readLog, "执行 SQL 失败") == 2 &&
                      readLog.Contains("WARN") && readLog.Contains("ERROR"),
                      "出现次数=" + CountOf(readLog, "执行 SQL 失败"));

                // ---------- 路 B：写语句（不重放、不重复记录） ----------
                LogService.Memory.Clear();

                Exception writeEx = null;
                try { SqliteHelper.ExecuteNonQuery(DbKind.Record, "DELETE FROM RouteLog;"); }
                catch (Exception ex) { writeEx = ex; }

                string writeLog = string.Join("\n", LogService.Memory.Snapshot().ToArray());
                Check("AF9 写语句失败也带着重试提示与库路径（异常不会变成一句看不懂的话）",
                      writeEx is System.Data.SQLite.SQLiteException &&
                      writeEx.Message.Contains("已自动重试 1 次") && writeEx.Message.Contains(badPath),
                      writeEx == null ? "(无异常)" : writeEx.Message);
                Check("AF10 写路径的现场是「打开数据库失败」，且同一次失败只记两条（打开层 WARN + ERROR）",
                      CountOf(writeLog, "打开数据库失败") == 2,
                      "出现次数=" + CountOf(writeLog, "打开数据库失败"));
                Check("AF11 写路径不再多记一条「执行 SQL 失败（写入）」（否则一次失败刷三条）",
                      CountOf(writeLog, "执行 SQL 失败") == 0,
                      "日志片段=" + Tail(writeLog, 300));
            }
            finally
            {
                if (hadOriginal)
                {
                    try { SqliteHelper.Initialize(DbKind.Record, originalPath); } catch { }
                }
                try { Directory.Delete(badPath, true); } catch { }
                try { Directory.Delete(dir, true); } catch { }
                try { Directory.Delete(logDir, true); } catch { }
            }
        }

        private static string Tail(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "(空)";
            return text.Length <= max ? text : text.Substring(text.Length - max);
        }
    }
}
