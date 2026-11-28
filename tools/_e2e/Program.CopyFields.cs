using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using FileRouter.Common;
using FileRouter.Core;
using FileRouter.Models;

namespace FileRouterE2E
{
    /// <summary>
    /// 场景 AA（v2.9.2 补）：**「复制 / 导出」这类逐字段搬运的路径必须带出全部字段**。
    ///
    /// 起因：v2.9 给任务加了「日历」，但 `TaskListForm.CopyTaskFields` 是手写逐字段赋值，
    /// 没跟着加 → 复制出来的任务永远变成「交易所」。
    ///
    /// 这类 bug 的特点是**不报错、不崩、只是值不对**，靠人眼很难发现，
    /// 所以这里用**反射**兜住：遍历 `MonitorTask` 的全部可写属性，
    /// 给源任务每项塞一个「与构造函数默认值不同」的哨兵值，再逐项比对副本。
    /// **以后 MonitorTask 再加字段，只要 CopyTaskFields 忘了同步，AA1 立刻红。**
    ///
    /// 白名单只有两项，且数量被 AA1c 钉死 —— 防止有人把漏掉的字段塞进白名单来「修好」测试。
    /// </summary>
    internal static partial class Program
    {
        private static void CaseAA_CopyTaskFields()
        {
            Console.WriteLine("---- 场景 AA：复制任务 / 配置导出必须带出全部字段（v2.9.2）----");

            MethodInfo copyFields = typeof(FileRouter.UI.TaskListForm).GetMethod(
                "CopyTaskFields", BindingFlags.NonPublic | BindingFlags.Static);
            if (copyFields == null)
            {
                Check("AA0 反射到 TaskListForm.CopyTaskFields（private static）", false, "方法不存在或签名变了");
                return;
            }
            Check("AA0 反射到 TaskListForm.CopyTaskFields（private static）", true);

            // ---------------- ① 哨兵值：每项都取「与构造函数默认值不同」的值 ----------------
            MonitorTask src = new MonitorTask
            {
                Id = 987654,
                TaskName = "AA-复制源任务",
                Remark = "AA 备注",
                GroupName = "AA 分组",
                PeriodType = PeriodType.Month,
                DayMode = DayMode.Workday,
                WeekOptionCodes = new List<int> { 1, 3, 5 },
                MonthOptionCodes = new List<int> { 2, 4 },
                StartTime = new TimeSpan(8, 15, 30),
                EndTime = new TimeSpan(19, 45, 0),
                MonitorMode = MonitorMode.Interval,
                IntervalSeconds = 137,
                Status = EnableStatus.Disabled,
                AutoRunOnStart = false,
                AutoRunOnEnd = false,
                BusinessDateOffset = -3,
                BusinessDateOffsetMode = BusinessDateOffsetMode.TradingDay,
                CalendarKind = CalendarKind.Interbank,
                RuleIds = new List<long> { 11, 22 }
            };

            MonitorTask copy = new MonitorTask { Id = 0, TaskName = "AA-复制源任务_副本" };
            copyFields.Invoke(null, new object[] { src, copy });

            // ---------------- ② 逐字段比对（白名单只有 Id / TaskName） ----------------
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "Id", "TaskName" };
            PropertyInfo[] props = typeof(MonitorTask).GetProperties(BindingFlags.Public | BindingFlags.Instance);

            int compared = 0;
            var missing = new List<string>();
            foreach (PropertyInfo p in props)
            {
                if (!p.CanRead || !p.CanWrite) continue;   // CalendarText / IsSingleShot 等派生只读属性跳过
                compared++;
                if (allowed.Contains(p.Name)) continue;
                object a = p.GetValue(src, null);
                object b = p.GetValue(copy, null);
                if (!ValueEquals(a, b))
                {
                    missing.Add(string.Format("{0}（源={1}，副本={2}）", p.Name, Describe(a), Describe(b)));
                }
            }

            Check(string.Format("AA1 MonitorTask 全部 {0} 个可写字段都被 CopyTaskFields 带出（漏一个即失败）", compared),
                  missing.Count == 0, string.Join("；", missing.ToArray()));

            Check("AA1b CopyTaskFields 不碰 Id / TaskName（副本的 Id 归零、名称另取，由 BuildCopy 决定）",
                  copy.Id == 0 && copy.TaskName == "AA-复制源任务_副本",
                  string.Format("Id={0}，TaskName={1}（源={2}/{3}）",
                                copy.Id, copy.TaskName, src.Id, src.TaskName));

