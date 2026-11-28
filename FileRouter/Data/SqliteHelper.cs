using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.IO;
using FileRouter.Common;
using FileRouter.Core.Logging;

namespace FileRouter.Data
{
    /// <summary>
    /// 数据库种类。v1.5 起数据按用途拆分为三个物理库：
    /// 主库放配置/规则/任务，日志库放执行日志，日历库放工作日历。
    /// </summary>
    public enum DbKind
    {
        /// <summary>FileRouter.db：规则、任务、参数等全部配置</summary>
        Main = 0,

        /// <summary>RouterLog.db：路由执行日志（系统运行日志库；v2.3 前叫 RouterRecord.db）</summary>
        Record = 1,

        /// <summary>Calendar.db：工作日历设置</summary>
        Calendar = 2
    }

    /// <summary>
    /// SQLite 访问辅助类（多库版）。
    /// 数据库文件均位于软件运行目录 Data 下：FileRouter.db / RouterLog.db / Calendar.db。
    /// 每个操作使用独立连接 + SQLite 内置连接池，避免长连接导致锁表。
    /// 约定：带 <see cref="DbKind"/> 参数的重载操作指定库；不带该参数的默认操作主库。
    /// </summary>
    public static class SqliteHelper
    {
        private static readonly Dictionary<DbKind, string> _connectionStrings = new Dictionary<DbKind, string>();
        private static readonly Dictionary<DbKind, string> _filePaths = new Dictionary<DbKind, string>();

        /// <summary>主数据库文件路径</summary>
        public static string DbFilePath
        {
            get { return GetPath(DbKind.Main); }
        }

        /// <summary>获取指定库的文件路径</summary>
        public static string GetPath(DbKind kind)
        {
            string path;
            return _filePaths.TryGetValue(kind, out path) ? path : string.Empty;
        }

