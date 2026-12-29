// Employee setup runs from a shared or personalized executable. The MSI and invitation
// carry no device secret. Only the elevated process creates local credentials.
package main

import (
	"bytes"
	"crypto/rand"
	"crypto/sha256"
	"crypto/tls"
	"crypto/x509"
	_ "embed"
	"encoding/binary"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"net/http"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"syscall"
	"time"
	"unsafe"
)

//go:embed TrustForgeEndpoint.msi
var msi []byte

type Invitation struct {
	Portal, Pin, Invite string
	Key, Root           []byte
	IP, RootHash        string
	Minimum             int64
}
type Device struct {
	Portal, Pin, Token string
	Minimum            int64
}

func hash(b []byte) string  { return fmt.Sprintf("%x", sha256.Sum256(b)) }
func wide(s string) *uint16 { return syscall.StringToUTF16Ptr(s) }

var quiet = len(os.Args) == 2 && os.Args[1] == "--quiet"

func message(s string) {
	if quiet {
		return
	}
	syscall.NewLazyDLL("user32.dll").NewProc("MessageBoxW").Call(0, uintptr(unsafe.Pointer(wide(s))), uintptr(unsafe.Pointer(wide("TrustForge"))), 0)
}
func main() {
	exe, e := os.Executable()
	if e != nil {
		return
	}
	admin, _, _ := syscall.NewLazyDLL("shell32.dll").NewProc("IsUserAnAdmin").Call()
	if admin == 0 {
		if quiet {
			os.Exit(2)
		}
		result, _, _ := syscall.NewLazyDLL("shell32.dll").NewProc("ShellExecuteW").Call(0, uintptr(unsafe.Pointer(wide("runas"))), uintptr(unsafe.Pointer(wide(exe))), 0, 0, 1)
		if result <= 32 {
			message("安装需要管理员授权，请联系 IT。")
		}
		return
	}
	msg, e := install(exe)
	if e != nil {
		if quiet {
			fmt.Fprintln(os.Stderr, e)
		}
		message("安装未完成，请联系 IT。\n" + e.Error())
		os.Exit(1)
	}
	message(msg)
}

const pairingDialog = `
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
[Windows.Forms.Application]::EnableVisualStyles()
$form = New-Object Windows.Forms.Form
$form.Text = 'TrustForge · 绑定电脑 / Pair PC'
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MaximizeBox = $false
$form.ClientSize = New-Object Drawing.Size(520,235)
$form.AutoScaleMode = 'Dpi'
$form.TopMost = $true
$label = New-Object Windows.Forms.Label
$label.SetBounds(18,16,480,46)
$label.Text = '请在浏览器打开下方网址，登录后在「企业终端」生成设备配对码。 / Sign in at this address and generate a device pairing code.'
$url = New-Object Windows.Forms.TextBox
$url.SetBounds(18,66,480,26)
$url.ReadOnly = $true
$url.Text = $env:TF_WORKSPACE
$status = New-Object Windows.Forms.Label
$status.SetBounds(18,100,480,24)
$status.Text = '正在等待企业 DNS 和 HTTPS / Checking connectivity…'
$code = New-Object Windows.Forms.TextBox
$code.SetBounds(18,130,480,26)
$code.UseSystemPasswordChar = $true
$ok = New-Object Windows.Forms.Button
$ok.Text = '配对 / Pair'
$ok.SetBounds(358,174,140,38)
$ok.Enabled = $false
$ok.DialogResult = 'OK'
$form.AcceptButton = $ok
$form.Controls.AddRange(@($label,$url,$status,$code,$ok))
$timer = New-Object Windows.Forms.Timer
$timer.Interval = 500
$timer.add_Tick({
 if([IO.File]::Exists($env:TF_READY)){
  $status.Text = '请粘贴配对码，勿输入密码 / Paste pairing code only'
  $ok.Enabled = $code.Text.Trim() -match '^[0-9a-f]{32}$'
 }
})
$form.add_Shown({$form.Activate();$code.Focus();$timer.Start()})
$form.add_Deactivate({$form.TopMost=$false})
try {
 if($form.ShowDialog() -eq 'OK'){[Console]::Write($code.Text.Trim())}
} finally {$timer.Dispose();$form.Dispose()}
`

