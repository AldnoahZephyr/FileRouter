# -*- coding: utf-8 -*-
"""
生成 / 登记用于给发布包做数字签名的代码签名证书。

【重要说明】
本脚本生成的是**自签名**证书，只适合内部使用：
  · 它能让 exe 带上合法的 Authenticode 签名，「文件属性 → 数字签名」里能看到签名者与时间戳；
  · 但因为没有受信任的根证书，Windows 仍会提示「未知发布者」，只有把这台证书
    导入到客户机的「受信任的根证书颁发机构 / 受信任的发布者」之后才会显示为可信。
  · 正式对外分发请购买 OV / EV 代码签名证书（DigiCert、Sectigo、GlobalSign 等），
    然后把 .pfx 与口令通过环境变量交给打包脚本：
        set FR_SIGN_PFX=D:\\certs\\my.pfx
        set FR_SIGN_PFX_PASSWORD=******
    （或在 tools/signing/signer.json 里配置；细节见 tools/codesign.py 顶部注释）

用法：
    python tools/make_codesign_cert.py            # 已存在则直接登记，不重复创建
    python tools/make_codesign_cert.py --force    # 强制新建一张（旧的留在证书库里）
"""

import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
SIGNING_DIR = os.path.join(HERE, "signing")
CONFIG = os.path.join(SIGNING_DIR, "signer.json")

FRIENDLY = "FileRouter Code Signing"
SUBJECT = "CN=FileRouter, O=FileRouter, C=CN"
YEARS = 10

PS_CREATE = """
$ErrorActionPreference='Stop'
$existing = Get-ChildItem Cert:\\CurrentUser\\My |
    Where-Object {{ $_.FriendlyName -eq '{friendly}' }} |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if ({force} -or -not $existing) {{
    $c = New-SelfSignedCertificate -Type CodeSigningCert -Subject '{subject}' `
        -KeyUsage DigitalSignature -FriendlyName '{friendly}' `
        -CertStoreLocation 'Cert:\\CurrentUser\\My' `
        -NotAfter (Get-Date).AddYears({years}) `
        -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256
}} else {{
    $c = $existing
}}
"THUMBPRINT=" + $c.Thumbprint
"SUBJECT=" + $c.Subject
"NOTAFTER=" + $c.NotAfter.ToString('yyyy-MM-dd')
"""


def main():
    force = "--force" in sys.argv
    script = PS_CREATE.format(friendly=FRIENDLY, subject=SUBJECT, years=YEARS,
                              force="$true" if force else "$false")
    try:
        p = subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", script],
                           stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=180)
    except Exception as ex:
        print("调用 PowerShell 失败：%r" % (ex,))
        return 1

    out = (p.stdout or b"").decode("gbk", "ignore")
    info = {}
    for line in out.splitlines():
        line = line.strip()
        if "=" in line:
            k, _s, v = line.partition("=")
            if k in ("THUMBPRINT", "SUBJECT", "NOTAFTER"):
                info[k] = v.strip()

    if "THUMBPRINT" not in info:
        print("创建证书失败，PowerShell 输出：")
        print(out)
        return 1

    print("证书就绪：")
    print("  指纹     : %s" % info["THUMBPRINT"])
    print("  主题     : %s" % info.get("SUBJECT", ""))
    print("  有效期至 : %s" % info.get("NOTAFTER", ""))

    if not os.path.isdir(SIGNING_DIR):
        os.makedirs(SIGNING_DIR)
    cfg = {"sha1": info["THUMBPRINT"], "comment": FRIENDLY + "（自签名，仅内部使用）"}
    if os.path.isfile(CONFIG):
        try:
            with open(CONFIG, "r", encoding="utf-8") as f:
                old = json.load(f)
            if old.get("pfx"):
                print("  已存在 pfx 配置，保持不变：%s" % old["pfx"])
                return 0
        except Exception:
            pass
    with open(CONFIG, "w", encoding="utf-8") as f:
        json.dump(cfg, f, ensure_ascii=False, indent=2)
    print("  已写入签名配置：%s" % CONFIG)
    return 0


if __name__ == "__main__":
    sys.exit(main())
