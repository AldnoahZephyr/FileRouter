using System;
using System.Windows.Forms;

namespace FileRouter.UI.Widgets
{
    /// <summary>
    /// 可内嵌到主界面标签页中的页面窗体基类。
    ///
    /// 主界面采用「多标签页」形态：主页标签固定且不可关闭，
    /// 远程服务器 / 规则设置 / 任务设置 / 日志查询 / 参数设置 作为**可关闭**标签页与主页并列显示。
    /// 内嵌方式为 TopLevel=false + FormBorderStyle=None + Dock=Fill。
    ///
    /// 页面若存在「关闭前需要确认」的状态（例如参数设置里有未保存的修改），
    /// 重写 <see cref="CanClose"/> 即可 —— 主界面在关闭标签页前会先询问页面本身。
    /// </summary>
    public class HostedPageForm : Form
    {
        /// <summary>
        /// 页面内部请求关闭本页（例如页面自带的【关闭】按钮）。
        /// 宿主订阅后会统一走「关闭标签页」流程，保证未保存校验不会被绕过。
        /// </summary>
        public event Action CloseRequested;

        /// <summary>请求宿主关闭本页；若没有被宿主内嵌，则退化为直接关闭本窗体。</summary>
        protected void RequestClose()
        {
            Action h = CloseRequested;
            if (h != null) h();
            else Close();
        }

        /// <summary>
        /// 宿主关闭本页标签页之前调用；返回 false 表示取消关闭（页面保持打开）。
        /// 基类默认允许关闭。
        /// </summary>
        public virtual bool CanClose()
        {
            return true;
        }
    }
}
