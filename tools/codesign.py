# -*- coding: utf-8 -*-
"""
Authenticode 数字签名工具（供打包流程复用，也可单独当命令行用）。

签名证书的查找顺序（先命中先用）：
  1. 环境变量  FR_SIGN_PFX + FR_SIGN_PFX_PASSWORD   —— 正式证书（.pfx 文件 + 口令）
               FR_SIGN_SHA1                          —— 已装在证书库里的证书（按指纹）
               FR_SIGN_TIMESTAMP                     —— 自定义时间戳服务器（可选）
  2. tools/signing/signer.json                       —— 项目内固化一份签名配置（可提交）
        {
          "pfx": "certs/FileRouter-CodeSign.pfx",     // 或 "sha1": "ABCDEF..."
          "password": "……",                           // 仅 pfx 方式需要
          "timestamp": "http://timestamp.digicert.com"
        }
  3. 证书库自动探测：Cert:\\CurrentUser\\My 下
        · Subject 含 "FileRouter" 且用于 Code Signing 的证书
        · 或 FriendlyName = "FileRouter Code Signing"

signtool 的查找顺序：
  1. 环境变量 FR_SIGNTOOL
  2. PATH 中的 signtool
  3. 常见 Windows SDK / ClickOnce 安装位置

用法：
    python tools/codesign.py sign <文件或目录>
    python tools/codesign.py verify <文件>
    python tools/codesign.py info                    # 打印当前会用到哪个证书/工具
"""

import glob
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
SIGNER_CONFIG = os.path.join(HERE, "signing", "signer.json")

# 时间戳服务器（依次尝试，全部失败则改为「不打时间戳」）
TIMESTAMP_URLS = [
    "http://timestamp.digicert.com",
    "http://timestamp.sectigo.com",
    "http://timestamp.comodoca.com/rfc3161",
]

SIGNTOOL_CANDIDATES = [
    os.path.join(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)"),
                 r"Microsoft SDKs\ClickOnce\SignTool\signtool.exe"),
    r"C:\Program Files (x86)\Windows Kits\10\bin\x64\signtool.exe",
    r"C:\Program Files (x86)\Windows Kits\8.1\bin\x64\signtool.exe",
    r"C:\Program Files\Windows Kits\10\bin\x64\signtool.exe",
]


def _run(args, timeout=180):
    try:
        p = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
        return p.returncode, (p.stdout or b"").decode("gbk", "ignore")
    except Exception as ex:
        return -1, repr(ex)


# ---------------- 工具与证书定位 ----------------

def find_signtool():
    env = os.environ.get("FR_SIGNTOOL")
    if env and os.path.isfile(env):
        return env
    for p in SIGNTOOL_CANDIDATES:
        if os.path.isfile(p):
            return p
    code, out = _run(["where", "signtool"])
    if code == 0:
        for line in out.splitlines():
            line = line.strip()
            if line.lower().endswith("signtool.exe") and os.path.isfile(line):
                return line
    return None


def _cert_store_thumbprint():
    """在证书库里自动探测一个可用的代码签名证书，返回指纹（找不到返回 None）。"""
    ps = (
        "$ErrorActionPreference='SilentlyContinue';"
        "$c = Get-ChildItem Cert:\\CurrentUser\\My | Where-Object {"
        " ($_.EnhancedKeyUsageList.ObjectId -contains '1.3.6.1.5.5.7.3.3') -and"
        " (($_.Subject -like '*FileRouter*') -or ($_.FriendlyName -like '*FileRouter*')) } |"
        " Sort-Object NotAfter -Descending | Select-Object -First 1;"
        "if ($c) { $c.Thumbprint }"
    )
    code, out = _run(["powershell", "-NoProfile", "-NonInteractive", "-Command", ps], timeout=60)
    if code != 0:
        return None
    for line in out.splitlines():
        line = line.strip()
        if len(line) == 40 and all(ch in "0123456789ABCDEFabcdef" for ch in line):
            return line.upper()
    return None


def _cert_in_store(thumbprint):
    """指定指纹的证书是否在本机「个人」证书库里。"""
    ps = ("$ErrorActionPreference='SilentlyContinue';"
          "if (Test-Path 'Cert:\\CurrentUser\\My\\%s') { 'YES' }" % thumbprint)
    code, out = _run(["powershell", "-NoProfile", "-NonInteractive", "-Command", ps], timeout=60)
    return code == 0 and "YES" in out


def load_signer():
    """返回 (kind, value, extra, 描述)。kind ∈ {'pfx','sha1',None}"""
    pfx = os.environ.get("FR_SIGN_PFX")
    if pfx:
        pwd = os.environ.get("FR_SIGN_PFX_PASSWORD", "")
        return "pfx", pfx, {"password": pwd}, "环境变量 FR_SIGN_PFX"

    sha1 = os.environ.get("FR_SIGN_SHA1")
    if sha1:
        return "sha1", sha1.strip().upper(), {}, "环境变量 FR_SIGN_SHA1"

    if os.path.isfile(SIGNER_CONFIG):
        try:
            with open(SIGNER_CONFIG, "r", encoding="utf-8") as f:
                cfg = json.load(f)
            if cfg.get("pfx"):
                p = cfg["pfx"]
                if not os.path.isabs(p):
                    p = os.path.join(ROOT, p)
                return ("pfx", p, {"password": cfg.get("password", ""),
                                   "timestamp": cfg.get("timestamp")},
                        "签名配置 %s" % os.path.relpath(SIGNER_CONFIG, ROOT))
            if cfg.get("sha1"):
                tp = cfg["sha1"].strip().upper()
                # 配置里记的证书是「本机证书库」里的那张；换一台机器就没有了，
                # 这时不能直接拿它去签（signtool 会报找不到证书），改为回落到自动探测。
                if _cert_in_store(tp):
                    return ("sha1", tp, {"timestamp": cfg.get("timestamp")},
                            "签名配置 %s" % os.path.relpath(SIGNER_CONFIG, ROOT))
                print("  ! 签名配置里的证书（指纹 %s…）不在本机证书库，改为自动探测" % tp[:12])
        except Exception as ex:
            print("  ! 读取签名配置失败：%r" % (ex,))

    tp = _cert_store_thumbprint()
    if tp:
        return "sha1", tp, {}, "证书库中的 FileRouter 代码签名证书"

    return None, None, {}, "未找到任何签名证书"


