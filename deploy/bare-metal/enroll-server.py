#!/usr/bin/env python3
"""Ubuntu target operations. Web enrollment supplies a fixed payload over pinned SSH."""
import argparse
import base64
import fcntl
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import re
import shutil
import ssl
import subprocess
import sys
import tempfile
import time

ETC = Path("/etc/trustforge")
RESOLVED = Path("/etc/systemd/resolved.conf.d")
STUB = Path("/run/systemd/resolve/stub-resolv.conf")
RESOLV = Path("/etc/resolv.conf")
PROGRAM = "/usr/local/libexec/trustforge/enroll-server.py"


class Problem(Exception):
    pass


def run(*args, timeout=15):
    result = subprocess.run(args, stdin=subprocess.DEVNULL, capture_output=True,
                            text=True, timeout=timeout)
    if result.returncode:
        raise Problem("命令失败 " + " ".join(map(str, args[:3]))[:140])
    return result.stdout


def active(unit):
    return subprocess.run(["systemctl", "is-active", "--quiet", unit],
                          stdin=subprocess.DEVNULL).returncode == 0


def write(path, data, mode=0o600):
    path = Path(path)
    if path.is_symlink():
        raise Problem("拒绝覆盖软链接 " + str(path))
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as f:
            f.write(data.encode() if isinstance(data, str) else data)
            os.fchmod(f.fileno(), mode)
        os.replace(name, path)
    finally:
        Path(name).unlink(missing_ok=True)


