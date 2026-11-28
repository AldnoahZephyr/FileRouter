using System;
using System.IO;
using System.Threading;

namespace FileRouter.Common
{
    /// <summary>
    /// 文件移动策略。
    ///
    /// 背景：文件夹规则里「不保留原文件」以前是「先复制到目标目录、再把源文件删掉」。
    /// 这种做法既多了一次完整写入，又形成了「短时间内大量写新文件 + 删旧文件」的组合，
    /// 这种特征非常接近勒索软件（加密写入新文件后删除原文件），容易被亚信、深信服等安全软件拦截。
    ///
    /// 因此改为直接「移动」：
    ///   · 同一磁盘分区内，<see cref="File.Move"/> 只是一次目录项改名（Rename），几乎无 IO、瞬时完成；
    ///   · 跨分区时由操作系统内部完成，行为与资源管理器剪切/粘贴一致；
    ///   · 同样带重试（应对文件仍被上游占用）与节流（避免出现爆发式文件操作特征）。
    ///
    /// 节流参数与删除节流共用【参数设置 - 安全】中的配置。
    /// </summary>
    public static class FileMovePolicy
    {
        private static int _movedSincePause;
        private static readonly object _throttleLock = new object();

        /// <summary>
        /// 移动单个文件（目标已存在时，先按删除策略清理目标再移动，等价于「覆盖」语义）。
        /// </summary>
        /// <returns>移动成功返回 true</returns>
        public static bool Move(string source, string dest, int retry = 3, int delayMs = 200)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(dest)) return false;
            if (!File.Exists(source)) return false;

            string srcFull = Path.GetFullPath(source);
            string dstFull = Path.GetFullPath(dest);

            // 源与目标完全一致：无需任何操作
            if (string.Equals(srcFull, dstFull, StringComparison.OrdinalIgnoreCase)) return true;

            FileUtil.EnsureDirectory(Path.GetDirectoryName(dstFull));

            Exception last = null;
            for (int i = 0; i < retry; i++)
            {
                string backup = null;
                try
                {
                    if (File.Exists(dstFull))
                    {
                        // v2.6.3：**绝不能先删目标**。
                        // 原实现是「删目标 → 移动 → 失败重试」，一旦移动连试 3 次都失败
                        //（源文件被上游占用 / 跨分区网络盘抖动 / 权限不足），
                        // 目标目录里的旧文件已经被删掉、新文件又没进来 —— 旧文件永久丢失，
                        // 而默认删除策略是「直接删除」，删掉即不可恢复。
                        //
                        // 现在改成「先把旧文件改名成同目录备份 → 再移动 → 成功后才清理备份」：
                        // 分区内改名只是改目录项（瞬时、无写入），移动失败就把备份改回原名，
                        // 于是无论这一步以何种方式失败，两个文件都还在。
                        backup = dstFull + BackupSuffix + Guid.NewGuid().ToString("N").Substring(0, 8);
                        File.Move(dstFull, backup);
                    }

                    File.Move(srcFull, dstFull);
                    Throttle();
                    DeleteBackup(backup);
                    return true;
                }
                catch (Exception ex)
                {
                    last = ex;
                    RestoreBackup(backup, dstFull);
                    Thread.Sleep(delayMs);
                }
            }

            throw new IOException(
                string.Format("移动文件失败：{0} → {1}，原因：{2}", source, dest,
                    last == null ? "未知" : last.Message), last);
        }

        /// <summary>覆盖前暂存的旧目标文件后缀（正常流程下转瞬即逝；异常残留时文件名仍可辨认）</summary>
        private const string BackupSuffix = ".frbak-";

        /// <summary>移动成功后按统一删除策略清理备份（失败只影响残留一个文件，不影响本次移动结果）</summary>
        private static void DeleteBackup(string backup)
        {
            if (string.IsNullOrEmpty(backup)) return;
            try
            {
                if (File.Exists(backup)) FileDeletePolicy.Delete(backup);
            }
            catch (Exception ex)
            {
                // 备份清理失败不能把「已经成功的移动」判成失败；但要留下线索便于人工清理
                FileRouter.Core.Logging.LogService.Warn("覆盖目标文件后清理备份失败：{0}，原因：{1}", backup, ex.Message);
            }
        }

        /// <summary>移动失败时把备份改回原名，保证目标目录不丢文件</summary>
        private static void RestoreBackup(string backup, string dstFull)
        {
            if (string.IsNullOrEmpty(backup)) return;
            try
            {
                if (!File.Exists(backup)) return;
                if (!File.Exists(dstFull)) File.Move(backup, dstFull);
            }
            catch (Exception ex)
            {
                // 改回失败：文件仍在磁盘上（只是名字多了 .frbak- 后缀），把完整路径写进日志便于找回
                FileRouter.Core.Logging.LogService.Error(ex, "恢复目标文件失败，原文件暂存为：{0}", backup);
            }
        }

        /// <summary>移动前的节流：避免连续移动形成爆发式文件操作特征</summary>
        private static void Throttle()
        {
            if (!FileDeletePolicy.ThrottleEnabled || FileDeletePolicy.ThrottleDelayMs <= 0) return;

            bool pause = false;
            lock (_throttleLock)
            {
                _movedSincePause++;
                if (_movedSincePause >= FileDeletePolicy.ThrottleBatch)
                {
                    _movedSincePause = 0;
                    pause = true;
                }
            }
            if (pause) Thread.Sleep(FileDeletePolicy.ThrottleDelayMs);
        }

        /// <summary>当前移动策略的文字描述（供界面显示）</summary>
        public static string Description
        {
            get
            {
                string throttle = (FileDeletePolicy.ThrottleEnabled && FileDeletePolicy.ThrottleDelayMs > 0)
                    ? string.Format("，每移动 {0} 个文件暂停 {1} 毫秒", FileDeletePolicy.ThrottleBatch, FileDeletePolicy.ThrottleDelayMs)
                    : "，未启用节流";
                return "直接移动文件（同分区为改名，不产生全量写入）" + throttle;
            }
        }
    }
}
