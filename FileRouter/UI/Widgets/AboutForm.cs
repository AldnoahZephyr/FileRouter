using System;
using System.Drawing;
using System.Windows.Forms;
using FileRouter.Common;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 【关于】弹窗（v2.9.5 从 MessageBox 换成专用窗体）。
    ///
    /// 换掉 MessageBox 的三个理由：
    /// 1. 要在里面放【帮助】按钮 —— MessageBox 只能有系统按钮，塞不下自定义按钮；
    /// 2. 系统消息框的字体 / 间距不受主题控制，和主界面明显不是一套东西；
    /// 3. 产品名 + 版本号 + 图标 + 一句话说明，用消息框排版挤成一坨，不好看。
    ///
    /// **【帮助】按钮的显示规则（需求原话：弹窗时检测根目录下是否存在使用手册，没有就不显示帮助按钮）**：
    /// 由调用方把 <see cref="AppPaths.ManualExists"/> 的结果传进来，false 时**整块不创建**，
    /// 而不是创建后隐藏 —— 隐藏的控件仍会被 UI 自动化枚举到，将来写断言容易误判「按钮还在」。
    ///
    /// 版面（自下而上四段，宽度固定 560）：
    ///   ┌──────────────────────────────────────────┐
    ///   │ [64px 图标]  文件路由系统                  │ 白底头部（96px）
    ///   │              版本 2.9.6.0 · x64           │
    ///   ├──────────────────────────────────────────┤ 1px 分隔线
    ///   │ ┌──────────────────────────────────────┐ │
    ///   │ │ 【主要功能】                          │ │ 灰底 + 白卡片
    ///   │ │ 按照规则任务监控源文件变化，自动转发…   │ │
    ///   │ └──────────────────────────────────────┘ │
    ///   ├──────────────────────────────────────────┤
    ///   │                             [帮助] [关闭] │ 白底页脚（58px）
    ///   └──────────────────────────────────────────┘
    ///
    /// v2.9.6：页脚左侧的「按 F1 也能打开操作手册」提示已删除 —— 用户要求取消 F1，
    /// 打开手册只保留本弹窗的【帮助】按钮。
    /// </summary>
    public class AboutForm : Form
    {
        private const int FormWidth = 560;
        private const int HeaderHeight = 96;
        private const int FooterHeight = 58;
        /// <summary>主体白卡片的高度：按「小节标题 + 一行说明」量出来，再留一点换行余量</summary>
        private const int CardHeight = 104;

        /// <summary>
        /// 点【帮助】时抛给调用方（由主窗体负责真正去打开手册，窗体自身不碰文件）。
        /// ⚠ 名字**不能叫 HelpRequested**：`Control` 自带同名事件（系统帮助键触发），
        /// 覆盖它既报警告 CS0108，也会让「按了帮助键却打开了我们的手册」这种诡异现象有解释空间。
        /// </summary>
        public event EventHandler ManualOpenRequested;

        /// <param name="helpAvailable">
        /// 操作手册是否存在。false ⇒ **不创建**帮助按钮（手册没随包部署时，
        /// 给一个点了必然报错的按钮还不如不给）。
        /// </param>
        public AboutForm(bool helpAvailable)
        {
            UiTheme.ApplyForm(this, "关于", new Size(FormWidth, 286), false);
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(0),
                Margin = new Padding(0),
                BackColor = UiTheme.FormBack
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, HeaderHeight));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, FooterHeight));

            root.Controls.Add(BuildHeader(), 0, 0);
            root.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Border, Margin = new Padding(0) }, 0, 1);
            root.Controls.Add(BuildBody(), 0, 2);

            Button btnClose = UiTheme.CreateButton("关闭", false, 92);
            btnClose.Click += delegate { Close(); };
            root.Controls.Add(BuildFooter(helpAvailable, btnClose), 0, 3);

            // 回车 = 关闭。**不能**让【帮助】成为 AcceptButton：验收脚本按回车关窗，
            // 若回车去开了手册，浏览器会被顶到前台，后续断言全乱。
            AcceptButton = btnClose;
            CancelButton = btnClose;

            Controls.Add(root);
        }

        #region 头部：图标 + 产品名 + 版本

        private Control BuildHeader()
        {
            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.PanelBack,
                Margin = new Padding(0)
            };

            var pic = new PictureBox
            {
                Bounds = new Rectangle(22, 16, 64, 64),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent,
                Image = LargeAppIcon()
            };
            header.Controls.Add(pic);

            var lblName = new Label
            {
                Text = "文件路由系统",
                Font = UiTheme.FontAppName,
                ForeColor = UiTheme.TextPrimary,
                AutoSize = true,
                Location = new Point(102, 20)
            };
            header.Controls.Add(lblName);

            // 版本号显示**完整四段**，与 exe 的文件版本 / 产品版本严格一致
            // （不再截成 vX.Y.Z，避免同一份程序在不同地方显示成两个版本号）
            var lblVersion = new Label
            {
                Text = "版本 v" + AppFingerprint.FileVersion + "　·　x64",
                Font = UiTheme.FontNormal,
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true,
                Location = new Point(104, 58)
            };
            header.Controls.Add(lblVersion);

            return header;
        }

        private static Image LargeAppIcon()
        {
            try
            {
                // 按 64 取一次（ico 里含多尺寸，这里显式要大的），ToBitmap 得到清晰的大图标
                var icon = new Icon(AppIcon.Window, 64, 64);
                return icon.ToBitmap();
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region 主体：白卡片 + 【主要功能】

        private Control BuildBody()
        {
            var body = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.FormBack,
                Padding = new Padding(16, 12, 16, 12),
                Margin = new Padding(0)
            };

            // 外层 1px 浅色边 + 内层白底 = 卡片（WinForms 的 Panel 没有 BorderStyle=细线，常用这个套法）
            var frame = new Panel
            {
                Dock = DockStyle.Top,
                Height = CardHeight,
                BackColor = UiTheme.BorderLight,
                Padding = new Padding(1),
                Margin = new Padding(0)
            };

            var card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.PanelBack,
                Padding = new Padding(18, 14, 18, 12),
                Margin = new Padding(0)
            };

            var stack = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = false,
                BackColor = UiTheme.PanelBack,
                Margin = new Padding(0)
            };

            // ⚠ 验收脚本按「行首是【的小节」来数小节，全窗只能有这一行以【开头
            var lblSection = new Label
            {
                Text = "【主要功能】",
                Font = UiTheme.FontSubTitle,
                ForeColor = UiTheme.Primary,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8)
            };
            stack.Controls.Add(lblSection);

            var lblDesc = new Label
            {
                Text = "按照规则任务监控源文件变化，自动转发至下游目录。",
                Font = UiTheme.FontNormal,
                ForeColor = UiTheme.TextPrimary,
                AutoSize = true,
                MaximumSize = new Size(FormWidth - 100, 0),
                Margin = new Padding(0, 0, 0, 0)
            };
            stack.Controls.Add(lblDesc);

            card.Controls.Add(stack);
            frame.Controls.Add(card);
            body.Controls.Add(frame);
            return body;
        }

        #endregion

        #region 页脚：【帮助】(可选) +【关闭】

        private Control BuildFooter(bool helpAvailable, Button btnClose)
        {
            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.PanelBack,
                Margin = new Padding(0)
            };

            // v2.9.6：左侧原本有一行「按 F1 也能打开操作手册」的灰色小字，随 F1 快捷键一起删掉了。
            // 页脚只留按钮，靠右排；**不要再把任何快捷键写在这里** —— 手册入口只有【帮助】按钮这一条径。

            // 按钮靠右：RightToLeft 的流式布局，**先加的排最右**
            var bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                AutoSize = true,
                Padding = new Padding(0, 15, 16, 0),
                BackColor = UiTheme.PanelBack,
                Margin = new Padding(0)
            };
            bar.Controls.Add(btnClose);

            if (helpAvailable)
            {
                var btnHelp = UiTheme.CreateButton("帮助", true, 92);
                btnHelp.Click += delegate
                {
                    EventHandler handler = ManualOpenRequested;
                    if (handler != null) handler(this, EventArgs.Empty);
                };
                bar.Controls.Add(btnHelp);
            }

            footer.Controls.Add(bar);
            return footer;
        }

        #endregion
    }
}
