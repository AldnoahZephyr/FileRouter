using System;
using System.Collections.Concurrent;
using FileRouter.Core.Logging;

namespace FileRouter.Core.Remote
{
    /// <summary>
    /// 远程服务器「认证失败」的退避闸门（v2.8）。
    ///
    /// 为什么必须有它：定时扫描按间隔反复重试，一旦密码错了（或服务器上改了密码），
    /// 就是**每分钟一次登录失败**。域账户默认 5 次失败锁定 30 分钟，
    /// 而扫描会一直撞下去 —— 账号被永久锁在「锁定 → 解锁 → 又锁」的循环里。
    ///
    /// 策略：
    ///   · 连续 <see cref="MaxConsecutiveFailures"/> 次认证失败 → 该服务器暂停 <see cref="BlockMinutes"/> 分钟；
    ///   · 暂停期内**不再发起任何连接**（扫描直接跳过并记 Warn，执行直接报错返回）；
    ///   · 只有「认证失败」（<see cref="RemoteAuthException"/>）才计数；
    ///     目录不存在、网络超时都不算，避免把偶发故障当成密码错；
    ///   · 用户在【远程服务器】里改了配置或点了「校验连接」成功 → 调 <see cref="Reset"/> 清零。
    ///
    /// 内存态即可：程序重启后重新计数，反正重启也是一次人为动作。
    /// </summary>
    public static class RemoteFailureGuard
    {
        /// <summary>连续认证失败多少次后暂停</summary>
        public const int MaxConsecutiveFailures = 3;

        /// <summary>暂停多少分钟</summary>
        public const int BlockMinutes = 10;

        private static readonly ConcurrentDictionary<long, int> Failures = new ConcurrentDictionary<long, int>();
        private static readonly ConcurrentDictionary<long, DateTime> BlockedUntil = new ConcurrentDictionary<long, DateTime>();
        /// <summary>已经就「暂停」写过 Warn 的服务器，避免每轮扫描刷屏</summary>
        private static readonly ConcurrentDictionary<long, bool> Warned = new ConcurrentDictionary<long, bool>();

        /// <summary>该服务器当前是否处于暂停期</summary>
        public static bool IsBlocked(long serverId)
        {
            DateTime until;
            if (!BlockedUntil.TryGetValue(serverId, out until)) return false;
            if (DateTime.Now < until) return true;

            // 到期自动解除，重新开始计数
            DateTime ignored;
            BlockedUntil.TryRemove(serverId, out ignored);
            int n;
            Failures.TryRemove(serverId, out n);
            bool w;
            Warned.TryRemove(serverId, out w);
            return false;
        }

        /// <summary>剩余暂停秒数（界面提示用；不在暂停期返回 0）</summary>
        public static int RemainingSeconds(long serverId)
        {
            DateTime until;
            if (!BlockedUntil.TryGetValue(serverId, out until)) return 0;
            double s = (until - DateTime.Now).TotalSeconds;
            return s > 0 ? (int)Math.Ceiling(s) : 0;
        }

        /// <summary>记一次认证失败；达到阈值后进入暂停期</summary>
        public static void MarkAuthFailure(long serverId, string serverName)
        {
            int count = Failures.AddOrUpdate(serverId, 1, delegate (long k, int v) { return v + 1; });
            if (count < MaxConsecutiveFailures) return;

            BlockedUntil[serverId] = DateTime.Now.AddMinutes(BlockMinutes);
            if (!Warned.TryAdd(serverId, true)) return;

            LogService.Warn("远程服务器[{0}] 连续 {1} 次认证失败，已暂停重试 {2} 分钟；" +
                            "请检查账号密码，改完后到【远程服务器】里点一次「校验连接」",
                serverName, count, BlockMinutes);
        }

        /// <summary>成功一次就清零（认证通过即视为恢复）</summary>
        public static void Reset(long serverId)
        {
            int n;
            Failures.TryRemove(serverId, out n);
            DateTime d;
            BlockedUntil.TryRemove(serverId, out d);
            bool w;
            Warned.TryRemove(serverId, out w);
        }

        /// <summary>当前连续失败次数（界面/诊断用）</summary>
        public static int FailureCount(long serverId)
        {
            int n;
            return Failures.TryGetValue(serverId, out n) ? n : 0;
        }
    }
}
