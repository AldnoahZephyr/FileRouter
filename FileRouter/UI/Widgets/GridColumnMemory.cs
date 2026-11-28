using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using FileRouter.Models;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 列表「列宽记忆」辅助类（v2.4）。
    ///
    /// 需求：用户手工拖动列头改变列宽后**记住**，下次打开按上次的宽度展示；
    /// **没有手工调过的列仍按默认**。
    ///
    /// 实现要点：
    ///   · 挂载时先还原（<see cref="Apply"/>），之后监听 <c>ColumnWidthChanged</c>，
    ///     防抖 500ms 再写回配置库（拖动时该事件会按像素连续触发，不防抖会疯狂写库）；
    ///   · 记录口径**同时覆盖两种列宽模式**，不依赖「拖动一定会把列踢出 Fill 模式」这个实现细节：
    ///       - 列已脱离 Fill（<c>AutoSizeMode = None</c>）→ 记固定像素宽（<c>N:宽度</c>）；
    ///       - 列仍在 Fill 体系内 → 只记 <c>FillWeight</c>（<c>F:权重</c>）。
    ///     后者还顺带解决了一个污染问题：**窗口缩放**会让 Fill 列的像素宽变化、从而触发
    ///     <c>ColumnWidthChanged</c>，但 FillWeight 不变，所以记下来的值与之前一致，不会把
    ///     「窗口变大变小」误当成「用户调过列宽」。
    ///   · 列可能还没创建就挂载（各窗体都是先 <c>StyleGrid</c>、后 <c>Columns.Add</c>），
    ///     所以除了立即尝试还原一次，还会在句柄创建后（此时列必已就绪）再还原一次。
    ///   · 存储走配置库的键值表（<c>AppSetting</c>），键名见
    ///     <see cref="SettingKeys.GridColumnsKeyPrefix"/>。
    /// </summary>
    public static class GridColumnMemory
    {
        /// <summary>拖动结束到写库之间的静默时长（防抖）</summary>
        private const int SaveDelayMs = 500;

        /// <summary>
        /// 存储后端。默认写进配置库的键值表（<c>AppSetting</c>，键名带
        /// <see cref="SettingKeys.GridColumnsKeyPrefix"/> 前缀）；
        /// 验收工程（tools/_e2e，刻意不初始化数据库）可换成内存实现，
        /// 这样「保存 → 还原」这条链路能被完整跑一遍。
        /// </summary>
        private static IGridColumnStore _store = new AppSettingColumnStore();

        /// <summary>替换存储后端（**仅验收用**；传 null 恢复默认的配置库后端）</summary>
        public static void UseStore(IGridColumnStore store)
        {
            _store = store ?? new AppSettingColumnStore();
        }

        /// <summary>正在还原中的网格：还原过程本身会触发列宽变化，不要把它再写回去</summary>
        private static readonly HashSet<DataGridView> Applying = new HashSet<DataGridView>();

        /// <summary>每个网格一个防抖计时器</summary>
        private static readonly Dictionary<DataGridView, Timer> Timers = new Dictionary<DataGridView, Timer>();

        /// <summary>每个网格对应的记忆标识（收尾补写时要用）</summary>
        private static readonly Dictionary<DataGridView, string> Keys = new Dictionary<DataGridView, string>();

        /// <summary>
        /// 给列表挂上「列宽记忆」。
        /// </summary>
        /// <param name="grid">目标列表</param>
        /// <param name="key">稳定且唯一的标识（如 <c>RuleList</c>）。换掉它等于清空该列表的记忆</param>
        public static void Attach(DataGridView grid, string key)
        {
            if (grid == null || string.IsNullOrWhiteSpace(key)) return;

            Keys[grid] = key;

            if (grid.Columns.Count > 0) Apply(grid, key);
            grid.HandleCreated += delegate { Apply(grid, key); };

            grid.ColumnWidthChanged += delegate { ScheduleSave(grid, key); };
            grid.Disposed += delegate
            {
                StopTimer(grid);
                // 拖完不到 500ms 就关窗体：防抖里那次还没落库，销毁前补写一次
                if (!Applying.Contains(grid)) { try { Save(grid, key); } catch { } }
                Keys.Remove(grid);
                Applying.Remove(grid);
            };
        }

        /// <summary>
        /// 立刻把待写入的列宽落库，不等防抖计时器。
        /// 收尾（关窗体 / 藏起列表）时调一下，免得「拖完马上关窗口」丢掉最后一次调整。
        /// </summary>
        public static void Flush(DataGridView grid)
        {
            if (grid == null || grid.IsDisposed) return;

            string key;
            if (!Keys.TryGetValue(grid, out key)) return;

            StopTimer(grid);
            if (Applying.Contains(grid)) return;
            try { Save(grid, key); } catch { /* 写失败忽略 */ }
        }

        private static void StopTimer(DataGridView grid)
        {
            Timer t;
            if (Timers.TryGetValue(grid, out t))
            {
                try { t.Stop(); t.Dispose(); } catch { }
                Timers.Remove(grid);
            }
        }

        // ---------------------------------- 还原 ----------------------------------

        private static void Apply(DataGridView grid, string key)
        {
            if (grid == null || grid.IsDisposed || grid.Columns.Count == 0) return;
            if (!Applying.Add(grid)) return;      // 防重入

            try
            {
                string raw = _store.Read(key);
                if (string.IsNullOrEmpty(raw)) return;

                Dictionary<string, string> map = Parse(raw);
                foreach (DataGridViewColumn col in grid.Columns)
                {
                    if (col == null || string.IsNullOrWhiteSpace(col.Name)) continue;

                    string spec;
                    if (!map.TryGetValue(col.Name, out spec)) continue;   // 没记录 = 用户没调过 → 保持默认

                    int colon = spec.IndexOf(':');
                    if (colon <= 0) continue;

                    float num;
                    if (!float.TryParse(spec.Substring(colon + 1), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out num) || num <= 0) continue;

                    if (spec.Substring(0, colon) == "N")
                    {
                        // 用户拖过这一列：脱离 Fill，固定成他调出来的像素宽
                        col.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                        col.Width = (int)Math.Round(num);
                    }
                    else
                    {
                        // 用户在 Fill 体系内调过比例：还原权重
                        col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                        col.FillWeight = num;
                    }
                }
            }
            catch
            {
                // 记忆只是锦上添花：读失败就当没记过，绝不影响列表本身
            }
            finally
            {
                Applying.Remove(grid);
            }
        }

        // ---------------------------------- 保存 ----------------------------------

        private static void ScheduleSave(DataGridView grid, string key)
        {
            if (grid == null || grid.IsDisposed || Applying.Contains(grid)) return;

            Timer t;
            if (!Timers.TryGetValue(grid, out t))
            {
                t = new Timer { Interval = SaveDelayMs };
                t.Tick += delegate
                {
                    t.Stop();
                    try { Save(grid, key); } catch { /* 写失败忽略 */ }
                };
                Timers[grid] = t;
            }
            t.Stop();      // 重新计时：拖动过程中反复触发也不会中途写库
            t.Start();
        }

        private static void Save(DataGridView grid, string key)
        {
            if (grid == null || grid.IsDisposed || grid.Columns.Count == 0) return;

            var sb = new StringBuilder();
            foreach (DataGridViewColumn col in grid.Columns)
            {
                if (col == null || string.IsNullOrWhiteSpace(col.Name)) continue;

                string spec = col.AutoSizeMode == DataGridViewAutoSizeColumnMode.None
                    ? "N:" + col.Width.ToString(CultureInfo.InvariantCulture)
                    : "F:" + col.FillWeight.ToString("0.##", CultureInfo.InvariantCulture);

                if (sb.Length > 0) sb.Append(';');
                sb.Append(col.Name).Append('=').Append(spec);
            }
            _store.Write(key, sb.ToString());
        }

        // --------------------------------- 解析 -----------------------------------

        private static Dictionary<string, string> Parse(string raw)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(raw)) return map;

            foreach (string part in raw.Split(';'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                map[part.Substring(0, eq)] = part.Substring(eq + 1);
            }
            return map;
        }
    }

    /// <summary>
    /// 「列宽记忆」的存储后端（v2.4）。
    /// 默认实现写进配置库的键值表；验收工程可换成内存实现，
    /// 这样「保存 → 还原」这条链路能被完整跑一遍。
    /// </summary>
    public interface IGridColumnStore
    {
        /// <summary>读一条记忆；没有则返回 null / 空串</summary>
        string Read(string key);

        /// <summary>写一条记忆</summary>
        void Write(string key, string value);
    }

    /// <summary>
    /// 默认后端：配置库（<c>AppSetting</c>）键值表。
    /// 真实键名 = <see cref="SettingKeys.GridColumnsKeyPrefix"/> + 列表标识。
    /// 数据库尚未初始化时读写一律是空操作 —— 列宽记忆只是锦上添花，
    /// 绝不能因为「库没起来」而影响界面。
    /// </summary>
    internal sealed class AppSettingColumnStore : IGridColumnStore
    {
        public string Read(string key)
        {
            if (!AppServices.Initialized || AppServices.SettingRepository == null) return null;
            return AppServices.SettingRepository.Get(SettingKeys.GridColumnsKeyPrefix + key, string.Empty);
        }

        public void Write(string key, string value)
        {
            if (!AppServices.Initialized || AppServices.SettingRepository == null) return;
            AppServices.SettingRepository.Set(SettingKeys.GridColumnsKeyPrefix + key, value);
        }
    }
}
