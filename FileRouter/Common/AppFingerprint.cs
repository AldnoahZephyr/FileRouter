using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace FileRouter.Common
{
    /// <summary>
    /// 程序指纹：exe 路径、版本号、SHA-256。
    /// 提交给安全软件（亚信 / 深信服 / 火绒 / Defender 等）做信任加白时需要用到，
    /// 在【参数设置 - 安全】页可以一键复制。
    /// </summary>
    public static class AppFingerprint
    {
        private static readonly object _sync = new object();
        private static bool _loaded;
        private static string _exePath;
        private static string _fileVersion;
        private static string _productVersion;
        private static string _company;
        private static string _sha256;

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (_sync)
            {
                if (_loaded) return;

                try
                {
                    _exePath = Process.GetCurrentProcess().MainModule.FileName;
                }
                catch
                {
                    try { _exePath = Assembly.GetExecutingAssembly().Location; }
                    catch { _exePath = Path.Combine(AppPaths.BaseDir, "FileRouter.exe"); }
                }

                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(_exePath);
                    _fileVersion = vi.FileVersion;
                    _productVersion = vi.ProductVersion;
                    _company = vi.CompanyName;
                }
                catch
                {
                    _fileVersion = "未知";
                    _productVersion = "未知";
                    _company = string.Empty;
                }

                _sha256 = ComputeSha256(_exePath);
                _loaded = true;
            }
        }

        public static string ExePath { get { EnsureLoaded(); return _exePath; } }
        public static string FileVersion { get { EnsureLoaded(); return _fileVersion; } }
        public static string ProductVersion { get { EnsureLoaded(); return _productVersion; } }
        public static string Company { get { EnsureLoaded(); return _company; } }
        public static string Sha256 { get { EnsureLoaded(); return _sha256; } }

        /// <summary>
        /// 三段式版本号（如「1.5.0」），界面展示统一用它。
        /// 程序集里的文件版本是四段（1.5.0.0），多出来的修订号对用户没有意义，
        /// 这里截到前三段，避免界面上出现「v1.5.0.0」。
        /// </summary>
        public static string ShortVersion
        {
            get
            {
                EnsureLoaded();
                string v = _fileVersion;
                if (string.IsNullOrEmpty(v) || v == "未知") v = _productVersion;
                if (string.IsNullOrEmpty(v) || v == "未知") return "未知";

                string[] parts = v.Split('.');
                if (parts.Length <= 3) return v;
                return string.Join(".", parts, 0, 3);
            }
        }

        private static string ComputeSha256(string file)
        {
            try
            {
                if (!File.Exists(file)) return "（无法读取）";
                using (var sha = SHA256.Create())
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] hash = sha.ComputeHash(fs);
                    var sb = new StringBuilder(hash.Length * 2);
                    foreach (byte b in hash) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch
            {
                return "（无法读取）";
            }
        }

        /// <summary>多行描述，用于展示与复制</summary>
        public static string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("程序名称：文件路由系统（FileRouter）");
            sb.AppendLine("程序路径：" + ExePath);
            sb.AppendLine("文件版本：" + FileVersion);
            if (!string.IsNullOrEmpty(Company)) sb.AppendLine("发布者：" + Company);
            sb.AppendLine("SHA-256：" + Sha256);
            return sb.ToString();
        }
    }
}
