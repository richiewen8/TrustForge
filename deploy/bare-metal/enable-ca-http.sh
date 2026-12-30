#!/usr/bin/env bash
# Add a DER-only bootstrap site to the stock v0.1.2 CA virtual host.
set -euo pipefail
[[ $EUID == 0 ]] || { echo '请使用 sudo bash'; exit 1; }
site=/etc/nginx/sites-available/trustforge-ca.conf
web=/var/www/trustforge-ca
[[ -f $site && ! -L $site && $site -ef /etc/nginx/sites-enabled/trustforge-ca.conf &&
   -d $web && ! -L $web && ! -L $web/root.cer ]] || { echo '请先部署 v0.1.2 CA 门户'; exit 1; }
domain=$(awk '$1=="server_name"{sub(/;$/,"",$2); print $2; exit}' "$site")
[[ $domain =~ ^[a-zA-Z0-9.-]+$ && $domain == *.* ]] || exit 1
openssl x509 -in /etc/trustforge/secrets/root_ca.crt -outform DER | cmp - "$web/root.cer" ||
    { echo '根证书不一致，停止配置'; exit 1; }
tmp=$(mktemp -d /root/trustforge-ca-http.XXXXXXXX)
cp -p "$site" "$tmp/original"
cat >"$tmp/bootstrap.html" <<EOF
<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>首次安装根证书 · TrustForge</title>
<style>
body{background:#f1f5fa;color:#19344b;font:16px/1.8 system-ui,sans-serif;margin:0}
main{max-width:680px;margin:5vh auto;background:white;padding:5%;border-radius:20px}
header{color:#14675b;font-weight:bold}h1{font-size:28px}h2{font-size:19px}
aside{background:#fff4df;border-left:4px solid #cd7600;padding:16px}
a{color:#096959}a[download]{background:#096959;color:white;padding:10px 20px;border-radius:8px;display:inline-block;text-decoration:none}
code{overflow-wrap:anywhere}section{border-top:1px solid #dde5ef;margin-top:24px}
</style><main><header>TrustForge　/　首次接入</header>
<h1>员工首次接入 · Employee setup</h1>
<aside>本页不登录。先通过公司可信渠道取得 IT 通知，核对下载文件的完整 SHA-256 后再运行。<br>Never enter credentials here. Verify the file against the SHA-256 sent separately by IT before running it.</aside>
<p><a href="/TrustForge-Setup.exe" download>下载 Windows x64 安装程序 · Download</a></p>
<p>连接内网或 VPN，安装后在 HTTPS 工作台登录，生成设备配对码，填入安装窗口，等待 IT 批准。</p>
<p>Connect to your office network or VPN. Sign in at the HTTPS workspace, generate a pairing code and paste it into Setup for IT approval.</p>
<h2>手动安装根证书 · Install the root CA</h2>
<details lang="en"><summary>English instructions</summary>
<aside>This HTTP page and download can be modified in transit. Obtain the expected SHA-256 fingerprint and verification steps independently from your administrator. Never enter credentials here.</aside>
<p>Save root.cer first. Verify the SHA-256 of the entire DER file against the trusted fingerprint. Stop if you cannot verify it. After verification, install it in the trusted root store. For Linux, convert DER to PEM before updating the trust store. Reopen your browser and check the HTTPS site.</p></details>
<aside>当前连接使用 HTTP，页面和文件可能被篡改。先向管理员独立取得 SHA-256 指纹和校验方法。不要输入密码，也不要直接运行此页面提供的命令。</aside>
<h2>1　下载证书</h2>
<a href="/root.cer" download>下载根证书 · Download DER</a>
<h2>2　核对文件</h2>
<p>先保存文件，不要直接安装。用可信工具计算整个 root.cer 文件的 SHA-256，逐位对照管理员通过其他可信渠道提供的 64 位指纹。无法核对或不一致时，请停止并联系管理员。</p>
<h2>3　确认一致后安装</h2>
<p>Windows 双击已核验的文件，选择「安装证书 → 当前用户 → 将所有的证书都放入下列存储 → 受信任的根证书颁发机构」。</p>
<p>macOS 使用「钥匙串访问」导入系统钥匙串并配置 SSL 信任。Linux 请先将已核验的 DER 转为 PEM，再更新系统信任库。手机请使用管理员核验并分发的文件。</p>
<section><p>安装完成后重新打开浏览器，前往 <a href="https://$domain/">HTTPS 证书门户</a> 验证，并查看各系统详细说明。</p></section></main></html>
EOF
install -m 0644 "$tmp/bootstrap.html" "$web/bootstrap-ready.html"
sed '/href="\/TrustForge-Setup.exe"/c\<aside>Windows 安装包尚未就绪，请联系 IT 在「CA 管理中心 → 首次部署向导」检查签名公钥和下载状态。请稍后刷新本页。<br>Windows Setup is not ready. Ask IT to check the deployment wizard and refresh this page later.</aside>' \
    "$tmp/bootstrap.html" > "$tmp/pending.html"
install -m 0644 "$tmp/pending.html" "$web/bootstrap.html"
cat >"$tmp/locations" <<'EOF'
    # TrustForge CA bootstrap
    root /var/www/trustforge-ca;
    add_header Cache-Control no-store always;
    add_header X-Content-Type-Options nosniff always;
    add_header Content-Security-Policy "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'" always;
    location = / { try_files /bootstrap.html =404; }
    location = /root.cer {
        types { }
        default_type application/octet-stream;
        try_files $uri =404;
    }
    location / { return 404; }
EOF
if ! grep -Fq '# TrustForge CA bootstrap' "$site"; then
    grep -Fxq "    return 308 https://$domain\$request_uri;" "$site" ||
        { echo '检测到自定义站点，请人工核对'; exit 1; }
    line=$(grep -Fnx "    return 308 https://$domain\$request_uri;" "$site" | cut -d: -f1)
    [[ $line =~ ^[0-9]+$ ]] || exit 1
    sed -e "${line}r $tmp/locations" -e "${line}d" "$site" >"$tmp/new"
    install -m 0644 "$tmp/new" "$site"
fi
# Match IPv4 literals only in the port 80 block. Keep the named HTTPS site unchanged.
if ! grep -Fq 'location = /TrustForge-Setup.exe' "$site"; then
    awk -v domain="$domain" '
        !done && $1=="server_name" && $2==domain";" {
            print "    server_name " domain " ~^[0-9]+[.][0-9]+[.][0-9]+[.][0-9]+$;"
            done=1
            next
        }
        /location = \/root[.]cer/ {
            print "    location = /TrustForge-Setup.exe { default_type application/octet-stream; try_files $uri =404; }"
        }
        {print}
        END {if(!done) exit 1}
    ' "$site" >"$tmp/ip"
    install -m 0644 "$tmp/ip" "$site"
fi
if ! grep -Fq 'bootstrap-live.html' "$site"; then
    # shellcheck disable=SC2016
    sed -e 's@location = / { try_files /bootstrap.html =404; }@location = / { try_files /bootstrap-live.html /bootstrap.html =503; }@' \
        -e 's@location = /TrustForge-Setup.exe { default_type application/octet-stream; try_files $uri =404; }@location = /TrustForge-Setup.exe { types { } default_type application/octet-stream; error_page 503 /bootstrap.html; try_files $uri =503; }\n    location = /bootstrap.html { internal; }@' "$site" >"$tmp/wizard"
    if ! grep -Fq 'bootstrap-live.html' "$tmp/wizard" || ! grep -Fq 'error_page 503 /bootstrap.html' "$tmp/wizard"; then
        echo '检测到自定义下载配置，请核对站点'; exit 1
    fi
    install -m 0644 "$tmp/wizard" "$site"
fi
rollback(){
    cp -p "$tmp/original" "$site"
    nginx -t && systemctl reload nginx
    echo "已尝试回退配置，备份在 $tmp/original"
    exit 1
}
nginx -t || rollback
if [[ ${1:-} != --prepare ]]; then
    systemctl reload nginx || rollback
    sleep 1
    check(){
        curl --noproxy '*' -fsS --max-time 5 --resolve "$domain:80:127.0.0.1" "http://$domain/$1" | cmp - "$web/$2"
    }
    for i in 1 2 3 4 5; do
        landing=bootstrap.html
        if [[ -s $web/bootstrap-live.html ]]; then landing=bootstrap-live.html; fi
        if check '' "$landing" && check root.cer root.cer; then break; fi
        [[ $i != 5 ]] || rollback
        sleep 1
    done
fi
echo "首次安装入口 http://$domain/  配置备份 $tmp/original"
sha256sum "$web/root.cer"