def valid_domain(name):
    return 0 < len(name) <= 253 and all(
        re.fullmatch(r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", label)
        for label in name.split("."))


def private(address):
    ip = ipaddress.IPv4Address(address)
    return any(ip in ipaddress.ip_network(net) for net in
               ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16"))


def configure_dns(server, zone, check, expected, zones=None):
    if not (private(server) and private(expected) and valid_domain(zone)
            and valid_domain(check) and check.endswith("." + zone)):
        raise Problem("请检查主机 DNS、区域和验证记录")
    if not active("systemd-resolved") or not STUB.is_file() or RESOLV.resolve() not in (STUB, STUB.with_name("resolv.conf")):
        # Keep an already configured Debian resolver intact.
        import socket
        try:
            if set(socket.gethostbyname_ex(check+".")[2]) == {expected} and server in [
                    line.split()[1] for line in RESOLV.read_text().splitlines()
                    if len(line.split())>=2 and line.split()[0]=="nameserver"]:
                return
        except OSError:
            pass
    if not active("systemd-resolved") or not STUB.is_file():
        raise Problem("需要启用 systemd-resolved 及其本地存根，未修改 DNS")
    if RESOLV.resolve() not in (STUB, STUB.with_name("resolv.conf")):
        raise Problem("resolv.conf 由其他程序管理，请先配置 systemd-resolved 存根")
    drop = RESOLVED / ("90-trustforge-" + zone + ".conf")
    previous = drop.read_bytes() if drop.exists() else None
    link = os.readlink(RESOLV)
    changed_link = RESOLV.resolve() != STUB
    def replace_link(target):
        tmp = RESOLV.with_name(".tf-resolv-" + str(os.getpid()))
        tmp.symlink_to(target)
        os.replace(tmp, RESOLV)
    routes = list(dict.fromkeys([zone, *(zones or [])]))
    if not all(valid_domain(item) for item in routes):
        raise Problem("无效的 DNS 路由区域")
    config = f"[Resolve]\nDNS={server}\nDomains={' '.join('~'+item for item in routes)}\n".encode()
    changed = previous != config or changed_link
    try:
        if changed:
            if previous is not None:
                write(ETC / "backup" / (drop.name + ".bak"), previous)
            write(drop, config, 0o644)
            if changed_link:
                write(ETC / "backup/resolv-link", link)
                replace_link(STUB)
            run("systemctl", "restart", "systemd-resolved")
        run("resolvectl", "flush-caches")
        if server not in run("resolvectl", "dns").split():
            raise Problem("主 DNS 未生效")
        for _ in range(3):
            try:
                answer = run("getent", "ahostsv4", check, timeout=5)
                if {s.split()[0] for s in answer.splitlines() if s} == {expected}:
                    return
            except (Problem, subprocess.TimeoutExpired):
                pass
            time.sleep(1)
        raise Problem(f"解析 {check} 未得到 {expected}，检查主机 A 记录及 UDP/TCP 53")
    except Exception:
        if changed:
            if changed_link:
                replace_link(link)
            if previous is None:
                drop.unlink(missing_ok=True)
            else:
                write(drop, previous, 0o644)
            run("systemctl", "restart", "systemd-resolved")
        raise


def detect():
    live = [name for name in ("apache2", "nginx") if active(name)]
    if len(live) != 1:
        raise Problem("需要一个运行中的 Apache2 或 Nginx；双服务请明确由哪个服务监听 443")
    return live[0]


def test_web(web):
    run("apache2ctl", "configtest") if web == "apache2" else run("nginx", "-t")


def blocks(text, web):
    if web == "apache2":
        for match in re.finditer(r"(?ims)^[ \t]*<VirtualHost\s+[^>]+>.*?^[ \t]*</VirtualHost>", text):
            yield match.span()
    else:
        # Ignore quoted strings, variables and comments when balancing nginx blocks.
        tokens = re.compile(r"""#[^\n]*|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\\.|[$]\{[^}]*\}|(?P<server>\bserver\s*\{)|[{}]""")
        depth = 0
        for m in tokens.finditer(text):
            if not depth and m.lastgroup == "server":
                start = m.start()
                depth = 1
            elif depth:
                if m.group() == "{":
                    depth += 1
                elif m.group() == "}":
                    depth -= 1
                    if not depth:
                        yield start, m.end()


def plan(sites, web, domain, current):
    candidates = []
    apache = web == "apache2"
    for path, text in sites.items():
        for start, end in blocks(text, web):
            part = text[start:end]
            names = re.findall(r"(?im)^[ \t]*(?:ServerName|ServerAlias)\s+([^#\n]+)" if apache else
                               r"(?im)^[ \t]*server_name\s+([^;#]+);", part)
            names = " ".join(names).lower().split()
            if domain not in names:
                continue
            if apache:
                ports = re.findall(r":(\d+)\b", part.split(">", 1)[0])
            else:
                ports = re.findall(r"(?im)^[ \t]*listen[ \t]+(?:[^;\s]+:)?(\d+)\b", part) or ["80"]
            if "443" in ports or "80" in ports:
                candidates.append(("443" in ports, path, start, end, names))
    tls = [v for v in candidates if v[0]]
    chosen = tls or candidates
    if len(chosen) != 1 or set(chosen[0][4]) != {domain}:
        raise Problem("需唯一匹配该域名的独立站点，检查 ServerName/server_name、别名及监听端口")
    secure, path, start, end, _ = chosen[0]
    text = sites[path]
    part = text[start:end]
    cert, key = current + "/chain.pem", current + "/private-key.pem"
    if secure:
        for directive, value in zip(("SSLCertificateFile", "SSLCertificateKeyFile") if apache else
                                    ("ssl_certificate", "ssl_certificate_key"), (cert, key)):
            part, count = re.subn(r"(?im)^([ \t]*" + directive + r"[ \t]+)[^#;\n]+[ \t]*" + ("" if apache else ";"),
                                  lambda m: m[1] + value + ("" if apache else ";"), part)
            if count != 1 or re.search(r"(?im)^\s*SSLCertificateChainFile\b", part):
                raise Problem("现有证书指令不唯一或位于 include 中，请先整理站点的证书路径")
    else:
        if re.search(r"(?im)^\s*(?:Redirect\w*|RewriteRule|return\s+30\d|rewrite\s+.*https:|ssl_certificate\w*|SSLEngine)\b", part):
            raise Problem("HTTP 站点包含重定向或 TLS 指令，无法安全启用 HTTPS")
        if apache:
            if not re.match(r"(?i)\s*<VirtualHost\s+\*:80\s*>", part):
                raise Problem("Apache HTTP 站点需要独立的 *:80 虚拟主机")
            part = re.sub(r"(?i)<VirtualHost\s+\*:80\s*>",
                          f"<VirtualHost *:80 *:443>\n    SSLEngine on\n    SSLCertificateFile {cert}\n    SSLCertificateKeyFile {key}",part, count=1)
        else:
            extra = "" if re.search(r"(?m)^\s*listen\s", part) else "\n    listen 80;"
            part = part.replace("{", "{" + extra + f"\n    listen 443 ssl;\n    ssl_certificate {cert};\n    ssl_certificate_key {key};", 1)
    return path, text[:start] + part + text[end:]


def sites(web):
    if web == "apache2":
        files = re.findall(r"\((/etc/apache2/[^()\n]+):\d+\)", run("apache2ctl", "-S"))
    else:
        files = re.findall(r"^# configuration file (/etc/nginx/.*):$", run("nginx", "-T"), re.M)
    result = {}
    for path in set(map(lambda f: Path(f).resolve(), files)):
        if path.is_file() and path.stat().st_uid == 0 and not path.stat().st_mode & 0o022:
            result[path] = path.read_text()
    return result

def switch(sid):
    # Called by the deployment helper after swapping current, including on rollback.
    state = ETC / "web" / sid
    cfg = json.loads((state / "site.json").read_text())
    path, web = Path(cfg["path"]), cfg["web"]
    original, desired = (state / "original").read_bytes(), (state / "managed").read_bytes()
    now = path.read_bytes()
    want = desired if Path(cfg["current"]).is_symlink() else original
    if now not in (original, desired):
        if want == original or not all((cfg["current"] + "/" + f).encode() in now for f in ("chain.pem","private-key.pem")):
            raise Problem("站点已被修改，拒绝覆盖，请重新同步")
        want = now
    mode = path.stat().st_mode & 0o777
    if now != want:
        write(path, want, mode)
    try:
        test_web(web)
        run("systemctl", "reload", web)
    except Exception:
        if now != want:
            write(path, now, mode)
            test_web(web)
            run("systemctl", "reload", web)
        raise


def install(data):
    web = detect()
    if web != data["web"]:
        raise Problem("Web 服务发生变化，请重试")
    test_web(web)
    sid, domain = data["id"], data["domain"]
    if not re.fullmatch("[a-f0-9]{32}", sid) or not valid_domain(domain):
        raise Problem("服务标识或域名无效")
    current = "/etc/trustforge/tls/" + sid + "/current"
    conf = data["config"]
    if [conf[k] for k in ("certificatePath","chainPath","privateKeyPath")] != [
            current + "/" + f for f in ("certificate.pem","chain.pem","private-key.pem")]:
        raise Problem("部署路径不匹配")
    sources = sites(web)
    path, desired = plan(sources, web, domain, current)
    for binary in ("openssl","ssh-keygen","sudo","visudo","sshd"):
        if not shutil.which(binary):
            raise Problem("缺少离线依赖 " + binary)
    registration = ETC / "services" / (sid + ".json")
    if registration.exists() and json.loads(registration.read_text()) != conf:
        raise Problem("目标已有不同服务配置，拒绝覆盖")
    if web == "apache2" and "ssl_module" not in run("apache2ctl", "-M"):
        run("a2enmod","ssl")
        test_web(web)
    state = ETC / "web" / sid
    if not state.exists():
        state.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=state.parent) as d:
            folder = Path(d)
            write(folder / "original", sources[path])
            write(folder / "managed", desired)
            write(folder / "site.json", json.dumps(dict(path=str(path), web=web, current=current)))
            # Preserve the original file even if setup is retried.
            state.mkdir(mode=0o700)
            for f in folder.iterdir():
                os.replace(f, state / f.name)
    elif (json.loads((state / "site.json").read_text())["path"] != str(path)
          or (state / "managed").read_text() != desired):
        raise Problem("已有站点备份与当前配置不同，请核对 /etc/trustforge/web")
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        for key in ("installer","helper"):
            write(root / key, base64.b64decode(data[key]))
        write(root / "deploy.pub", data["publicKey"] + "\n")
        run("bash", root/"installer", "--offline", "--helper-path", root/"helper",
            "--authorized-key-file", root/"deploy.pub", "--reload-action-id", conf["reloadActionId"],
            "--reload-cmd", f"/usr/bin/python3 -I {PROGRAM} activate {sid}", timeout=30)
    write(PROGRAM, base64.b64decode(data["program"]), 0o700)
    registry = ETC / "actions.json"
    actions = json.loads(registry.read_text())
    actions[conf["healthCheckId"]] = ["/usr/local/libexec/trustforge/check-tls","{service_id}","443",domain]
    write(registry,json.dumps(actions,indent=2))
    write(registration,json.dumps(conf,indent=2))


def install_ca(data):
    pem = data["rootCa"]
    if pem.count("BEGIN CERTIFICATE") != 1 or "PRIVATE KEY" in pem:
        raise Problem("CA 公钥证书格式异常")
    der = ssl.PEM_cert_to_DER_cert(pem)
    if hashlib.sha256(der).hexdigest().upper() != data.get("caFingerprint"):
        raise Problem("根 CA SHA-256 指纹不符，未安装")
    bundle = "/etc/ssl/certs/ca-certificates.crt"
    def trusted():
        return der in ssl.create_default_context(cafile=bundle).get_ca_certs(binary_form=True)
    with tempfile.TemporaryDirectory() as tmp:
        cert = Path(tmp) / "ca.crt"
        write(cert, pem)
        if "CA:TRUE" not in run("openssl", "x509", "-in", cert, "-noout", "-text"):
            raise Problem("未提供有效 CA 证书")
        run("openssl","verify","-check_ss_sig","-CAfile",cert,cert)
    ca = Path("/usr/local/share/ca-certificates/trustforge-" + data["zone"] + ".crt")
    if ca.exists() and ssl.PEM_cert_to_DER_cert(ca.read_text()) != der:
        raise Problem("原 CA 与当前根证书不同，请先完成 CA 轮换")
    if trusted():
        return
    new = not ca.exists()
    if new:
        write(ca,pem,0o644)
    try:
        run("update-ca-certificates",timeout=30)
        if not trusted():
            raise Problem("系统信任库未包含指定指纹的根 CA")
    except Exception:
        if new:
            ca.unlink()
            run("update-ca-certificates",timeout=30)
        raise


def enroll(data):
    if Path("/etc/trustforge/trustforge.env").exists() or active("trustforge"):
        raise Problem("拒绝在 TrustForge 主机上执行子服务器接入")
    if data["mode"] == "probe":
        web = detect()
        test_web(web)
        plan(sites(web), web, data["domain"], "/etc/trustforge/tls/probe/current")
        return web
    if "offlineFingerprint" in data:
        missing = [cmd for cmd in ("ssh-keygen","ip","openssl","sudo","visudo","sshd","update-ca-certificates","bash")
                   if not shutil.which(cmd)]
        if missing:
            raise Problem("目标机缺少命令 " + ", ".join(missing))
        host = run("ssh-keygen", "-E", "sha256", "-lf", "/etc/ssh/ssh_host_ed25519_key.pub").split()[1]
        if host != data["offlineFingerprint"]:
            raise Problem("SSH 主机指纹不匹配，已停止")
        ips = {a["local"] for nic in json.loads(run("ip","-j","-4","addr","show"))
               for a in nic.get("addr_info", [])}
        if data["expected"] not in ips:
            raise Problem("本机没有登记的 IPv4 地址")
        if enroll(dict(data,mode="probe")) != data["web"]:
            raise Problem("站点类型与登记不符")
    configure_dns(data["dns"], data["zone"], data["domain"], data["expected"], data.get("zones"))
    if data.get("rootCa"):
        install_ca(data)
    if data["mode"] == "install":
        install(data)
    return "ok"


def main():
    args = None
    activation = len(sys.argv) == 3 and sys.argv[1] == "activate" and re.fullmatch("[a-f0-9]{32}",sys.argv[2])
    if not activation and "payload" not in globals():
        parser = argparse.ArgumentParser(description="Configure and verify the internal DNS zone")
        for name in ("dns","zone","domain","expected"):
            parser.add_argument("--"+name, required=True)
        args = vars(parser.parse_args())
    if os.geteuid() != 0:
        raise Problem("请使用 sudo")
    os.umask(0o022)
    with open("/run/trustforge-enrollment.lock","a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if activation:
            switch(sys.argv[2])
        elif len(sys.argv) == 1 and "payload" in globals():
            print(enroll(payload))
        else:
            print(enroll(dict(args,mode="dns")))


if __name__ == "__main__":
    try:
        main()
    except Problem as exc:
        print("TFERROR:" + str(exc),file=sys.stderr)
        sys.exit(1)
    except Exception as exc:
        print("TFERROR:操作失败 " + type(exc).__name__,file=sys.stderr)
        sys.exit(1)
