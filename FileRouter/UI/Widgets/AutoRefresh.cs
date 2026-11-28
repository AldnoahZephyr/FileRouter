using System;
using System.Windows.Forms;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 查询条件变化后自动刷新列表的辅助类。
    /// 所有条件控件统一走防抖（默认 300ms），避免在文本框里每敲一个字符就查一次库。
    /// </summary>
    public sealed class AutoRefresh : IDisposable
    {
        private readonly Timer _timer = new Timer();
        private readonly Action _action;
        private bool _disposed;

        public AutoRefresh(Action action, int delayMs = 300)
        {
            _action = action;
            _timer.Interval = delayMs < 50 ? 50 : delayMs;
            _timer.Tick += delegate
            {
                _timer.Stop();
                Fire();
            };
        }

        /// <summary>刷新期间置为 true，可避免程序内部赋值触发查询</summary>
        public bool Suspended { get; set; }

        /// <summary>绑定任意条件控件（自动识别类型并挂接合适的事件）</summary>
        public void Bind(params Control[] controls)
        {
            if (controls == null) return;
            foreach (Control c in controls)
            {
                if (c == null) continue;

                var combo = c as ComboBox;
                if (combo != null)
                {
                    combo.SelectedIndexChanged += delegate { Debounce(); };
                    combo.TextChanged += delegate { Debounce(); };
                    continue;
                }

                var dtp = c as DateTimePicker;
                if (dtp != null)
                {
                    dtp.ValueChanged += delegate { Debounce(); };
                    continue;
                }

                var num = c as NumericUpDown;
                if (num != null)
                {
                    num.ValueChanged += delegate { Debounce(); };
                    continue;
                }

                var tb = c as TextBoxBase;
                if (tb != null)
                {
                    tb.TextChanged += delegate { Debounce(); };
                    continue;
                }

                if (c is CheckBox)
                {
                    ((CheckBox)c).CheckedChanged += delegate { Debounce(); };
                }
            }
        }

        /// <summary>立即触发一次（用于重置按钮等场景）</summary>
        public void Trigger()
        {
            _timer.Stop();
            Fire();
        }

        private void Debounce()
        {
            if (_disposed || Suspended) return;
            _timer.Stop();
            _timer.Start();
        }

        private void Fire()
        {
            if (_disposed || Suspended || _action == null) return;
            try { _action(); } catch { }
        }

        public void Dispose()
        {
            _disposed = true;
            _timer.Stop();
            _timer.Dispose();
        }
    }
}