            Check("AA1c 白名单只有 Id / TaskName 两项（防止把漏掉的字段塞进白名单绕过本条）",
                  allowed.Count == 2, "白名单：" + string.Join(",", new List<string>(allowed).ToArray()));

            // BuildCopy 依赖数据库（生成不重名的副本名），这里跑不起来，只确认它还在 ——
            // 它一旦改名/被替换，CopyTaskFields 就可能变成「没人调用的孤儿」，护栏就失效了。
            Check("AA1d BuildCopy 仍在（复制任务的实际入口，字段搬运交给 CopyTaskFields）",
                  typeof(FileRouter.UI.TaskListForm).GetMethod("BuildCopy",
                      BindingFlags.NonPublic | BindingFlags.Static) != null);

            // ---------------- ③ 本次事故的原始点：日历 ----------------
            Check("AA2 源任务用「银行间」日历，复制出来的副本仍是「银行间」",
                  copy.CalendarKind == CalendarKind.Interbank,
                  "副本 = " + EnumText.CalendarKindText(copy.CalendarKind));

            Check("AA2b 副本是独立对象，改副本不影响源任务",
                  !ReferenceEquals(src, copy) && !ReferenceEquals(src.RuleIds, copy.RuleIds));
        }

        /// <summary>
        /// 场景 AB（v2.9.4）：**复制规则的字段搬运也要被反射盯住**。
        ///
        /// 场景 AA 只盯了任务侧；规则侧 `RuleListForm.BuildCopy` 一直是手写清单，
        /// 而 v2.8 加 `SourceKind` / `RemoteServerId` 时正是靠人手记得才没漏 —— 这种「靠记得」
        /// 就是 v2.9.3 翻车的根因。这里把规则侧也接进同一套护栏。
        ///
        /// 白名单四项：Id / RuleName（副本自己决定）＋ CreateTime / UpdateTime（插入时由仓储重写）。
        /// </summary>
        private static void CaseAB_CopyRuleFields()
        {
            Console.WriteLine("---- 场景 AB：复制规则必须带出全部字段（v2.9.4）----");

            MethodInfo copyFields = typeof(FileRouter.UI.RuleListForm).GetMethod(
                "CopyRuleFields", BindingFlags.NonPublic | BindingFlags.Static);
            if (copyFields == null)
            {
                Check("AB0 反射到 RuleListForm.CopyRuleFields（private static）", false, "方法不存在或签名变了");
                return;
            }
            Check("AB0 反射到 RuleListForm.CopyRuleFields（private static）", true);

            // ---------------- ① 哨兵值：每项都取「与默认值不同」的值 ----------------
            var src = new RouteRule
            {
                Id = 987654,
                Category1 = "AB-一级分类",
                Category2 = "AB-二级分类",
                RuleName = "AB-复制源规则",
                Remark = "AB 备注",
                RuleType = RuleType.Folder,
                SourcePath = @"D:\AB\源目录",
                SourceKind = SourceLocation.Remote,
                RemoteServerId = 4321,
                RemoteServerName = "AB-FTP",
                Status = EnableStatus.Disabled
            };
            src.FileItems.Add(new RuleFileItem { FileName = "*.csv", KeepSource = true });
            src.FileItems.Add(new RuleFileItem { FileName = "*.xlsx", KeepSource = false });

            var target = new RouteTarget
            {
                TargetName = "AB-目标一",
                TargetPath = @"D:\AB\目标目录",
                IsExtract = ExtractOption.Yes,
                KeepArchive = false,
                FilterMode = TargetFilterMode.Include,
                SortIndex = 3
            };
            target.ExcludeItems.Add(new TargetExcludeItem { FileName = "~$*.xlsx" });
            src.Targets.Add(target);

            var copy = new RouteRule { Id = 0, RuleName = "AB-复制源规则_副本" };
            copyFields.Invoke(null, new object[] { src, copy });

            // ---------------- ② 逐字段比对（标量 + 两个集合都做深比对） ----------------
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "Id", "RuleName",          // 副本自己决定
                "CreateTime", "UpdateTime" // 插入时由仓储重写，不该从源规则搬
            };
            PropertyInfo[] props = typeof(RouteRule).GetProperties(BindingFlags.Public | BindingFlags.Instance);

            int compared = 0;
            var missing = new List<string>();
            foreach (PropertyInfo p in props)
            {
                if (!p.CanRead || !p.CanWrite) continue;    // IsRemote / SourceLocationText 等派生属性跳过
                compared++;
                if (allowed.Contains(p.Name)) continue;
                object a = p.GetValue(src, null);
                object b = p.GetValue(copy, null);
                // 集合里装的是对象（RuleFileItem / RouteTarget），Equals 是引用比较，
                // 必须先摊平成「结构签名」再比，否则深拷贝也会判成不相等。
                string sa = Signature(a, 6), sb = Signature(b, 6);
                if (sa != sb)
                {
                    missing.Add(string.Format("{0}（源={1}，副本={2}）", p.Name, sa, sb));
                }
            }

