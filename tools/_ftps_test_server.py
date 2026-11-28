#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
FTPS 本地测试服务器（v2.8.2 自测用，不参与发布）

为什么自己写：Windows 上没有现成的「隐式 FTPS」服务器可装，而 v2.8.2 要验的
恰恰是隐式模式（现场那台就是非标端口 + 隐式）。这里用标准库实现一份最小可用的
FTPS 服务端，显式 / 隐式两种模式都支持，供 tools/e2e 与手工自测使用。

支持的命令（够 FluentFTP 走完「连接 → 列目录 → 下载 → 删除」）：
    AUTH / PBSZ / PROT / USER / PASS / SYST / FEAT / OPTS / PWD / CWD / TYPE
    PASV / EPSV / LIST / NLST / MLSD / RETR / DELE / SIZE / MDTM / QUIT

用法：
    python tools/_ftps_test_server.py --mode implicit --port 2990 --root <dir> --user u --pass p
    python tools/_ftps_test_server.py --mode explicit --port 2121 --root <dir> --user u --pass p

⚠ 仅供本机联调：证书是自签的，认证是明文的固定账号，不要拿到生产上跑。
"""

import argparse
import datetime
import os
import socket
import ssl
import sys
import threading

BINARY = True


def unix_list_line(name, full, is_dir):
    st = os.stat(full)
    mode = "drwxr-xr-x" if is_dir else "-rw-r--r--"
    size = 0 if is_dir else st.st_size
    ts = datetime.datetime.fromtimestamp(st.st_mtime)
    return "%s 1 owner group %d %s %2d %s %s" % (
        mode, size, ts.strftime("%b"), ts.day, ts.strftime("%H:%M"), name)


def mlsd_line(name, full, is_dir):
    st = os.stat(full)
    ts = datetime.datetime.utcfromtimestamp(st.st_mtime)
    kind = "dir" if is_dir else "file"
    return "type=%s;size=%d;modify=%s; %s" % (kind, st.st_size, ts.strftime("%Y%m%d%H%M%S"), name)


class Session(threading.Thread):
    def __init__(self, conn, addr, ctx, root, user, password, mode, verbose):
        threading.Thread.__init__(self)
        self.daemon = True
        self.conn = conn
        self.addr = addr
        self.ctx = ctx
        self.root = root
        self.user = user
        self.password = password
        self.mode = mode
        self.verbose = verbose
        self.cwd = "/"
        self.authed = False
        self.encrypted = (mode == "implicit")
        self.prot_p = (mode == "implicit")
        self.pasv = None
        self.buf = b""

    # ---------- I/O ----------

    def log(self, text):
        if self.verbose:
            sys.stderr.write("[ftps] %s\n" % text)
            sys.stderr.flush()

    def send(self, line):
        self.log(">> " + line)
        self.conn.sendall((line + "\r\n").encode("utf-8"))

    def readline(self):
        while b"\n" not in self.buf:
            chunk = self.conn.recv(4096)
            if not chunk:
                return None
            self.buf += chunk
        line, _, self.buf = self.buf.partition(b"\n")
        text = line.decode("utf-8", "replace").rstrip("\r")
        self.log("<< " + text)
        return text

    # ---------- 数据连接 ----------

    def open_pasv(self):
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        s.bind(("127.0.0.1", 0))
        s.listen(1)
        self.pasv = s
        return s.getsockname()[1]

    def data_send(self, payload):
        if self.pasv is None:
            self.send("425 Use PASV or EPSV first")
            return False
        try:
            conn, _ = self.pasv.accept()
            if self.prot_p:
                conn = self.ctx.wrap_socket(conn, server_side=True)
            conn.sendall(payload)
            try:
                conn.unwrap()
            except Exception:
                pass
            conn.close()
            return True
        finally:
            try:
                self.pasv.close()
            except Exception:
                pass
            self.pasv = None

    def abspath(self, arg):
        path = arg.replace("\\", "/")
        if not path.startswith("/"):
            path = self.cwd.rstrip("/") + "/" + path
        norm = os.path.normpath(path).replace("\\", "/")
        local = os.path.join(self.root, norm.lstrip("/"))
        return norm, local

    # ---------- 主循环 ----------

    def run(self):
        try:
            if self.mode == "implicit":
                self.conn = self.ctx.wrap_socket(self.conn, server_side=True)
            self.send("220 FileRouter FTPS Test Server ready")

            while True:
                line = self.readline()
                if line is None:
                    return
                if not line:
                    continue
                cmd, _, arg = line.partition(" ")
                cmd = cmd.upper().strip()
                arg = arg.strip()

                if cmd == "QUIT":
                    self.send("221 Bye")
                    return
                elif cmd == "AUTH":
                    if self.mode == "implicit":
                        self.send("500 Already TLS")
                    elif arg.upper() != "TLS":
                        self.send("504 Unsupported AUTH type")
                    else:
                        self.send("234 AUTH TLS successful")
                        self.conn = self.ctx.wrap_socket(self.conn, server_side=True)
                        self.encrypted = True
                        self.buf = b""
                elif cmd == "PBSZ":
                    self.send("200 PBSZ=0")
                elif cmd == "PROT":
                    self.prot_p = (arg.upper() == "P")
                    self.send("200 PROT set to %s" % arg.upper())
                elif cmd == "USER":
                    self.send("331 Password required")
                elif cmd == "PASS":
                    if arg == self.password:
                        self.authed = True
                        self.send("230 Logged in")
                    else:
                        self.send("530 Login incorrect")
                elif cmd == "SYST":
                    self.send("215 UNIX Type: L8")
                elif cmd == "FEAT":
                    self.send("211-Features:")
                    self.conn.sendall(b" UTF8\r\n")
                    self.conn.sendall(b" SIZE\r\n")
                    self.conn.sendall(b" MDTM\r\n")
                    self.send("211 End")
                elif cmd == "OPTS":
                    self.send("200 OPTS ok")
                elif cmd == "CLNT":
                    self.send("200 CLNT ok")
                elif cmd == "PWD" or cmd == "XPWD":
                    self.send('257 "%s" is the current directory' % self.cwd)
                elif cmd in ("CWD", "XCWD"):
                    norm, local = self.abspath(arg)
                    if os.path.isdir(local):
                        self.cwd = norm
                        self.send("250 Directory changed")
                    else:
                        self.send("550 No such directory")
                elif cmd == "TYPE":
                    self.send("200 Type set")
                elif cmd == "MODE":
                    self.send("200 Mode set")
                elif cmd == "STRU":
                    self.send("200 Structure set")
                elif cmd == "PASV":
                    port = self.open_pasv()
                    self.send("227 Entering Passive Mode (127,0,0,1,%d,%d)" % (port >> 8, port & 0xFF))
                elif cmd == "EPSV":
                    port = self.open_pasv()
                    self.send("229 Entering Extended Passive Mode (|||%d|)" % port)
                elif cmd in ("LIST", "NLST", "MLSD"):
                    self.do_list(cmd, arg)
                elif cmd == "SIZE":
                    norm, local = self.abspath(arg)
                    if os.path.isfile(local):
                        self.send("213 %d" % os.path.getsize(local))
                    else:
                        self.send("550 Not a file")
                elif cmd == "MDTM":
                    norm, local = self.abspath(arg)
                    if os.path.isfile(local):
                        ts = datetime.datetime.utcfromtimestamp(os.path.getmtime(local))
                        self.send("213 " + ts.strftime("%Y%m%d%H%M%S"))
                    else:
                        self.send("550 Not a file")
                elif cmd == "RETR":
                    self.do_retr(arg)
                elif cmd == "DELE":
                    norm, local = self.abspath(arg)
                    if os.path.isfile(local):
                        os.remove(local)
                        self.send("250 Deleted")
                    else:
                        self.send("550 No such file")
                else:
                    self.send("502 Command not implemented: " + cmd)
        except Exception as ex:      # 单条连接出错不影响其它连接
            self.log("session error: %r" % (ex,))
        finally:
            try:
                self.conn.close()
            except Exception:
                pass

    def do_list(self, cmd, arg):
        norm, local = self.abspath(arg) if arg and not arg.startswith("-") else (self.cwd, os.path.join(self.root, self.cwd.lstrip("/")))
        if not os.path.isdir(local):
            self.send("550 No such directory")
            return

        self.send("150 Here comes the listing")
        lines = []
        for name in sorted(os.listdir(local)):
            full = os.path.join(local, name)
            is_dir = os.path.isdir(full)
            if cmd == "MLSD":
                lines.append(mlsd_line(name, full, is_dir))
            elif cmd == "NLST":
                lines.append(name)
            else:
                lines.append(unix_list_line(name, full, is_dir))

        payload = ("\r\n".join(lines) + ("\r\n" if lines else "")).encode("utf-8")
        if self.data_send(payload):
            self.send("226 Transfer complete")
        else:
            self.send("426 Transfer aborted")

    def do_retr(self, arg):
        norm, local = self.abspath(arg)
        if not os.path.isfile(local):
            self.send("550 No such file")
            return
        self.send("150 Opening data connection")
        with open(local, "rb") as f:
            payload = f.read()
        if self.data_send(payload):
            self.send("226 Transfer complete")
        else:
            self.send("426 Transfer aborted")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--mode", choices=["explicit", "implicit"], default="implicit")
    ap.add_argument("--port", type=int, required=True)
    ap.add_argument("--root", required=True)
    ap.add_argument("--cert", required=True)
    ap.add_argument("--key", required=True)
    ap.add_argument("--user", default="demo")
    ap.add_argument("--pass", dest="password", default="demo")
    ap.add_argument("-v", "--verbose", action="store_true")
    args = ap.parse_args()

    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.load_cert_chain(args.cert, args.key)
    # 老服务器常只开 TLS1.0/1.1，这里也放开，和客户端保持一致
    try:
        ctx.minimum_version = ssl.TLSVersion.TLSv1
    except Exception:
        pass

    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("0.0.0.0", args.port))
    srv.listen(16)
    sys.stderr.write("[ftps] %s mode listening on %d, root=%s\n" % (args.mode, args.port, args.root))
    sys.stderr.flush()

    while True:
        conn, addr = srv.accept()
        Session(conn, addr, ctx, args.root, args.user, args.password, args.mode, args.verbose).start()


if __name__ == "__main__":
    main()
