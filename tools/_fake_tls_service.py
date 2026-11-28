"""模拟生产那台「SFTP」：端口上其实是 TLS 服务，收到任何非 TLS 数据就回一条 TLS 告警。

行为刻意和真实 HTTPS 一致——**不主动发 banner**，必须等客户端先开口。
这正是 SSH.NET 报 "null character at position 0x00000004" 的原因。
"""
import socket
import threading
import sys

HOST = '127.0.0.1'
PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 12222

# TLS1.2 Alert: fatal / handshake_failure
ALERT = bytes([0x15, 0x03, 0x03, 0x00, 0x02, 0x02, 0x28])


def serve():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind((HOST, PORT))
    srv.listen(8)
    print('fake TLS service on %s:%d' % (HOST, PORT), flush=True)

    while True:
        try:
            conn, _ = srv.accept()
        except Exception:
            break

        def handle(c=conn):
            try:
                c.settimeout(5)
                try:
                    c.recv(128)          # 等客户端先说话
                except Exception:
                    pass
                c.sendall(ALERT)
            except Exception:
                pass
            finally:
                try:
                    c.close()
                except Exception:
                    pass

        threading.Thread(target=handle, daemon=True).start()


if __name__ == '__main__':
    serve()
