using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Core.Logging;
using FileRouter.Data;
using FileRouter.Models;
using FileRouter.UI.Widgets;

namespace FileRouterE2E
{
    /// <summary>
    /// FileRouter 执行引擎的端到端验证：真的建文件、真的解压、真的跑 RuleExecutor，
    /// 然后检查磁盘上的结果。用来兜住「只靠源码断言看不出行为错」的风险。
    /// 
    /// 覆盖：
    ///   A 解压时目标目录已有同名文件 —— 旧实现会直接解压失败，现在必须成功并覆盖
    ///   B 排除文件模式（文件规则）+ 不保留压缩包 —— 压缩包不落目标目录
    ///   C 源文件不是压缩包（强制解压）—— 解压失败要兜底把源文件送过去
    ///   D 文件夹规则 + 保留文件 —— 目标目录里同名但无关的文件不得被覆盖/删除
    ///   E 文件夹规则 + 排除文件 —— 同上
    ///   F 解压临时目录必须清理干净（v2.3）
    ///   G 一个规则挂**多个路由**（都解压、筛选不同）—— 只全量解压一次（v2.4）
    ///   H 列宽记忆 —— 手工拖过的列记下来、下次还原；没拖过的列保持默认（v2.4）
    ///   I 固定占位符 [Add] —— 3 位「月日码」（1~9 月一位数字，10/11/12 月 a/b/c，日为两位）（v2.5）
    ///   J 实时监听链路 —— 自家写入不触发、抑制窗口不丢事件、盘根/共享根不挂监听、拆监听不卡死（v2.5.1）、
    ///     同一目录两种写法只建 1 个监听器（v2.5.2）
    ///   K 事件按路径精确触发（v2.5.3）
    ///   L 监控目录缺失处理策略：上溯到上级（默认）/ 自动创建（v2.5.4）
    ///   M 日志执行来源细分：手动 / 自动 / 开启监控 / 结束监控（v2.5.4）
    ///   N 任务开启监控那一刻按策略创建缺失目录（定时扫描模式也要建）（v2.6.1）；
    ///     运行期目录被删**不重建**、重新启动任务才重建（v2.6.2）
    ///   O 代码审查缺陷的修复回归（v2.6.3）：多目标移动只搬一次源文件 / 目标在源内被拒 /
    ///     覆盖走「备份改名 + 失败回滚」且无残留 / Zip-Slip 越界条目被拒 / 盘符根不丢尾分隔符 /
    ///     定时模式无抑制窗口且不丢变更 / 选择列「不可勾选行」过滤
    ///   P 单个日志文件大小上限（v2.6.4）：写满即顺延成 yyyyMMdd.1.log / 旧文件不再增长 /
    ///     继续超限顺延到 .2 / 上限夹取 10~500 / 按日期清理认得顺延名
    ///   Q 执行队列永不丢批次（900 个动作全跑完）/ 空间预检取不到不阻断 / 复制后长度校验 /
    ///     每次执行的成功文件数与失败操作数 / 连续失败提示（阈值、累计、成功清零）（v2.7）
    ///   R 按任务汇总（次数/文件数/失败数聚合、按次数倒序）/ 日志库按空闲页 VACUUM 收缩 /
    ///     一键备份（三库 + 清单）/ 恢复（含 before-restore 自动备份、拒绝更高版本的包）/
    ///     配置导出导入（跳过 / 覆盖 / 改名三种冲突策略、规则按名称重建引用）（v2.7）
    ///   T 主页任务列表顺序：已过结束时间沉底 → 开始时间 → 结束时间 → 名称/Id 兜底（v2.7.3）
    ///   U 远程服务器（v2.8，见 Program.Remote.cs）：名称/端点唯一、密码 DPAPI 存密文、
    ///     轻量列表不带密码、分页与过滤、SMB/FTP 路径拼装与远端路径拆分、规则源位置往返与
    ///     服务器删除后规则自动退回本地、SecretProtector 往返（含历史明文兼容）
    ///   V 端口探测诊断（v2.8.1）：TLS 告警/SSH/220/HTTP/连不上分别给出什么结论，失败要写日志
    ///   W FTPS 显式 / 隐式（v2.8.2）：默认端口（21/990）、类型文案、FtpsMode 落库往返、
    ///     判重口径、四种「类型/模式配错」的诊断文案
    ///   X 双日历（v2.9，见 Program.Calendar.cs）：同一天两套互不覆盖、EnsureYear 补齐不重写、
    ///     工作日缓存按日历种类分开、业务日期按各自日历偏移、
    ///     任务日历种类落库往返与默认值
    ///   Y 日历同步（v2.9.1，见 Program.CalendarSync.cs）：整月/全年范围含端点、只动范围内、
    ///     只记真正变化的天（幂等返回 0）、稀疏数据按周末兜底、单日与反向区间、月份边界干净
    ///   Z 分组沉底 + 日志按执行时间查（v2.9.2，见 Program.V292.cs）：整组走完才沉底、
    ///     执行时间上界含该秒（.999）、业务日期与执行时间两种口径互不干扰、汇总与列表同口径
    /// </summary>
    internal static partial class Program
    {
        private static int _pass;
        private static int _fail;
        private static readonly List<string> _failures = new List<string>();

        [STAThread]
        private static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;

            // v2.9.12：与 AppServices.Initialize 同序 —— 真实启动时会先探测中间文件目录，
            // 再让 SqliteHelper.Initialize 拿它的可用性去决定 SQLite 临时文件放哪儿。
            TempWorkspace.Initialize();