func prepare(inv Invitation, host, tmp, sys string, fresh bool) error {
	root, err := x509.ParseCertificate(inv.Root)
	ip := net.ParseIP(inv.IP)
	if err != nil || !root.IsCA || root.CheckSignatureFrom(root) != nil || hash(inv.Root) != inv.RootHash ||
		ip.To4() == nil || !ip.IsGlobalUnicast() || !strings.HasPrefix(host, "portal.") || inv.Invite != "" {
		return errors.New("企业安装包无效，请向 IT 获取新版本")
	}
	// Verify the live portal against the embedded root before changing machine trust.
	pool := x509.NewCertPool()
	pool.AddCert(root)
	conn, err := tls.DialWithDialer(&net.Dialer{Timeout: 8 * time.Second}, "tcp", net.JoinHostPort(inv.IP, "443"),
		&tls.Config{ServerName: host, RootCAs: pool, MinVersion: tls.VersionTLS12})
	if err != nil {
		return fmt.Errorf("请连接企业网络或 VPN，并核对工作台地址与证书 / Portal TLS: %w", err)
	}
	conn.Close()
	path := filepath.Join(tmp, "root.cer")
	if err = os.WriteFile(path, inv.Root, 0600); err != nil {
		return err
	}
	if err = exec.Command(filepath.Join(sys, "certutil.exe"), "-addstore", "Root", path).Run(); err != nil {
		return errors.New("企业根证书导入失败，请联系管理员")
	}
	if fresh {
		// Seed the existing reversible VPN detector until a central policy arrives.
		policy, _ := json.Marshal(map[string]string{
			"Domain": strings.TrimPrefix(host, "portal."), "Primary": inv.IP, "PortalIP": inv.IP,
			"Mode": "auto", "Interface": "auto", "CIDR": "auto",
			"SangforInterface": "auto", "SangforCIDR": "auto",
			"HuaweiInterface": "auto", "HuaweiCIDR": "auto",
		})
		return os.WriteFile(filepath.Join(tmp, "bootstrap.json"), policy, 0600)
	}
	return nil
}

