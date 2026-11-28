using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using FileRouter.Common;
using FileRouter.Core.Logging;
using FileRouter.UI;

namespace FileRouter
{
    internal static class Program
    {
        /// <summary>单实例互斥锁，防止软件被重复启动导致重复路由</summary>
        private static Mutex _singleInstanceMutex;

        /// <summary>
        /// 自动重启时传给新进程的命令行参数（v2.9.7，参数设置 - 通用的「自动重启」）。
        /// 新进程见到它才做两件事：启动前先睡一小会儿（给旧进程留出落库收尾的时间）、
        /// 等待旧进程释放单实例互斥锁 —— 旧进程退出、finally 释放锁通常在几百毫秒内完成，
        /// 留 15 秒余量足够；普通双开不带参数，互斥锁被占用时立即提示「已在运行中」，不多等。
        /// </summary>
        public const string ArgAutoRestart = "--auto-restart";

        /// <summary>
        /// 自动重启时传给新进程的参数前缀（v2.9.8）：<c>--window=maximized|normal|minimized|hidden</c>。
        ///
        /// 为什么走命令行而不是写设置表：它是**一次性的过程状态**，写完新进程读完就该消失。
        /// 落库反而会留下「上次重启前是隐藏着的」这种脏数据，下次冷启动也被带着走。
        /// </summary>
        public const string ArgWindowPrefix = "--window=";

        /// <summary>新进程启动时的界面形态（v2.9.8）</summary>
        public enum StartupWindowMode
        {
            /// <summary>最大化（历史默认行为）</summary>
            Maximized,
            /// <summary>常规窗口</summary>
            Normal,
            /// <summary>最小化到任务栏</summary>
            Minimized,
            /// <summary>隐藏到托盘（不显示主界面）</summary>
            Hidden
        }

        /// <summary>
        /// 本次启动要恢复的界面形态。默认 <see cref="StartupWindowMode.Maximized"/> ——
        /// 与 v2.9.7 之前「一启动就是最大化」的行为保持一致，只有定时重启才可能带别的值。
        /// </summary>
        public static StartupWindowMode StartupWindow { get; private set; } = StartupWindowMode.Maximized;

        /// <summary>
        /// 命令行里是否**显式**给了 <c>--window=</c>（v2.9.8）。只有定时重启才会带，
        /// 普通启动不带 —— 用来区分「用户双击打开」和「定时重启恢复」，日志里也只对后者记一条。
        /// </summary>
        public static bool WindowArgSpecified { get; private set; }

        /// <summary>
        /// 带 <see cref="ArgAutoRestart"/> 启动时，等待旧进程释放互斥锁的最长时间（毫秒）。
        ///
        /// v2.9.8 由 15 秒放宽到 60 秒：实测（Windows 10/11 + 实时防护）旧进程调用
        /// <c>Process.Start</c> 拉起新进程时，杀毒/签名校验可能把它拖住**几十秒**，
        /// 这段时间旧进程还没走到 Close()、互斥锁也没释放，新进程等满 15 秒就放弃，
        /// 于是弹出「已在运行中」——重启失败。旧进程收尾本身也可能慢（大数据量执行完要关库）。
        /// 60 秒内拿到锁就正常接上，拿不到才判定重启失败。
        /// </summary>
        private const int AutoRestartMutexWaitMs = 60000;

        /// <summary>启动探针装载段超过这个毫秒数时额外记一条 Warn（默认 3 秒，已明显偏慢）</summary>
        private const long StartupProbeWarnMs = 3000;

        /// <summary>启动探针（v2.4.1）：进程创建时刻；取不到时为 <see cref="DateTime.MinValue"/></summary>
        private static DateTime _processStartTime = DateTime.MinValue;

        /// <summary>启动探针（v2.4.1）：托管代码开始执行的时刻（= Main 的第一句）</summary>
        private static DateTime _managedStartTime = DateTime.MinValue;

        /// <summary>
        /// 启动探针（v2.4.1）：「进程创建 → 托管代码开始」的毫秒数。
        /// 取不到进程创建时刻时返回 -1（此时日志里显示「未知」）。
        ///
        /// 背景：生产环境（Windows Server）反馈「任务管理器里已经有进程了，但 Data / Logs / Temp
        /// 三个目录很久才出现，之后主界面才弹出来」。这三个目录是 AppServices.Initialize() 的
        /// **第一句** AppPaths.EnsureDirectories() 建的 —— 目录还没出现，就说明本程序的托管代码
        /// 一行都还没跑，这段时间花在 PE 装载 / 启动 CLR / 加载程序集 / JIT / 杀毒软件扫描 /
        /// 数字签名的联网吊销检查上，与本程序的初始化逻辑无关。把这段耗时直接写进日志，
        /// 任何一台机器上都能一眼分清是「装载段慢」还是「程序初始化慢」。
        /// </summary>
        private static long PreManagedElapsedMs
        {
            get
            {
                if (_processStartTime == DateTime.MinValue) return -1;
                return (long)(_managedStartTime - _processStartTime).TotalMilliseconds;
            }
        }