def describe():
    tool = find_signtool()
    kind, val, extra, src = load_signer()
    print("signtool : %s" % (tool or "（未找到）"))
    if kind == "pfx":
        print("证书     : %s（%s，%s）" % (os.path.basename(val),
                                        "存在" if os.path.isfile(val) else "**文件不存在**", src))
    elif kind == "sha1":
        print("证书     : 指纹 %s（%s）" % (val, src))
    else:
        print("证书     : 未配置（%s）" % src)
    return bool(tool) and bool(kind)


# ---------------- 签名 / 校验 ----------------

def sign(path, verbose=True):
    """对单个文件做 Authenticode 签名。返回 (是否成功, 说明)。"""
    tool = find_signtool()
    if not tool:
        return False, "未找到 signtool（可设置环境变量 FR_SIGNTOOL 指定）"
    kind, val, extra, src = load_signer()
    if not kind:
        return False, "未找到可用的签名证书（%s）" % src
    if kind == "pfx" and not os.path.isfile(val):
        return False, "证书文件不存在：%s" % val

    base = [tool, "sign", "/fd", "sha256"]
    if kind == "pfx":
        base += ["/f", val]
        if extra.get("password"):
            base += ["/p", extra["password"]]
    else:
        base += ["/sha1", val]

    urls = [u for u in ([extra.get("timestamp")] + TIMESTAMP_URLS) if u]
    # 先带时间戳签（时间戳能保证证书过期后签名依然有效）
    for url in urls:
        code, out = _run(base + ["/tr", url, "/td", "sha256", path])
        if code == 0 and "Successfully signed" in out:
            if verbose:
                print("  已签名（含时间戳 %s）：%s" % (url, os.path.basename(path)))
            return True, "ok"

    # 时间戳服务器不可达（离线环境）→ 退化为不带时间戳，仍然产生合法签名
    code, out = _run(base + [path])
    if code == 0 and "Successfully signed" in out:
        if verbose:
            print("  已签名（**未打时间戳**：时间戳服务器不可达，证书到期后签名会失效）：%s"
                  % os.path.basename(path))
        return True, "no-timestamp"
    return False, out.strip()[:400]


def verify(path):
    """校验签名。

    返回 (状态, 输出, 是否有时间戳)，状态 ∈ {'ok', 'untrusted', 'fail'}。
    'untrusted' 表示签名本身有效、但证书链终止于不受信任的根
    —— 自签名证书必然如此，属预期结果；正式证书应为 'ok'。
    """
    tool = find_signtool()
    if not tool:
        return "fail", "未找到 signtool", False
    code, out = _run([tool, "verify", "/pa", "/v", path])
    low = out.lower()
    stamped = any(k in low for k in ("timestamp responder", "timestampping", "timestamping",
                                     "rfc3161", "timestamped"))
    untrusted = ("not trusted" in low) or ("不受信任" in out) or ("终止于" in out)
    if code == 0:
        return "ok", out.strip(), stamped
    if untrusted and "SignTool Error" in out and out.count("SignTool Error") == 1:
        return "untrusted", out.strip(), stamped
    return "fail", out.strip(), stamped


def sign_files(paths):
    ok, fail = [], []
    for p in paths:
        good, msg = sign(p)
        (ok if good else fail).append((p, msg))
    return ok, fail


def collect_targets(target):
    """展开成待签名文件：目录 → 其中的 .exe / 自家 .dll。"""
    if os.path.isfile(target):
        return [target]
    out = []
    for pat in ("*.exe", "FileRouter*.dll"):
        out += sorted(glob.glob(os.path.join(target, pat)))
    return out


def main():
    if len(sys.argv) < 2 or sys.argv[1] in ("-h", "--help", "help"):
        print(__doc__)
        return 0
    cmd = sys.argv[1]
    if cmd == "info":
        return 0 if describe() else 1
    if len(sys.argv) < 3:
        print("缺少参数：需要文件或目录")
        return 2
    target = sys.argv[2]
    if cmd == "sign":
        files = collect_targets(target)
        if not files:
            print("没有找到待签名文件：%s" % target)
            return 1
        ok, fail = sign_files(files)
        print("签名完成：成功 %d，失败 %d" % (len(ok), len(fail)))
        for p, m in fail:
            print("  ✗ %s：%s" % (os.path.basename(p), m))
        return 0 if not fail else 1
    if cmd == "verify":
        status, out, stamped = verify(target)
        print(out)
        print("校验结果：%s；时间戳：%s" % (
            {"ok": "通过（证书链受信任）",
             "untrusted": "签名有效，但证书链终止于不受信任的根（自签名证书的正常表现）",
             "fail": "失败"}[status], "有" if stamped else "无"))
        return 0 if status != "fail" else 1
    print("未知命令：%s" % cmd)
    return 2


if __name__ == "__main__":
    sys.exit(main())
