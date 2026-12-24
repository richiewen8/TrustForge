"""Publish only normalized public X.509 certificates and an offline installation guide."""
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path
from urllib.parse import urlsplit


def publish(path, data):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as f:
        f.write(data)
    os.chmod(f.name, 0o644)
    os.replace(f.name, path)


def openssl(*args, data=None):
    return subprocess.run(["openssl", *args], input=data, stdout=subprocess.PIPE, check=True).stdout


def generate(directory, base, out, anchor):
    uri = urlsplit(directory)
    host = uri.hostname or ""
    provisioner = re.fullmatch(r"/acme/([A-Za-z0-9_.-]+)/directory", uri.path)
    if (uri.scheme != "https" or uri.netloc != f"{host}:{uri.port}" or uri.port == 443
            or not re.fullmatch(r"(?:[a-z0-9][a-z0-9-]*\.)+[a-z0-9][a-z0-9-]*", host)
            or uri.query or uri.fragment or not provisioner):
        raise ValueError("请检查本机 ACME 目录地址")
    config = json.loads((base / "config/ca.json").read_text())
    issuer = next(p for p in config["authority"]["provisioners"]
                  if p["type"].lower() == "acme" and p["name"] == provisioner[1])
    root = base / "certs/root_ca.crt"
    intermediate = base / "certs/intermediate_ca.crt"
    openssl("verify", "-trusted", root, "-check_ss_sig", root, intermediate)
    der = openssl("x509", "-in", root, "-outform", "DER")
    if der != openssl("x509", "-in", anchor, "-outform", "DER"):
        raise ValueError("平台与本机 CA 根证书不一致，停止发布")
    fingerprint = hashlib.sha256(der).hexdigest().upper()
    files = {"root.cer": der, "root.crt": openssl("x509", "-in", root),
             "intermediate.crt": openssl("x509", "-in", intermediate)}
    policy = dict(directory=directory, duration=issuer.get("claims", {}).get("defaultTLSCertDuration"),
                  crl=bool(config.get("crl", {}).get("enabled")))
    files["policy.json"] = json.dumps(policy).encode()
    files["index.html"] = PAGE.replace("@host", host).replace("@pin", fingerprint).encode()
    out.mkdir(mode=0o755, parents=True, exist_ok=True)
    for name, content in files.items():
        publish(out / name, content)
    return host


