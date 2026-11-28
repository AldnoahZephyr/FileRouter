using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FileRouter.Common
{
    /// <summary>
    /// 程序图标（原始素材为项目内置的原创图标 Assets\FileRouter.ico，无第三方素材）：
    ///   Window —— 窗体标题栏左上角 / 任务栏 / Alt+Tab（图标内含全部尺寸，系统按需选取）
    ///   Tray   —— 系统托盘（按系统小图标尺寸选取）
    ///
    /// 加载顺序：内嵌资源 → 运行期按同款图形绘制。
    /// 图标固定内置于程序中，不依赖任何外部文件，发布包中无需附带图标目录。
    /// </summary>
    public static class AppIcon
    {
        private const string ResourceName = "FileRouter.Assets.FileRouter.ico";

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr handle);

        private static readonly object Sync = new object();
        private static Icon _window;
        private static Icon _tray;

        /// <summary>窗体/任务栏图标</summary>
        public static Icon Window
        {
            get { EnsureLoaded(); return _window; }
        }

        /// <summary>托盘图标</summary>
        public static Icon Tray
        {
            get { EnsureLoaded(); return _tray; }
        }

        private static void EnsureLoaded()
        {
            if (_window != null && _tray != null) return;
            lock (Sync)
            {
                if (_window != null && _tray != null) return;

                try
                {
                    using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
                    {
                        if (stream != null)
                        {
                            _window = new Icon(stream);
                            stream.Position = 0;
                            _tray = new Icon(stream, SystemInformation.SmallIconSize);
                        }
                    }
                }
                catch
                {
                    _window = null;
                    _tray = null;
                }

                if (_window == null) _window = DrawFallback(32);
                if (_tray == null) _tray = DrawFallback(Math.Max(16, SystemInformation.SmallIconSize.Width));
            }
        }

        #region 兜底绘制（与 ico 同款图形：圆角方徽标 + 源节点分流箭头）

        /// <summary>运行期绘制同款图标（仅在资源缺失时使用）</summary>
        private static Icon DrawFallback(int size)
        {
            Icon result = null;
            using (var bmp = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    float n = size;

                    // 圆角方 + 蓝青渐变
                    using (var path = RoundedRect(0.03f * n, 0.03f * n, 0.94f * n, 0.94f * n, 0.235f * n))
                    using (var brush = new LinearGradientBrush(
                        new RectangleF(0, 0, n, n),
                        Color.FromArgb(27, 106, 232), Color.FromArgb(11, 158, 166), 45f))
                    {
                        g.FillPath(brush, path);
                    }

                    float stroke = 0.09f * n;
                    using (var pen = new Pen(Color.White, stroke))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        var node = new PointF(0.255f * n, 0.5f * n);
                        var hub = new PointF(0.5f * n, 0.5f * n);

                        using (var b = new SolidBrush(Color.White))
                        {
                            float r = 0.125f * n;
                            g.FillEllipse(b, node.X - r, node.Y - r, r * 2, r * 2);
                        }
                        g.DrawLine(pen, node, hub);

                        foreach (float sy in new[] { -1f, 1f })
                        {
                            var end = new PointF(0.665f * n, (0.5f + sy * 0.175f) * n);
                            g.DrawLine(pen, hub, end);
                            float dx = end.X - hub.X, dy = end.Y - hub.Y;
                            float len = (float)Math.Sqrt(dx * dx + dy * dy);
                            float ux = dx / len, uy = dy / len;
                            float al = 0.19f * n;
                            var tip = new PointF(end.X + ux * al, end.Y + uy * al);
                            var p1 = new PointF(end.X - uy * 0.105f * n, end.Y + ux * 0.105f * n);
                            var p2 = new PointF(end.X + uy * 0.105f * n, end.Y - ux * 0.105f * n);
                            using (var b = new SolidBrush(Color.White))
                            {
                                g.FillPolygon(b, new[] { tip, p1, p2 });
                            }
                        }
                    }
                }

                IntPtr handle = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(handle))
                    {
                        result = (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
            return result;
        }

        private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            float d = r * 2;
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
