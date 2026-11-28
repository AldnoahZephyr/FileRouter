using System;
using System.Collections.Generic;
using System.Reflection;
using FileRouter.Common;
using FileRouter.Core.Logging;
using NLog;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AE（v2.9.8）：批量执行时的日志开销优化。
    ///
    /// 这一轮改的两处都在「每条日志 / 每个文件都会走一遍」的路径上，出错不会报异常、
    /// 只会**悄悄变错**（少几行、多几行、边界差一），所以拿真值钉：
    /// ① <see cref="MemoryLogTarget"/> 的 O(1) 行数计数：环形队列该丢的丢、该留的留，
    ///    Count 与真实队列长度始终一致（原实现用 ConcurrentQueue.Count 每次遍历，慢但不会错；
    ///    改成自增计数后**一旦漏减就会永久漂移**，这正是要测的点）；
    /// ② <see cref="FileUtil.TryGetFreeSpace"/> 的按盘缓存：返回值语义不能变 ——
    ///    盘符根要给出正数、UNC 拿不到就返回 false（调用方据此跳过预检，绝不能变成「拒绝转发」）。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAE_LogBudgetAndFreeSpace()
        {
            Console.WriteLine("---- 场景 AE：日志开销优化 / 磁盘空间缓存（v2.9.8）----");

            // ---------- ① MemoryLogTarget：环形队列 + O(1) 计数 ----------
            var target = new MemoryLogTarget { Name = "e2e-ae", MaxLines = 100, Layout = "${message}" };
            target.SetConsoleMinLevel(LogLevel.Trace);

            for (int i = 0; i < 350; i++) WriteLog(target, LogEventInfo.Create(LogLevel.Info, "e2e", "第 " + i + " 行"));

            Check("AE1 写入 350 条、上限 100：Count 恰好等于上限（计数与队列同步，没有漂移）",
                  target.Count == 100, "实际=" + target.Count);

            List<string> snap = target.Snapshot();
            Check("AE2 队列长度与 Count 一致", snap.Count == target.Count, "快照=" + snap.Count + " Count=" + target.Count);
            Check("AE3 保留的是**最新**的 100 条（第 250 ～ 349 行）",
                  snap.Count == 100 && snap[0] == "第 250 行" && snap[99] == "第 349 行",
                  "首=" + (snap.Count > 0 ? snap[0] : "(空)") + " 末=" + (snap.Count > 0 ? snap[snap.Count - 1] : "(空)"));

            for (int i = 0; i < 40; i++) WriteLog(target, LogEventInfo.Create(LogLevel.Info, "e2e", "追加 " + i));
            Check("AE4 继续写入不涨破上限（多退少补，Trim 一次补到位）",
                  target.Count == 100, "实际=" + target.Count);

            target.Clear();
            Check("AE5 Clear 之后 Count 归零（漏减会让下一次写入永远不 Trim）",
                  target.Count == 0 && target.Snapshot().Count == 0, "实际=" + target.Count);

            WriteLog(target, LogEventInfo.Create(LogLevel.Info, "e2e", "清空后的第一行"));
            Check("AE6 清空后还能正常接收新行", target.Count == 1, "实际=" + target.Count);

            // ---------- ② TryGetFreeSpace：按盘缓存后语义不变 ----------
            long free;
            bool okSystem = FileUtil.TryGetFreeSpace(Environment.GetFolderPath(Environment.SpecialFolder.Windows), out free);
            Check("AE7 盘符路径能拿到可用空间（正数）", okSystem && free > 0,
                  "ok=" + okSystem + " free=" + free);

            long freeAgain;
            bool okAgain = FileUtil.TryGetFreeSpace(Environment.GetFolderPath(Environment.SpecialFolder.Windows), out freeAgain);
            Check("AE8 同一块盘连续调用结果一致（走缓存也不能变味）",
                  okAgain == okSystem && freeAgain == free, "第二次=" + freeAgain);

            long uncFree;
            bool okUnc = FileUtil.TryGetFreeSpace(@"\\192.0.2.1\share\sub", out uncFree);
            Check("AE9 UNC 路径返回 false（调用方跳过预检，绝不阻断转发）", !okUnc && uncFree == 0);

            long emptyFree;
            bool okEmpty = FileUtil.TryGetFreeSpace("", out emptyFree);
            Check("AE10 空路径返回 false（不抛异常）", !okEmpty);
        }

        /// <summary>
        /// NLog 的 Target.Write(LogEventInfo) 是 protected override，产品代码不该为测试开 public 口子，
        /// 这里用反射直接喂事件（E2E 里只有这一步用到反射，比改产品可见性安全）。
        /// </summary>
        private static void WriteLog(MemoryLogTarget target, LogEventInfo ev)
        {
            MethodInfo m = typeof(MemoryLogTarget).GetMethod(
                "Write",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null,
                new[] { typeof(LogEventInfo) },
                null);
            m.Invoke(target, new object[] { ev });
        }
    }
}
