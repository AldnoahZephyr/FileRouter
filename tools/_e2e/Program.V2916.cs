using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AK（v2.9.16）：文件夹型规则「只在自己关心的文件变了时才被叫醒」。
    ///
    /// 现场：实时任务下一条**文件夹型**规则配了文件列表（`*.rar`），源目录里任何一个文件
    /// 被动一下都会把它叫醒，跑一遍只得到「未匹配到文件」—— 白跑一次、日志里多一条空记录。
    /// 根因是实时触发只比对了「事件路径是否落在源目录下」，**完全没看规则的文件列表**。
    ///
    /// 这里全部用反射直接调 `BuildPathMatcher` + `MarkPendingForPath`：
    /// 两者都是纯内存运算、不碰磁盘，可以脱离真实 FileSystemWatcher 验证 ——
    /// 而真实监听器什么时候投递几条事件，在测试里无法稳定复现。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAK_FolderRuleNameFilter(string root)
        {
            Console.WriteLine();
            Console.WriteLine("=== 场景 AK：文件夹型规则按文件名筛选决定要不要叫醒（v2.9.16） ===");

            Type rtType = typeof(TaskRuntime);
            MethodInfo build = rtType.GetMethod("BuildPathMatcher", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo mark = rtType.GetMethod("MarkPendingForPath", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo pendingField = rtType.GetField("_pending", BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo signature = rtType.GetMethod("ComputeWatchPlanSignature", BindingFlags.NonPublic | BindingFlags.Instance);

            if (build == null || mark == null || pendingField == null || signature == null)
            {
                Check("AK 反射拿不到 RulePathMatcher/MarkPendingForPath/_pending/签名方法", false,
                      "私有成员改名或改签名就得同步改本用例");
                return;
            }

            string dir = Path.Combine(root, "ak");
            Directory.CreateDirectory(dir);
            string srcDir = Path.Combine(dir, "recv");
            string outDir = Path.Combine(dir, "out");
            Directory.CreateDirectory(srcDir);
            Directory.CreateDirectory(outDir);

            DateTime day = new DateTime(2026, 11, 20);

            // ---------- ① 配了文件列表：不在列表里的文件不叫醒 ----------
            RouteRule rarRule = NewAkRule(9401, "AK-只要 rar", srcDir);
            rarRule.FileItems.Add(new RuleFileItem { RuleId = 9401, FileName = "*.rar", KeepSource = true });

            var onlyRar = new List<RouteRule> { rarRule };
            IList onlyRarMatchers = BuildMatchers(build, onlyRar, day);

            IDictionary p1 = PendingAfter(mark, pendingField, onlyRarMatchers, onlyRar,
                Path.Combine(srcDir, "说明.txt"), false);
            Check("AK1 文件列表里没有 txt：源目录里的说明.txt 变化**不叫醒**规则（本次需求的核心）",
                  !Woke(p1, rarRule.Id), "被叫醒=" + Keys(p1));

            IDictionary p2 = PendingAfter(mark, pendingField, onlyRarMatchers, onlyRar,
                Path.Combine(srcDir, "清算.rar"), false);
            Check("AK2 列表里有的 rar 变化照常叫醒（没有把正常触发一起挡掉）",
                  Woke(p2, rarRule.Id), "被叫醒=" + Keys(p2));

            IDictionary p3 = PendingAfter(mark, pendingField, onlyRarMatchers, onlyRar,
                Path.Combine(srcDir, "子目录", "清算.rar"), false);
            Check("AK3 子目录里的 rar 同样叫醒（文件夹规则是递归的，筛选不能把层级也算进去）",
                  Woke(p3, rarRule.Id), "被叫醒=" + Keys(p3));

            // ---------- ② 文件列表带日期占位符：按业务日期展开 ----------
            RouteRule dateRule = NewAkRule(9402, "AK-带日期", srcDir);
            dateRule.FileItems.Add(new RuleFileItem { RuleId = 9402, FileName = "清算_[yyyyMMdd].rar", KeepSource = true });

            var dateOnly = new List<RouteRule> { dateRule };
            IList dateMatchers = BuildMatchers(build, dateOnly, day);

            IDictionary p4 = PendingAfter(mark, pendingField, dateMatchers, dateOnly,
                Path.Combine(srcDir, "清算_20261120.rar"), false);
            Check("AK4 文件列表里的 [yyyyMMdd] 按业务日期展开，业务日期当天的文件名能叫醒",
                  Woke(p4, dateRule.Id), "被叫醒=" + Keys(p4));

            IDictionary p5 = PendingAfter(mark, pendingField, dateMatchers, dateOnly,
                Path.Combine(srcDir, "清算_20261121.rar"), false);
            Check("AK5 别的日期的文件不叫醒（展开的是业务日期，不是「今天」）",
                  !Woke(p5, dateRule.Id), "被叫醒=" + Keys(p5));

            // ---------- ③ 目标筛选（排除模式） ----------
            RouteRule excludeRule = NewAkRule(9403, "AK-排除 tmp", srcDir);
            excludeRule.Targets[0].FilterMode = TargetFilterMode.Exclude;
            excludeRule.Targets[0].ExcludeItems.Add(new TargetExcludeItem { TargetId = 1, FileName = "*.tmp" });

            var excludeOnly = new List<RouteRule> { excludeRule };
            IList excludeMatchers = BuildMatchers(build, excludeOnly, day);

            IDictionary p6 = PendingAfter(mark, pendingField, excludeMatchers, excludeOnly,
                Path.Combine(srcDir, "~$临时.tmp"), false);
            Check("AK6 目标「排除 *.tmp」：tmp 文件变化不叫醒（跑一遍也不会有任何写入）",
                  !Woke(p6, excludeRule.Id), "被叫醒=" + Keys(p6));

            IDictionary p7 = PendingAfter(mark, pendingField, excludeMatchers, excludeOnly,
                Path.Combine(srcDir, "回执.dat"), false);
            Check("AK7 同一个规则：没被排除的 dat 照常叫醒",
                  Woke(p7, excludeRule.Id), "被叫醒=" + Keys(p7));

            // ---------- ④ 多目标：任一目标愿意接收就算有事可做 ----------
            RouteRule multiRule = NewAkRule(9404, "AK-两个目标", srcDir);
            RouteTarget second = new RouteTarget
            {
                Id = 2,
                RuleId = 9404,
                TargetName = "AK-目标2",
                TargetPath = Path.Combine(outDir, "b"),
                IsExtract = ExtractOption.No,
                KeepArchive = true
            };
            multiRule.Targets[0].FilterMode = TargetFilterMode.Exclude;
            multiRule.Targets[0].ExcludeItems.Add(new TargetExcludeItem { TargetId = 1, FileName = "*.rar" });
            multiRule.Targets.Add(second);   // 第二个目标不筛选 → 什么都收

            var multi = new List<RouteRule> { multiRule };
            IList multiMatchers = BuildMatchers(build, multi, day);

            IDictionary p8 = PendingAfter(mark, pendingField, multiMatchers, multi,
                Path.Combine(srcDir, "清算.rar"), false);
            Check("AK8 目标 A 排除 rar、目标 B 不筛选：rar 仍要叫醒（任一目标愿意接收就算有事可做）",
                  Woke(p8, multiRule.Id), "被叫醒=" + Keys(p8));

            // ---------- ⑤ 所有目标都会筛掉 → 不叫醒 ----------
            RouteRule allKeepRule = NewAkRule(9405, "AK-只要 csv", srcDir);
            allKeepRule.Targets[0].FilterMode = TargetFilterMode.Include;
            allKeepRule.Targets[0].ExcludeItems.Add(new TargetExcludeItem { TargetId = 1, FileName = "*.csv" });
            var third = new RouteTarget
            {
                Id = 3,
                RuleId = 9405,
                TargetName = "AK-目标2",
                TargetPath = Path.Combine(outDir, "c"),
                IsExtract = ExtractOption.No,
                KeepArchive = true,
                FilterMode = TargetFilterMode.Include
            };
            third.ExcludeItems.Add(new TargetExcludeItem { TargetId = 3, FileName = "*.csv" });
            allKeepRule.Targets.Add(third);

            var allKeep = new List<RouteRule> { allKeepRule };
            IList allKeepMatchers = BuildMatchers(build, allKeep, day);

            IDictionary p9 = PendingAfter(mark, pendingField, allKeepMatchers, allKeep,
                Path.Combine(srcDir, "说明.txt"), false);
            Check("AK9 两个目标都是「保留 *.csv」：txt 变化不叫醒（每个目标都会把它筛掉）",
                  !Woke(p9, allKeepRule.Id), "被叫醒=" + Keys(p9));

            IDictionary p10 = PendingAfter(mark, pendingField, allKeepMatchers, allKeep,
                Path.Combine(srcDir, "明细.csv"), false);
            Check("AK10 同一规则下 csv 变化照常叫醒",
                  Woke(p10, allKeepRule.Id), "被叫醒=" + Keys(p10));

            // ---------- ⑥ 没有筛选条件 → 行为完全不变 ----------
            RouteRule plainRule = NewAkRule(9406, "AK-没配筛选", srcDir);
            var plain = new List<RouteRule> { plainRule };
            IList plainMatchers = BuildMatchers(build, plain, day);

            IDictionary p11 = PendingAfter(mark, pendingField, plainMatchers, plain,
                  Path.Combine(srcDir, "随便什么.bin"), false);
            Check("AK11 没配文件列表、也没配目标筛选：任何文件变化都叫醒（老行为不变）",
                  Woke(p11, plainRule.Id), "被叫醒=" + Keys(p11));

            RouteRule blankRule = NewAkRule(9407, "AK-空白项", srcDir);
            blankRule.FileItems.Add(new RuleFileItem { RuleId = 9407, FileName = "   ", KeepSource = true });
            var blank = new List<RouteRule> { blankRule };
            IList blankMatchers = BuildMatchers(build, blank, day);

            IDictionary p12 = PendingAfter(mark, pendingField, blankMatchers, blank,
                  Path.Combine(srcDir, "随便什么.bin"), false);
            Check("AK12 文件列表只有空白项 → 视为没配筛选（不然一条空白行会让规则永不触发）",
                  Woke(p12, blankRule.Id), "被叫醒=" + Keys(p12));

            // ---------- ⑦ 删除事件同样要过文件名筛选 ----------
            IDictionary p13 = PendingAfter(mark, pendingField, onlyRarMatchers, onlyRar,
                  Path.Combine(srcDir, "说明.txt"), true);
            Check("AK13 删除事件：名字不在文件列表里的文件被删，也不叫醒",
                  !Woke(p13, rarRule.Id), "被叫醒=" + Keys(p13));

            IDictionary p14 = PendingAfter(mark, pendingField, onlyRarMatchers, onlyRar,
                  Path.Combine(srcDir, "清算.rar"), true);
            Check("AK14 删除事件：名字在列表里的文件被删，照常叫醒（删除类事件没被整体忽略）",
                  Woke(p14, rarRule.Id), "被叫醒=" + Keys(p14));

            // ---------- ⑧ 筛选条件进签名：改配置/跨天会重挂监听器 ----------
            var sigRules = new List<RouteRule> { NewAkRule(9408, "AK-签名", srcDir) };
            sigRules[0].FileItems.Add(new RuleFileItem { RuleId = 9408, FileName = "*.rar", KeepSource = true });
            TaskRuntime sigRt = NewRuntime(sigRules);

            string sig1 = Convert.ToString(signature.Invoke(sigRt, new object[] { day }));
            sigRules[0].FileItems.Add(new RuleFileItem { RuleId = 9408, FileName = "*.csv", KeepSource = true });
            string sig2 = Convert.ToString(signature.Invoke(sigRt, new object[] { day }));

            Check("AK15 文件列表一变，监听方案签名跟着变（否则会拿着旧条件跨天静默漏触发）",
                  !string.Equals(sig1, sig2, StringComparison.Ordinal),
                  "改前长度=" + (sig1 == null ? 0 : sig1.Length) + " 改后长度=" + (sig2 == null ? 0 : sig2.Length));

            // ---------- ⑨ 没有扩展名的路径一律放行（多半是被整体搬入的子目录） ----------
            IDictionary p16 = PendingAfter(mark, pendingField, onlyRarMatchers, onlyRar,
                  Path.Combine(srcDir, "20261120包"), false);
            Check("AK16 无扩展名的路径（多半是整目录搬入）一律放行 —— 里面的文件不会有单独事件，筛掉就等于漏掉",
                  Woke(p16, rarRule.Id), "被叫醒=" + Keys(p16));
        }

        // ---------------- 辅助 ----------------

        private static RouteRule NewAkRule(long id, string name, string sourceDir)
        {
            var rule = new RouteRule
            {
                Id = id,
                RuleName = name,
                RuleType = RuleType.Folder,
                SourcePath = sourceDir,
                SourceKind = SourceLocation.Local,
                Status = EnableStatus.Enabled
            };
            rule.Targets.Add(new RouteTarget
            {
                Id = 1,
                RuleId = id,
                TargetName = "AK-目标1",
                TargetPath = Path.Combine(sourceDir, "..", "out"),
                IsExtract = ExtractOption.No,
                KeepArchive = true
            });
            return rule;
        }

        private static IList BuildMatchers(MethodInfo build, List<RouteRule> rules, DateTime day)
        {
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(build.ReturnType));
            foreach (RouteRule r in rules) list.Add(build.Invoke(null, new object[] { r, day }));
            return list;
        }

        private static IDictionary PendingAfter(MethodInfo mark, FieldInfo pendingField, IList matchers,
                                                List<RouteRule> rules, string path, bool deleted)
        {
            TaskRuntime rt = NewRuntime(rules);
            mark.Invoke(rt, new object[] { matchers, path, deleted });
            return (IDictionary)pendingField.GetValue(rt);
        }

        private static bool Woke(IDictionary pending, long ruleId)
        {
            return pending != null && pending.Contains(ruleId);
        }
    }
}