PAGE = """<!doctype html>
<html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>内网证书服务 · TrustForge</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#f1f5fa;color:#192f48;font:16px/1.75 system-ui,sans-serif}
main{max-width:900px;margin:auto;padding:30px 5%}header{font-weight:700;color:#18665d;letter-spacing:.06em}
section,details{background:white;border:1px solid #d9e2eb;border-radius:16px;padding:16px 24px;margin:12px 0}
section{background:#102f48;color:#fff;padding:26px}h1{margin:0;font-size:clamp(24px,5vw,36px)}
h2{font-size:20px;margin-top:30px}summary{cursor:pointer;font-weight:bold}a{color:#006f67}
section a{background:#8aefcf;color:#12364a;display:inline-block;margin:4px 8px 4px 0;padding:9px 16px;border-radius:8px;text-decoration:none;font-weight:bold}
code,pre{white-space:pre-wrap;overflow-wrap:anywhere}pre{background:#eaf2f7;padding:12px;border-radius:8px}
section code{display:block;color:#99eedb;user-select:all}footer{font-size:14px;margin:24px 0}
</style><main><header>TrustForge　/　@host</header>
<section><h1>内网证书服务</h1><p>为设备安装根证书，安全访问组织内的 HTTPS 服务。每台设备通常只需安装一次。</p>
<a href="/root.cer" download>下载根证书 · DER</a><a href="/root.crt" download>下载根证书 · PEM</a>
<p>根证书 SHA-256 指纹（DER）<code>@pin</code></p></section>
<details lang="en"><summary>English · Install the root CA</summary>
<p>Obtain the expected SHA-256 certificate fingerprint from your administrator through a separate trusted channel. If your device does not trust this site, ask for offline distribution or use the HTTP bootstrap page and independently verify the entire DER file. Do not bypass certificate warnings.</p>
<p>Windows and macOS: download <a href="/root.cer">root.cer</a>, verify the SHA-256 file hash, then import into Trusted Root Certification Authorities or Keychain Access. Linux: download <a href="/root.crt">root.crt</a> and verify the certificate fingerprint with openssl x509 -in root.crt -noout -fingerprint -sha256. On Ubuntu install the verified file under /usr/local/share/ca-certificates/ and run sudo update-ca-certificates.</p>
<p>On iOS and Android use the verified certificate supplied by your administrator. Enable trust for the installed root and reopen the HTTPS portal. Never trust an intermediate as a root.</p></details>
<h2>01　先确认来源</h2>
<p>请向管理员当面或通过已验证的渠道取得指纹。下载后与独立获取的指纹逐位比对，忽略大小写和冒号。不一致时停止安装。首次访问若遇到证书警告，可使用管理员核验的离线文件，或从 HTTP 首次安装入口下载 DER 并独立核验整个文件。不要跳过警告。</p>
<h2>02　选择设备并安装</h2>
<details open><summary>Windows · Edge / Chrome</summary>
<p>下载 DER，在下载目录打开 PowerShell，核对以下输出。</p><pre>Get-FileHash .\\root.cer -Algorithm SHA256</pre>
<p>确认一致后，将根证书导入当前用户的「受信任的根证书颁发机构」。</p>
<pre>Import-Certificate -FilePath .\\root.cer -CertStoreLocation Cert:\\CurrentUser\\Root</pre></details>
<details><summary>Ubuntu / Debian · Linux 服务器</summary>
<p>下载 PEM，在文件所在目录核对指纹。</p><pre>openssl x509 -in root.crt -noout -fingerprint -sha256</pre>
<p>一致后执行</p><pre>sudo install -m 644 root.crt /usr/local/share/ca-certificates/trustforge-root-ca.crt
sudo update-ca-certificates</pre></details>
<details><summary>RHEL / Rocky Linux / Fedora</summary>
<p>下载 PEM，先运行 openssl x509 -in root.crt -noout -fingerprint -sha256 核对指纹。一致后执行</p>
<pre>sudo install -m 644 root.crt /etc/pki/ca-trust/source/anchors/trustforge-root-ca.crt
sudo update-ca-trust extract</pre></details>
<details><summary>macOS · Safari</summary><p>下载 DER，在下载目录执行 shasum -a 256 root.cer。核对一致后打开「钥匙串访问」，将 root.cer 导入「系统」，双击证书展开「信任」，将 SSL 设为「始终信任」，关闭并用管理员权限确认。</p></details>
<details><summary>iPhone / iPad</summary><p>由管理员核对 DER 指纹并安全分发。在设置中打开已下载的描述文件并安装。进入「设置 → 通用 → 关于本机 → 证书信任设置」，为该根证书启用完全信任。</p></details>
<details><summary>Android</summary><p>由管理员核对并分发 DER 文件。在设置中搜索「安装证书」，选择「CA 证书」，验证锁屏密码后选择 root.cer。部分应用不接受用户安装的 CA。</p></details>
<h2>03　验证连接</h2><p>重启浏览器并重新打开 https://@host/，确认没有证书警告。命令行可执行</p>
<pre>curl -fsSI https://@host/</pre>
<footer>运维人员可<a href="/intermediate.crt" download>下载中间证书</a>用于检查服务器证书链。不要把中间证书安装到受信任的根目录。</footer></main></html>"""


if __name__ == "__main__":
    print(generate(sys.argv[1], Path("/etc/step-ca"), Path("/var/www/trustforge-ca"),
                   Path("/etc/trustforge/secrets/root_ca.crt")))
