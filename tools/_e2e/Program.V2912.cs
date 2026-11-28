using System;
using System.IO;
using FileRouter.Common;
using FileRouter.Data;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AH（v2.9.12）：中间文件一律落在软件运行目录，不写系统（C 盘）临时目录。
    ///
    /// 需求原话：「系统运行过程产生的中间数据或者文件，不要放 C 盘缓存，就放在软件自己的运行目录」。
    ///
    /// 覆盖四类中间文件里的两类（另外两类——解压中转、备份中转——早就在 AppPaths.TempDir，
    /// 由 CaseF / CaseR 盯着）：
    ///   ① 启动探测与探针不留垃圾
    ///   ② 启动清理：崩溃 / 强杀留下的目录与 etilqs_* 文件
    ///   ③ SQLite 的排序临时文件（这一类不走我们的代码，只能靠 PRAGMA 指定，
    ///      所以必须**读回确认**——目录不可写时 SQLite 会静默拒绝，不读回就会以为设上了）
    ///
    /// 行为侧的关键点：软件目录不可用时要**回落系统临时目录**，不能因为「没有可写目录」
    /// 让所有查询失败。回落分支在真实环境里造不出来（那是 Program Files 或只读盘），
    /// 这里只用源码锚点（ui_auto）盯住，不在 E2E 里模拟。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAH_TempWorkspaceStaysInAppDir()
        {
            Console.WriteLine();
            Console.WriteLine("=== 场景 AH：中间文件一律落在软件运行目录（v2.9.12） ===");

            string root = TempWorkspace.Root;
            string appTemp = Path.Combine(AppPaths.BaseDir, "Temp");

            Check("AH1 中间文件根目录＝<软件运行目录>\\Temp",
                  string.Equals(root, appTemp, StringComparison.OrdinalIgnoreCase),
                  root);

            Check("AH2 它**不是**系统临时目录（这条就是本次需求的本质）",
                  !string.Equals(Path.GetFullPath(root).TrimEnd('\\'),
                                 Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'),
                                 StringComparison.OrdinalIgnoreCase),
                  "软件目录=" + root + "；系统 TEMP=" + Path.GetTempPath());

            bool ok = TempWorkspace.Initialize();
            Check("AH3 启动探测：目录可写（真写 1 MB 再删，1 字节探针会在磁盘将满时骗人）",
                  ok && TempWorkspace.IsUsable,
                  TempWorkspace.Describe());

            string[] probes = Directory.GetFiles(root, "fr_probe_*");
            Check("AH4 探针写完即删，不留垃圾", probes.Length == 0, "残留 " + probes.Length + " 个");

            // ---------- 启动清理：崩溃残留 ----------
            string staleDir = Path.Combine(root, "extract_20200101000000_deadbeef");
            Directory.CreateDirectory(staleDir);
            File.WriteAllBytes(Path.Combine(staleDir, "a.bin"), new byte[4096]);
            string staleSub = Path.Combine(staleDir, "nested");
            Directory.CreateDirectory(staleSub);
            File.WriteAllBytes(Path.Combine(staleSub, "b.bin"), new byte[2048]);
            string staleFile = Path.Combine(root, "etilqs_deadbeef");
            File.WriteAllBytes(staleFile, new byte[1024]);

            long freedBytes;
            int removed = TempWorkspace.CleanupStale(out freedBytes);

            Check("AH5 启动清理：崩溃留下的解压中转目录（含嵌套子目录）被整个删掉",
                  !Directory.Exists(staleDir),
                  "仍存在=" + Directory.Exists(staleDir));

            Check("AH6 启动清理：残留的 SQLite 临时文件（etilqs_*）也被删掉",
                  !File.Exists(staleFile),
                  "仍存在=" + File.Exists(staleFile));

            Check("AH7 启动清理：汇报删除条目数与释放字节数（日志里要看得到清了多少）",
                  removed >= 2 && freedBytes >= 4096 + 2048 + 1024,
                  "removed=" + removed + " freed=" + freedBytes);

            // ---------- SQLite 排序临时文件 ----------
            string mainPath = SqliteHelper.GetPath(DbKind.Main);
            if (!string.IsNullOrEmpty(mainPath))
            {
                SqliteHelper.Initialize(DbKind.Main, mainPath);
            }

            object value = SqliteHelper.ExecuteScalar(DbKind.Main, "PRAGMA temp_store_directory;");
            string actual = value == null ? string.Empty : Convert.ToString(value);

            Check("AH8 SQLite 的排序临时文件目录指向软件运行目录（读回确认，不只看执行没报错）",
                  !string.IsNullOrEmpty(actual) &&
                  string.Equals(Path.GetFullPath(actual).TrimEnd('\\'),
                                Path.GetFullPath(root).TrimEnd('\\'),
                                StringComparison.OrdinalIgnoreCase),
                  "实际=" + (string.IsNullOrEmpty(actual) ? "(空)" : actual));

            Check("AH9 现场描述指向软件目录且带可写判定（下次出问题看日志就能定性）",
                  TempWorkspace.ProbeNow() == "可写" &&
                  TempWorkspace.Describe().Contains(root) &&
                  TempWorkspace.Describe().Contains("可写"),
                  TempWorkspace.Describe());
        }
    }
}
