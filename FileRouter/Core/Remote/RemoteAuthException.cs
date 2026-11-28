using System;
using System.IO;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// 远程服务器**认证失败**（v2.8）。
    ///
    /// 单独一个类型是为了和「目录不存在」「网络抖动」区分开：
    /// 只有认证明明是错的，才应该计入 <see cref="RemoteFailureGuard"/> 的失败次数并暂停重试 ——
    /// 否则定时扫描每分钟重试一次错误密码，域账户很快会被策略锁定。
    /// </summary>
    public class RemoteAuthException : IOException
    {
        public RemoteAuthException(string message) : base(message) { }
        public RemoteAuthException(string message, Exception inner) : base(message, inner) { }
    }
}