        /// <summary>初始化指定库的连接串（可对多个库分别调用）</summary>
        public static void Initialize(DbKind kind, string dbFilePath)
        {
            var builder = new SQLiteConnectionStringBuilder
            {
                DataSource = dbFilePath,
                Version = 3,
                Pooling = true,
                FailIfMissing = false,
                JournalMode = SQLiteJournalModeEnum.Wal,
                SyncMode = SynchronizationModes.Normal,
                DateTimeFormat = SQLiteDateFormats.ISO8601,
                DateTimeKind = DateTimeKind.Local,
                BusyTimeout = 5000
            };

            string dir = Path.GetDirectoryName(dbFilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            _filePaths[kind] = dbFilePath;
            _connectionStrings[kind] = builder.ToString();

            if (!File.Exists(dbFilePath))
            {
                SQLiteConnection.CreateFile(dbFilePath);
            }

            // v2.9.12：把 SQLite 的临时文件（排序 / 分组用的 etilqs_*）也指到软件运行目录。
            // 放在这里而不是调用方：三个库都是同一个进程，谁先初始化谁把它设上（幂等）。
            ApplyTempStoreDirectory(kind);
        }

        /// <summary>兼容旧代码：初始化主库</summary>
        public static void Initialize(string dbFilePath)
        {
            Initialize(DbKind.Main, dbFilePath);
        }

        public static string ConnectionString
        {
            get
            {
                string cs;
                return _connectionStrings.TryGetValue(DbKind.Main, out cs) ? cs : string.Empty;
            }
        }

        public static SQLiteConnection OpenConnection()
        {
            return OpenConnection(DbKind.Main);
        }

        /// <summary>
        /// 打开数据库；若这次打开失败（CantOpen / IoErr），清池后重开一次。
        /// **读操作不要直接用它** —— 读语句由 <see cref="Query"/> / <see cref="ExecuteScalar(DbKind,string,SQLiteParameter[])"/>
        /// 在语句层统一重试一次（那一层能连「执行到一半才失败」一起兜住）；
        /// 这里再重试一次就变成重试两次，日志也会重复两遍。读路径用 <see cref="OpenConnectionNoRetry"/>。
        /// </summary>
        public static SQLiteConnection OpenConnection(DbKind kind)
        {
            string cs;
            if (!_connectionStrings.TryGetValue(kind, out cs))
            {
                throw new InvalidOperationException("数据库[" + kind + "]尚未初始化。");
            }

            try
            {
                return OpenOnce(cs);
            }
            catch (SQLiteException ex) when (IsRetryableDbFailure(ex))
            {
                // v2.9.9（生产问题：查询历史日志偶发「unable to open database file」，重启后即恢复）
                // 这类错误**不是 SQL 写错了**，而是操作系统层面这一次没打开文件（杀软扫描 / 句柄耗尽 /
                // 网络盘瞬断 / 目录权限抖动）。原来它一路弹到界面上，日志里一个字都没有，完全没法查。
                // 处理：① 先把现场记下来（路径、文件在不在、剩余空间、进程句柄数）；
                //       ② 丢掉连接池里的旧物理连接（坏掉的多半就在池子里），等 200ms 重开一次；
                //       ③ 还是不行就带着现场信息抛出去 —— 下一次再出，日志里就能看到原因。
                LogOpenFailure(kind, ex, 1);

                if (!RecoverPool())
                {
                    throw;   // 清池都做不了，重试没有意义，别把原始异常吞掉
                }

                try
                {
                    return OpenOnce(cs);
                }
                catch (SQLiteException second)
                {
                    LogOpenFailure(kind, second, 2);
                    throw WithRetryHint(kind, second);
                }
            }
        }

        /// <summary>打开数据库但**不重试**（读路径专用，重试交给语句层统一做一次）</summary>
        private static SQLiteConnection OpenConnectionNoRetry(DbKind kind)
        {
            string cs;
            if (!_connectionStrings.TryGetValue(kind, out cs))
            {
                throw new InvalidOperationException("数据库[" + kind + "]尚未初始化。");
            }
            return OpenOnce(cs);
        }

        /// <summary>重试前等待的毫秒数（只用于瞬时故障，不参与正常路径）</summary>
        private const int RetryOpenDelayMs = 200;

        private static SQLiteConnection OpenOnce(string connectionString)
        {
            var conn = new SQLiteConnection(connectionString);
            try
            {
                conn.Open();

                // v2.9.13：软件目录不可用时，本连接的临时数据只放内存。
                // **绝不回落到系统临时目录** —— 那是环境变量的地盘（`TEMP` / `TMP`），
                // 用户明确要求「软件产生的中间数据一律在软件目录，不碰环境变量」。
                // temp_store 是**连接级**设置，所以每条连接打开后都要补一次（代价是一个 PRAGMA）。
                if (_tempStoreInMemory) UseMemoryTempStore(conn);
                return conn;
            }
            catch
            {
                // 打开失败必须自己收掉：否则这个连接会带着坏状态回到池子里，
                // 之后每次取到它都失败（那才是真正的「重启才好」）。
                try { conn.Dispose(); } catch { }
                throw;
            }
        }

        /// <summary>
        /// 丢掉连接池里的物理连接并稍等片刻，返回是否清池成功。
        /// 失败的那条连接多半已经坏了，重试必须换一条新的物理连接才有意义。
        /// </summary>
        private static bool RecoverPool()
        {
            try
            {
                SQLiteConnection.ClearAllPools();
                System.Threading.Thread.Sleep(RetryOpenDelayMs);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 这次失败值不值得重开一次。
        ///
        /// 只认 CantOpen / IoErr：这两类是操作系统层面的瞬时失败，清池重开大概率就好。
        /// **故意不含 Busy / Locked** —— 连接串里 BusyTimeout=5000 已经先等过 5 秒，
        /// 再重试一次等于让界面卡 10 秒，用户会以为程序死了；那种情况该错就错。
        ///
        /// ⚠ v2.9.10：这个判定**不只用于打开连接**。生产堆栈显示错误发生在 `SQLite3.Step`
        ///   （连接已经开好了，是执行语句时才发现文件打不开）—— WAL 库的 `-wal` / `-shm`
        ///   是在**第一次读**时才惰性打开的，那一步就在 Step 里。所以读语句也要按这个条件重试。
        /// </summary>
        private static bool IsRetryableDbFailure(SQLiteException ex)
        {
            if (ex == null) return false;
            switch (ex.ResultCode)
            {
                case SQLiteErrorCode.CantOpen:
                case SQLiteErrorCode.IoErr:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 采集失败现场（路径 / 文件 / 目录 / 剩余空间 / 进程），全部字段都不抛异常。
        /// **绝不在这里碰数据库** —— 已经打不开库了，再查一次只会制造第二个异常。
        /// </summary>
        private static void CollectScene(DbKind kind, out string path, out string fileState,
            out string dirState, out string freeState, out string procState)
        {
            path = GetPath(kind);
            fileState = "未知";
            dirState = "未知";
            freeState = "未知";
            procState = "未知";

            try
            {
                var fi = new FileInfo(path);
                fileState = fi.Exists ? ("存在，" + fi.Length + " 字节") : "不存在";

                // WAL 库真正要打开的是 -wal / -shm：它们的状态比 .db 本身更能说明问题
                // （例如 .db 好端端的，但 -wal 被锁住/建不出来 —— 生产那次就是这种形态）。
                // 所以**无论 .db 在不在**都要把这三个旁挂文件报出来。
                fileState += SidecarState(path + "-wal", "-wal");
                fileState += SidecarState(path + "-shm", "-shm");
                fileState += SidecarState(path + "-journal", "-journal");
            }
            catch { }

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    dirState = Directory.Exists(dir) ? "存在" : "**不存在**";
                }
            }
            catch { }

            try
            {
                long free;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && FileUtil.TryGetFreeSpace(dir, out free))
                {
                    freeState = FileUtil.FormatSize(free);
                }
            }
            catch { }

            try
            {
                using (var p = System.Diagnostics.Process.GetCurrentProcess())
                {
                    procState = "句柄 " + p.HandleCount + " / 私有内存 " + FileUtil.FormatSize(p.PrivateMemorySize64);
                }
            }
            catch { }
        }

        /// <summary>旁挂文件（-wal / -shm / -journal）的状态，形如「；-wal 存在，0 字节」</summary>
        private static string SidecarState(string sidecarPath, string label)
        {
            try
            {
                var fi = new FileInfo(sidecarPath);
                return "；" + label + (fi.Exists ? (" 存在，" + fi.Length + " 字节") : " 不存在");
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// 打开数据库失败时记现场。**绝不能自己抛异常**：这里一抛就会把原始错误顶掉，
        /// 从「打不开库」变成「记日志时崩了」，更难查。
        /// </summary>
        private static void LogOpenFailure(DbKind kind, SQLiteException ex, int attempt)
        {
            try
            {
                string path, fileState, dirState, freeState, procState;
                CollectScene(kind, out path, out fileState, out dirState, out freeState, out procState);

                string msg = string.Format(
                    "打开数据库失败（{0}，第 {1} 次）：{2}〔库文件={3}；文件{4}；目录{5}；所在盘剩余 {6}；进程 {7}〕",
                    kind, attempt, ex.Message, path, fileState, dirState, freeState, procState);

                if (attempt <= 1) LogService.Warn(msg);
                else LogService.Error(msg);
            }
            catch { /* 记现场不许反过来影响主流程 */ }
        }

        /// <summary>
        /// 执行语句失败时记现场（v2.9.10）。和打开失败分开记：
        /// 堆栈落在 `SQLite3.Step` 就说明连接是好的，问题出在「执行到一半需要打开某个文件」。
        /// 把 SQL 前三行一起记下来，才能分清是读日志列表还是按任务汇总。
        /// </summary>
        private static void LogStatementFailure(DbKind kind, SQLiteException ex, string action,
            string sql, int attempt)
        {
            try
            {
                string path, fileState, dirState, freeState, procState;
                CollectScene(kind, out path, out fileState, out dirState, out freeState, out procState);

                string msg = string.Format(
                    "执行 SQL 失败（{0}，{1}，第 {2} 次）：{3}〔SQL={4}；库文件={5}；文件{6}；目录{7}；所在盘剩余 {8}；进程 {9}；临时目录 {10}〕",
                    kind, action, attempt, ex.Message, ShortSql(sql), path,
                    fileState, dirState, freeState, procState, TempDirState());

                if (attempt <= 1) LogService.Warn(msg);
                else LogService.Error(msg);
            }
            catch { }
        }

        /// <summary>
        /// 临时目录状态（v2.9.11 引入，v2.9.12 跟随中间文件收口改为软件运行目录，
        /// v2.9.13 起**不再记录系统 TEMP / TMP**）。
        ///
        /// 排序 / 分组 / 去重时 SQLite 要建临时文件（名字形如 `etilqs_xxxx`）。**建不出来时它抛的是
        /// `SQLITE_CANTOPEN` +「unable to open database file」** —— 文案指向库文件，实际跟库毫无关系。
        /// 生产上就是这样：同一台机器查某一天正常、换一天就报「打不开数据库文件」，
        /// 差别只在「这一天的数据量够不够把排序器挤到落盘」。
        ///
        /// v2.9.13 刻意**不打印 `TEMP` / `TMP`**：那两个值只是环境变量里写的东西，跟本软件用什么目录无关，
        /// 打出来反而让人误以为程序还在用它（生产上就有人被 `C:\Users\ADMINI~1\...` 这种失效短名误导过）。
        /// 现在这里只报**真正生效的位置**：软件目录，或者「内存」。
        /// </summary>
        private static string TempDirState()
        {
            string state = _tempStoreInMemory
                ? "内存（软件目录不可用，不落盘）"
                : TempWorkspace.ProbeNow();

            return TempWorkspace.Root + "〔" + state + "〕";
        }

        /// <summary>「临时文件目录」是否已经**成功**设过（进程级全局，成功一次就够）</summary>
        private static bool _tempStoreDirectoryApplied;

        /// <summary>软件目录不可用时是否已经警告过（避免三个库初始化时刷三遍）</summary>
        private static bool _tempStoreDirectoryWarned;

        /// <summary>
        /// SQLite 的临时数据是否只能放内存（v2.9.13）。
        /// 软件目录不可用、或 PRAGMA 设不上时为 true —— 此时**一条临时文件都不落盘**。
        /// 只影响 SQLite 的排序 / 分组临时数据；我们自己的解压、备份中转仍然只认软件目录。
        /// </summary>
        private static bool _tempStoreInMemory;

        /// <summary>
        /// 把 SQLite 的临时文件（排序 / 分组用的 etilqs_*）指到**软件自己的运行目录**（v2.9.12）。
        ///
        /// 为什么必须单独做：这类文件不由我们创建，是 SQLite 内部按「进程临时目录」建的。
        /// 不指定的话它会去读环境变量 `TEMP` —— 那套东西跟我们无关，机器上写错一个短名
        /// （生产上就是 `C:\Users\ADMINI~1\...` 这种已失效的 8.3 名）就会报
        /// 「unable to open database file」，而文案指向的是库文件，完全误导（v2.9.11 已定位）。
        ///
        /// `PRAGMA temp_store_directory` 是**进程级全局**（设一次影响之后所有连接），
        /// SQLite 3.31 起标为废弃 —— 但它仍是「不改系统环境变量」就能指定目录的唯一手段，所以照用。
        /// 代价是：目录不可写时它会**静默拒绝**，因此设完必须**读回确认**，不确认会以为设上了。
        ///
        /// ⚠ v2.9.13 起**不再回落到系统临时目录**：设不上就改放内存（`temp_store=MEMORY`）。
        ///   原来的"宁可写 C 盘"是怕查询全失败，但用户明确要求「中间数据一律在软件目录、
        ///   不碰环境变量」，而落到一个坏掉的 `TEMP` 本来也跑不通 —— 内存模式至少还能出结果。
        /// </summary>
        private static void ApplyTempStoreDirectory(DbKind kind)
        {
            if (_tempStoreDirectoryApplied) return;

            string dir = TempWorkspace.Root;
            if (string.IsNullOrEmpty(dir))
            {
                SwitchToMemoryTempStore(kind, "取不到软件目录");
                return;
            }

            if (!TempWorkspace.IsUsable)
            {
                SwitchToMemoryTempStore(kind, "软件目录不可用：" + (TempWorkspace.LastError ?? "未探测"));
                return;
            }

            string cs;
            if (!_connectionStrings.TryGetValue(kind, out cs)) return;

            try
            {
                using (var conn = new SQLiteConnection(cs))
                {
                    conn.Open();

                    using (var cmd = new SQLiteCommand("PRAGMA temp_store_directory='" + dir.Replace("'", "''") + "';", conn))
                    {
                        cmd.ExecuteNonQuery();
                    }

                    string actual;
                    using (var cmd = new SQLiteCommand("PRAGMA temp_store_directory;", conn))
                    {
                        object o = cmd.ExecuteScalar();
                        actual = o == null ? string.Empty : Convert.ToString(o);
                    }

                    if (string.Equals(TrimDir(actual), TrimDir(dir), StringComparison.OrdinalIgnoreCase))
                    {
                        _tempStoreDirectoryApplied = true;
                        _tempStoreInMemory = false;
                        LogService.Info("SQLite 临时文件目录：{0}", dir);
                    }
                    else
                    {
                        SwitchToMemoryTempStore(kind, string.Format("目录设置未生效（期望 {0}，实际 {1}）",
                            dir, string.IsNullOrEmpty(actual) ? "(空)" : actual));
                    }
                }
            }
            catch (Exception ex)
            {
                SwitchToMemoryTempStore(kind, "设置目录失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 改放内存（v2.9.13）：软件目录指不过去时，SQLite 的临时数据一律留在内存里，
        /// **不写系统临时目录**。每条连接打开时由 <see cref="OpenOnce"/> 补 `PRAGMA temp_store=MEMORY`。
        ///
        /// 风险说清楚：`Content`（执行日志正文）没有长度上限，极端情况下大查询可能吃掉较多内存。
        /// 但这是在「软件目录写不进去」这个前提下唯一的出路，且**它仍能给出结果**、
        /// 不会把临时文件丢到环境变量指的陌生目录去。
        /// </summary>
        private static void SwitchToMemoryTempStore(DbKind kind, string reason)
        {
            _tempStoreInMemory = true;
            _tempStoreDirectoryApplied = true;

            if (_tempStoreDirectoryWarned) return;
            _tempStoreDirectoryWarned = true;

            LogService.Warn("SQLite 临时数据改放内存（{0} 库：{1}），不写系统临时目录",
                kind, reason);
        }

        /// <summary>去掉尾分隔符，用于比较两个目录路径是否同一个（盘符根 C:\ 要保留）</summary>
        private static string TrimDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return string.Empty;
            string trimmed = dir.TrimEnd('\\', '/');
            return trimmed.Length == 0 ? dir : trimmed;
        }


        /// <summary>
        /// 让这条连接把临时存储放在内存里（v2.9.11，只用于**重试**）。
        ///
        /// 正常路径仍然允许落盘：把排序全塞进内存，遇到一条几十 MB 的 `Content` 会撑爆进程。
        /// 只有第一次已经因为「临时文件建不出来」失败了，才改用内存 —— 那时候的备选是「查询直接失败」，
        /// 内存方案再差也是多一次机会。
        /// </summary>
        private static void UseMemoryTempStore(SQLiteConnection conn)
        {
            try
            {
                using (var cmd = new SQLiteCommand("PRAGMA temp_store=MEMORY;", conn))
                {
                    cmd.ExecuteNonQuery();
                }
            }
            catch { /* 设不上就按原样重试，不影响主流程 */ }
        }

        /// <summary>
        /// 重试成功时补一条 WARN（v2.9.11）。查询本身已经救回来了，用户看不到弹窗，
        /// 但这台机器的环境问题还在 —— 留一条记录，免得下次「又好了又坏了」再从头查一遍。
        /// </summary>
        private static void LogRetrySucceeded(DbKind kind, string sql)
        {
            try
            {
                LogService.Warn("执行 SQL 重试成功（已改用内存临时存储；临时目录 {0}）：{1}〔{2}〕",
                    TempDirState(), kind, ShortSql(sql));
            }
            catch { }
        }

        /// <summary>SQL 摘要（单行、截断），只用于日志，不参与执行</summary>
        private static string ShortSql(string sql)        {
            if (string.IsNullOrEmpty(sql)) return string.Empty;
            string one = sql.Replace("\r", " ").Replace("\n", " ").Trim();
            while (one.IndexOf("  ", StringComparison.Ordinal) >= 0) one = one.Replace("  ", " ");
            return one.Length <= 160 ? one : one.Substring(0, 160) + "…";
        }

        // ---------------------------------------------------------------- 主库（默认）

        /// <summary>执行非查询语句（主库）</summary>
        public static int ExecuteNonQuery(string sql, params SQLiteParameter[] parameters)
        {
            return ExecuteNonQuery(DbKind.Main, sql, parameters);
        }

        /// <summary>执行非查询语句并返回自增主键（主库）</summary>
        public static long ExecuteInsert(string sql, params SQLiteParameter[] parameters)
        {
            return ExecuteInsert(DbKind.Main, sql, parameters);
        }

        /// <summary>执行并返回首行首列（主库）</summary>
        public static object ExecuteScalar(string sql, params SQLiteParameter[] parameters)
        {
            return ExecuteScalar(DbKind.Main, sql, parameters);
        }

        /// <summary>查询并返回 DataTable（主库）</summary>
        public static DataTable Query(string sql, params SQLiteParameter[] parameters)
        {
            return Query(DbKind.Main, sql, parameters);
        }

        /// <summary>查询单行（无结果返回 null）（主库）</summary>
        public static DataRow QuerySingleRow(string sql, params SQLiteParameter[] parameters)
        {
            return QuerySingleRow(DbKind.Main, sql, parameters);
        }

        /// <summary>创建事务型批量执行（主库）</summary>
        public static void ExecuteInTransaction(Action<SQLiteConnection, SQLiteTransaction> action)
        {
            ExecuteInTransaction(DbKind.Main, action);
        }

        /// <summary>把查询结果映射为对象列表（主库）</summary>
        public static List<T> QueryList<T>(string sql, Func<DataRow, T> map, params SQLiteParameter[] parameters)
        {
            return QueryList(DbKind.Main, sql, map, parameters);
        }

        // ---------------------------------------------------------------- 指定库

        /// <summary>
        /// 执行非查询语句。
        /// 写操作**不自动重试**（重放一条 INSERT/DELETE 的代价比报错大），失败只记现场。
        /// </summary>
        public static int ExecuteNonQuery(DbKind kind, string sql, params SQLiteParameter[] parameters)
        {
            try
            {
                using (var conn = OpenConnection(kind))
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    if (parameters != null && parameters.Length > 0) cmd.Parameters.AddRange(parameters);
                    return cmd.ExecuteNonQuery();
                }
            }
            catch (SQLiteException ex) when (IsRetryableDbFailure(ex))
            {
                // 打开阶段就已经失败并记过现场的（消息里带重试提示）不再重复记一遍
                if (!IsAlreadyReported(ex)) LogStatementFailure(kind, ex, "写入", sql, 1);
                throw;
            }
        }

        /// <summary>执行非查询语句并返回自增主键（同 <see cref="ExecuteNonQuery"/>：只记现场、不重试）</summary>
        public static long ExecuteInsert(DbKind kind, string sql, params SQLiteParameter[] parameters)
        {
            try
            {
                using (var conn = OpenConnection(kind))
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    if (parameters != null && parameters.Length > 0) cmd.Parameters.AddRange(parameters);
                    cmd.ExecuteNonQuery();
                    using (var idCmd = new SQLiteCommand("SELECT last_insert_rowid();", conn))
                    {
                        object o = idCmd.ExecuteScalar();
                        return o == null ? 0 : Convert.ToInt64(o);
                    }
                }
            }
            catch (SQLiteException ex) when (IsRetryableDbFailure(ex))
            {
                // 打开阶段就已经失败并记过现场的（消息里带重试提示）不再重复记一遍
                if (!IsAlreadyReported(ex)) LogStatementFailure(kind, ex, "写入", sql, 1);
                throw;
            }
        }

        /// <summary>
        /// 执行并返回首行首列。
        ///
        /// v2.9.10：读语句失败（CantOpen / IoErr）**在这里重开一次**。
        /// 为什么不在打开连接那层做：生产堆栈落在 `SQLite3.Step`，说明连接是好的，
        /// 是执行到一半需要惰性打开 `-wal` / `-shm` 时才失败。只有换一条新的物理连接重执行，
        /// 才能把这一步重走一遍；只重开连接不重执行语句是没用的。
        /// </summary>
        public static object ExecuteScalar(DbKind kind, string sql, params SQLiteParameter[] parameters)
        {
            try
            {
                return ExecuteScalarOnce(kind, sql, parameters, false);
            }
            catch (SQLiteException ex) when (IsRetryableDbFailure(ex))
            {
                LogStatementFailure(kind, ex, "查询", sql, 1);
                if (!RecoverPool()) throw;

                try
                {
                    object value = ExecuteScalarOnce(kind, sql, parameters, true);
                    LogRetrySucceeded(kind, sql);
                    return value;
                }
                catch (SQLiteException second)
                {
                    LogStatementFailure(kind, second, "查询", sql, 2);
                    throw WithRetryHint(kind, second);
                }
            }
        }

        private static object ExecuteScalarOnce(DbKind kind, string sql, SQLiteParameter[] parameters,
            bool memoryTempStore)
        {
            using (var conn = OpenConnectionNoRetry(kind))
            {
                if (memoryTempStore) UseMemoryTempStore(conn);
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    if (parameters != null && parameters.Length > 0) cmd.Parameters.AddRange(parameters);
                    return cmd.ExecuteScalar();
                }
            }
        }

        /// <summary>
        /// 查询并返回 DataTable。
        /// v2.9.10：同 <see cref="ExecuteScalar(DbKind, string, SQLiteParameter[])"/>，失败重开一次再执行。
        /// 读操作重放是安全的（不改数据），所以这里敢重试；写操作一律不重试。
        /// </summary>
        public static DataTable Query(DbKind kind, string sql, params SQLiteParameter[] parameters)
        {
            try
            {
                return QueryOnce(kind, sql, parameters, false);
            }
            catch (SQLiteException ex) when (IsRetryableDbFailure(ex))
            {
                LogStatementFailure(kind, ex, "查询", sql, 1);
                if (!RecoverPool()) throw;

                try
                {
                    DataTable table = QueryOnce(kind, sql, parameters, true);
                    LogRetrySucceeded(kind, sql);
                    return table;
                }
                catch (SQLiteException second)
                {
                    LogStatementFailure(kind, second, "查询", sql, 2);
                    throw WithRetryHint(kind, second);
                }
            }
        }

        private static DataTable QueryOnce(DbKind kind, string sql, SQLiteParameter[] parameters,
            bool memoryTempStore)
        {
            using (var conn = OpenConnectionNoRetry(kind))
            {
                if (memoryTempStore) UseMemoryTempStore(conn);
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    if (parameters != null && parameters.Length > 0) cmd.Parameters.AddRange(parameters);
                    using (var adapter = new SQLiteDataAdapter(cmd))
                    {
                        var table = new DataTable();
                        adapter.Fill(table);
                        return table;
                    }
                }
            }
        }

        /// <summary>重试仍失败：异常类型不变（上层按类型兜底），消息补一句「重试过了」和库路径</summary>
        private static SQLiteException WithRetryHint(DbKind kind, SQLiteException ex)
        {
            return new SQLiteException(ex.ResultCode,
                ex.Message + "（" + RetryHintMarker + "；库文件：" + GetPath(kind) + "）");
        }

        /// <summary>
        /// 这条异常是不是「已经记过现场了」。
        /// 判定依据：<see cref="WithRetryHint"/> 加过的那句提示。打开失败的消息里必然带它，
        /// 而语句层的失败不会带（语句层只在抛出前才加）。加这个是为了避免一次写失败记三条。
        /// </summary>
        private static bool IsAlreadyReported(SQLiteException ex)
        {
            return ex != null && ex.Message != null &&
                   ex.Message.IndexOf(RetryHintMarker, StringComparison.Ordinal) >= 0;
        }

        /// <summary>「重试过了」这句话的标记（记日志去重、以及给用户看的提示共用同一段文字）</summary>
        private const string RetryHintMarker = "已自动重试 1 次仍失败";


        /// <summary>查询单行（无结果返回 null）</summary>
        public static DataRow QuerySingleRow(DbKind kind, string sql, params SQLiteParameter[] parameters)
        {
            DataTable t = Query(kind, sql, parameters);
            return t.Rows.Count > 0 ? t.Rows[0] : null;
        }

        /// <summary>创建 SQLite 参数</summary>
        public static SQLiteParameter P(string name, object value)
        {
            return new SQLiteParameter(name, value ?? DBNull.Value);
        }

        // ---------------------------------------------------------------- 批量查询（IN 列表）

        /// <summary>SQLite 单条语句的变量数上限的保守取值（SQLITE_MAX_VARIABLE_NUMBER 默认 999）</summary>
        public const int InChunkSize = 400;

        /// <summary>把 Id 集合切分成若干批（每批不超过 <see cref="InChunkSize"/> 个），用于 IN (...) 查询</summary>
        public static List<long[]> ChunkIds(IEnumerable<long> ids)
        {
            var result = new List<long[]>();
            if (ids == null) return result;
            var buffer = new List<long>(InChunkSize);
            foreach (long id in ids)
            {
                buffer.Add(id);
                if (buffer.Count >= InChunkSize)
                {
                    result.Add(buffer.ToArray());
                    buffer.Clear();
                }
            }
            if (buffer.Count > 0) result.Add(buffer.ToArray());
            return result;
        }

        /// <summary>
        /// 构造 IN (...) 的占位符串（"@p0,@p1,..."），并通过 <paramref name="parameters"/> 返回对应参数。
        ///
        /// 之所以要这个：查询子表原来是一条规则一次查询（N+1），
        /// 规则一多、任务一多，光打开界面就要开上百次连接 —— 这正是「打开软件卡好几秒」的主因。
        /// 改成「按 Id 集合一次查完、再在内存里归组」后，查询次数与数据量无关。
        /// </summary>
        public static string InList(long[] ids, out SQLiteParameter[] parameters)
        {
            if (ids == null || ids.Length == 0)
            {
                parameters = new SQLiteParameter[0];
                return "NULL";
            }
            var names = new string[ids.Length];
            parameters = new SQLiteParameter[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                names[i] = "@in" + i;
                parameters[i] = P(names[i], ids[i]);
            }
            return string.Join(",", names);
        }

        /// <summary>创建事务型批量执行</summary>
        public static void ExecuteInTransaction(DbKind kind, Action<SQLiteConnection, SQLiteTransaction> action)
        {
            using (var conn = OpenConnection(kind))
            using (var tran = conn.BeginTransaction())
            {
                try
                {
                    action(conn, tran);
                    tran.Commit();
                }
                catch
                {
                    // v2.6.3：回滚本身也可能抛（Commit 失败后事务状态不确定，
                    // `Rollback()` 会抛 InvalidOperationException「事务已提交或已回滚」）。
                    // 原实现让这个二次异常顶掉了 `throw;`，界面弹的是「事务已提交/已回滚」，
                    // 用户和运维都看不到真正的失败原因（磁盘满 / 数据库被锁 / 约束冲突）。
                    // 这里吞掉回滚异常，**无条件保留原始异常**。
                    try { tran.Rollback(); }
                    catch { /* 保留原始异常，绝不能覆盖 */ }
                    throw;
                }
            }
        }

        /// <summary>把查询结果映射为对象列表（避免引入 ORM）</summary>
        public static List<T> QueryList<T>(DbKind kind, string sql, Func<DataRow, T> map, params SQLiteParameter[] parameters)
        {
            var list = new List<T>();
            DataTable t = Query(kind, sql, parameters);
            foreach (DataRow row in t.Rows)
            {
                list.Add(map(row));
            }
            return list;
        }

        // ---------------------------------------------------------------- 库结构辅助

        /// <summary>判断指定库中是否存在某张表</summary>
        public static bool TableExists(DbKind kind, string tableName)
        {
            object o = ExecuteScalar(kind,
                "SELECT COUNT(1) FROM sqlite_master WHERE type='table' AND name=@n;",
                P("@n", tableName));
            return ToInt(o) > 0;
        }

        /// <summary>判断指定库中是否存在某个字段</summary>
        public static bool ColumnExists(DbKind kind, string tableName, string columnName)
        {
            if (!TableExists(kind, tableName)) return false;
            DataTable t = Query(kind, "PRAGMA table_info(" + tableName + ");");
            foreach (DataRow row in t.Rows)
            {
                if (string.Equals(ToStr(row["name"]), columnName, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>为表补充字段（已存在则跳过）</summary>
        public static void AddColumnIfMissing(DbKind kind, string tableName, string columnName, string definition)
        {
            if (ColumnExists(kind, tableName, columnName)) return;
            ExecuteNonQuery(kind, "ALTER TABLE " + tableName + " ADD COLUMN " + columnName + " " + definition + ";");
        }

        /// <summary>
        /// 把源库中的表整表搬到目标库，并删除源库中的旧表（用于旧版单库一次性拆分迁移）。
        /// 使用 INSERT OR IGNORE 保证半途失败后重跑也幂等（Id 为主键）。
        /// 调用前需保证目标库中该表已按新结构建好；columns 只列出源表中确实存在的列。
        /// </summary>
        public static void MoveTable(DbKind sourceKind, string tableName, DbKind targetKind, string[] columns)
        {
            if (!TableExists(sourceKind, tableName)) return;

            string targetPath = GetPath(targetKind);
            string columnList = string.Join(", ", columns);

            using (var conn = OpenConnection(sourceKind))
            {
                using (var attach = new SQLiteCommand("ATTACH DATABASE @p AS mig;", conn))
                {
                    attach.Parameters.AddWithValue("@p", targetPath);
                    attach.ExecuteNonQuery();
                }

                try
                {
                    using (var copy = new SQLiteCommand(
                        "INSERT OR IGNORE INTO mig." + tableName + "(" + columnList + ") SELECT " + columnList + " FROM main." + tableName + ";",
                        conn))
                    {
                        copy.ExecuteNonQuery();
                    }

                    using (var drop = new SQLiteCommand("DROP TABLE main." + tableName + ";", conn))
                    {
                        drop.ExecuteNonQuery();
                    }
                }
                finally
                {
                    using (var detach = new SQLiteCommand("DETACH DATABASE mig;", conn))
                    {
                        detach.ExecuteNonQuery();
                    }
                }
            }
        }

        public static long ToLong(object value)
        {
            if (value == null || value == DBNull.Value) return 0;
            return Convert.ToInt64(value);
        }

        public static int ToInt(object value)
        {
            if (value == null || value == DBNull.Value) return 0;
            return Convert.ToInt32(value);
        }

        public static string ToStr(object value)
        {
            if (value == null || value == DBNull.Value) return string.Empty;
            return value.ToString();
        }

        public static bool ToBool(object value)
        {
            if (value == null || value == DBNull.Value) return false;
            return ToInt(value) != 0;
        }

        public static DateTime ToDate(object value)
        {
            if (value == null || value == DBNull.Value) return DateTime.MinValue;
            DateTime d;
            if (DateTime.TryParse(value.ToString(), out d)) return d;
            return DateTime.MinValue;
        }

        public static TimeSpan ToTimeSpan(object value)
        {
            string s = ToStr(value);
            TimeSpan ts;
            if (TimeSpan.TryParse(s, out ts)) return ts;
            return TimeSpan.Zero;
        }
    }
}
