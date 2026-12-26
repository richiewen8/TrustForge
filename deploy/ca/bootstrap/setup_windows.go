// Employee setup runs from one personalized executable. The MSI and invitation
// carry no device secret. Only the elevated process creates local credentials.
package main

import (
	"bytes"
	"crypto/rand"
	"crypto/sha256"
	_ "embed"
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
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
	Key                 []byte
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
	if n < 1 || n > 16384 || n > len(raw)-4 || json.Unmarshal(raw[len(raw)-4-n:len(raw)-4], &inv) != nil || hash(inv.Key) != inv.Pin || len(inv.Invite) != 64 || inv.Minimum < 1 {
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
		return "", fmt.Errorf("请从工作台重新下载个人安装包 (HTTP %d)", resp.StatusCode)
	}
	return "安装完成，请等待管理员确认。\n计算机：" + name + "\n设备编号：" + hash([]byte(key))[:12], nil
}
