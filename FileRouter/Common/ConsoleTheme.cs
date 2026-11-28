using System;
using System.Collections.Generic;
using System.Drawing;

namespace FileRouter.Common
{
    /// <summary>控制台配色方案</summary>
    public sealed class ConsoleTheme
    {
        public string Key { get; private set; }
        public string Name { get; private set; }
        /// <summary>背景色</summary>
        public Color Back { get; private set; }
        /// <summary>常规日志文字颜色</summary>
        public Color Fore { get; private set; }
        /// <summary>警告级别颜色</summary>
        public Color Warn { get; private set; }
        /// <summary>错误级别颜色</summary>
        public Color Error { get; private set; }
        /// <summary>选中文本背景色</summary>
        public Color Selection { get; private set; }

        public ConsoleTheme(string key, string name, Color back, Color fore, Color warn, Color error, Color selection)
        {
            Key = key;
            Name = name;
            Back = back;
            Fore = fore;
            Warn = warn;
            Error = error;
            Selection = selection;
        }
    }

    /// <summary>
    /// 控制台配色方案集合（主界面【控制台】的显示配色，可在
    /// 【参数设置 - 日志设置】中自由切换，保存在配置表里）。
    /// </summary>
    public static class ConsoleThemes
    {
        public const string DefaultKey = "dark";

        private static readonly List<ConsoleTheme> _all = new List<ConsoleTheme>
        {
            new ConsoleTheme("dark",     "深空灰（默认）", Color.FromArgb(28, 32, 38),    Color.FromArgb(214, 220, 228), Color.FromArgb(229, 181, 103), Color.FromArgb(255, 107, 107), Color.FromArgb(58, 74, 94)),
            new ConsoleTheme("black",    "经典黑",         Color.FromArgb(0, 0, 0),        Color.FromArgb(200, 200, 200), Color.FromArgb(255, 209, 102), Color.FromArgb(255, 85, 85),  Color.FromArgb(56, 56, 56)),
            new ConsoleTheme("midnight", "午夜蓝",         Color.FromArgb(11, 25, 41),     Color.FromArgb(159, 198, 232), Color.FromArgb(255, 196, 107), Color.FromArgb(255, 123, 114), Color.FromArgb(30, 62, 96)),
            new ConsoleTheme("matrix",   "终端绿",         Color.FromArgb(4, 23, 11),      Color.FromArgb(107, 224, 138), Color.FromArgb(232, 212, 77),  Color.FromArgb(255, 107, 107), Color.FromArgb(20, 70, 40)),
            new ConsoleTheme("ink",      "青墨",           Color.FromArgb(14, 36, 39),     Color.FromArgb(169, 229, 216), Color.FromArgb(242, 208, 107), Color.FromArgb(255, 128, 128), Color.FromArgb(28, 74, 76)),
            new ConsoleTheme("purple",   "紫夜",           Color.FromArgb(27, 23, 48),     Color.FromArgb(207, 196, 245), Color.FromArgb(240, 198, 116), Color.FromArgb(255, 122, 144), Color.FromArgb(58, 50, 100)),
            new ConsoleTheme("light",    "浅灰白",         Color.FromArgb(255, 255, 255),  Color.FromArgb(36, 41, 46),    Color.FromArgb(178, 106, 0),   Color.FromArgb(198, 40, 40),   Color.FromArgb(221, 235, 251)),
            new ConsoleTheme("paper",    "羊皮纸",         Color.FromArgb(251, 247, 236),  Color.FromArgb(59, 59, 59),    Color.FromArgb(138, 90, 0),    Color.FromArgb(179, 38, 30),   Color.FromArgb(238, 224, 190))
        };

        private static ConsoleTheme _current = _all[0];

        /// <summary>配色切换后触发（供主界面实时刷新控制台）</summary>
        public static event Action Changed;

        /// <summary>全部可选配色</summary>
        public static IList<ConsoleTheme> All
        {
            get { return _all; }
        }

        /// <summary>当前配色</summary>
        public static ConsoleTheme Current
        {
            get { return _current; }
        }

        /// <summary>按 Key 获取配色（找不到返回默认配色）</summary>
        public static ConsoleTheme Get(string key)
        {
            if (!string.IsNullOrEmpty(key))
            {
                foreach (ConsoleTheme t in _all)
                {
                    if (string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase)) return t;
                }
            }
            return _all[0];
        }

        /// <summary>当前配色在列表中的序号</summary>
        public static int IndexOf(string key)
        {
            for (int i = 0; i < _all.Count; i++)
            {
                if (string.Equals(_all[i].Key, key, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }

        /// <summary>切换配色</summary>
        public static void SetCurrent(string key)
        {
            ConsoleTheme t = Get(key);
            if (ReferenceEquals(t, _current)) return;
            _current = t;
            var h = Changed;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }
    }
}
