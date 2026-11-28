using System;
using System.Security.Cryptography;
using System.Text;
using FileRouter.Core.Logging;

namespace FileRouter.Common
{
    /// <summary>
    /// 远程服务器密码的本地加解密（v2.8）。
    ///
    /// 用 Windows DPAPI（<see cref="ProtectedData"/>）加密后落库，**不保存明文**：
    ///   · <see cref="DataProtectionScope.CurrentUser"/> —— 只有**同一个 Windows 用户**能解密；
    ///     换用户 / 换机器运行（例如以后改成服务或计划任务）会解不开，
    ///     此时 <see cref="Unprotect"/> 返回空串并写一条 WARN，需要到【远程服务器】里重录密码。
    ///     这是刻意选择：宁可要求重录，也不把密码明文或可逆密钥放在程序目录里。
    ///   · 密文带 <see cref="CipherPrefix"/> 前缀，便于认出「这一列到底加没加密」；
    ///     没有前缀的值按明文处理（手工改库、从旧版本迁移时不会直接崩）。
    ///
    /// ⚠ 任何日志、异常信息、界面提示里都**不要**输出密码明文或密文。
    /// </summary>
    public static class SecretProtector
    {
        /// <summary>密文前缀：有这个前缀才认为值已加密</summary>
        public const string CipherPrefix = "dpapi:";

        /// <summary>附加熵（固定值，只用来区分「本程序的凭据」与机器上其它程序的 DPAPI 数据）</summary>
        private static readonly byte[] Entropy =
            Encoding.UTF8.GetBytes("FileRouter.RemoteServer.Password.v1");

        /// <summary>加密：入参为空时原样返回空串（不产生一个「空密码的密文」）</summary>
        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return string.Empty;
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(plain);
                byte[] cipher = ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
                return CipherPrefix + Convert.ToBase64String(cipher);
            }
            catch (Exception ex)
            {
                // 加密失败（极端环境下 DPAPI 不可用）：不抛异常打断保存流程，
                // 但必须让用户知道——返回空串会导致下次认证失败，这里留下明确日志。
                LogService.Error(ex, "远程服务器密码加密失败，本次未能保存密码");
                return string.Empty;
            }
        }

        /// <summary>
        /// 解密：无前缀视为明文原样返回；解密失败（换了用户/机器）返回空串并写 WARN。
        /// </summary>
        public static string Unprotect(string cipherText)
        {
            if (string.IsNullOrEmpty(cipherText)) return string.Empty;

            if (!cipherText.StartsWith(CipherPrefix, StringComparison.Ordinal))
            {
                // 没前缀 = 明文（手工录入 / 旧数据），原样交给调用方
                return cipherText;
            }

            try
            {
                string b64 = cipherText.Substring(CipherPrefix.Length);
                byte[] cipher = Convert.FromBase64String(b64);
                byte[] data = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch (Exception ex)
            {
                // 换用户/换机器后必然走到这里。不要在这里打印密文。
                LogService.Warn("远程服务器密码解密失败（可能换了 Windows 用户或换了机器）：{0}；请到【远程服务器】重新录入密码",
                    ex.GetType().Name);
                return string.Empty;
            }
        }
    }
}
