using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace FileRouter.Common
{
    /// <summary>
    /// 按钮图标工厂：全部由程序**运行期自绘**，不读取任何外部图片文件，
    /// 因此发布包中不再需要 Icons 目录，使用者也不需要维护图标文件。
    ///
    ///   · <see cref="MonitorStart(int,Color)"/> —— 开始监控：实心播放三角
    ///   · <see cref="MonitorStop(int,Color)"/>  —— 停止监控：圆角方块
    ///
    /// 颜色由调用方传入（跟随按钮当前状态的文字色），这样按钮底色变深/变浅时
    /// 图标始终清晰可辨 —— 例如浅琥珀底就用深琥珀图标，实心蓝底就用白色图标。
    /// 绘制结果按「图形 + 尺寸 + 颜色」缓存，切换监控状态时不会重复绘制。
    /// </summary>
    public static class IconAssets
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Image> Cache = new Dictionary<string, Image>();

        /// <summary>「开始监控」图标（默认白色，用于实心深色按钮）</summary>
        public static Image MonitorStart(int size)
        {
            return MonitorStart(size, Color.White);
        }

        /// <summary>「开始监控」图标</summary>
        public static Image MonitorStart(int size, Color color)
        {
            return GetOrCreate("start|" + size + "|" + color.ToArgb(),
                delegate { return DrawStart(size, color); });
        }

        /// <summary>「停止监控」图标（默认白色，用于实心深色按钮）</summary>
        public static Image MonitorStop(int size)
        {
            return MonitorStop(size, Color.White);
        }

        /// <summary>「停止监控」图标</summary>
        public static Image MonitorStop(int size, Color color)
        {
            return GetOrCreate("stop|" + size + "|" + color.ToArgb(),
                delegate { return DrawStop(size, color); });
        }

        private static Image GetOrCreate(string key, Func<Image> factory)
        {
            lock (Sync)
            {
                Image img;
                if (Cache.TryGetValue(key, out img)) return img;
                img = factory();
                Cache[key] = img;
                return img;
            }
        }

        #region 绘制

        /// <summary>
        /// 图标在画布内的整体上移量（像素）。
        ///
        /// 为什么需要它：强调按钮用的是 WinForms 标准的
        /// `TextImageRelation.ImageBeforeText` 版式，它把图标按**文字行框**排版，
        /// 而中文行框底部留了 descender 空间，结果图标会比文字的视觉中心低约 2px
        /// （实测：18px 图标中心 y=18.0，文字中心 y=16.0，按钮几何中心 16.5）。
        /// 直接把图形在画布内上移这个量，就能让两者共用同一条垂直中心线 ——
        /// 比改成整按钮自绘（要自己处理 hover/pressed/禁用态）改动小得多，也更稳。
        /// </summary>
        private const float BaselineLift = 2f;

        /// <summary>播放三角（三个顶点补圆角，边角不会显得尖锐）</summary>
        private static Image DrawStart(int size, Color color)
        {
            var bmp = NewCanvas(size);
            using (Graphics g = Graphics.FromImage(bmp))
            using (var brush = new SolidBrush(color))
            {
                float n = size;
                var p = new[]
                {
                    new PointF(0.30f * n, 0.185f * n - BaselineLift),
                    new PointF(0.30f * n, 0.815f * n - BaselineLift),
                    new PointF(0.815f * n, 0.500f * n - BaselineLift)
                };
                g.FillPolygon(brush, p);

                // 顶点补圆：把三角形三个角磨圆，视觉上更柔和
                float r = 0.085f * n;
                foreach (PointF v in p)
                {
                    g.FillEllipse(brush, v.X - r, v.Y - r, r * 2, r * 2);
                }
            }
            return bmp;
        }

        /// <summary>圆角方块（停止）</summary>
        private static Image DrawStop(int size, Color color)
        {
            var bmp = NewCanvas(size);
            using (Graphics g = Graphics.FromImage(bmp))
            using (var brush = new SolidBrush(color))
            {
                float n = size;
                float w = 0.59f * n;
                float x = (n - w) / 2f;
                using (GraphicsPath path = RoundedRect(x, x - BaselineLift, w, w, 0.17f * n))
                {
                    g.FillPath(brush, path);
                }
            }
            return bmp;
        }

        private static Bitmap NewCanvas(int size)
        {
            if (size < 8) size = 8;
            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
            }
            return bmp;
        }

        private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            float d = r * 2;
            if (d > w) d = w;
            if (d > h) d = h;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        #endregion
    }
}
