using System;
using System.IO;
using System.Reflection;
using FileRouter.Common;
using FileRouter.Data;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AI（v2.9.13）：彻底不碰环境变量里的临时目录（TEMP / TMP）。
    ///
    /// 需求原话：「不要管环境变量是对是错，软件运行过程产生的中间数据全部放在软件目录下，
    /// 不要用环境变量的东西」。
    ///
    /// 为什么单独一个场景：v2.9.12 虽然把 SQLite 的 etilqs_* 指到了软件目录，但**兜底分支**
    /// 仍然写着「软件目录不可用就回落系统临时目录」—— 而系统临时目录就是 `TEMP` 环境变量，
    /// 生产那台机器上它指向一条已失效的 8.3 短名（`C:\Users\ADMINI~1\...`），落过去必然失败。
    /// v2.9.13 把兜底改成「改放内存」，并把日志里的 TEMP/TMP 全部删掉（留着只会误导人）。
    ///
    /// 这个场景盯三件事：
    ///   ① 正常路径：SQLite 临时目录＝软件目录，且**没有**退化成内存；
    ///   ② 现场描述只报真正生效的位置（不再出现 TEMP= / TMP=）；
    ///   ③ 把 TEMP / TMP 改成不存在的路径之后，查询照样成功、目录设置纹丝不动 ——
    ///      这是「不依赖环境变量」唯一能直接观测的证据。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAI_NoEnvTempDirectory(string root)
        {
            Console.WriteLine();
            Console.WriteLine("=== 场景 AI：不碰环境变量的临时目录（v2.9.13） ===");

            string appTemp = TempWorkspace.Root;

            object value = SqliteHelper.ExecuteScalar(DbKind.Main, "PRAGMA temp_store_directory;");
            string actual = value == null ? string.Empty : Convert.ToString(value);
            Check("AI1 SQLite 临时目录＝软件运行目录（PRAGMA 读回，不只看写进去没报错）",
                  !string.IsNullOrEmpty(actual) &&
                  string.Equals(Path.GetFullPath(actual).TrimEnd('\\'),
                                Path.GetFullPath(appTemp).TrimEnd('\\'),
                                StringComparison.OrdinalIgnoreCase),
                  "实际=" + (string.IsNullOrEmpty(actual) ? "(空)" : actual));

            object tempStore = SqliteHelper.ExecuteScalar(DbKind.Main, "PRAGMA temp_store;");
            int tempStoreMode = tempStore == null ? -1 : Convert.ToInt32(tempStore);
            Check("AI2 正常路径没有退化成内存临时存储（temp_store≠2；退化成内存说明目录没设上）",
                  tempStoreMode != 2,
                  "PRAGMA temp_store=" + tempStoreMode);

            FieldInfo memField = typeof(SqliteHelper).GetField("_tempStoreInMemory",
                BindingFlags.NonPublic | BindingFlags.Static);
            bool memFlag = memField != null && (bool)memField.GetValue(null);
            Check("AI3 内存兜底标志为 false（软件目录可写时不该触发兜底）", !memFlag,
                  "字段=" + (memField == null ? "(不存在)" : memFlag.ToString()));

            MethodInfo stateMethod = typeof(SqliteHelper).GetMethod("TempDirState",
                BindingFlags.NonPublic | BindingFlags.Static);
            string state = stateMethod == null ? "(取不到)" : Convert.ToString(stateMethod.Invoke(null, null));
            Check("AI4 失败现场只报软件目录，且不再出现 TEMP= / TMP=（日志不许再指向环境变量）",
                  state.Contains(appTemp) &&
                  !state.Contains("TEMP=") && !state.Contains("TMP="),
                  state);

            // ---------- 把环境变量改成坏路径，证明真的不看它 ----------
            string oldTemp = Environment.GetEnvironmentVariable("TEMP");
            string oldTmp = Environment.GetEnvironmentVariable("TMP");
            string dead = Path.Combine(root, "no_such_dir_for_e2e", "temp");
            try
            {
                Environment.SetEnvironmentVariable("TEMP", dead);
                Environment.SetEnvironmentVariable("TMP", dead);

                object after = SqliteHelper.ExecuteScalar(DbKind.Main, "PRAGMA temp_store_directory;");
                string afterDir = after == null ? string.Empty : Convert.ToString(after);

                int rows = 0;
                System.Data.DataTable table = SqliteHelper.Query(DbKind.Main,
                    "SELECT name FROM sqlite_master ORDER BY name;");
                if (table != null) rows = table.Rows.Count;

                Check("AI5 TEMP / TMP 指向不存在的目录后，排序查询照样成功（不依赖环境变量）",
                      table != null,
                      "取到 " + rows + " 个对象");

                Check("AI6 此时 SQLite 临时目录仍是软件目录，没有被环境变量带跑",
                      !string.IsNullOrEmpty(afterDir) &&
                      string.Equals(Path.GetFullPath(afterDir).TrimEnd('\\'),
                                    Path.GetFullPath(appTemp).TrimEnd('\\'),
                                    StringComparison.OrdinalIgnoreCase),
                      "实际=" + (string.IsNullOrEmpty(afterDir) ? "(空)" : afterDir));
            }
            finally
            {
                try { Environment.SetEnvironmentVariable("TEMP", oldTemp); } catch { }
                try { Environment.SetEnvironmentVariable("TMP", oldTmp); } catch { }
            }

            Check("AI7 环境变量已恢复（不给后续场景留脏状态）",
                  string.Equals(Environment.GetEnvironmentVariable("TEMP"), oldTemp, StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(Environment.GetEnvironmentVariable("TMP"), oldTmp, StringComparison.OrdinalIgnoreCase),
                  "TEMP=" + Environment.GetEnvironmentVariable("TEMP"));
        }
    }
}
