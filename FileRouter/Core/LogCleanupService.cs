using System;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.Data;

namespace FileRouter.Core
{
    /// <summary>
    /// 日志清理服务：
    /// - 清理超过保留天数的日志文件（运行目录 \Logs）
    /// - 清理超过保留天数的系统日志记录（数据库 RouteLog 表）
    /// 每日 0 点业务日期切换时自动触发。
    /// </summary>
    public class LogCleanupService
    {
        private readonly SettingRepository _settings;
        private readonly RouteLogRepository _logRepo;

        public LogCleanupService(SettingRepository settings, RouteLogRepository logRepo)
        {
            _settings = settings;
            _logRepo = logRepo;
        }

        /// <summary>执行清理，返回描述文本</summary>
        public string Cleanup()
        {
            int fileDays = _settings.LogFileRetentionDays;
            int dbDays = _settings.LogDbRetentionDays;
            // 0 = 永久保留（不清理）；负数视为配置异常，回退到默认 60 天
            bool keepFileForever = fileDays == 0;
            bool keepDbForever = dbDays == 0;
            if (fileDays < 0) fileDays = 60;
            if (dbDays < 0) dbDays = 60;

            int fileCount = 0;
            int dbCount = 0;

            if (!keepFileForever)
            {
                try
                {
                    fileCount = LogService.CleanupLogFiles(AppPaths.LogDir, fileDays);
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "清理日志文件失败");
                }
            }
            // 无论是否清理，都把保留天数同步给日志组件（0 = 不限制）
            try { LogService.SetRetentionDays(fileDays); }
            catch (Exception ex) { LogService.Error(ex, "同步日志保留天数失败"); }

            if (!keepDbForever)
            {
                try
                {
                    dbCount = _logRepo.PurgeByRetentionDays(dbDays);
                }
                catch (Exception ex)
                {
                    LogService.Error(ex, "清理系统日志记录失败");
                }
            }

            // v2.7：清理完顺手看一眼空闲页占比（0 点低峰），达标才 VACUUM 把文件真正缩回去。
            // SQLite 的 DELETE 不还盘，否则库文件会一直占着历史峰值。
            bool shrunk = false;
            if (!keepDbForever)
            {
                try { shrunk = _logRepo.TryShrink(); }
                catch (Exception ex) { LogService.Warn("日志库收缩检查失败：{0}", ex.Message); }
            }

            string msg = string.Format("日志清理完成：删除日志文件 {0} 个（保留 {1}），删除系统日志记录 {2} 条（保留 {3}）{4}",
                fileCount, keepFileForever ? "永久" : fileDays + " 天",
                dbCount, keepDbForever ? "永久" : dbDays + " 天",
                shrunk ? "，日志库已收缩" : string.Empty);
            LogService.Info(msg);
            return msg;
        }
    }
}
