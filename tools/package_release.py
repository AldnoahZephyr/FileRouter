# -*- coding: utf-8 -*-
"""
打包 Release 部署包（排除运行期产生的 Data / Logs / Temp / Backup），并在打包前做数字签名。

流程：
  1. 对构建产物里的可执行文件做 Authenticode 数字签名（必须在打包前做，签名会改动文件内容）；
  2. 再把整个输出目录压成 zip。

注意：v1.9 起程序**不再外置可替换图标目录**（没有 Icons\），图标全部内置在程序里，
      所以打包脚本不需要为图标做任何特殊处理。

注意：v2.1 起**只分发 64 位**（程序固定按 x64 编译），因此打包时排除 x86 目录 ——
      System.Data.SQLite.Core 会把 x86/SQLite.Interop.dll 与 x64/SQLite.Interop.dll
      一起复制到输出目录，32 位那份对纯 64 位部署是多余的（需求 5）。

注意：v2.2 起 SQLite.Interop.dll **直接放在发布包根目录**，不再用 x64/ 子目录 ——
      只剩一种架构时子目录没有意义（见 flatten_interop() 的说明）。

用法：
    python tools/package_release.py <输出zip> [版本号] [--no-sign]

签名证书的查找与替换方式见 tools/codesign.py 顶部说明；没有可用证书时会跳过签名并给出提示。
"""

import os
import shutil
import sys
import zipfile

SRC = r"FileRouter/bin/Release/net48"
EXCLUDE_DIRS = {"Data", "Logs", "Temp", "Backup", "x86"}
# FileRouterE2E.* 是 tools/_e2e 的验证宿主，跑完常被顺手拷到产物目录；
# 它**绝不能**进发布包（用户机器上没有任何用途，还会被安全软件当成不明程序）。
# v2.7.3 起在这里兜一层，不再只靠「打包前记得手工删」。
EXCLUDE_FILES = {".gitkeep", "FileRouterE2E.exe", "FileRouterE2E.exe.config",
                 "FileRouterE2E.pdb",
                 # v2.8.2：手工验证 FTPS 用的临时探针（引用 FileRouter.exe 直连测试服务器），
                 # 编译输出直接落在产物目录，跟 E2E 一样容易忘删 —— 兜一层
                 "FtpsProbe.exe", "FtpsProbe.exe.config", "FtpsProbe.pdb"}
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
MANUAL_NAME = u"使用手册.html"
sys.path.insert(0, HERE)

import codesign  # noqa: E402


def do_sign():
    """给构建产物签名并回显校验结果；返回 (是否全部成功, 说明)。"""
    files = codesign.collect_targets(SRC)
    if not files:
        return False, "没有找到待签名的可执行文件（%s）" % SRC

    tool = codesign.find_signtool()
    kind, value, _extra, src = codesign.load_signer()
    if not tool or not kind:
        return False, "未找到 signtool 或签名证书（signtool=%s，证书来源：%s）" % (tool, src)

    print("—— 数字签名 ——")
    print("  signtool：%s" % tool)
    print("  证书来源：%s" % src)
    ok, fail = codesign.sign_files(files)
    for p, m in fail:
        print("  ✗ %s：%s" % (os.path.basename(p), m))
    if not ok:
        return False, "签名失败"

    for p, _m in ok:
        status, _out, stamped = codesign.verify(p)
        label = {"ok": "通过（证书链受信任）",
                 "untrusted": "有效（自签名证书，未安装到受信任根时 Windows 会提示未知发布者）",
                 "fail": "校验失败"}[status]
        print("  ✓ %-22s %s；时间戳：%s" % (os.path.basename(p), label, "有" if stamped else "无"))
    return True, "ok"


