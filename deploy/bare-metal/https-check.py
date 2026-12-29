"""Run without sudo. Use system trust, verified DNS and fixed HTTPS health paths."""
import hashlib
import http.client
import json
import socket
import ssl
import sys


def check(host, ip, path, fingerprint):
    if host.lower().split('.')[0] in ('mail','mailnora'):
        path='/api/sso'
    if path not in ("/", "/healthcheck", "/status.php", "/health/ready", "/api/sso"):
        return "不支持的检查路径"
    addresses = {a[4][0] for a in socket.getaddrinfo(host, 443, socket.AF_INET, socket.SOCK_STREAM)}
    if addresses != {ip}:
        return "DNS 地址与登记 IP 不符"
    context = ssl.create_default_context()
    if not any(hashlib.sha256(x).hexdigest().upper() == fingerprint
               for x in context.get_ca_certs(binary_form=True)):
        return "系统未信任当前根 CA 指纹"
    with socket.create_connection((ip, 443), timeout=6) as raw:
        with context.wrap_socket(raw, server_hostname=host) as conn:
            conn.sendall(f"GET {path} HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n".encode("ascii"))
            response = http.client.HTTPResponse(conn)
            response.begin()
            if not 200 <= response.status < (400 if path == "/" else 300):
                return "HTTP " + str(response.status)
            if path == "/healthcheck" and response.read(256).strip() != b"true":
                return "Office 健康检查未返回 true"
            if path == "/api/sso":
                data=json.loads(response.read(65536))
                if not isinstance(data,dict) or data.get('client_id') not in ('tf-mailnora','tf-stalwart'):
                    return "Mailnora SSO configuration missing"
            if path == "/status.php":
                data = json.loads(response.read(65536))
                if not isinstance(data, dict) or data.get("installed") is not True or data.get("maintenance") is not False or data.get("needsDbUpgrade") is not False:
                    return "Nextcloud 未就绪"
            return "OK " + str(response.status)


if __name__ == "__main__":
    try:
        print(check(*sys.argv[1:]))
    except socket.gaierror:
        print("DNS 解析失败")
    except ssl.SSLCertVerificationError:
        print("证书链、有效期或域名校验失败")
    except (OSError, ValueError, http.client.HTTPException):
        print("HTTPS 连接或响应异常")