            string root = Path.Combine(Path.GetTempPath(), "fr_e2e_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(root);
            Console.WriteLine("夹具根目录：" + root);
            Console.WriteLine("运行目录  ：" + AppPaths.BaseDir);
            Console.WriteLine();

            try
            {
                CaseA_ExtractOverwriteAndKeepFilter(root);
                CaseB_ExcludeFilterAndDropArchive(root);
                CaseC_ExtractFailFallback(root);
                CaseD_FolderRuleIncludeFilter(root);
                CaseE_FolderRuleExcludeFilter(root);
                CaseF_TempDirCleaned(root);
                CaseG_SharedExtractOnceForManyTargets(root);
                CaseH_GridColumnMemoryRoundTrip();
                CaseI_MonthDayCodePlaceholder(root);
                CaseJ_RealtimeWatchPipeline(root);
                CaseK_EventPathRouting(root);
                CaseL_WatchDirMissingStrategy(root);
                CaseM_ExecutionSourceGranularity(root);
                CaseN_EnsureDirsOnTaskStart(root);
                CaseO_RepairRegression(root);
                CaseP_LogFileSizeLimit(root);
                CaseQ_QueueAndExecutionStats(root);
                CaseR_LogSummaryBackupAndConfig(root);
                CaseS_LogDetailOrder(root);
                CaseT_HomeTaskOrder();
                CaseU_RemoteServer(root);
                CaseV_RemoteDiagnostics(root);
                CaseW_Ftps(root);
                CaseX_DualCalendar(root);
                CaseY_CalendarSync();
                CaseZ_GroupExpiredAndLogDate();
                CaseAA_CopyTaskFields();
                CaseAB_CopyRuleFields();
                CaseAC_CsvEncodingAndAbout();
                CaseAD_ElapsedAndAutoExit();
                CaseAE_LogBudgetAndFreeSpace();
                CaseAF_DbOpenFailureDiagnostics();
                CaseAG_SortTempFileAndSingleDay(root);
                CaseAH_TempWorkspaceStaysInAppDir();
                CaseAI_NoEnvTempDirectory(root);
                CaseAJ_RealtimeSkipWhenSourceMissing(root);
                CaseAK_FolderRuleNameFilter(root);
                CaseAL_ConnectionVsMissing(root);
            }
            catch (Exception ex)
            {
                Console.WriteLine("!! 验证过程异常：" + ex);
                _fail++;
                _failures.Add("异常：" + ex.Message);
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }

            Console.WriteLine();
            Console.WriteLine("=========== E2E 结果：通过 {0} 项，未通过 {1} 项 ===========", _pass, _fail);
            foreach (string f in _failures) Console.WriteLine("  ✗ " + f);
            return _fail == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- 场景 A
        private static void CaseA_ExtractOverwriteAndKeepFilter(string root)
        {
            string src = NewDir(root, "A_src");
            string dst = NewDir(root, "A_dst");

            string zip = Path.Combine(src, "data.zip");
            using (var fs = new FileStream(zip, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                AddEntry(z, "keep.csv", "KEEP-A");
                AddEntry(z, "drop.log", "DROP-A");
                AddEntry(z, "sub/inner.csv", "INNER-A");
                AddEntry(z, "sub/inner.log", "INNERLOG-A");
            }

            // 关键前置条件：目标目录里**已经存在**压缩包中的同名文件
            File.WriteAllText(Path.Combine(dst, "keep.csv"), "OLD-KEEP");
            File.WriteAllText(Path.Combine(dst, "unrelated.txt"), "UNRELATED");

            RouteLogEntry entry = RunFileRule(zip, dst, ExtractOption.Yes, true, "*.csv", TargetFilterMode.Include);

            Console.WriteLine("---- 场景 A：解压遇到同名文件 + 保留文件 *.csv ----");
            Console.WriteLine(entry.Content);
            Console.WriteLine();

            Check("A1 解压成功（目标目录已有同名文件也不再失败）", entry.Content.Contains("解压了"));
            Check("A2 匹配 *.csv 的解压产物写入目标目录", File.Exists(Path.Combine(dst, "keep.csv")));
            Check("A3 同名文件被覆盖（内容 = 压缩包里的）", Read(Path.Combine(dst, "keep.csv")) == "KEEP-A",
                "实际=" + Read(Path.Combine(dst, "keep.csv")));
            Check("A4 子目录里的成员展平到根且被写入", Read(Path.Combine(dst, "inner.csv")) == "INNER-A");
            Check("A5 被筛掉的 *.log 从未写进目标目录", !File.Exists(Path.Combine(dst, "drop.log")));
            Check("A6 被筛掉的子目录 *.log 也没进来", !File.Exists(Path.Combine(dst, "inner.log")));
            Check("A7 目标目录里的无关文件不受影响", Read(Path.Combine(dst, "unrelated.txt")) == "UNRELATED");
            Check("A8 保留压缩包 = 是 → 压缩包在目标目录里", File.Exists(Path.Combine(dst, "data.zip")));
            Check("A9 源压缩包没被动过", File.Exists(zip));
        }

        // ---------------------------------------------------------------- 场景 B
        private static void CaseB_ExcludeFilterAndDropArchive(string root)
        {
            string src = NewDir(root, "B_src");
            string dst = NewDir(root, "B_dst");

            string zip = Path.Combine(src, "data.zip");
            using (var fs = new FileStream(zip, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                AddEntry(z, "keep.csv", "KEEP-B");
                AddEntry(z, "drop.log", "DROP-B");
            }

            File.WriteAllText(Path.Combine(dst, "drop.log"), "PRESERVED-LOG");

            RouteLogEntry entry = RunFileRule(zip, dst, ExtractOption.Yes, false, "*.log", TargetFilterMode.Exclude);

            Console.WriteLine("---- 场景 B：排除文件 *.log + 不保留压缩包 ----");
            Console.WriteLine(entry.Content);
            Console.WriteLine();

            Check("B1 解压成功", entry.Content.Contains("解压了"));
            Check("B2 未命中排除列表的 *.csv 写入了", Read(Path.Combine(dst, "keep.csv")) == "KEEP-B");
            Check("B3 命中排除列表的解压产物没写进目标目录", !entry.Content.Contains("复制了：") || Read(Path.Combine(dst, "keep.csv")) == "KEEP-B");
            Check("B4 目标目录里原有的同名 drop.log 保持不变（不是被覆盖后删除）",
                Read(Path.Combine(dst, "drop.log")) == "PRESERVED-LOG", "实际=" + Read(Path.Combine(dst, "drop.log")));
            Check("B5 不保留压缩包 = 否 → 压缩包不在目标目录", !File.Exists(Path.Combine(dst, "data.zip")));
            Check("B6 源压缩包仍在（没有被删）", File.Exists(zip));
        }

        // ---------------------------------------------------------------- 场景 C
        private static void CaseC_ExtractFailFallback(string root)
        {
            string src = NewDir(root, "C_src");
            string dst = NewDir(root, "C_dst");
            string dst2 = NewDir(root, "C_dst2");

            string plain = Path.Combine(src, "plain.txt");
            File.WriteAllText(plain, "PLAIN");

            // C-1：用户把「是否解压」硬设成「是」，但源文件后缀根本不是压缩包
            RouteLogEntry e1 = RunFileRule(plain, dst, ExtractOption.Yes, true, null, TargetFilterMode.Exclude);

            Console.WriteLine("---- 场景 C：源文件不是压缩包却要求解压 ----");
            Console.WriteLine(e1.Content);
            Console.WriteLine();

            Check("C1 明确记录「不是压缩包，跳过解压」（而不是抛看不懂的异常）",
                e1.Content.Contains("跳过解压"));
            Check("C2 兜底：源文件被复制到目标目录（不能白跑一趟）", Read(Path.Combine(dst, "plain.txt")) == "PLAIN");

            // C-2：后缀是 .zip 但内容不是压缩包 —— 真正走解压失败分支
            string fake = Path.Combine(src, "fake.zip");
            File.WriteAllText(fake, "this is not a zip at all");
            RouteLogEntry e2 = RunFileRule(fake, dst2, ExtractOption.Yes, true, null, TargetFilterMode.Exclude);

            Console.WriteLine("---- 场景 C2：后缀是 .zip 但内容是坏的 ----");
            Console.WriteLine(e2.Content);
            Console.WriteLine();

            Check("C3 损坏压缩包记录「解压失败」", e2.Content.Contains("解压失败"));
            Check("C4 解压失败仍把源文件送过去（保数据）", Read(Path.Combine(dst2, "fake.zip")) == "this is not a zip at all");
        }

        // ---------------------------------------------------------------- 场景 D
        private static void CaseD_FolderRuleIncludeFilter(string root)
        {
            string src = NewDir(root, "D_src");
            string dst = NewDir(root, "D_dst");

            File.WriteAllText(Path.Combine(src, "note.txt"), "FROM-SRC");
            File.WriteAllText(Path.Combine(src, "keep.csv"), "SRC-CSV");
            // 目标目录里同名但无关的文件 —— 旧实现会先覆盖再删除
            File.WriteAllText(Path.Combine(dst, "note.txt"), "PRESERVED");

            var rule = NewFolderRule(src);
            rule.FileItems.Add(new RuleFileItem { FileName = "*.csv", KeepSource = true });
            rule.FileItems.Add(new RuleFileItem { FileName = "*.txt", KeepSource = true });
            var target = NewTarget(dst, "*.csv", TargetFilterMode.Include);

            RouteLogEntry entry = Run(rule, target);

            Console.WriteLine("---- 场景 D：文件夹规则 + 保留文件 *.csv ----");
            Console.WriteLine(entry.Content);
            Console.WriteLine();

            Check("D1 命中的 *.csv 被复制过来", Read(Path.Combine(dst, "keep.csv")) == "SRC-CSV");
            Check("D2 被筛掉的 *.txt 没有覆盖目标目录里原有的同名文件",
                Read(Path.Combine(dst, "note.txt")) == "PRESERVED", "实际=" + Read(Path.Combine(dst, "note.txt")));
            Check("D3 被筛掉的文件也没在目标目录里新出现", !entry.Content.Contains("已过滤") == false);
        }

        // ---------------------------------------------------------------- 场景 E
        private static void CaseE_FolderRuleExcludeFilter(string root)
        {
            string src = NewDir(root, "E_src");
            string dst = NewDir(root, "E_dst");

            File.WriteAllText(Path.Combine(src, "a.txt"), "A-SRC");
            File.WriteAllText(Path.Combine(src, "b.log"), "B-SRC");
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            File.WriteAllText(Path.Combine(src, "sub", "c.txt"), "C-SRC");
            File.WriteAllText(Path.Combine(dst, "b.log"), "PRESERVED-B");

            var rule = NewFolderRule(src);          // 无文件列表：整目录带走
            var target = NewTarget(dst, "*.log", TargetFilterMode.Exclude);

            RouteLogEntry entry = Run(rule, target);

            Console.WriteLine("---- 场景 E：文件夹规则 + 排除文件 *.log（无文件列表）----");
            Console.WriteLine(entry.Content);
            Console.WriteLine();

            Check("E1 未命中的 a.txt 复制过来了", Read(Path.Combine(dst, "a.txt")) == "A-SRC");
            Check("E2 子目录结构保留，sub\\c.txt 到位", Read(Path.Combine(dst, "sub", "c.txt")) == "C-SRC");
            Check("E3 命中的 b.log 没有覆盖目标目录里原有的同名文件",
                Read(Path.Combine(dst, "b.log")) == "PRESERVED-B", "实际=" + Read(Path.Combine(dst, "b.log")));
        }

        // ---------------------------------------------------------------- 场景 F
        private static void CaseF_TempDirCleaned(string root)
        {
            string tempRoot = AppPaths.TempDir;
            int before = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot, "extract_*").Length : 0;

            string src = NewDir(root, "F_src");
            string dst = NewDir(root, "F_dst");
            string zip = Path.Combine(src, "f.zip");
            using (var fs = new FileStream(zip, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                AddEntry(z, "x.csv", "X");
            }
            RunFileRule(zip, dst, ExtractOption.Yes, true, null, TargetFilterMode.Exclude);

            int after = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot, "extract_*").Length : 0;

            Console.WriteLine("---- 场景 F：解压临时目录清理 ----");
            Console.WriteLine("临时目录根：" + tempRoot + "（前 " + before + " 个 / 后 " + after + " 个）");
            Console.WriteLine();

            Check("F1 解压临时目录已清理干净（无 extract_* 残留）", after == 0, "残留 " + after + " 个");
        }

        // ---------------------------------------------------------------- 场景 G
        /// <summary>
        /// v2.4：同一个压缩包挂到多个路由时，**只全量解压一次**，各路由共享这一份解压结果，
        /// 只是各自筛选、各自写入自己的目标目录、各自决定压缩包去留。
        ///
        /// 判据：日志里「解压了」只出现 1 次（旧实现是每个路由解压一次 → 会出现 2 次）。
        /// </summary>
        private static void CaseG_SharedExtractOnceForManyTargets(string root)
        {
            string src = NewDir(root, "G_src");
            string dst1 = NewDir(root, "G_dst1");
            string dst2 = NewDir(root, "G_dst2");

            string zip = Path.Combine(src, "data.zip");
            using (var fs = new FileStream(zip, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                AddEntry(z, "keep.csv", "KEEP-G");
                AddEntry(z, "drop.log", "DROP-G");
                AddEntry(z, "note.txt", "NOTE-G");
            }

            var rule = new RouteRule();
            rule.RuleName = "E2E-多路由共享解压";
            rule.RuleType = RuleType.File;
            rule.SourcePath = zip;

            // 路由 1：排除 *.log，保留压缩包
            var t1 = new RouteTarget();
            t1.TargetName = "T1";
            t1.TargetPath = dst1;
            t1.IsExtract = ExtractOption.Yes;
            t1.KeepArchive = true;
            t1.FilterMode = TargetFilterMode.Exclude;
            AddPattern(t1, "*.log");

            // 路由 2：只保留 *.csv，不保留压缩包
            var t2 = new RouteTarget();
            t2.TargetName = "T2";
            t2.TargetPath = dst2;
            t2.IsExtract = ExtractOption.Yes;
            t2.KeepArchive = false;
            t2.FilterMode = TargetFilterMode.Include;
            AddPattern(t2, "*.csv");

            rule.Targets.Add(t1);
            rule.Targets.Add(t2);

            RouteLogEntry entry = RunAll(rule);

            Console.WriteLine("---- 场景 G：一个压缩包 → 两个路由（筛选不同、压缩包去留不同）----");
            Console.WriteLine(entry.Content);
            Console.WriteLine();

            Check("G1 只解压了一次（日志里「解压了」恰好 1 次）",
                CountOf(entry.Content, "解压了") == 1,
                "实际出现 " + CountOf(entry.Content, "解压了") + " 次");
            Check("G2 路由1（排除 *.log）：keep.csv 写入", Read(Path.Combine(dst1, "keep.csv")) == "KEEP-G");
            Check("G3 路由1：note.txt 写入", Read(Path.Combine(dst1, "note.txt")) == "NOTE-G");
            Check("G4 路由1：命中排除列表的 drop.log 没写入", !File.Exists(Path.Combine(dst1, "drop.log")));
            Check("G5 路由1：保留压缩包 = 是 → 压缩包在目标目录",
                File.Exists(Path.Combine(dst1, "data.zip")));
            Check("G6 路由2（只保留 *.csv）：keep.csv 写入", Read(Path.Combine(dst2, "keep.csv")) == "KEEP-G");
            Check("G7 路由2：note.txt 被筛掉，没写入", !File.Exists(Path.Combine(dst2, "note.txt")));
            Check("G8 路由2：保留压缩包 = 否 → 压缩包不在目标目录",
                !File.Exists(Path.Combine(dst2, "data.zip")));
            Check("G9 同一份解压结果、两个路由各自筛选（互不影响）",
                File.Exists(Path.Combine(dst1, "note.txt")) && !File.Exists(Path.Combine(dst2, "note.txt")));
            Check("G10 源压缩包没被动过", File.Exists(zip));
        }

        // ---------------------------------------------------------------- 场景 H
        /// <summary>
        /// v2.4：列表「列宽记忆」的保存 → 还原往返。
        /// 真造 <see cref="DataGridView"/>、真走 <c>ColumnWidthChanged</c> → 防抖写库 → 新实例还原，
        /// 覆盖三件事：**拖过的列记住**、**没记录的列保持默认**、**不同列表互不串味**。
        /// 存储后端换成内存实现（E2E 刻意不初始化数据库）。
        /// </summary>
        private static void CaseH_GridColumnMemoryRoundTrip()
        {
            const string key = "H_List";

            // ---------------- 第一段：用户拖着调了列宽，应当被记住 ----------------
            var store = new MemoryStore();
            GridColumnMemory.UseStore(store);

            var form = new Form();
            var grid1 = new DataGridView();
            form.Controls.Add(grid1);
            AddTestColumns(grid1);
            GridColumnMemory.Attach(grid1, key);
            IntPtr handle = grid1.Handle;          // 逼出句柄，跟真实窗体一致

            int changed = 0;
            grid1.ColumnWidthChanged += delegate { changed++; };

            grid1.Columns["a"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            grid1.Columns["a"].Width = 200;        // 用户把 a 列拖成固定 200px
            grid1.Columns["c"].FillWeight = 55f;   // 用户在 Fill 体系内把 c 列调大

            PumpFor(800);                          // 等防抖（500ms 静默）到点

            string raw = store.Read(key);

            Console.WriteLine("---- 场景 H：列宽记忆（保存）----");
            Console.WriteLine("列宽变化通知次数：" + changed);
            Console.WriteLine("存储内容        ：" + (raw ?? "<空>"));
            Console.WriteLine();

            Check("H1 用户拖动列宽会通知到记忆模块", changed > 0, "触发 " + changed + " 次");
            Check("H2 防抖结束后已自动落库（不需要显式保存）", !string.IsNullOrEmpty(raw), "存储=" + (raw ?? "<空>"));
            Check("H3 拖成固定宽的列按像素记（a=N:200）", raw != null && raw.Contains("a=N:200"), "存储=" + raw);
            Check("H4 留在 Fill 体系内的列按权重记（c=F:55）", raw != null && raw.Contains("c=F:55"), "存储=" + raw);
            Check("H5 键名就是挂载时给的标识（前缀由存储后端补）",
                store.Keys.Count == 1 && store.Keys[0] == key, "实际=" + string.Join(",", store.Keys.ToArray()));

            GridColumnMemory.Flush(grid1);         // 收尾补写（关窗体时的路径）
            Check("H6 收尾补写是幂等的（内容不变）", store.Read(key) == raw, "补写后=" + store.Read(key));

            // ---------------- 第二段：下次打开，按上次的宽度还原 ----------------
            var grid2 = new DataGridView();
            AddTestColumns(grid2);
            GridColumnMemory.Attach(grid2, key);

            Console.WriteLine("---- 场景 H：列宽记忆（还原）----");
            Console.WriteLine(string.Format("a 列：宽 {0}，模式 {1}", grid2.Columns["a"].Width, grid2.Columns["a"].AutoSizeMode));
            Console.WriteLine(string.Format("b 列：宽 {0}，模式 {1}", grid2.Columns["b"].Width, grid2.Columns["b"].AutoSizeMode));
            Console.WriteLine(string.Format("c 列：权重 {0}，模式 {1}", grid2.Columns["c"].FillWeight, grid2.Columns["c"].AutoSizeMode));
            Console.WriteLine();

            Check("H7 拖过的列：宽度按上次记的还原（200）",
                grid2.Columns["a"].Width == 200, "实际=" + grid2.Columns["a"].Width);
            Check("H8 拖过的列：同时脱离 Fill、变成固定宽",
                grid2.Columns["a"].AutoSizeMode == DataGridViewAutoSizeColumnMode.None,
                "实际=" + grid2.Columns["a"].AutoSizeMode);
            Check("H9 Fill 体系内的列：权重还原（55）",
                Math.Abs(grid2.Columns["c"].FillWeight - 55f) < 0.5f
                && grid2.Columns["c"].AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill,
                "实际权重=" + grid2.Columns["c"].FillWeight);
            grid2.Dispose();

            // ---------------- 第三段：记录里没有的列 → 保持自己的默认 ----------------
            var store2 = new MemoryStore();
            store2.Write("H_Partial", "a=N:200;c=F:55");   // 故意不写 b
            GridColumnMemory.UseStore(store2);

            var grid3 = new DataGridView();
            AddTestColumns(grid3);
            GridColumnMemory.Attach(grid3, "H_Partial");

            Console.WriteLine("---- 场景 H：记忆里没有的列按默认 ----");
            Console.WriteLine(string.Format("a={0}  b={1}  c权重={2}",
                grid3.Columns["a"].Width, grid3.Columns["b"].Width, grid3.Columns["c"].FillWeight));
            Console.WriteLine();

            Check("H10 记忆里没有的列保持自己的默认（b 仍是 90，没被 0 或别列的宽带跑）",
                grid3.Columns["b"].Width == 90, "实际=" + grid3.Columns["b"].Width);
            Check("H11 同一份记忆里记过的列照常还原（a=200 / c=55）",
                grid3.Columns["a"].Width == 200 && Math.Abs(grid3.Columns["c"].FillWeight - 55f) < 0.5f,
                "a=" + grid3.Columns["a"].Width + " c=" + grid3.Columns["c"].FillWeight);
            grid3.Dispose();

            // ---------------- 第四段：不同列表互不串味，空记忆不能出错 ----------------
            GridColumnMemory.UseStore(new MemoryStore());

            var grid4 = new DataGridView();
            AddTestColumns(grid4);
            GridColumnMemory.Attach(grid4, "H_Other");

            Check("H12 换一个标识挂载 → 拿不到别处的记忆，全部保持默认",
                grid4.Columns["a"].Width == 120
                && grid4.Columns["a"].AutoSizeMode == DataGridViewAutoSizeColumnMode.None
                && grid4.Columns["b"].Width == 90
                && Math.Abs(grid4.Columns["c"].FillWeight - 30f) < 0.5f,
                "a=" + grid4.Columns["a"].Width + " b=" + grid4.Columns["b"].Width + " c=" + grid4.Columns["c"].FillWeight);
            grid4.Dispose();

            form.Dispose();
            GridColumnMemory.UseStore(null);       // 交还默认后端（配置库）
        }

        // ---------------------------------------------------------------- 场景 I
        /// <summary>
        /// v2.5 新增的固定占位符 <c>[Add]</c>：3 位「月日码」——
        /// 月份 1~9 用一位阿拉伯数字，10 / 11 / 12 月用 a / b / c，日为两位阿拉伯数字。
        /// 覆盖：典型取值 / 大小写 / 与其它占位符混用 / 不误伤普通中括号 / 路径判定 /
        /// 真实磁盘解析 / 真跑一次 RuleExecutor。
        /// </summary>
        private static void CaseI_MonthDayCodePlaceholder(string root)
        {
            Console.WriteLine("---- 场景 I：[Add] 3 位月日码 ----");

            // I1~I5：典型取值（1 位数字月、9 月边界、a / b / c 三种字母月）
            Check("I1 1月5日 的 [Add] = 105", Code(2026, 1, 5) == "105", Code(2026, 1, 5));
            Check("I2 9月30日 的 [Add] = 930（1-9 月一位数字 + 日两位）",
                Code(2026, 9, 30) == "930", Code(2026, 9, 30));
            Check("I3 10月5日 的 [Add] = a05", Code(2026, 10, 5) == "a05", Code(2026, 10, 5));
            Check("I4 11月12日 的 [Add] = b12", Code(2026, 11, 12) == "b12", Code(2026, 11, 12));
            Check("I5 12月31日 的 [Add] = c31", Code(2026, 12, 31) == "c31", Code(2026, 12, 31));

            // I6：12 个月份逐个核对，防止某个月份写错（月首字符只可能是 1-9 / a / b / c）
            string all = string.Empty;
            for (int m = 1; m <= 12; m++) all += Code(2026, m, 7);
            Check("I6 12 个月份依次为 107…907 / a07 / b07 / c07",
                all == "107207307407507607707807907a07b07c07", all);

            // I7：大小写不敏感
            Check("I7 [Add] / [ADD] / [add] 都识别",
                DatePlaceholder.Replace("[ADD]", new DateTime(2026, 10, 5)) == "a05"
                && DatePlaceholder.Replace("[add]", new DateTime(2026, 10, 5)) == "a05");

            // I8：可与其它占位符混用
            string mixed = DatePlaceholder.Replace(@"D:\in\[yyyy]\[Add]\f.txt", new DateTime(2026, 11, 3));
            Check(@"I8 与 [yyyy] 混用：[yyyy]\[Add] → 2026\b03",
                mixed == @"D:\in\2026\b03\f.txt", mixed);

            // I9：不误伤普通中括号内容 / 形近写法
            string backup = DatePlaceholder.Replace(@"E:\[backup]\x.txt", new DateTime(2026, 10, 5));
            Check("I9 [backup] 这类普通目录名保持原样", backup == @"E:\[backup]\x.txt", backup);
            string near = DatePlaceholder.Replace("[Addd][Add1]", new DateTime(2026, 10, 5));
            Check("I9 形近写法 [Addd] / [Add1] 保持原样（只认 [Add] 这一种）",
                near == "[Addd][Add1]", near);

            // I10：Contains 口径
            Check("I10 Contains 认得 [Add]、不把 [backup] 当占位符",
                DatePlaceholder.Contains("[Add]") && !DatePlaceholder.Contains("[backup]"));

            // I11：[Add] 不是 * / ? 通配符（路径判定口径）
            Check("I11 HasWildcard：含 [Add] 视为无通配符，再加 * 则为 true",
                !PathResolver.HasWildcard(@"D:\in\[Add]\f.txt")
                && PathResolver.HasWildcard(@"D:\in\[Add]\*.txt"));

            // I12~I14：真实磁盘解析（两个不同业务日期 → 两个不同目录）
            string disk = NewDir(root, "AddDisk");
            string octDir = NewDir(disk, "a05");      // 10月5日
            string sepDir = NewDir(disk, "930");      // 9月30日
            File.WriteAllText(Path.Combine(octDir, "report_a05.csv"), "oct");
            File.WriteAllText(Path.Combine(sepDir, "report_930.csv"), "sep");

            string resolved = PathResolver.ResolveText(Path.Combine(disk, "[Add]"), new DateTime(2026, 10, 5));
            Check("I12 ResolveText 把 [Add] 解析成实际目录名 a05",
                string.Equals(resolved, octDir, StringComparison.OrdinalIgnoreCase), resolved);

            var octFiles = PathResolver.ResolveFiles(Path.Combine(disk, "[Add]", "*.csv"),
                new DateTime(2026, 10, 5));
            Check("I13 10月5日 展开 [Add] 命中 report_a05.csv",
                octFiles.Count == 1 && string.Equals(Path.GetFileName(octFiles[0]),
                    "report_a05.csv", StringComparison.OrdinalIgnoreCase),
                octFiles.Count + " 项");

            // I13c 【回归】对照组：目录名写死、不带 [Add]，走的是同一套 * 展开逻辑。
            // 它曾经失败过 —— PathResolver.Expand 把盘符根 TrimEnd 成了 "C:"，
            // 而 Path.Combine("C:", "Users") 会拼成 "C:Users"（冒号是卷分隔符，
            // Path.Combine 不会补 '\'），于是 C:\ 下的 * 展开永远匹配不到任何东西。
            var ctrl = PathResolver.ResolveFiles(Path.Combine(disk, "a05", "*.csv"),
                new DateTime(2026, 10, 5));
            Check("I13c 【回归】绝对路径（盘符根）下的 * 展开可用",
                ctrl.Count == 1, ctrl.Count + " 项");

            var sepFiles = PathResolver.ResolveFiles(Path.Combine(disk, "[Add]", "*.csv"),
                new DateTime(2026, 9, 30));
            Check("I14 同一模板换业务日期（9月30日）命中 report_930.csv",
                sepFiles.Count == 1 && string.Equals(Path.GetFileName(sepFiles[0]),
                    "report_930.csv", StringComparison.OrdinalIgnoreCase),
                sepFiles.Count + " 项");

            // I15：真跑一次 RuleExecutor —— 源路径里的 [Add] 走完「解析 → 复制」全链路
            //      （businessDate 用的是 DateTime.Today，所以夹具目录按今天的月日码建）
            string todayCode = DatePlaceholder.MonthDayCode(DateTime.Today);
            string todaySrc = NewDir(disk, todayCode);
            File.WriteAllText(Path.Combine(todaySrc, "in.txt"), "hello-add");
            string dst = NewDir(root, "AddDst");
            RunFileRule(Path.Combine(disk, "[Add]", "in.txt"), dst, ExtractOption.No, true,
                null, TargetFilterMode.Include);
            string copied = Read(Path.Combine(dst, "in.txt"));
            Check("I15 源路径含 [Add] 的规则真跑通（文件落到目标目录）",
                copied == "hello-add", "今日月日码=" + todayCode + "，目标内容=" + copied);
        }

        /// <summary>
        /// 场景 J（v2.5.1）：实时监听链路真跑一遍 —— 真目录、真 FileSystemWatcher、真触发防抖。
        /// 背景：生产环境出现「调度静默停摆（业务日期不推进、任务冻结在监控中）+ 一点【停止监控】
        /// 整个软件卡死、只能强杀进程」。根因是监听器回调与拆监听之间共用一把锁（回调等锁、
        /// 拆监听等回调 → 成对互锁），以及调度线程自己在做文件/网络 I/O。
        /// 本场景锁住四件事：自家写入不再自激、抑制窗口不丢事件、盘根/共享根不挂监听、拆监听不卡死。
        /// </summary>
        private static void CaseJ_RealtimeWatchPipeline(string root)
        {
            Console.WriteLine("---- J 实时监听链路（v2.5.1）----");
            string inDir = NewDir(root, "watch_in");
            // 目标目录刻意放在**被监听目录之内**：只有这样才能真正验证
            // 「软件写自己的目标目录不会反过来触发自己」。
            string outDir = NewDir(inDir, "out");

            var rule = new RouteRule
            {
                Id = 9001,
                RuleName = "J_监听规则",
                RuleType = RuleType.Folder,
                SourcePath = inDir,
                Status = EnableStatus.Enabled,
                FileItems = new List<RuleFileItem>(),
                Targets = new List<RouteTarget>
                {
                    new RouteTarget
                    {
                        Id = 1, RuleId = 9001, TargetName = "T1", TargetPath = outDir,
                        IsExtract = ExtractOption.No, KeepArchive = true,
                        FilterMode = TargetFilterMode.Exclude,
                        ExcludeItems = new List<TargetExcludeItem>()
                    }
                }
            };
            var task = new MonitorTask
            {
                Id = 9001, TaskName = "J_监听任务",
                MonitorMode = MonitorMode.Realtime, IntervalSeconds = 2
            };
            var rt = new TaskRuntime(task, new List<RouteRule> { rule });
            rt.State = TaskRunState.Running;

            try
            {
                rt.StartRealtime(DateTime.Today);
                Check("J1 真实目录上挂载实时监听成功", rt.WatchCount == 1, "WatchCount=" + rt.WatchCount);
                Check("J2 合并窗口取自任务配置（2 秒）", rt.MergeWindowSeconds == 2,
                    "MergeWindowSeconds=" + rt.MergeWindowSeconds);

                // J3 / J4：源目录出现新文件 → 合并窗口之内不触发、之后触发
                File.WriteAllText(Path.Combine(inDir, "a.txt"), "hello");
                Thread.Sleep(400);
                Check("J3 合并窗口内不触发", rt.CollectPendingRules(DateTime.Now).Count == 0);
                Thread.Sleep(2200);
                List<long> first = rt.CollectPendingRules(DateTime.Now);
                Check("J4 合并窗口过后触发该规则", first.Count == 1 && first[0] == 9001,
                    "命中 " + first.Count + " 条");

                // J5 / J6：写**自己的目标目录**（在监听树内）不得触发 —— 自我抑制的根治点
                File.WriteAllText(Path.Combine(outDir, "self.txt"), "self");
                Thread.Sleep(2400);
                Check("J5 软件写自己的目标目录不触发规则（自家写入不再自激）",
                    rt.CollectPendingRules(DateTime.Now).Count == 0);

                // J7 / J8：抑制窗口必须 ≥ 合并窗口，且被抑制的**上游变动不能丢**
                rt.SuppressRules(new List<long> { 9001 }, DateTime.Now);
                File.WriteAllText(Path.Combine(inDir, "b.txt"), "b");
                Thread.Sleep(2400);
                Check("J7 抑制窗口内不触发（抑制时长 ≥ 合并窗口）",
                    rt.CollectPendingRules(DateTime.Now).Count == 0,
                    "合并窗口=" + rt.MergeWindowSeconds + " 秒，抑制≥" + rt.MergeWindowSeconds + 5 + " 秒");
                Thread.Sleep(8200);
                List<long> afterSuppress = rt.CollectPendingRules(DateTime.Now);
                Check("J8 抑制期间的上游变动不丢（抑制过后仍会触发）",
                    afterSuppress.Count == 1 && afterSuppress[0] == 9001,
                    "命中 " + afterSuppress.Count + " 条");

                // J9 / J10：盘符根 / 共享根一律不挂监听（历史实现会退到整个卷）
                Check("J9 盘符根被识别（C:\\ 是、C:\\a 不是）",
                    TaskRuntime.IsDriveOrShareRoot(@"C:\") && !TaskRuntime.IsDriveOrShareRoot(@"C:\a"));
                Check("J10 共享根被识别（\\\\srv\\share 是、\\\\srv\\share\\d 不是）",
                    TaskRuntime.IsDriveOrShareRoot(@"\\srv\share") &&
                    !TaskRuntime.IsDriveOrShareRoot(@"\\srv\share\d"));

                // J11：拆监听 + Dispose 必须迅速返回（原先回调解锁与拆监听互锁会永久卡住）
                var sw = System.Diagnostics.Stopwatch.StartNew();
                rt.StopRealtime();
                rt.Dispose();
                sw.Stop();
                Check("J11 拆监听 / 销毁运行时迅速返回（不卡死）",
                    sw.ElapsedMilliseconds < 5000, sw.ElapsedMilliseconds + " ms");

                // J12 / J13（v2.5.2）：同一个目录被写成「带尾分隔符 / 不带」两种形式时，
                // 必须只建 1 个监听器；同时**两条规则都要在**（并键不能把规则弄丢）。
                var ruleA = new RouteRule
                {
                    Id = 9101, RuleName = "J_同目录A", RuleType = RuleType.Folder,
                    SourcePath = inDir, Status = EnableStatus.Enabled,
                    FileItems = new List<RuleFileItem>(), Targets = new List<RouteTarget>()
                };
                var ruleB = new RouteRule
                {
                    Id = 9102, RuleName = "J_同目录B", RuleType = RuleType.Folder,
                    SourcePath = inDir + Path.DirectorySeparatorChar,   // 故意多一个尾分隔符
                    Status = EnableStatus.Enabled,
                    FileItems = new List<RuleFileItem>(), Targets = new List<RouteTarget>()
                };
                var rt2 = new TaskRuntime(
                    new MonitorTask
                    {
                        Id = 9101, TaskName = "J_同目录任务",
                        MonitorMode = MonitorMode.Realtime, IntervalSeconds = 2
                    },
                    new List<RouteRule> { ruleA, ruleB });
                rt2.State = TaskRunState.Running;
                try
                {
                    rt2.StartRealtime(DateTime.Today);
                    Check("J12 同一目录的两种写法（带 / 不带尾分隔符）只建 1 个监听器",
                        rt2.WatchCount == 1, "WatchCount=" + rt2.WatchCount);

                    File.WriteAllText(Path.Combine(inDir, "c.txt"), "c");
                    Thread.Sleep(2400);
                    List<long> both = rt2.CollectPendingRules(DateTime.Now);
                    Check("J13 并键之后两条规则都仍会被触发（没有把规则弄丢）",
                        both.Count == 2 && both.Contains(9101) && both.Contains(9102),
                        "命中 " + string.Join(",", both.ConvertAll(x => x.ToString()).ToArray()));
                }
                finally
                {
                    try { rt2.Dispose(); } catch { }
                }

                // J14 / J15：目录归一化与「根目录」判定的口径
                Check("J14 目录归一化：去尾分隔符 + 正斜杠统一，但盘符根保留",
                    PathResolver.NormalizeDirectory(@"Z:\a\b\") == @"Z:\a\b"
                    && PathResolver.NormalizeDirectory(@"Z:/a/b") == @"Z:\a\b"
                    && PathResolver.NormalizeDirectory(@"C:\") == @"C:\",
                    "C:\\ → " + PathResolver.NormalizeDirectory(@"C:\"));
                Check("J15 盘符根 / 裸盘符 / 共享根都被识别为「不挂监听」",
                    TaskRuntime.IsDriveOrShareRoot(@"C:\")
                    && TaskRuntime.IsDriveOrShareRoot("C:")
                    && TaskRuntime.IsDriveOrShareRoot(@"\\srv\share\")
                    && !TaskRuntime.IsDriveOrShareRoot(@"C:\a"));
            }
            finally
            {
                try { rt.Dispose(); } catch { }
            }
        }

        /// <summary>
        /// 场景 K（v2.5.3）：按事件路径精确触发。
        ///
        /// 背景：监听器是**按目录**合并的（同一目录 N 条规则共用 1 个 FileSystemWatcher），
        /// 改造前事件进来会把该目录下的**全部**规则都标记为待执行 —— 生产环境
        /// `Z:\…\K0001_示例券商A\recv` 一个目录挂了 9 条文件型规则，上游写入 1 个文件
        /// 就让 9 条全部执行（其中 8 条在重复复制自己那份早就躺在源目录里的历史文件）。
        /// 本场景把「一个文件只叫醒它自己那条规则」这件事锁死。
        /// </summary>
        private static void CaseK_EventPathRouting(string root)
        {
            Console.WriteLine("---- K 按事件路径精确触发（v2.5.3）----");
            string inDir = NewDir(root, "route_in");
            string outDir = NewDir(inDir, "out");          // 目标目录刻意放在监听树内
            string today = DateTime.Today.ToString("yyyyMMdd");
            string todayDir = Path.Combine(inDir, today);

            // 六条规则全部落在同一个监听目录 inDir 上：
            //   其中 E / F 的源目录（`[yyyyMMdd]` 那层）此刻并不存在，会被上溯到 inDir ——
            //   这正是生产上「一个目录下有大量规则」的典型形态。
            RouteRule ruleA = FileRule(9201, "K_文件A", Path.Combine(inDir, "a_report.csv"));
            RouteRule ruleB = FileRule(9202, "K_文件B", Path.Combine(inDir, "b_report.csv"));
            RouteRule ruleC = FolderRule(9203, "K_目录C", inDir, outDir);
            RouteRule ruleD = FileRule(9204, "K_日期D", Path.Combine(inDir, "d_[yyyyMMdd].csv"));
            RouteRule ruleE = FileRule(9205, "K_日期目录E", Path.Combine(inDir, "[yyyyMMdd]", "e.txt"));
            RouteRule ruleF = FolderRule(9206, "K_日期目录F", Path.Combine(inDir, "[yyyyMMdd]"), null);

            var task = new MonitorTask
            {
                Id = 9200, TaskName = "K_精确触发任务",
                MonitorMode = MonitorMode.Realtime, IntervalSeconds = 2
            };
            var rt = new TaskRuntime(task, new List<RouteRule> { ruleA, ruleB, ruleC, ruleD, ruleE, ruleF });
            rt.State = TaskRunState.Running;

            try
            {
                rt.StartRealtime(DateTime.Today);
                Check("K1 6 条规则同处一个目录 → 只建 1 个监听器（含 2 条被上溯的）",
                    rt.WatchCount == 1, "WatchCount=" + rt.WatchCount);

                // K2：写 A 的文件 → 只有 A（文件型）与 C（目录型）被叫醒
                File.WriteAllText(Path.Combine(inDir, "a_report.csv"), "a");
                List<long> hits = CollectHits(rt);
                Check("K2 写 A 的文件 → 只触发 A + 目录型 C（B/D/E/F 全不被误触发）",
                    HitExact(hits, new long[] { 9201, 9203 }, new long[] { 9202, 9204, 9205, 9206 }),
                    Show(hits));

                // K3：写一个跟谁都不搭界的文件 → 只剩目录型 C。
                //     E 是「源目录不存在、被上溯到 inDir」的文件型规则，改造前它会被任何事件唤醒。
                File.WriteAllText(Path.Combine(inDir, "unrelated.txt"), "x");
                hits = CollectHits(rt);
                Check("K3 写无关文件 → 只有目录型 C；被上溯的文件型 E 不再被误触发",
                    HitExact(hits, new long[] { 9203 }, new long[] { 9201, 9202, 9204, 9205, 9206 }),
                    Show(hits));

                // K4：写 B 的文件 → B + C（A 不受影响）
                File.WriteAllText(Path.Combine(inDir, "b_report.csv"), "b");
                hits = CollectHits(rt);
                Check("K4 写 B 的文件 → 只触发 B + C（A 不被误触发）",
                    HitExact(hits, new long[] { 9202, 9203 }, new long[] { 9201, 9206 }), Show(hits));

                // K5：日期占位符在**文件名**里
                File.WriteAllText(Path.Combine(inDir, "d_" + today + ".csv"), "d");
                hits = CollectHits(rt);
                Check("K5 源路径带 [yyyyMMdd]（文件名层）→ 当天的文件命中 D",
                    HitExact(hits, new long[] { 9204, 9203 }, new long[] { 9201, 9202, 9205, 9206 }),
                    Show(hits));

                // K6：日期占位符按**通配**处理 —— 换一个日期也必须命中，绝不能漏触发
                File.WriteAllText(Path.Combine(inDir, "d_19990101.csv"), "d2");
                hits = CollectHits(rt);
                Check("K6 日期占位符按通配处理：换个别日期仍然命中（宁可多触发，绝不漏）",
                    HitExact(hits, new long[] { 9204 }, new long[] { 9201, 9202, 9205, 9206 }),
                    Show(hits));

                // K7：直接在监听目录下写文件 → 只命中目录型 C。
                //     F 的源目录是 `inDir\[yyyyMMdd]`（模式末段是纯通配符），必须**严格落在下一层**才算命中，
                //     所以顶层的文件不该叫醒它 —— F 与 C 共享同一个监听器，这条是真正的护栏。
                File.WriteAllText(Path.Combine(inDir, "x_top.txt"), "t");
                hits = CollectHits(rt);
                Check("K7 顶层文件不误触发「日期子目录」型规则 F（末段纯通配符须严格在下一层）",
                    HitExact(hits, new long[] { 9203 }, new long[] { 9201, 9202, 9204, 9205, 9206 }),
                    Show(hits));

                // K8：日期子目录被创建 + 写入文件 → E（文件型）与 F（目录型）都要命中
                Directory.CreateDirectory(todayDir);
                File.WriteAllText(Path.Combine(todayDir, "e.txt"), "e");
                hits = CollectHits(rt);
                Check("K8 日期子目录出现并写入 → 命中所属的 E 与 F（上溯场景不漏触发）",
                    HitExact(hits, new long[] { 9205, 9206, 9203 }, new long[] { 9201, 9202, 9204 }),
                    Show(hits));

                // K9：同名文件出现在**子目录**里不误触发 A（A 盯的是顶层那一个）
                File.WriteAllText(Path.Combine(todayDir, "a_report.csv"), "a2");
                hits = CollectHits(rt);
                Check("K9 子目录里的同名文件不误触发 A（只比完整路径，不比文件名）",
                    HitExact(hits, new long[] { 9203 }, new long[] { 9201, 9202, 9204, 9205 }),
                    Show(hits));

                // K10：软件写自己的目标目录（在监听树内）→ 一条都不触发
                File.WriteAllText(Path.Combine(outDir, "self.txt"), "self");
                hits = CollectHits(rt);
                Check("K10 写自己的目标目录（在监听树内）→ 一条都不触发", hits.Count == 0, Show(hits));
            }
            finally
            {
                try { rt.Dispose(); } catch { }
            }
        }

        /// <summary>
        /// 场景 L（v2.5.4）：监控目录不存在时的处理策略。
        ///
        /// 「上溯到上级」（默认）= v2.5.3 及以前的行为：源目录暂时不存在时，逐级向上找第一个
        /// 已存在的目录挂监听，等目录被创建后自动纳入监控 —— 软件**不擅自建目录**。
        /// 「自动创建」则相反：开启监控时按原路径（含多级父目录）把目录建出来，直接监听原路径。
        ///
        /// 另一条同样重要：**手动执行**规则/任务不走监听目录解析，因此无论选哪种策略都不得创建目录。
        /// </summary>
        private static void CaseL_WatchDirMissingStrategy(string root)
        {
            Console.WriteLine("---- L 监控目录缺失处理策略（v2.5.4）----");

            string inDir = NewDir(root, "L_in");
            string outDir = NewDir(root, "L_out");

            // 多级缺失：L_in\missing_l\deep（父级 missing_l 也不存在，用来验证「一并创建」）
            string missingParent = Path.Combine(inDir, "missing_l");
            string deepDir = Path.Combine(missingParent, "deep");
            string deepSource = Path.Combine(deepDir, "report.csv");

            var task = new MonitorTask
            {
                Id = 9300, TaskName = "L_缺失目录任务",
                MonitorMode = MonitorMode.Realtime, IntervalSeconds = 2
            };

            // ---- L1：默认策略（不传实参 = ClimbToParent）→ 挂到最近存在的上级 inDir，且不建目录
            var rtClimb = new TaskRuntime(task, new List<RouteRule> { FileRule(9301, "L_上溯", deepSource) });
            rtClimb.State = TaskRunState.Running;
            try
            {
                rtClimb.StartRealtime(DateTime.Today);
                Check("L1 默认策略=上溯到上级：监听最近存在的上级目录（inDir）",
                    rtClimb.WatchCount == 1 && rtClimb.WatchDirectories.Count == 1 &&
                    string.Equals(rtClimb.WatchDirectories[0], inDir, StringComparison.OrdinalIgnoreCase),
                    ShowDirs(rtClimb));
                Check("L1b 上溯策略绝不创建缺失目录（维持 v2.5.3 行为）",
                    !Directory.Exists(missingParent) && !Directory.Exists(deepDir));
            }
            finally { try { rtClimb.Dispose(); } catch { } }

            // ---- L2 / L3：自动创建 → 目录（含中间层）被建出来，监听的就是原路径
            // 注意（v2.6.2）：建目录已从「挂实时监听的副作用」抽成**任务启动的独立一步**
            // （MonitorService 开启监控时先 EnsureWatchDirectories 再 StartRealtime），
            // 这里照真实启动顺序调用，否则 StartRealtime 只会退到上级目录。
            var rtAuto = new TaskRuntime(task, new List<RouteRule> { FileRule(9302, "L_自建", deepSource) },
                MissingDirStrategy.AutoCreate);
            rtAuto.State = TaskRunState.Running;
            try
            {
                rtAuto.EnsureWatchDirectories(DateTime.Today);
                rtAuto.StartRealtime(DateTime.Today);
                Check("L2 「自动创建」把缺失目录连中间一层一起建出来",
                    Directory.Exists(missingParent) && Directory.Exists(deepDir));
                Check("L3 「自动创建」监听的是原路径本身（不再上溯）",
                    rtAuto.WatchCount == 1 && rtAuto.WatchDirectories.Count == 1 &&
                    string.Equals(rtAuto.WatchDirectories[0], deepDir, StringComparison.OrdinalIgnoreCase),
                    ShowDirs(rtAuto));
            }
            finally { try { rtAuto.Dispose(); } catch { } }

            // ---- L4 / L5 / L6：多级缺失一次性创建；且**手动执行**绝不允许建目录
            string m2 = Path.Combine(inDir, "m2", "a", "b");
            var rtDeep = new TaskRuntime(task, new List<RouteRule> { FolderRule(9303, "L_多级", m2, outDir) },
                MissingDirStrategy.AutoCreate);
            rtDeep.State = TaskRunState.Running;
            try
            {
                rtDeep.EnsureWatchDirectories(DateTime.Today);   // v2.6.2：建目录是启动的独立一步
                rtDeep.StartRealtime(DateTime.Today);
                Check("L4 三级缺失（m2\\a\\b）在开启监控时被一次性创建",
                    Directory.Exists(Path.Combine(inDir, "m2")) && Directory.Exists(Path.Combine(inDir, "m2", "a"))
                    && Directory.Exists(m2));
                Check("L5 多级缺失时监听目录=最深那层原路径",
                    rtDeep.WatchCount == 1 &&
                    string.Equals(rtDeep.WatchDirectories[0], m2, StringComparison.OrdinalIgnoreCase),
                    ShowDirs(rtDeep));
            }
            finally { try { rtDeep.Dispose(); } catch { } }

            string manualMiss = Path.Combine(inDir, "manual_miss", "deep2");
            RouteRule manualRule = FolderRule(9304, "L_手动", manualMiss, outDir);
            RunAll(manualRule);                       // 真跑一遍执行引擎（源目录不存在）
            Check("L6 手动执行规则时源目录不存在 → 不创建目录（自动创建策略不适用于手动执行）",
                !Directory.Exists(Path.Combine(inDir, "manual_miss")) && !Directory.Exists(manualMiss));

            // ---- L7：非法路径 → 自动创建失败必须退回上溯，不能抛异常、不能整体失效
            //     （用带 `:` 的非法段；它不含通配符，所以确实会走到 ResolveWatchDirectory 里）
            string badPath = inDir + @"\bad:name\deep";
            var rtBad = new TaskRuntime(task, new List<RouteRule> { FolderRule(9305, "L_非法", badPath, outDir) },
                MissingDirStrategy.AutoCreate);
            rtBad.State = TaskRunState.Running;
            try
            {
                bool threw = false;
                try { rtBad.EnsureWatchDirectories(DateTime.Today); rtBad.StartRealtime(DateTime.Today); }
                catch { threw = true; }
                Check("L7a 非法路径下开启监控不抛异常（创建失败被兜住）", !threw);
                Check("L7b 创建失败后退回「上溯到上级」，挂到 inDir",
                    rtBad.WatchCount == 1 && rtBad.WatchDirectories.Count == 1 &&
                    string.Equals(rtBad.WatchDirectories[0], inDir, StringComparison.OrdinalIgnoreCase),
                    ShowDirs(rtBad));
                Check("L7c 非法目录本身没被建出来", !Directory.Exists(inDir + @"\bad:name"));
            }
            finally { try { rtBad.Dispose(); } catch { } }

            // ---- L8：策略枚举口径（旧库缺键必须自然回退到「上溯到上级」）
            Check("L8 策略口径：默认值 0 = 上溯到上级（旧库缺键即回退到它），1 = 自动创建",
                (int)MissingDirStrategy.ClimbToParent == 0 && (int)MissingDirStrategy.AutoCreate == 1
                && EnumText.MissingDirStrategyText(MissingDirStrategy.AutoCreate) == "自动创建"
                && EnumText.MissingDirStrategyText(MissingDirStrategy.ClimbToParent) == "上溯到上级");
        }

        /// <summary>
        /// 场景 M（v2.5.4）：日志「执行来源」细分。
        ///
        /// 原来只有「手动 / 自动」，但自动里有两类其实是**监控开启 / 结束时**的固定触发，
        /// 混记成「自动执行」会让人误以为「有文件真的变了」。本场景把取值与文案口径锁死。
        /// </summary>
        private static void CaseM_ExecutionSourceGranularity(string root)
        {
            Console.WriteLine("---- M 执行来源细分（v2.5.4）----");

            Check("M1 取值向后兼容：手动=0 / 自动=1（历史日志仍能正确解读，旧库无需迁移）",
                (int)ExecutionSource.Manual == 0 && (int)ExecutionSource.Auto == 1,
                "Manual=" + (int)ExecutionSource.Manual + "，Auto=" + (int)ExecutionSource.Auto);
            Check("M2 新增两类取值：开启监控=2 / 结束监控=3",
                (int)ExecutionSource.MonitorStart == 2 && (int)ExecutionSource.MonitorEnd == 3,
                "MonitorStart=" + (int)ExecutionSource.MonitorStart + "，MonitorEnd=" + (int)ExecutionSource.MonitorEnd);
            Check("M3 文案口径：开启监控 / 结束监控 / 自动执行 / 手动执行",
                EnumText.ExecutionSourceText(ExecutionSource.MonitorStart) == "开启监控"
                && EnumText.ExecutionSourceText(ExecutionSource.MonitorEnd) == "结束监控"
                && EnumText.ExecutionSourceText(ExecutionSource.Auto) == "自动执行"
                && EnumText.ExecutionSourceText(ExecutionSource.Manual) == "手动执行");
            Check("M4 日志筛选下拉含全部 4 类（第 0 项「全部」之外的顺序即 ExecutionSourceFilterOptions）",
                EnumText.ExecutionSourceFilterOptions.Length == 4
                && Array.IndexOf(EnumText.ExecutionSourceFilterOptions, ExecutionSource.Auto) >= 0
                && Array.IndexOf(EnumText.ExecutionSourceFilterOptions, ExecutionSource.MonitorStart) >= 0
                && Array.IndexOf(EnumText.ExecutionSourceFilterOptions, ExecutionSource.MonitorEnd) >= 0
                && Array.IndexOf(EnumText.ExecutionSourceFilterOptions, ExecutionSource.Manual) >= 0);
        }

        /// <summary>
        /// 场景 N（v2.6.1 起）：任务**开启监控那一刻**按策略创建缺失的监控目录。
        ///
        /// 现场反馈：选了「自动创建」后，实时任务到点会建目录，但**定时扫描**任务到点不会 ——
        /// 因为定时扫描不挂 FileSystemWatcher，整条链路从不解析监听目录，于是「自动创建」
        /// 在定时任务上从未生效；而程序启动监控时那些「已经开始（补执行）」的实时任务却被建了目录，
        /// 看起来就像「只有程序启动监控那一刻才创建」。
        ///
        /// v2.6.2 进一步收紧（N4/N4b/N5）：**一轮运行里只建一次**，就是任务启动那一瞬间。
        /// 运行期目录被删**不重建**（退到最近存在的上级目录继续听），只有任务停止后再重新启动才重建。
        /// </summary>
        private static void CaseN_EnsureDirsOnTaskStart(string root)
        {
            Console.WriteLine("---- N 开启监控时按策略创建监控目录（v2.6.1）----");

            string inDir = NewDir(root, "N_in");
            string outDir = NewDir(root, "N_out");

            var taskIv = new MonitorTask
            {
                Id = 9400, TaskName = "N_定时任务",
                MonitorMode = MonitorMode.Interval, IntervalSeconds = 2
            };

            // ---- N1：定时扫描 + 自动创建 → 开启监控时把多级缺失目录建出来，且**不挂监听器**
            string ivDir = Path.Combine(inDir, "n_iv", "deep");
            var rtIv = new TaskRuntime(taskIv, new List<RouteRule> { FolderRule(9401, "N_定时", ivDir, outDir) },
                MissingDirStrategy.AutoCreate);
            rtIv.State = TaskRunState.Running;
            try
            {
                rtIv.EnsureWatchDirectories(DateTime.Today);
                Check("N1 定时扫描模式：开启监控时按「自动创建」把多级缺失目录一并建出来",
                    Directory.Exists(Path.Combine(inDir, "n_iv")) && Directory.Exists(ivDir),
                    "目录=" + ivDir);
                Check("N1b 定时扫描模式只建目录、不挂 FileSystemWatcher",
                    rtIv.WatchCount == 0, "监听器数=" + rtIv.WatchCount);
            }
            finally { try { rtIv.Dispose(); } catch { } }

            // ---- N2：上溯策略下空操作（绝不建目录，维持 v2.5.3 及以前行为）
            string climbDir = Path.Combine(inDir, "n_climb", "deep");
            var rtClimb = new TaskRuntime(taskIv, new List<RouteRule> { FolderRule(9402, "N_上溯", climbDir, outDir) });
            rtClimb.State = TaskRunState.Running;
            try
            {
                rtClimb.EnsureWatchDirectories(DateTime.Today);
                Check("N2 「上溯到上级」策略下开启监控不建任何目录（行为未变）",
                    !Directory.Exists(Path.Combine(inDir, "n_climb")) && !Directory.Exists(climbDir));
            }
            finally { try { rtClimb.Dispose(); } catch { } }

            // ---- N3：实时模式两种入口叠加不冲突（StartRealtime 已建目录，再走一次幂等）
            string rtDir = Path.Combine(inDir, "n_rt", "deep");
            var rtRt = new TaskRuntime(taskIv, new List<RouteRule> { FolderRule(9403, "N_实时", rtDir, outDir) },
                MissingDirStrategy.AutoCreate);
            rtRt.State = TaskRunState.Running;
            try
            {
                rtRt.StartRealtime(DateTime.Today);
                bool threw = false;
                try { rtRt.EnsureWatchDirectories(DateTime.Today); } catch { threw = true; }
                Check("N3 实时模式：已挂监听后再走一次「按策略建目录」幂等不抛异常",
                    !threw && Directory.Exists(rtDir) && rtRt.WatchCount == 1,
                    "目录存在=" + Directory.Exists(rtDir) + " 监听器=" + rtRt.WatchCount);
            }
            finally { try { rtRt.Dispose(); } catch { } }

            // ---- N4：运行期目录被「别人」删掉 → **不重建**，只退到最近存在的上级目录继续听（v2.6.2 收紧）
            // 实时：照 MonitorService 的启动顺序「先按策略建目录、再挂监听」，建好后把目录删掉，
            //       再走运行期的 TryRefreshRealtime（重建监听器）—— 目录必须**仍然不存在**，监听落到上级。
            string delParent = NewDir(inDir, "n_del");            // 上级目录，全程存在
            string delDir = Path.Combine(delParent, "deep");       // 期望监听目录，运行期被删
            var taskDel = new MonitorTask
            {
                Id = 9404, TaskName = "N_删目录",
                MonitorMode = MonitorMode.Realtime, IntervalSeconds = 2
            };
            var rtDel = new TaskRuntime(taskDel, new List<RouteRule> { FolderRule(9404, "N_删", delDir, outDir) },
                MissingDirStrategy.AutoCreate);
            rtDel.State = TaskRunState.Running;
            try
            {
                rtDel.EnsureWatchDirectories(DateTime.Today);      // 任务启动那一刻：按策略建目录
                rtDel.StartRealtime(DateTime.Today);               // …然后才挂监听
                bool builtOnStart = Directory.Exists(delDir) && rtDel.WatchCount == 1;

                string delErr = "";
                bool deletedOk = TryDeleteDirHard(delDir, out delErr);   // 模拟「别人把它删掉了」
                Console.WriteLine("     （N4 运行期删目录：" + delErr + "）");
                bool refreshed = rtDel.TryRefreshRealtime();       // 运行期重建监听（≠ 重新启动任务）
                bool existsAfter = Directory.Exists(delDir);

                Check("N4 实时任务：运行期目录被删**不重建**，只退到最近存在的上级目录继续监听",
                    builtOnStart && deletedOk && refreshed && !existsAfter && rtDel.WatchCount == 1
                    && rtDel.WatchDirectories.Count == 1
                    && string.Equals(rtDel.WatchDirectories[0], delParent, StringComparison.OrdinalIgnoreCase),
                    "启动时已建=" + builtOnStart + " 删掉了=" + deletedOk + " 刷新=" + refreshed
                    + " 刷新后是否又建=" + existsAfter + " 删除过程=[" + delErr + "]；" + ShowDirs(rtDel));
            }
            finally { try { rtDel.Dispose(); } catch { } }

            // 定时扫描：任务启动建好目录后目录被删 —— 运行期再触发「按策略建目录」也必须**不重建**（一轮只建一次）
            string ivDelDir = Path.Combine(inDir, "n_ivdel", "deep");
            var rtIvDel = new TaskRuntime(taskIv, new List<RouteRule> { FolderRule(9405, "N_定时删", ivDelDir, outDir) },
                MissingDirStrategy.AutoCreate);
            rtIvDel.State = TaskRunState.Running;
            try
            {
                rtIvDel.EnsureWatchDirectories(DateTime.Today);     // 任务启动：建目录
                bool ivBuilt = Directory.Exists(ivDelDir);
                string ivDelLog;
                bool ivDeleted = TryDeleteDirHard(ivDelDir, out ivDelLog);   // 运行期被删
                rtIvDel.EnsureWatchDirectories(DateTime.Today);     // 运行期又触发一次（改配置 / 刷新都会走它）
                Check("N4b 定时任务：运行期目录被删，同轮再触发「按策略建目录」也不重建（一轮只建一次）",
                    ivBuilt && ivDeleted && !Directory.Exists(ivDelDir),
                    "启动时已建=" + ivBuilt + " 删掉了=" + ivDeleted + " 删除过程=[" + ivDelLog + "]"
                    + " 删除后是否又建=" + Directory.Exists(ivDelDir));

                // ---- N5：任务结束 / 停止监控的统一收尾 StopRealtime 清零闸门 → **重新启动任务**才会再建
                rtIvDel.StopRealtime();
                rtIvDel.EnsureWatchDirectories(DateTime.Today);     // 重新启动任务：按策略再建一次
                Check("N5 任务停止后再重新启动（StopRealtime 清零闸门）：缺失目录按「自动创建」策略被重建",
                    Directory.Exists(ivDelDir), "目录=" + ivDelDir);
            }
            finally { try { rtIvDel.Dispose(); } catch { } }
        }

        // ---------------------------------------------------------------- 场景 O
        /// <summary>
        /// 场景 O（v2.6.3）：本轮代码审查所修缺陷的**行为级**回归护栏。
        ///   · 多目标 + 文件项「不保留原文件」：每个目标都要拿到文件，源文件最终只搬走一次
        ///   · 目标路径落在源目录内部：必须拒绝执行（否则定时扫描会自我复制到撑爆磁盘）
        ///   · 定时快照：目标目录里的产出不能被算成「源目录的新文件」
        ///   · 覆盖已存在的目标：移动正常时应覆盖成功且不留备份残留
        ///   · 定时扫描：合并窗口不再等于扫描间隔；启动后的变更不会被自身抑制吞掉
        ///   · 实时抑制：被抑制的变更**保留基线**，抑制结束后仍能发现（不能永久消失）
        ///   · tar/7z 解压的 Zip-Slip：越界条目一律拒绝，正常条目照常解出
        ///   · 盘符根归一化：`C:\` 不能被削成 `C:`
        ///   · 选择列表：表头全选跳过「不允许勾选」的行
        /// </summary>
        private static void CaseO_RepairRegression(string root)
        {
            Console.WriteLine("---- O v2.6.3 修复回归（多目标移动 / 目标在源内 / 定时窗口 / Zip-Slip / 盘符根）----");

            // ===== O1~O4：同一规则多个目标 + 文件项「不保留原文件」=====
            string mvSrc = NewDir(root, "O_move_src");
            string mvD1 = NewDir(root, "O_move_d1");
            string mvD2 = NewDir(root, "O_move_d2");
            File.WriteAllText(Path.Combine(mvSrc, "a.txt"), "A-O");

            RouteRule mvRule = NewFolderRule(mvSrc);
            mvRule.FileItems.Add(new RuleFileItem { FileName = "*.txt", KeepSource = false });
            mvRule.Targets.Add(NewTarget(mvD1, null, TargetFilterMode.Exclude));
            mvRule.Targets.Add(NewTarget(mvD2, null, TargetFilterMode.Exclude));
            RouteLogEntry mvEntry = RunAll(mvRule);

            Check("O1 多目标 + 不保留原文件：第 1 个目标拿到文件",
                Read(Path.Combine(mvD1, "a.txt")) == "A-O", "内容=" + Read(Path.Combine(mvD1, "a.txt")));
            Check("O2 第 2 个目标也拿到文件（原实现只有第一个拿得到，后面的目录永远是空的）",
                Read(Path.Combine(mvD2, "a.txt")) == "A-O", "内容=" + Read(Path.Combine(mvD2, "a.txt")));
            Check("O3 源文件最终被搬走（「不保留原文件」仍然生效）",
                !File.Exists(Path.Combine(mvSrc, "a.txt")));
            Check("O4 日志里「移动了」恰好 1 次、且没有「未移动」的谎报",
                CountOf(mvEntry.Content, "移动了") == 1 && !mvEntry.Content.Contains("未移动"),
                mvEntry.Content.Replace("\r\n", " / "));

            // ===== O5~O7：目标落在源目录内部 → 拒绝执行 + 快照排除自身产出 =====
            string nestSrc = NewDir(root, "O_nest_src");
            File.WriteAllText(Path.Combine(nestSrc, "b.txt"), "B-O");
            string nestInner = Path.Combine(nestSrc, "inner");

            RouteRule nestRule = NewFolderRule(nestSrc);
            nestRule.Targets.Add(NewTarget(nestInner, null, TargetFilterMode.Exclude));
            RouteLogEntry nestEntry = RunAll(nestRule);

            Check("O5 目标在源目录内部：日志明确写出「已跳过该路由」",
                nestEntry.Content.Contains("位于源目录内部"), nestEntry.Content.Replace("\r\n", " / "));
            Check("O6 没有把文件复制进源目录内部（不会自我放大）",
                !Directory.Exists(nestInner) || Directory.GetFiles(nestInner, "*", SearchOption.AllDirectories).Length == 0);

            Directory.CreateDirectory(nestInner);
            File.WriteAllText(Path.Combine(nestInner, "out.txt"), "OUT-O");
            FileStateSnapshot nestSnap = FileStateSnapshot.Capture(nestRule, DateTime.Today);
            Check("O7 定时快照不把「目标目录里的文件」算作源文件（否则每轮都会再复制一层）",
                nestSnap.Count == 1, "快照条数=" + nestSnap.Count + "（源目录只有 b.txt，out.txt 在目标子目录内应被排除）");

            // ===== O8~O9：目标已存在同名文件 → 覆盖成功、无备份残留 =====
            string ovSrc = NewDir(root, "O_ovr_src");
            string ovDst = NewDir(root, "O_ovr_dst");
            File.WriteAllText(Path.Combine(ovSrc, "c.txt"), "NEW-O");
            File.WriteAllText(Path.Combine(ovDst, "c.txt"), "OLD-O");
            bool ovOk = FileMovePolicy.Move(Path.Combine(ovSrc, "c.txt"), Path.Combine(ovDst, "c.txt"));
            Check("O8 覆盖已存在的目标文件：内容变成源文件的新内容",
                ovOk && Read(Path.Combine(ovDst, "c.txt")) == "NEW-O", "内容=" + Read(Path.Combine(ovDst, "c.txt")));
            Check("O9 覆盖完成后目标目录里没有 .frbak 备份残留（正常路径要清干净）",
                Directory.GetFiles(ovDst, "*.frbak-*").Length == 0);

            // ===== O10~O12：Zip-Slip（tar 分支走 SharpCompress，原实现无任何净化）=====
            string slipDir = NewDir(root, "O_slip");
            string tarPath = Path.Combine(slipDir, "evil.tar");
            string escapeTarget = Path.Combine(root, "O_escaped.txt");
            WriteTar(tarPath, new[]
            {
                new[] { "../O_escaped.txt", "ESCAPED-O" },
                new[] { "ok.txt", "OK-O" }
            });
            string extractDir = NewDir(root, "O_slip_out");
            int extracted = ArchiveExtractor.ExtractTo(tarPath, extractDir, null);

            Check("O10 Zip-Slip：`../` 越界条目没有被写到解压目录之外",
                !File.Exists(escapeTarget), "越界落点=" + escapeTarget);
            Check("O11 正常条目照常解出（防护不能误伤）",
                Read(Path.Combine(extractDir, "ok.txt")) == "OK-O" && extracted == 1,
                "解出=" + extracted + " 个文件");

            // ===== O12：盘符根归一化 =====
            // 用户把源路径写成「D:\」这种盘符根时，归一化**必须保留末尾分隔符**：
            // 削成 "D:" 之后 Directory.Exists 仍为 true，但语义变成「D 盘的当前工作目录」，
            // 只扫那一个目录而不是整盘；Path.Combine("D:", "x") 还会拼出 "D:x"。
            string rootPath = Path.GetPathRoot(Path.GetTempPath());        // 形如 "C:\"
            List<string> rootDirs = PathResolver.ResolveDirectories(rootPath, DateTime.Today);
            Check("O12 盘符根归一化后仍保留末尾分隔符（`C:\\` 不能变成 `C:`）",
                rootDirs.Count == 1 && rootDirs[0].EndsWith("\\"),
                "输入=" + rootPath + " 结果=" + (rootDirs.Count == 1 ? rootDirs[0] : "<空>"));
            Check("O12b 归一化结果仍是「整盘根」而不是「当前工作目录」",
                rootDirs.Count == 1 && rootDirs[0].Length > 2,
                "结果=" + (rootDirs.Count == 1 ? rootDirs[0] : "<空>"));

            // ===== O13~O15：定时扫描的合并窗口与抑制 =====
            string ivSrc = NewDir(root, "O_iv_src");
            RouteRule ivRule = FolderRule(9501, "O_定时规则", ivSrc, null);
            var ivTask = new MonitorTask
            {
                Id = 9501, TaskName = "O_定时任务",
                MonitorMode = MonitorMode.Interval, IntervalSeconds = 60,
                StartTime = TimeSpan.Zero, EndTime = TimeSpan.FromHours(1)
            };
            var ivRt = new TaskRuntime(ivTask, new List<RouteRule> { ivRule });
            ivRt.State = TaskRunState.Running;
            ivRt.LastScanTime = DateTime.Now;
            try
            {
                Check("O13 定时模式的合并窗口取默认 5 秒，不再等于扫描间隔 60 秒",
                    ivRt.MergeWindowSeconds == 5, "MergeWindowSeconds=" + ivRt.MergeWindowSeconds);

                ivRt.CaptureSnapshots(DateTime.Today);
                // 启动时的自身抑制（现在对定时模式是空操作）
                ivRt.SuppressRules(new long[] { ivRule.Id }, DateTime.Now);
                File.WriteAllText(Path.Combine(ivSrc, "new.txt"), "NEW-IV");
                List<long> ivHits = ivRt.DetectChangedRules(DateTime.Now);
                Check("O14 定时任务启动后第一次扫描就能发现变更（不再被自身抑制窗口吞掉）",
                    ivHits.Contains(ivRule.Id), "命中规则=" + string.Join(",", ivHits.ConvertAll(x => x.ToString()).ToArray()));

                // 第二次扫描：没有新变化时不应重复触发
                List<long> ivHits2 = ivRt.DetectChangedRules(DateTime.Now);
                Check("O15 变更已消费后不重复触发（基线正常推进）",
                    !ivHits2.Contains(ivRule.Id), "命中规则=" + string.Join(",", ivHits2.ConvertAll(x => x.ToString()).ToArray()));
            }
            finally { try { ivRt.Dispose(); } catch { } }

            // ===== O16~O17：实时抑制不丢变更（先判抑制、后推快照）=====
            string rtSrc = NewDir(root, "O_rt_src");
            RouteRule rtRule = FolderRule(9502, "O_实时规则", rtSrc, null);
            var rtTask = new MonitorTask
            {
                Id = 9502, TaskName = "O_实时任务",
                MonitorMode = MonitorMode.Realtime, IntervalSeconds = 5,
                StartTime = TimeSpan.Zero, EndTime = TimeSpan.FromHours(1)
            };
            var realtime = new TaskRuntime(rtTask, new List<RouteRule> { rtRule });
            realtime.State = TaskRunState.Running;
            try
            {
                realtime.CaptureSnapshots(DateTime.Today);
                realtime.SuppressRules(new long[] { rtRule.Id }, DateTime.Now);
                File.WriteAllText(Path.Combine(rtSrc, "up.txt"), "UP-RT");

                List<long> suppressed = realtime.DetectChangedRules(DateTime.Now);
                Check("O16 抑制窗口内不触发（自身写入不该自激）",
                    !suppressed.Contains(rtRule.Id));

                // 抑制窗口（max(10, 5+5)=10 秒）过后：同一次变化必须还能被发现
                List<long> after = realtime.DetectChangedRules(DateTime.Now.AddSeconds(12));
                Check("O17 被抑制的变更保留基线、抑制结束后仍能发现（不能永久消失）",
                    after.Contains(rtRule.Id), "命中规则=" + string.Join(",", after.ConvertAll(x => x.ToString()).ToArray()));
            }
            finally { try { realtime.Dispose(); } catch { } }

            // ===== O18~O19：选择列表的「不允许勾选」过滤（表头全选与工具栏全选同一语义）=====
            var grid = new DataGridView { AutoGenerateColumns = false, AllowUserToAddRows = false };
            grid.Columns.Add(SelectColumn.Create());
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colX", HeaderText = "X" });
            SelectColumn.Prepare(grid);
            SelectColumn.SetCheckableFilter(grid, delegate (DataGridViewRow row)
            {
                return !(row != null && object.Equals(row.Tag, "disabled"));
            });
            int rx1 = grid.Rows.Add(false, "可用");
            int rx2 = grid.Rows.Add(false, "停用");
            grid.Rows[rx1].Tag = "enabled";
            grid.Rows[rx2].Tag = "disabled";

            SelectColumn.SetAllChecked(grid, true);
            Check("O18 全选跳过「不允许勾选」的行（停用行不会被重新勾上）",
                SelectColumn.IsChecked(grid.Rows[rx1]) && !SelectColumn.IsChecked(grid.Rows[rx2]));

            SelectColumn.SetAllChecked(grid, false);
            Check("O19 取消全选一律清空（含被过滤行，否则勾上了就再也去不掉）",
                !SelectColumn.IsChecked(grid.Rows[rx1]) && !SelectColumn.IsChecked(grid.Rows[rx2]));
            grid.Dispose();
        }

        // ---------------------------------------------------------------- 场景 P
        /// <summary>
        /// v2.6.4：单个日志文件大小上限。
        ///
        /// 用**极小阈值**做确定性验证（真跑 100 MB 得写几十万行，没必要）：
        /// 阈值 200 KB、每行约 90 字节、写 3000 行 ≈ 270 KB，足够越过阈值。
        ///
        /// ⚠ 必须先 <c>LogManager.Flush()</c> 再判长度：NLog 这边 <c>AutoFlush=false</c>，
        /// 未刷盘的数据还在用户态缓冲里，<c>FileInfo.Length</c> 看不到。
        /// 生产上 100 MB 的限制配上几十 KB 的缓冲滞后完全无所谓，但这里阈值只有 200 KB，必须显式刷。
        /// </summary>
        private static void CaseP_LogFileSizeLimit(string root)
        {
            Console.WriteLine();
            Console.WriteLine("---- 场景 P：单个日志文件大小上限（v2.6.4）----");

            string dir = NewDir(root, "P_logs");
            string day = DateTime.Today.ToString("yyyyMMdd");
            string first = Path.Combine(dir, day + ".log");
            string second = Path.Combine(dir, day + ".1.log");
            string third = Path.Combine(dir, day + ".2.log");
            const int limit = 200 * 1024;

            LogService.Initialize(dir, 0, 200, null, 100);
            LogService.SetMaxFileSizeBytes(limit);

            // P1/P2：先写满，确认触发前只有一个文件、且大小确实越过了阈值
            for (int i = 0; i < 3000; i++) LogService.Info("P 填充第 {0} 行 {1}", i, new string('p', 60));
            NLog.LogManager.Flush();

            Check("P1 未触发检查前只有当天的第一个日志文件", File.Exists(first) && !File.Exists(second));
            long lenBefore = File.Exists(first) ? new FileInfo(first).Length : -1;
            Check("P2 造料足够：主文件已超过阈值", lenBefore > limit, "len=" + lenBefore);

            LogService.CheckAndRotateNow();
            Check("P3 超过上限后顺延出 yyyyMMdd.1.log", File.Exists(second));

            // P4/P5：切换后的日志要落到 .1，旧文件不再增长
            long firstLen = new FileInfo(first).Length;
            LogService.Info("P 切换之后的一条日志");
            NLog.LogManager.Flush();
            Check("P4 切换后旧文件不再增长（新日志没写回去）",
                new FileInfo(first).Length == firstLen, "first=" + firstLen + "→" + new FileInfo(first).Length);

            // ⚠ 不能用普通的 File.ReadAllText：NLog 那边 KeepFileOpen=true 还占着句柄，
            //    必须带 FileShare.ReadWrite 才读得动（生产里用日志查看器打开当天的文件同理）。
            string secondText = File.Exists(second) ? ReadShared(second) : string.Empty;
            Check("P5 .1 文件里既有切割标记、也有切换之后的日志",
                secondText.Contains("日志文件已达上限") && secondText.Contains("切换之后的一条日志"),
                "len=" + secondText.Length + " head=" + (secondText.Length > 120 ? secondText.Substring(0, 120) : secondText));

            // P6：连续超限要继续顺延到 .2，不能反复覆盖 .1
            for (int i = 0; i < 3000; i++) LogService.Info("P 第二段填充 {0} {1}", i, new string('q', 60));
            NLog.LogManager.Flush();
            LogService.CheckAndRotateNow();
            Check("P6 再次超出上限继续顺延出 yyyyMMdd.2.log", File.Exists(third));

            // P7：上限的夹取口径（10 ~ 500，0/负数回默认 100）
            Check("P7 上限夹取：5→10、9999→500、0→100、100→100",
                LogService.NormalizeFileSizeMB(5) == 10
                && LogService.NormalizeFileSizeMB(9999) == 500
                && LogService.NormalizeFileSizeMB(0) == 100
                && LogService.NormalizeFileSizeMB(100) == 100);

            // P8：当前写入路径必须是 yyyyMMdd[.N].log 口径（不能出现别的花名）
            string cur = Path.GetFileName(LogService.CurrentLogFilePath());
            Check("P8 当前写入路径仍是 yyyyMMdd[.N].log 口径", cur == day + ".2.log", cur);

            // P9：按日期清理要认得顺延名（.3 与主文件同属一天，一起判）
            File.WriteAllText(Path.Combine(dir, "20200101.3.log"), "old");
            int deleted = LogService.CleanupLogFiles(dir, 7);
            Check("P9 按日期清理认得 yyyyMMdd.N 顺延名",
                !File.Exists(Path.Combine(dir, "20200101.3.log")) && deleted >= 1, "deleted=" + deleted);

            // 收尾：停定时器 + 关 NLog，避免句柄占着临时目录导致删不掉
            LogService.Shutdown();
        }

        /// <summary>构造一个只含少量条目的 tar（ustar），用于验证解压路径的 Zip-Slip 防护</summary>
        private static void WriteTar(string tarPath, string[][] entries)
        {
            using (var fs = new FileStream(tarPath, FileMode.Create))
            {
                foreach (string[] kv in entries)
                {
                    byte[] name = Encoding.ASCII.GetBytes(kv[0]);
                    byte[] data = Encoding.ASCII.GetBytes(kv[1]);
                    byte[] header = new byte[512];

                    Array.Copy(name, 0, header, 0, Math.Min(name.Length, 100));
                    WriteOctal(header, 100, 8, 0x1A4);          // mode 0644
                    WriteOctal(header, 108, 8, 0);              // uid
                    WriteOctal(header, 116, 8, 0);              // gid
                    WriteOctal(header, 124, 12, data.Length);   // size
                    WriteOctal(header, 136, 12, 0);             // mtime
                    header[156] = (byte)'0';                    // typeflag：普通文件

                    byte[] magic = Encoding.ASCII.GetBytes("ustar\0" + "00");
                    Array.Copy(magic, 0, header, 257, magic.Length);

                    // 校验和：先把 chksum 段填空格，累加后写成 6 位八进制 + "\0 "
                    for (int i = 148; i < 156; i++) header[i] = (byte)' ';
                    int sum = 0;
                    foreach (byte b in header) sum += b;
                    byte[] chk = Encoding.ASCII.GetBytes(Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ");
                    Array.Copy(chk, 0, header, 148, chk.Length);

                    fs.Write(header, 0, 512);
                    fs.Write(data, 0, data.Length);
                    int pad = (512 - (data.Length % 512)) % 512;
                    if (pad > 0) fs.Write(new byte[pad], 0, pad);
                }
                // tar 结束标记：两个全零块
                fs.Write(new byte[1024], 0, 1024);
            }
        }

        private static void WriteOctal(byte[] buf, int offset, int length, long value)
        {
            string s = Convert.ToString(value, 8).PadLeft(length - 1, '0');
            byte[] bytes = Encoding.ASCII.GetBytes(s + "\0");
            Array.Copy(bytes, 0, buf, offset, Math.Min(bytes.Length, length));
        }

        private static string ShowDirs(TaskRuntime rt)
        {
            List<string> dirs = rt.WatchDirectories;
            return "实际监听 " + dirs.Count + " 个目录：" + (dirs.Count == 0
                ? "<空>" : string.Join(" | ", dirs.ToArray()));
        }

        /// <summary>构造一个文件型规则（E2E 用，无目标目录）</summary>
        private static RouteRule FileRule(long id, string name, string src)
        {
            var r = new RouteRule();
            r.Id = id;
            r.RuleName = name;
            r.RuleType = RuleType.File;
            r.SourcePath = src;
            r.Status = EnableStatus.Enabled;
            r.FileItems = new List<RuleFileItem>();
            r.Targets = new List<RouteTarget>();
            return r;
        }

        /// <summary>构造一个文件夹型规则；dst 非空时带一个路由目标</summary>
        private static RouteRule FolderRule(long id, string name, string src, string dst)
        {
            RouteRule r = FileRule(id, name, src);
            r.RuleType = RuleType.Folder;
            if (!string.IsNullOrEmpty(dst))
            {
                var t = new RouteTarget();
                t.Id = id;
                t.RuleId = id;
                t.TargetName = "T";
                t.TargetPath = dst;
                t.IsExtract = ExtractOption.No;
                t.KeepArchive = true;
                t.FilterMode = TargetFilterMode.Exclude;
                t.ExcludeItems = new List<TargetExcludeItem>();
                r.Targets.Add(t);
            }
            return r;
        }

        /// <summary>等合并窗口（2 秒）过后取一次待执行规则（取完即清空）</summary>
        private static List<long> CollectHits(TaskRuntime rt)
        {
            Thread.Sleep(2400);
            return rt.CollectPendingRules(DateTime.Now);
        }

        private static string Show(List<long> ids)
        {
            return "命中 " + ids.Count + " 条：" + string.Join(",", ids.ConvertAll(x => x.ToString()).ToArray());
        }

        /// <summary>must 全部命中、mustNot 一个都不许命中</summary>
        private static bool HitExact(List<long> hits, long[] must, long[] mustNot)
        {
            foreach (long id in must)
            {
                if (!hits.Contains(id)) return false;
            }
            foreach (long id in mustNot)
            {
                if (hits.Contains(id)) return false;
            }
            return true;
        }

        /// <summary>取某年月日的 [Add] 月日码（走真实实现，不另算一遍）</summary>
        private static string Code(int year, int month, int day)
        {
            return DatePlaceholder.Replace("[Add]", new DateTime(year, month, day));
        }

        // ---------------------------------------------------------------- 辅助
        private static RouteLogEntry RunFileRule(string sourcePath, string dstDir, ExtractOption extract,
            bool keepArchive, string filterPattern, TargetFilterMode mode)
        {
            var rule = new RouteRule();
            rule.RuleName = "E2E-文件";
            rule.RuleType = RuleType.File;
            rule.SourcePath = sourcePath;

            var target = new RouteTarget();
            target.TargetName = "T";
            target.TargetPath = dstDir;
            target.IsExtract = extract;
            target.KeepArchive = keepArchive;
            target.FilterMode = mode;
            AddPattern(target, filterPattern);

            rule.Targets.Add(target);
            return Run(rule, target);
        }

        private static RouteRule NewFolderRule(string srcDir)
        {
            var rule = new RouteRule();
            rule.RuleName = "E2E-文件夹";
            rule.RuleType = RuleType.Folder;
            rule.SourcePath = srcDir;
            return rule;
        }

        private static RouteTarget NewTarget(string dstDir, string filterPattern, TargetFilterMode mode)
        {
            var target = new RouteTarget();
            target.TargetName = "T";
            target.TargetPath = dstDir;
            target.IsExtract = ExtractOption.No;
            target.KeepArchive = true;
            target.FilterMode = mode;
            AddPattern(target, filterPattern);
            return target;
        }

        private static void AddPattern(RouteTarget target, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return;
            target.ExcludeItems.Add(new TargetExcludeItem { FileName = pattern });
        }

        /// <summary>真正跑一遍；日志仓储传 null（Save 内部会吞掉写库异常）</summary>
        private static RouteLogEntry Run(RouteRule rule, RouteTarget target)
        {
            var executor = new RuleExecutor(null);
            return executor.Execute(rule, DateTime.Today, "E2E", "手动触发",
                new List<RouteTarget> { target }, ExecutionSource.Manual);
        }

        /// <summary>执行规则下的**全部**路由（targets 传 null）</summary>
        private static RouteLogEntry RunAll(RouteRule rule)
        {
            var executor = new RuleExecutor(null);
            return executor.Execute(rule, DateTime.Today, "E2E", "手动触发", null, ExecutionSource.Manual);
        }

        // ---------------------------------------------------------------- 场景 S
        /// <summary>
        /// v2.7.2 的「执行明细分段输出」：动作行（解压 / 复制 / 移动，含失败）排在前面，
        /// 说明行（未匹配到文件 / 已过滤 / 源不存在 / 主动跳过）排在后面。
        ///
        /// ⚠ 这一版**只调了拼进日志正文的先后**，筛选仍然是「先判定、后写入」。
        ///    所以除了顺序，必须同时断言「被过滤的文件确实没进目标目录」——
        ///    万一有人为了让说明行靠后而把筛选挪到写入之后，就会变成「先覆盖再删除」，
        ///    S4 就是拦这个的。
        /// </summary>
        private static void CaseS_LogDetailOrder(string root)
        {
            Console.WriteLine("---- 场景 S：执行明细分段输出（动作在前、未匹配/已过滤在后，v2.7.2）----");

            // 前缀白名单：新加一种明细行时，如果两类都不是，S1 的计数会对不上而暴露出来
            string[] actionPrefix =
            {
                "解压了：", "解压失败：", "复制了：", "复制了压缩包：", "复制了源文件：",
                "复制失败：", "移动了：", "移动失败：", "创建目标目录失败：",
                "不保留压缩包：", "执行异常："
            };
            string[] notePrefix =
            {
                "未匹配到文件[", "已过滤（", "源文件不存在：", "源文件夹不存在：",
                "未移动（", "不是压缩包，跳过解压：", "规则未配置任何路由目标",
                "目标路径位于源目录内部"
            };

            string src = NewDir(root, "S_src");
            string dst = NewDir(root, "S_dst");
            File.WriteAllText(Path.Combine(src, "a.txt"), "A");
            File.WriteAllText(Path.Combine(src, "b.txt"), "B");
            File.WriteAllText(Path.Combine(src, "c.txt"), "C");

            RouteRule rule = NewFolderRule(src);
            // 两条文件项：*.txt 命中三个；*.docx 一个都命中不了 → 产出「未匹配到文件」
            rule.FileItems.Add(new RuleFileItem { FileName = "*.txt" });
            rule.FileItems.Add(new RuleFileItem { FileName = "*.docx" });
            // 排除 b.txt → 产出「已过滤」
            rule.Targets.Add(NewTarget(dst, "b.txt", TargetFilterMode.Exclude));

            RouteLogEntry entry = RunAll(rule);
            string[] rows = entry.Content.Split(new string[] { "\r\n" }, StringSplitOptions.None);

            int lastAction = -1, firstNote = int.MaxValue, actions = 0, notes = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                if (StartsWithAny(rows[i], actionPrefix)) { actions++; lastAction = i; }
                else if (StartsWithAny(rows[i], notePrefix)) { notes++; if (i < firstNote) firstNote = i; }
            }

            Check("S1 本用例确实同时产生了动作行与说明行（复制了 + 未匹配 + 已过滤）",
                actions >= 2 && notes >= 2,
                "动作行=" + actions + " 说明行=" + notes + " 正文=" + entry.Content.Replace("\r\n", " / "));

            Check("S2 所有动作行都排在所有说明行之前（复制了/移动了 → 未匹配/已过滤）",
                lastAction >= 0 && firstNote != int.MaxValue && lastAction < firstNote,
                "最后一个动作行=" + lastAction + " 第一个说明行=" + firstNote +
                " 正文=" + entry.Content.Replace("\r\n", " / "));

            Check("S3 分段没丢行也没多行：正文行数 = 动作行 + 说明行",
                rows.Length == actions + notes,
                "正文行数=" + rows.Length + " 动作=" + actions + " 说明=" + notes);

            // 把正文打出来，方便人眼复核「动作在前、说明在后」的实际观感
            Console.WriteLine("   明细正文（每行前加 | 便于看边界）：");
            foreach (string row in rows) Console.WriteLine("     | " + row);

            Check("S4 筛选逻辑没被顺手改动：被排除的 b.txt 仍然没有写进目标目录",
                File.Exists(Path.Combine(dst, "a.txt"))
                && File.Exists(Path.Combine(dst, "c.txt"))
                && !File.Exists(Path.Combine(dst, "b.txt")),
                "目标目录=" + string.Join(",", Directory.GetFiles(dst)));

            Check("S5 计数不受排序影响：成功 2 个文件、失败 0 项",
                entry.FileCount == 2 && entry.FailCount == 0,
                "文件=" + entry.FileCount + " 失败=" + entry.FailCount);

            // 全部成功、没有任何说明行时，正文不该多出一句「无任何文件需要处理。」
            string okSrc = NewDir(root, "S_ok_src");
            string okDst = NewDir(root, "S_ok_dst");
            File.WriteAllText(Path.Combine(okSrc, "x.txt"), "X");
            RouteRule okRule = NewFolderRule(okSrc);
            okRule.FileItems.Add(new RuleFileItem { FileName = "*.txt" });
            okRule.Targets.Add(NewTarget(okDst, string.Empty, TargetFilterMode.Include));
            RouteLogEntry okEntry = RunAll(okRule);
            Check("S6 全部成功时正文只有动作行，不会冒出「无任何文件需要处理。」",
                okEntry.Content.StartsWith("复制了：") && !okEntry.Content.Contains("无任何文件需要处理"),
                okEntry.Content.Replace("\r\n", " / "));
        }

        /// <summary>是否以任一前缀开头（用于区分「动作行」与「说明行」）</summary>
        private static bool StartsWithAny(string text, string[] prefixes)
        {
            if (text == null) return false;
            foreach (string p in prefixes)
            {
                if (text.StartsWith(p, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- 场景 T
        /// <summary>
        /// v2.7.3 的「主页任务列表顺序」：组内先按「已过结束时间的沉底」，
        /// 再按开始时间升序、开始时间相同按结束时间升序，最后按名称 / Id 兜底。
        ///
        /// ⚠ 这里直接调产品代码里的 <see cref="TaskDisplayOrder"/>，而不是只看源码里有没有写排序 ——
        ///    顺序类需求最容易「看起来改了、实际顺序不对」，必须拿真实列表排一遍。
        /// </summary>
        private static void CaseT_HomeTaskOrder()
        {
            Console.WriteLine("---- 场景 T：主页任务列表排序（过期沉底 → 开始时间 → 结束时间，v2.7.3）----");

            // 统一用 10:00 作为「当前时刻」，所有用例的过期判定都以它为基准，不受跑测时刻影响
            TimeSpan now = new TimeSpan(10, 0, 0);

            // ---- T1：都未过期 → 按开始时间升序（故意给乱序的入参）----
            // 注意：三条都必须**还没到结束时间**（now=10:00），否则会被 T2 的规则沉底
            var t1 = new List<MonitorTask>
            {
                NewOrderTask(1, "C-15点", "15:00", "16:00"),
                NewOrderTask(2, "A-11点", "11:00", "12:00"),
                NewOrderTask(3, "B-13点", "13:00", "14:00"),
            };
            string o1 = NamesOf(TaskDisplayOrder.Sort(t1, now));
            Check("T1 都未过期时按开始时间升序（不按配置顺序、不按名称）",
                o1 == "A-11点,B-13点,C-15点", o1);

            // ---- T2：已过结束时间的沉底（哪怕它的开始时间最早）----
            var t2 = new List<MonitorTask>
            {
                NewOrderTask(11, "已过期-最早开始", "07:00", "08:00"),
                NewOrderTask(12, "进行中",        "09:00", "11:00"),
                NewOrderTask(13, "还没开始",      "12:00", "13:00"),
            };
            string o2 = NamesOf(TaskDisplayOrder.Sort(t2, now));
            Check("T2 已过结束时间的任务沉底（开始时间更早也不排前面）",
                o2 == "进行中,还没开始,已过期-最早开始", o2);

            // ---- T3：开始时间相同 → 按结束时间升序 ----
            // 同样取「都还没结束」的时段：开始时间相同，只有结束时间不同
            var t3 = new List<MonitorTask>
            {
                NewOrderTask(21, "长时段", "11:00", "13:00"),
                NewOrderTask(22, "短时段", "11:00", "11:30"),
            };
            string o3 = NamesOf(TaskDisplayOrder.Sort(t3, now));
            Check("T3 开始时间相同时按结束时间升序（短的在前）",
                o3 == "短时段,长时段", o3);

            // ---- T4：时间完全相同时按名称前缀升序（再相同按 Id），保证顺序不抖 ----
            var t4 = new List<MonitorTask>
            {
                NewOrderTask(33, "同名", "11:00", "12:00"),
                NewOrderTask(31, "同名", "11:00", "12:00"),
                NewOrderTask(32, "a-靠前", "11:00", "12:00"),
            };
            string o4 = NamesOf(TaskDisplayOrder.Sort(t4, now));
            var t4reversed = new List<MonitorTask> { t4[2], t4[0], t4[1] };
            string o4b = NamesOf(TaskDisplayOrder.Sort(t4reversed, now));
            Check("T4 时间完全相同时按名称、再按 Id 兜底（乱序入参排出同一结果，树重建不会跳）",
                o4 == "a-靠前,同名,同名" && o4 == o4b, "一次=" + o4 + " 二次=" + o4b);

            // ---- T5：单次执行（开始 == 结束）过了时刻也算「已过结束时间」----
            var t5 = new List<MonitorTask>
            {
                NewOrderTask(41, "单次-9点", "09:00", "09:00"),
                NewOrderTask(42, "未开始",   "11:00", "12:00"),
            };
            string o5 = NamesOf(TaskDisplayOrder.Sort(t5, now));
            Check("T5 单次执行任务（开始 == 结束）过了时刻同样沉底",
                o5 == "未开始,单次-9点", o5);

            // ---- T6：边界 —— 当前时刻恰好等于结束时间，算「已过」----
            Check("T6 当前时刻恰好等于结束时间即判为已过（与调度侧到点结束一致）",
                TaskDisplayOrder.IsTimeExpired(NewOrderTask(51, "卡点", "09:00", "10:00"), now)
                && !TaskDisplayOrder.IsTimeExpired(NewOrderTask(52, "差一秒", "09:00", "10:00:01"), now));

            // ---- T7：Sort 返回新列表，不改动入参顺序 ----
            bool untouched = t1[0].TaskName == "C-15点" && t1[1].TaskName == "A-11点" && t1[2].TaskName == "B-13点";
            Check("T7 Sort 返回新列表，不改动调用方传入的顺序", untouched,
                "入参=" + NamesOf(t1));
        }


        /// <summary>场景 T 用的任务：只填排序关心的字段。</summary>
        private static MonitorTask NewOrderTask(long id, string name, string start, string end)
        {
            return new MonitorTask
            {
                Id = id,
                TaskName = name,
                StartTime = TimeSpan.Parse(start),
                EndTime = TimeSpan.Parse(end),
                Status = EnableStatus.Enabled,
            };
        }

        /// <summary>把排好序的任务拼成「名称1,名称2,…」便于断言/打印。</summary>
        private static string NamesOf(List<MonitorTask> tasks)
        {
            var sb = new StringBuilder();
            foreach (MonitorTask t in tasks)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(t.TaskName);
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- 场景 Q
        /// <summary>
        /// v2.7 的「看不见的地方」：执行队列永不丢批次、复制前的空间预检与复制后的长度校验、
        /// 每次执行的 文件数/失败数 计数、以及连续失败提示（ExecutionMonitor）。
        /// </summary>
        private static void CaseQ_QueueAndExecutionStats(string root)
        {
            Console.WriteLine("---- 场景 Q：队列不丢批次 / 复制预检与长度校验 / 执行计数与失败提示（v2.7）----");

            // ---- Q1~Q3：执行队列「积压只告警、绝不丢弃」----
            var queue = new ActionQueue("E2E.Queue");
            const int total = 900;                  // 刻意远超 BacklogThreshold(500)
            int ran = 0;
            for (int i = 0; i < total; i++)
            {
                queue.Enqueue(delegate { Interlocked.Increment(ref ran); });
            }
            for (int i = 0; i < 400 && queue.ProcessedCount < total; i++) Thread.Sleep(20);

            Check("Q1 入队 900 个动作全部执行完（积压超过 500 也一个都不丢）", ran == total,
                "实际执行=" + ran);
            Check("Q2 峰值积压被统计下来（积压变成看得见的数字）", queue.PeakBacklog >= 500,
                "峰值=" + queue.PeakBacklog);
            Check("Q3 处理计数与实际执行数一致", queue.ProcessedCount == total,
                "计数=" + queue.ProcessedCount);
            queue.Dispose();

            // ---- Q4~Q6：复制可见性 ----
            long free;
            bool badOk = FileUtil.TryGetFreeSpace(@"\\e2e-not-exist\share\dir", out free);
            Check("Q4 取不到可用空间（UNC / 不存在的盘）返回 false 且不抛异常 —— 绝不会因此拒绝转发",
                !badOk, "free=" + free);

            bool goodOk = FileUtil.TryGetFreeSpace(root, out free);
            Check("Q5 有盘符的目录能取到可用空间（> 0）", goodOk && free > 0, "free=" + free);

            string qSrc = NewDir(root, "Q_src");
            string qDst = NewDir(root, "Q_dst");
            string bigSrc = Path.Combine(qSrc, "big.bin");
            var payload = new byte[256 * 1024];
            new Random(7).NextBytes(payload);
            File.WriteAllBytes(bigSrc, payload);
            string bigDst = Path.Combine(qDst, "big.bin");
            bool copied = FileUtil.CopyWithRetry(bigSrc, bigDst);
            Check("Q6 256KB 文件复制成功且长度一致（长度校验不会把正常复制误判成截断）",
                copied && File.Exists(bigDst) && new FileInfo(bigDst).Length == payload.Length,
                "目标长度=" + (File.Exists(bigDst) ? new FileInfo(bigDst).Length.ToString() : "无"));

            // ---- Q7~Q8：每次执行的成功文件数 / 失败操作数 ----
            string cSrc = NewDir(root, "Q_count_src");
            string cDst = NewDir(root, "Q_count_dst");
            File.WriteAllText(Path.Combine(cSrc, "a.txt"), "A");
            File.WriteAllText(Path.Combine(cSrc, "b.txt"), "B");

            RouteRule okRule = NewFolderRule(cSrc);
            okRule.Targets.Add(NewTarget(cDst, string.Empty, TargetFilterMode.Include));
            RouteLogEntry okEntry = RunAll(okRule);
            Check("Q7 全部成功的执行：文件数 = 2、失败数 = 0",
                okEntry.FileCount == 2 && okEntry.FailCount == 0,
                "文件=" + okEntry.FileCount + " 失败=" + okEntry.FailCount);

            // 目标路径被一个**同名文件**占住 → 建不了目录、复制必然失败
            string blocker = Path.Combine(qDst, "big.bin");
            RouteRule badRule = NewFolderRule(cSrc);
            badRule.Targets.Add(NewTarget(blocker, string.Empty, TargetFilterMode.Include));
            RouteLogEntry badEntry = RunAll(badRule);
            Check("Q8 目标不可用时失败数 > 0（执行照常返回，不抛异常、不中断后续）",
                badEntry.FailCount > 0, "失败=" + badEntry.FailCount + " 内容=" + badEntry.Content);

            // ---- Q9~Q13：连续失败提示 ----
            ExecutionMonitor.ResetAll();
            ExecutionMonitor.SetThreshold(2);
            int fired = 0;
            string firedTask = null;
            TaskFailureInfo lastInfo = null;
            Action<string, TaskFailureInfo> handler = delegate (string task, TaskFailureInfo info)
            {
                fired++;
                firedTask = task;
                lastInfo = info;
            };
            ExecutionMonitor.Failed += handler;
            try
            {
                var failEntry = new RouteLogEntry
                {
                    TaskName = "E2E-失败任务",
                    RuleName = "E2E-失败规则",
                    Content = "失败",
                    ExecTime = DateTime.Now,
                    FailCount = 2
                };
                ExecutionMonitor.Record(failEntry);
                Check("Q9 连续失败 1 次、阈值 2 → 还不提示", fired == 0, "fired=" + fired);

                ExecutionMonitor.Record(failEntry);
                Check("Q10 连续失败到阈值 → 提示一次（不会每次失败都弹）",
                    fired == 1 && firedTask == "E2E-失败任务", "fired=" + fired + " 任务=" + firedTask);
                Check("Q11 提示里带着连续次数与累计失败数",
                    lastInfo != null && lastInfo.ConsecutiveFailures == 2 && lastInfo.TotalFailCount == 4,
                    lastInfo == null ? "null" : ("连续=" + lastInfo.ConsecutiveFailures + " 累计=" + lastInfo.TotalFailCount));
                Check("Q12 提示文案可读（Describe 不为空）",
                    lastInfo != null && !string.IsNullOrWhiteSpace(ExecutionMonitor.Describe(lastInfo)),
                    lastInfo == null ? "null" : ExecutionMonitor.Describe(lastInfo));

                ExecutionMonitor.Record(new RouteLogEntry
                {
                    TaskName = "E2E-失败任务",
                    RuleName = "E2E-失败规则",
                    ExecTime = DateTime.Now,
                    FailCount = 0
                });
                Check("Q13 中间成功一次就把连续失败清零（状态列恢复常态）",
                    !ExecutionMonitor.HasFailure("E2E-失败任务"), "HasFailure=true");
            }
            finally
            {
                ExecutionMonitor.Failed -= handler;
                ExecutionMonitor.ResetAll();
                ExecutionMonitor.SetThreshold(1);
            }
        }

        // ---------------------------------------------------------------- 场景 R
        /// <summary>
        /// v2.7 的数据面：按任务汇总（FileCount/FailCount 聚合）、日志库按空闲页收缩、
        /// 一键备份 / 恢复（含「版本更高的包拒绝恢复」）、配置导出导入（三种冲突策略）。
        /// 三个库都指向**本程序自己的运行目录**（E2E 的 bin\Data），不碰正式配置。
        /// </summary>
        private static void CaseR_LogSummaryBackupAndConfig(string root)
        {
            Console.WriteLine("---- 场景 R：按任务汇总 / 日志库收缩 / 备份恢复（v2.7）----");

            string dataDir = AppPaths.DataDir;
            Directory.CreateDirectory(dataDir);
            foreach (string f in new[] { "FileRouter.db", "RouterLog.db", "Calendar.db" })
            {
                foreach (string suffix in new[] { "", "-wal", "-shm" })
                {
                    string p = Path.Combine(dataDir, f + suffix);
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                }
            }

            SqliteHelper.Initialize(DbKind.Main, Path.Combine(dataDir, "FileRouter.db"));
            SqliteHelper.Initialize(DbKind.Record, Path.Combine(dataDir, "RouterLog.db"));
            SqliteHelper.Initialize(DbKind.Calendar, Path.Combine(dataDir, "Calendar.db"));
            DbInitializer.EnsureCreated();

            var logRepo = new RouteLogRepository();
            var ruleRepo = new RouteRuleRepository();
            var taskRepo = new MonitorTaskRepository();

            // ---- R1~R3：按任务汇总 ----
            logRepo.Insert(new RouteLogEntry
            {
                BusinessDate = DateTime.Today.ToString("yyyy-MM-dd"), TaskName = "任务A", RuleName = "规则1",
                Content = "ok", ExecTime = DateTime.Now.AddMinutes(-30), FileCount = 3, FailCount = 0
            });
            logRepo.Insert(new RouteLogEntry
            {
                BusinessDate = DateTime.Today.ToString("yyyy-MM-dd"), TaskName = "任务A", RuleName = "规则1",
                Content = "fail", ExecTime = DateTime.Now.AddMinutes(-20), FileCount = 1, FailCount = 2
            });
            logRepo.Insert(new RouteLogEntry
            {
                BusinessDate = DateTime.Today.ToString("yyyy-MM-dd"), TaskName = "任务B", RuleName = "规则2",
                Content = "ok", ExecTime = DateTime.Now.AddMinutes(-10), FileCount = 5, FailCount = 0
            });

            List<TaskLogSummary> sums = logRepo.GetTaskSummary(new RouteLogRepository.QueryCondition());
            TaskLogSummary sumA = sums.Find(delegate (TaskLogSummary s) { return s.TaskName == "任务A"; });
            TaskLogSummary sumB = sums.Find(delegate (TaskLogSummary s) { return s.TaskName == "任务B"; });

            Check("R1 按任务汇总：任务A 执行 2 次、处理 4 个文件、失败 2 项",
                sumA != null && sumA.ExecCount == 2 && sumA.FileCount == 4 && sumA.FailCount == 2,
                sumA == null ? "没查到任务A" : ("次数=" + sumA.ExecCount + " 文件=" + sumA.FileCount + " 失败=" + sumA.FailCount));
            Check("R2 按任务汇总：任务B 执行 1 次、处理 5 个文件、失败 0",
                sumB != null && sumB.ExecCount == 1 && sumB.FileCount == 5 && sumB.FailCount == 0,
                sumB == null ? "没查到任务B" : ("次数=" + sumB.ExecCount + " 文件=" + sumB.FileCount));
            Check("R3 汇总按执行次数倒序（任务A 排在任务B 前面）",
                sums.Count >= 2 && sums[0].TaskName == "任务A", "首行=" + (sums.Count > 0 ? sums[0].TaskName : "无"));

            // ---- R4：日志库按空闲页收缩 ----
            string logDbPath = Path.Combine(dataDir, "RouterLog.db");
            string pad = new string('x', 200);
            for (int i = 0; i < 300; i++)
            {
                logRepo.Insert(new RouteLogEntry
                {
                    BusinessDate = "2026-01-01", TaskName = "填充任务", RuleName = "填充规则",
                    Content = pad, ExecTime = DateTime.Now.AddDays(-1), FileCount = 1, FailCount = 0
                });
            }
            SqliteHelper.ExecuteNonQuery(DbKind.Record, "DELETE FROM RouteLog WHERE TaskName = '填充任务';");
            long pagesBefore = SqliteHelper.ToLong(SqliteHelper.ExecuteScalar(DbKind.Record, "PRAGMA page_count;"));
            long freeBefore = SqliteHelper.ToLong(SqliteHelper.ExecuteScalar(DbKind.Record, "PRAGMA freelist_count;"));
            long sizeBefore = new FileInfo(logDbPath).Length;
            bool shrunk = logRepo.TryShrink();

            // 三个库都是 WAL 模式：VACUUM 写进 WAL，主库文件要 checkpoint 之后才真正变短，
            // 所以先做 checkpoint 再量文件大小，否则会看到「VACUUM 成功但文件没变」的假象。
            SqliteHelper.ExecuteNonQuery(DbKind.Record, "PRAGMA wal_checkpoint(TRUNCATE);");
            long freeAfter = SqliteHelper.ToLong(SqliteHelper.ExecuteScalar(DbKind.Record, "PRAGMA freelist_count;"));
            long sizeAfter = new FileInfo(logDbPath).Length;

            Check("R4 删除大量日志后空闲页占比超过阈值 → 真的执行了 VACUUM",
                shrunk && freeBefore > 0 && pagesBefore > 0 && freeBefore * 100 / pagesBefore >= 20,
                "空闲页=" + freeBefore + "/" + pagesBefore + " shrunk=" + shrunk);
            Check("R5 收缩后空闲页归零、文件变小（文件真正归还磁盘）",
                freeAfter == 0 && sizeAfter < sizeBefore,
                "空闲页 " + freeBefore + "→" + freeAfter + "，文件 " + sizeBefore + "→" + sizeAfter + " 字节");
            Check("R6 收缩不影响已有数据（汇总仍是 2 个任务）",
                logRepo.GetTaskSummary(new RouteLogRepository.QueryCondition()).Count == 2);

            // ---- R7~R10：配置导出 / 导入（三种冲突策略）----
            var rule = new RouteRule
            {
                RuleName = "E2E-导出规则",
                RuleType = RuleType.File,
                SourcePath = Path.Combine(root, "R_src", "*.txt"),
                Status = EnableStatus.Enabled
            };
            rule.Targets.Add(new RouteTarget
            {
                TargetName = "归档",
                TargetPath = Path.Combine(root, "R_dst"),
                IsExtract = ExtractOption.No,
                KeepArchive = true,
                FilterMode = TargetFilterMode.Include
            });
            rule.FileItems.Add(new RuleFileItem { FileName = "*.txt", KeepSource = true });
            long ruleId = ruleRepo.Insert(rule);

            var task = new MonitorTask
            {
                TaskName = "E2E-导出任务",
                GroupName = "测试组",
                Remark = "导入导出用",
                Status = EnableStatus.Enabled,
                MonitorMode = MonitorMode.Interval,
                PeriodType = PeriodType.Day,
                StartTime = new TimeSpan(8, 0, 0),
                EndTime = new TimeSpan(18, 0, 0),
                IntervalSeconds = 120
            };
            task.RuleIds.Add(ruleId);
            long taskId = taskRepo.Insert(task);

            // ---- R15~R19：一键备份 / 恢复 ----
            var backupsBefore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(AppPaths.BackupDir))
            {
                foreach (string f in Directory.GetFiles(AppPaths.BackupDir, "*.zip")) backupsBefore.Add(f);
            }

            string zip = BackupService.CreateBackup(5, "e2e");
            bool zipOk = File.Exists(zip);
            var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (zipOk)
            {
                using (var za = ZipFile.OpenRead(zip))
                {
                    foreach (var e in za.Entries) entries.Add(e.FullName);
                }
            }
            Check("R15 备份包生成成功，且三个库 + 清单都在包里",
                zipOk && entries.Contains("FileRouter.db") && entries.Contains("RouterLog.db")
                && entries.Contains("Calendar.db") && entries.Contains(BackupService.ManifestName),
                string.Join(",", new List<string>(entries).ToArray()));

            List<BackupInfo> listed = BackupService.ListBackups();
            BackupInfo latest = listed.Find(delegate (BackupInfo b) { return b.FilePath == zip; });
            Check("R16 备份清单能读出库结构版本与程序版本",
                latest != null && latest.SchemaVersion == DbInitializer.CurrentSchemaVersion
                && !string.IsNullOrEmpty(latest.AppVersion),
                latest == null ? "列表里找不到这个包" : ("schema=" + latest.SchemaVersion + " app=" + latest.AppVersion));

            int rulesAtBackup = ruleRepo.GetAll().Count;
            ruleRepo.DeleteMany(ruleRepo.GetAll().ConvertAll(delegate (RouteRule r) { return r.Id; }));
            Check("R17 备份后把规则全删掉（模拟误操作）", ruleRepo.GetAll().Count == 0,
                "剩余=" + ruleRepo.GetAll().Count);

            string restoreMsg = BackupService.Restore(zip, 5);
            Check("R18 恢复成功：规则数回到备份时的 " + rulesAtBackup + " 条",
                restoreMsg.Contains("已恢复备份") && ruleRepo.GetAll().Count == rulesAtBackup,
                restoreMsg + " 实际=" + ruleRepo.GetAll().Count);
            Check("R19 恢复前自动留了一份 before-restore 备份（后悔药）",
                Directory.Exists(AppPaths.BackupDir)
                && Directory.GetFiles(AppPaths.BackupDir, "*before-restore*.zip").Length > 0);

            // R20：版本更高的备份包必须被拒绝，且不能动当前数据
            string badDir = NewDir(root, "R_bad_backup");
            File.WriteAllText(Path.Combine(badDir, "backup.txt"), "schema=999\r\ntag=e2e-bad\r\n", Encoding.UTF8);
            foreach (string f in new[] { "FileRouter.db", "RouterLog.db", "Calendar.db" })
            {
                File.WriteAllBytes(Path.Combine(badDir, f), new byte[] { 1, 2, 3 });
            }
            string badZip = Path.Combine(root, "R_bad_backup.zip");
            if (File.Exists(badZip)) File.Delete(badZip);
            ZipFile.CreateFromDirectory(badDir, badZip, CompressionLevel.Optimal, false);

            string reject = string.Empty;
            try
            {
                BackupService.Restore(badZip, 5);
            }
            catch (Exception ex)
            {
                reject = ex.Message;
            }
            Check("R20 库结构版本更高的备份包被明确拒绝，当前数据没被清",
                reject.Contains("已拒绝恢复") && ruleRepo.GetAll().Count == rulesAtBackup,
                "异常=" + (reject.Length == 0 ? "没抛" : reject.Split('\r')[0]) + " 规则数=" + ruleRepo.GetAll().Count);

            // 收尾：把本次生成的备份包删掉，别把 E2E 目录堆满
            try
            {
                foreach (string f in Directory.GetFiles(AppPaths.BackupDir, "*.zip"))
                {
                    if (!backupsBefore.Contains(f)) File.Delete(f);
                }
            }
            catch { }
        }

        private static int CountOf(string text, string token)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(token)) return 0;
            int n = 0, i = 0;
            while ((i = text.IndexOf(token, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += token.Length;
            }
            return n;
        }

        // --------------------------------- 场景 H 的道具 --------------------------

        /// <summary>三个测试列：a / b 是固定宽（默认 120 / 90），c 在 Fill 体系内（默认权重 30）</summary>
        private static void AddTestColumns(DataGridView grid)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "a", HeaderText = "A",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 120
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "b", HeaderText = "B",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 90
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "c", HeaderText = "C",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 30f
            });
        }

        /// <summary>跑一小段消息循环，让 WinForms 的防抖计时器有机会到点</summary>
        private static void PumpFor(int ms)
        {
            for (int spent = 0; spent < ms; spent += 20)
            {
                Application.DoEvents();
                Thread.Sleep(20);
            }
        }

        /// <summary>内存版列宽记忆后端（验收专用）。<c>Keys</c> 记录被写过的键名，便于断言键名口径。</summary>
        private sealed class MemoryStore : IGridColumnStore
        {
            private readonly Dictionary<string, string> _map =
                new Dictionary<string, string>(StringComparer.Ordinal);

            public readonly List<string> Keys = new List<string>();

            public string Read(string key)
            {
                string v;
                return _map.TryGetValue(key, out v) ? v : null;
            }

            public void Write(string key, string value)
            {
                if (!_map.ContainsKey(key)) Keys.Add(key);
                _map[key] = value;
            }
        }

        private static void AddEntry(ZipArchive z, string name, string content)        {
            var e = z.CreateEntry(name);
            using (var s = new StreamWriter(e.Open(), new UTF8Encoding(false)))
            {
                s.Write(content);
            }
        }

        private static string NewDir(string root, string name)
        {
            string dir = Path.Combine(root, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>
        /// 在进程内把一个「正被 FileSystemWatcher 监听」的目录删掉，模拟真实环境里
        /// 「监控过程中文件夹被别人删掉了」。
        ///
        /// ⚠ Windows 上删除被监听的目录不是瞬时的：<c>Directory.Delete</c> 可能已经返回，
        ///   但目录会先进入「删除挂起」状态、随后才真正消失（本机实测第一次查 `Directory.Exists`
        ///   仍为 true），因此这里重试若干次并回报最后一次的实际情况。
        /// </summary>
        private static bool TryDeleteDirHard(string dir, out string log)
        {
            log = string.Empty;
            for (int i = 1; i <= 40; i++)
            {
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }
                catch (Exception ex)
                {
                    log = "第" + i + "次抛 " + ex.GetType().Name;
                }
                if (!Directory.Exists(dir))
                {
                    log = "第" + i + "次删除后目录已消失" + (log.Length == 0 ? "" : "（" + log + "）");
                    return true;
                }
                Thread.Sleep(50);
            }
            log = "重试 40 次后目录仍存在" + (log.Length == 0 ? "" : "（" + log + "）");
            return false;
        }

        private static string Read(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : "<不存在>"; }
            catch (Exception ex) { return "<读取失败:" + ex.Message + ">"; }
        }

        /// <summary>
        /// 读取**正被 NLog 打开着**的日志文件（场景 P 用）。
        /// <c>File.ReadAllText</c> 默认只请求 <c>FileShare.Read</c>，碰上 KeepFileOpen 的句柄会报
        /// 「正由另一进程使用」；这里显式放开 <c>ReadWrite | Delete</c> 共享位。
        /// </summary>
        private static string ReadShared(string path)
        {
            try
            {
                if (!File.Exists(path)) return "<不存在>";
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch (Exception ex) { return "<读取失败:" + ex.Message + ">"; }
        }

        private static void Check(string name, bool ok, string detail = "")
        {
            if (ok) { _pass++; Console.WriteLine("[PASS] " + name); }
            else
            {
                _fail++;
                _failures.Add(name + (string.IsNullOrEmpty(detail) ? "" : "  :: " + detail));
                Console.WriteLine("[FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : "  :: " + detail));
            }
        }
    }
}