def flatten_interop():
    """把 SQLite 的原生 interop 收敛成「根目录里唯一一份 64 位」（v2.2 需求 1）。

    做两件事：
      1. 构建目标 FlattenSQLiteInterop 已经把 x64\\SQLite.Interop.dll 移到输出根目录，
         但会留下一个**空的 x64\\ 目录**（MSBuild 的 RemoveDir 在本环境会让构建永久挂起，
         所以 csproj 里只用 Move、不用 RemoveDir），这里把它删掉；
      2. 万一构建目标没跑（旧产物 / 带 -p:SkipFlattenSQLiteInterop=true 构的），
         在这里兜底把 x64\\ 里那份搬上来。

    为什么这样放是安全的：System.Data.SQLite 的加载器**先在应用目录找**
    SQLite.Interop.dll，找不到才退到 x64\\ 架构子目录（官方文档里 x86/x64 子目录的用途是
    「同一份部署同时携带两种架构」）。本项目固定 x64、且不再分发 32 位，只留一种架构，
    所以放根目录即可、目录更干净。已实测：把 x64\\ 整体移走、只留根目录一份，
    程序启动 / 数据库读写 / 实时监听全部正常。

    注意：**不要**把 x64 加进 EXCLUDE_DIRS —— 万一上面的搬运失败，留在 x64\\ 里的那份
    仍然能被程序加载；加进排除名单反而可能把唯一一份 interop 丢掉，部署到客户机上直接起不来。
    """
    x64 = os.path.join(SRC, "x64")
    nested = os.path.join(x64, "SQLite.Interop.dll")

    if os.path.isfile(nested):
        try:
            shutil.move(nested, os.path.join(SRC, "SQLite.Interop.dll"))
            print("—— 已把 SQLite.Interop.dll 从 x64/ 移到输出根目录")
        except Exception as ex:
            print("  ! 移动 SQLite.Interop.dll 失败（保留原位置，程序仍能加载）：%s" % ex)

    if os.path.isdir(x64):
        leftover = os.listdir(x64)
        if leftover:
            print("  ! x64/ 目录里仍有 %d 项，未删除：%s" % (len(leftover), leftover[:5]))
        else:
            shutil.rmtree(x64, ignore_errors=True)
            print("—— 已移除空的 x64 目录（interop 只保留根目录那一份）")


def drop_x86():
    """删除构建产物里的 x86 目录：只分发 64 位（需求 5）。

    System.Data.SQLite.Core 会把 32 位与 64 位两份 SQLite.Interop.dll 都复制到输出目录，
    程序固定按 x64 编译、生产机也都是 64 位系统，32 位那份属于多余文件。
    这里先清掉产物目录，再在下面的遍历里用 EXCLUDE_DIRS 兜一层，
    保证「本地产物目录」与「发布包」内容一致，不会再出现「明明删了却还在包里」的情况。
    """
    path = os.path.join(SRC, "x86")
    if os.path.isdir(path):
        shutil.rmtree(path, ignore_errors=True)
        print("—— 已移除构建产物中的 x86 目录（只分发 64 位）")


def stage_manual():
    """把操作手册放进产物目录（v2.9.4 起）。

    【关于】弹窗里的【帮助】按钮是按 **exe 同目录**去找 `使用手册.html` 的，所以它必须真的躺在包里，
    否则那个按钮根本不会出现（v2.9.5 起：找不到就把按钮连同整块都不创建，不弹「文件缺失」）。
    ⚠ v2.9.6 起手册是**单个 HTML**（截图 base64 内联），发布包里**不带 images 目录**，别再把图目录拷进来。

    这里只做搬运 + 缺失提示，**不自己生成** —— 生成是 `tools/build_manual.py` 的事
    （把截图 base64 内联成单文件），职责分开，打包脚本不依赖 Pillow 之类的库。
    """
    src = os.path.join(ROOT, MANUAL_NAME)
    if not os.path.exists(src):
        print(u"  ! 没找到 %s，本次发布包将不含操作手册" % src)
        print(u"    先执行：python tools/build_manual.py")
        return
    dst = os.path.join(SRC, MANUAL_NAME)
    shutil.copy2(src, dst)
    print(u"—— 已收入操作手册：%s（%.1f KB）" % (MANUAL_NAME, os.path.getsize(dst) / 1024.0))


def main():
    argv = [a for a in sys.argv[1:] if not a.startswith("--")]
    out = argv[0] if argv else "FileRouter-Release.zip"
    version = argv[1] if len(argv) > 1 else ""
    skip_sign = "--no-sign" in sys.argv or os.environ.get("FR_NO_SIGN") == "1"

    if skip_sign:
        print("—— 数字签名 —— 已按参数要求跳过（--no-sign）")
    else:
        signed, msg = do_sign()
        if not signed:
            print("  ! 未签名：%s" % msg)
            print("  ! 正式分发前请准备好代码签名证书，详见 tools/codesign.py 顶部说明。")

    drop_x86()
    flatten_interop()
    stage_manual()

    added = []
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for root, dirs, files in os.walk(SRC):
            dirs[:] = [d for d in dirs if d not in EXCLUDE_DIRS]
            rel = os.path.relpath(root, SRC).replace("\\", "/")
            if rel != ".":
                z.writestr(rel + "/", b"")
            for f in sorted(files):
                if f in EXCLUDE_FILES:
                    continue
                full = os.path.join(root, f)
                arc = (rel + "/" + f) if rel != "." else f
                z.write(full, arc)
                added.append((arc, os.path.getsize(full)))

    print("已生成 %s%s（%d 个条目）" % (out, ("  v" + version) if version else "", len(added)))
    for a, s in added:
        print("  %-50s %10d" % (a, s))


if __name__ == "__main__":
    main()