            Check(string.Format("AB1 RouteRule 全部 {0} 个可写字段都被 CopyRuleFields 带出（漏一个即失败）", compared),
                  missing.Count == 0, string.Join("；", missing.ToArray()));

            Check("AB1b CopyRuleFields 不碰 Id / RuleName（副本 Id 归零、名称另取，由 BuildCopy 决定）",
                  copy.Id == 0 && copy.RuleName == "AB-复制源规则_副本",
                  string.Format("Id={0}，RuleName={1}（源={2}/{3}）",
                                copy.Id, copy.RuleName, src.Id, src.RuleName));

            Check("AB1c 白名单只有 Id / RuleName / CreateTime / UpdateTime 四项",
                  allowed.Count == 4, "白名单：" + string.Join(",", new List<string>(allowed).ToArray()));

            Check("AB1d BuildCopy 仍在（复制规则的实际入口，字段搬运交给 CopyRuleFields）",
                  typeof(FileRouter.UI.RuleListForm).GetMethod("BuildCopy",
                      BindingFlags.NonPublic | BindingFlags.Static) != null);

            // ---------------- ③ 历史上真出过事的点：远程源字段 ----------------
            Check("AB2 源规则是「远程服务器」规则，复制出来仍是远程（不会退化成本地路径）",
                  copy.SourceKind == SourceLocation.Remote && copy.RemoteServerId == 4321
                  && copy.RemoteServerName == "AB-FTP",
                  string.Format("副本：{0} / 服务器 Id={1} / 名称={2}",
                                copy.SourceKind, copy.RemoteServerId, copy.RemoteServerName));

            Check("AB2b 目标与筛选项是深拷贝：改副本的路径不会影响源规则",
                  !ReferenceEquals(src.Targets, copy.Targets)
                  && !ReferenceEquals(src.Targets[0], copy.Targets[0])
                  && !ReferenceEquals(src.Targets[0].ExcludeItems, copy.Targets[0].ExcludeItems)
                  && !ReferenceEquals(src.FileItems, copy.FileItems));
        }

        /// <summary>
        /// 把任意值摊平成「结构签名」用于比较：
        /// 集合按元素递归、对象按可读属性递归、标量直接取值。
        /// 用于「对象集合的深比对」——`List&lt;RouteTarget&gt;` 的 Equals 是引用比较，直接用会误报。
        /// </summary>
        private static string Signature(object v, int depth)
        {
            if (v == null) return "null";
            if (v is string) return "\"" + v + "\"";
            IEnumerable e = v as IEnumerable;
            if (e != null)
            {
                var parts = new List<string>();
                foreach (object o in e) parts.Add(Signature(o, depth - 1));
                return "[" + string.Join(",", parts.ToArray()) + "]";
            }
            Type t = v.GetType();
            if (t.IsPrimitive || t.IsEnum || v is DateTime || v is decimal) return Convert.ToString(v);
            if (depth <= 0) return t.Name;
            var sb = new List<string>();
            foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                sb.Add(p.Name + "=" + Signature(p.GetValue(v, null), depth - 1));
            }
            return t.Name + "{" + string.Join(",", sb.ToArray()) + "}";
        }

        /// <summary>值比较：集合按元素逐个比（List 的 Equals 是引用比较，会误报）。</summary>
        private static bool ValueEquals(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            IEnumerable ea = a as IEnumerable, eb = b as IEnumerable;
            if (ea != null && eb != null && !(a is string))
            {
                IEnumerator ia = ea.GetEnumerator(), ib = eb.GetEnumerator();
                while (true)
                {
                    bool ha = ia.MoveNext(), hb = ib.MoveNext();
                    if (ha != hb) return false;
                    if (!ha) return true;
                    if (!object.Equals(ia.Current, ib.Current)) return false;
                }
            }
            return a.Equals(b);
        }

        private static string Describe(object v)
        {
            if (v == null) return "null";
            IEnumerable e = v as IEnumerable;
            if (e != null && !(v is string))
            {
                var parts = new List<string>();
                foreach (object o in e) parts.Add(Convert.ToString(o));
                return "[" + string.Join(",", parts.ToArray()) + "]";
            }
            return Convert.ToString(v);
        }
    }
}