        [STAThread]
        private static void Main()
        {
            // ---- 启动探针（v2.4.1）：下面三行必须是 Main 的最前面 ----
            // 后面那条「启动探针」日志靠它们算出「进程创建 → 托管代码开始」这一段耗时。
            _managedStartTime = DateTime.Now;
            try { _processStartTime = System.Diagnostics.Process.GetCurrentProcess().StartTime; }
            catch { _processStartTime = DateTime.MinValue; }
            var swBoot = System.Diagnostics.Stopwatch.StartNew();

            // 自动重启（v2.9.7）：新进程先睡 1.5 秒 —— 旧进程正在收尾（停监控、冲刷日志、
            // 关闭 SQLite 连接），立刻开跑会和它抢库；Mutex 一被占就退避重试，见下面循环。
            bool autoRestart = HasArg(ArgAutoRestart);
            // 界面形态在窗体创建之前解析：MainForm 构造时 BuildUi 就要按它设置 WindowState
            StartupWindow = ParseStartupWindow();
            if (autoRestart) Thread.Sleep(1500);

            bool createdNew;
            int waited = 0;
            while (true)
            {
                _singleInstanceMutex = new Mutex(true, "Global\\FileRouter_1F2E3D4C_9A8B_4C7D_8E6F", out createdNew);
                if (createdNew) break;
                if (!autoRestart || waited >= AutoRestartMutexWaitMs) break;
                // 旧进程还没退干净：释放本次尝试、等 1 秒再要一次锁
                _singleInstanceMutex.Dispose();
                Thread.Sleep(1000);
                waited += 1000;
            }
            if (!createdNew)
            {
                MessageBox.Show("文件路由系统已在运行中，请勿重复启动。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 全局异常兜底：避免 7*24 运行过程中因未捕获异常崩溃
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += Application_ThreadException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;

            MainForm mainForm = null;
            try
            {
                // 「托管代码开始 → 初始化开始」这一段（互斥锁 + EnableVisualStyles 等）
                // 必须在这里就截止：放到 Initialize() 之后再取，会把它自己的耗时也算进来。
                long bootMs = swBoot.ElapsedMilliseconds;

                // 启动耗时分两段记录（Info 级、一定写进日志）：
                // 生产环境反馈「打开软件要卡好几秒」，这两行能直接区分是「数据库/配置初始化慢」
                // 还是「监控任务清单加载慢」，不用再去猜。
                var sw = System.Diagnostics.Stopwatch.StartNew();

                AppServices.Initialize();
                LogService.Info("应用程序启动，版本：{0}（数据库与配置初始化耗时 {1} ms）",
                    Application.ProductVersion, sw.ElapsedMilliseconds);
                LogStartupProbe(bootMs);

                sw.Restart();
                AppServices.Monitor.Start();
                LogService.Info("监控服务已启动（耗时 {0} ms）", sw.ElapsedMilliseconds);

                mainForm = new MainForm();
                Application.Run(mainForm);
            }
            catch (Exception ex)
            {
                try
                {
                    LogService.Fatal(ex, "应用程序发生未处理异常，即将退出");
                }
                catch { }
                // v2.9.8：**启动阶段失败时 LogService 可能还没配好**（NLog 没有规则 = 什么都不写），
                // 现场表现就是「双击了、托盘里也没有、日志一个字都没有」。这里额外落一份裸文本，
                // 只依赖文件系统，保证启动失败永远留得下痕迹（定时重启的新进程就踩过这个坑）。
                WriteStartupFailureLog(ex);
                MessageBox.Show("程序启动失败：" + ex.Message + Environment.NewLine + Environment.NewLine +
                                "详细信息请查看日志目录：" + AppPaths.LogDir,
                    "严重错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                // 强制清理托盘图标
                if (mainForm != null)
                {
                    try { mainForm.DisposeTray(); } catch { }
                }
                AppServices.Shutdown();
                if (_singleInstanceMutex != null)
                {
                    try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                    _singleInstanceMutex.Dispose();
                }
            }
        }

        /// <summary>
        /// 输出「启动探针」日志（v2.4.1）。把启动耗时拆成两段，都是 Info 级、一定写进日志文件：
        ///   ① 进程创建 → 托管代码开始 —— 这一段**在本程序代码之外**（PE 装载、启动 CLR、
        ///      加载程序集、JIT、杀毒软件扫描、数字签名的联网吊销检查、程序目录位于网络盘），
        ///      它偏大就说明是环境侧的问题，改程序没有用；
        ///   ② 托管代码开始 → 初始化开始 —— 互斥锁 + EnableVisualStyles() 等，通常几十毫秒。
        /// 装载段超过 <see cref="StartupProbeWarnMs"/> 时额外记一条 Warn，方便在生产日志里一眼看到。
        /// </summary>
        private static void LogStartupProbe(long bootMs)
        {
            long pre = PreManagedElapsedMs;

            LogService.Info("启动探针：进程创建 → 托管代码开始 {0}；托管代码开始 → 初始化开始 {1} ms",
                pre < 0 ? "未知（取不到进程创建时刻）" : pre + " ms", bootMs);

            if (pre >= StartupProbeWarnMs)
            {
                LogService.Warn("启动探针：装载段（进程创建 → 托管代码开始）耗时 {0} ms，已明显偏慢。" +
                                "这一段在程序代码之外 —— PE 装载 / 启动 CLR / 加载程序集 / JIT / " +
                                "杀毒软件扫描 / 数字签名联网吊销检查 / 程序目录位于网络盘；" +
                                "程序自身的初始化耗时见上一行「数据库与配置初始化耗时」",
                    pre);
            }
        }

        private static void Application_ThreadException(object sender, ThreadExceptionEventArgs e)
        {
            HandleException(e.Exception, "UI 线程异常");
        }

        /// <summary>
        /// 把「启动阶段」的异常原样追加到 <c>Logs\启动失败.log</c>（v2.9.8）。
        /// 不走 NLog：这一步失败时 NLog 可能根本没配好，用最原始的文件写入保证有据可查。
        /// 命令行也一并记下来 —— 定时重启带的 <c>--auto-restart --window=...</c> 一看就知道来路。
        /// </summary>
        private static void WriteStartupFailureLog(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogDir);
                string path = Path.Combine(AppPaths.LogDir, "启动失败.log");
                string text = string.Format(
                    "{0:yyyy-MM-dd HH:mm:ss}  版本 {1}{2}命令行：{3}{2}{4}{2}{2}",
                    DateTime.Now,
                    Application.ProductVersion,
                    Environment.NewLine,
                    string.Join(" ", Environment.GetCommandLineArgs()),
                    ex);
                File.AppendAllText(path, text, Encoding.UTF8);
            }
            catch { /* 连这个都写不了，就只剩 MessageBox 了 */ }
        }

        /// <summary>命令行里是否带了指定参数（大小写不敏感；首个参数即命令行字符串本身）</summary>
        private static bool HasArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 解析 <c>--window=...</c>（v2.9.8）。认不出来的一律按最大化 ——
        /// 宁可多显示一次主界面，也不要因为参数写错就把程序藏起来、让人以为没启动成功。
        /// </summary>
        private static StartupWindowMode ParseStartupWindow()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == null || !arg.StartsWith(ArgWindowPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                string value = arg.Substring(ArgWindowPrefix.Length).Trim();
                if (string.Equals(value, "hidden", StringComparison.OrdinalIgnoreCase)) { WindowArgSpecified = true; return StartupWindowMode.Hidden; }
                if (string.Equals(value, "minimized", StringComparison.OrdinalIgnoreCase)) { WindowArgSpecified = true; return StartupWindowMode.Minimized; }
                if (string.Equals(value, "normal", StringComparison.OrdinalIgnoreCase)) { WindowArgSpecified = true; return StartupWindowMode.Normal; }
                if (string.Equals(value, "maximized", StringComparison.OrdinalIgnoreCase)) { WindowArgSpecified = true; return StartupWindowMode.Maximized; }
            }
            return StartupWindowMode.Maximized;
        }

        private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            HandleException(e.ExceptionObject as Exception, "非 UI 线程异常");
        }

        private static void HandleException(Exception ex, string title)
        {
            if (ex == null) return;
            try
            {
                LogService.Error(ex, "{0}", title);
            }
            catch { }

            try
            {
                MessageBox.Show(title + "：" + ex.Message + Environment.NewLine + Environment.NewLine +
                                "程序将尝试继续运行，详细信息请查看日志。",
                    "运行异常", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        }
    }
}