func install(exe string) (string, error) {
	raw, e := os.ReadFile(exe)
	if e != nil {
		return "", e
	}
	if len(raw) < 4 {
		return "", errors.New("invalid package")
	}
	var inv Invitation
	n := int(binary.LittleEndian.Uint32(raw[len(raw)-4:]))
	if n < 1 || n > 16384 || n > len(raw)-4 || json.Unmarshal(raw[len(raw)-4-n:len(raw)-4], &inv) != nil || hash(inv.Key) != inv.Pin || (len(inv.Invite) != 64 && len(inv.Root) == 0) || inv.Minimum < 1 {
		return "", errors.New("请从统一工作台重新下载个人安装包")
	}
	base, e := url.Parse(inv.Portal)
	if e != nil || base.Scheme != "https" || base.Hostname() == "" || base.User != nil || inv.Portal != "https://"+base.Host {
		return "", errors.New("工作台地址无效")
	}
	pf := os.Getenv("ProgramFiles")
	tmp, e := os.MkdirTemp(pf, "TFSetup-")
	if e != nil {
		return "", e
	}
	defer os.RemoveAll(tmp)
	msiPath := filepath.Join(tmp, "endpoint.msi")
	if e = os.WriteFile(msiPath, msi, 0600); e != nil {
		return "", e
	}
	sys := filepath.Join(os.Getenv("SystemRoot"), "System32")
	if e = exec.Command(filepath.Join(sys, "icacls.exe"), tmp, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F").Run(); e != nil {
		return "", e
	}

	dir := filepath.Join(os.Getenv("ProgramData"), "TrustForgeAgent")
	src := dir
	var d Device
	existing, e := os.ReadFile(filepath.Join(dir, "config.json"))
	fresh := os.IsNotExist(e)
	if fresh {
		src = tmp
		var secret [32]byte
		if _, e = rand.Read(secret[:]); e != nil {
			return "", e
		}
		d = Device{inv.Portal, inv.Pin, fmt.Sprintf("%x", secret), inv.Minimum}
		config, _ := json.Marshal(d)
		if e = os.WriteFile(filepath.Join(tmp, "config.json"), config, 0600); e != nil {
			return "", e
		}
		if e = os.WriteFile(filepath.Join(tmp, "signing.pem"), inv.Key, 0600); e != nil {
			return "", e
		}
	} else if e != nil || json.Unmarshal(bytes.TrimPrefix(existing, []byte{239, 187, 191}), &d) != nil || !strings.EqualFold(d.Pin, inv.Pin) || d.Portal != inv.Portal {
		return "", errors.New("原有设备属于其他工作台或签名密钥不匹配，已保留原配置")
	}
	if !fresh {
		key, err := os.ReadFile(filepath.Join(dir, "signing.pem"))
		if err != nil || hash(key) != inv.Pin || len(d.Token) != 64 {
			return "", errors.New("请核对原设备的配置和签名公钥")
		}
	}
	shared := len(inv.Root) != 0
	if shared {
		if quiet {
			return "", errors.New("通用安装包需要交互式配对")
		}
		if err := prepare(inv, base.Hostname(), tmp, sys, fresh); err != nil {
			return "", err
		}
	}
	mode := "/passive"
	if quiet {
		mode = "/qn"
	}
	cmd := exec.Command(filepath.Join(sys, "msiexec.exe"), "/i", msiPath, mode, "/norestart")
	if e = cmd.Run(); e != nil {
		return "", fmt.Errorf("MSI: %w", e)
	}
	ps := filepath.Join(sys, "WindowsPowerShell", "v1.0", "powershell.exe")
	script := filepath.Join(pf, "TrustForge Endpoint", "install-windows.ps1")
	cmd = exec.Command(ps, "-NoProfile", "-NonInteractive", "-File", script, "-EnrollmentDirectory", src, "-ExpectedPin", inv.Pin, "-Employee")
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true}
	if output, err := cmd.CombinedOutput(); err != nil {
		if quiet {
			fmt.Fprint(os.Stderr, string(output))
		}
		return "", fmt.Errorf("请检查 PowerShell 执行策略和本机权限 (%w)", err)
	}
	client := http.Client{Timeout: 12 * time.Second, CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
	if shared {
		client.Transport = &http.Transport{}
		// Suppress only the console. SW_HIDE can suppress the first GUI window too.
		marker := filepath.Join(tmp, "ready")
		prompt := exec.Command(ps, "-NoProfile", "-STA", "-Command", pairingDialog)
		prompt.Env = append(os.Environ(), "TF_WORKSPACE="+inv.Portal, "TF_READY="+marker)
		prompt.SysProcAttr = &syscall.SysProcAttr{CreationFlags: 0x08000000}
		var out bytes.Buffer
		prompt.Stdout = &out
		if err := prompt.Start(); err != nil {
			return "", errors.New("无法启动配对窗口，请检查 Windows PowerShell")
		}
		done := make(chan error, 1)
		go func() { done <- prompt.Wait() }()
		probe := http.Client{Transport: client.Transport, CheckRedirect: client.CheckRedirect, Timeout: 3 * time.Second}
		deadline := time.Now().Add(90 * time.Second)
		for {
			if resp, err := probe.Head(inv.Portal + "/"); err == nil {
				resp.Body.Close()
				if resp.StatusCode == 200 && os.WriteFile(marker, nil, 0600) == nil {
					break
				}
			}
			if time.Now().After(deadline) {
				prompt.Process.Kill()
				<-done
				return "", errors.New("请确认企业 DNS 能解析 " + base.Hostname() + "，并检查系统时间、VPN 与 HTTPS 证书")
			}
			select {
			case <-done:
				return "", errors.New("配对窗口已关闭或启动失败，请检查 Windows PowerShell 和 .NET")
			case <-time.After(2 * time.Second):
			}
		}
		if err := <-done; err != nil {
			return "", errors.New("无法显示配对窗口，请检查 Windows PowerShell 和 .NET")
		}
		code := strings.ToLower(strings.TrimSpace(out.String()))
		if _, invalid := hex.DecodeString(code); invalid != nil || len(code) != 32 {
			return "", errors.New("配对已取消或配对码无效，请重新运行安装程序")
		}
		inv.Invite = hash([]byte("pair:" + code))
	}
	key := hash([]byte(d.Token))
	name, _ := os.Hostname()
	body, _ := json.Marshal(map[string]string{"name": name, "key": key, "invite": inv.Invite})
	resp, e := client.Post(inv.Portal+"/api/v1/endpoint/apply", "application/json", bytes.NewReader(body))
	if e != nil {
		return "", errors.New("请连接企业网络，确认工作台 HTTPS 受信任后重新运行安装程序")
	}
	defer resp.Body.Close()
	if resp.StatusCode == 208 && !fresh {
		return "原有客户端已升级，设备身份已保留。", nil
	}
	if resp.StatusCode != 204 {
		if shared {
			return "", fmt.Errorf("请在工作台生成新配对码并重试，若设备已有申请请联系 IT (HTTP %d)", resp.StatusCode)
		}
		return "", fmt.Errorf("请从工作台重新下载个人安装包 (HTTP %d)", resp.StatusCode)
	}
	return "安装完成，请等待管理员确认。\n计算机：" + name + "\n设备编号：" + hash([]byte(key))[:12], nil
}
