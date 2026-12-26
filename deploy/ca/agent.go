// TrustForge root agent. Only signed, single-certificate additions are supported.
package main

import (
	"bytes"
	"crypto"
	"crypto/rsa"
	"crypto/sha256"
	"crypto/x509"
	"encoding/json"
	"encoding/pem"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"time"
)

type Config struct {
	Portal, Token, Pin string
	Minimum            int64
}
type Envelope struct{ Payload, Signature []byte }
type Update struct {
	Sequence           int64
	Root, Intermediate []byte
	Previous           string
	Expires            int64
}
type State struct {
	Sequence    int64
	Fingerprint string
}

func digest(b []byte) string { return fmt.Sprintf("%x", sha256.Sum256(b)) }
func verify(raw, key []byte, previous State, now time.Time) (Update, error) {
	var env Envelope
	var u Update
	invalid := errors.New("invalid signature, chain, time or version")
	block, _ := pem.Decode(key)
	if block == nil || len(raw) > 65536 || json.Unmarshal(raw, &env) != nil {
		return u, invalid
	}
	pub, e := x509.ParsePKIXPublicKey(block.Bytes)
	r, ok := pub.(*rsa.PublicKey)
	h := sha256.Sum256(env.Payload)
	if e != nil || !ok || r.N.BitLen() < 3072 || rsa.VerifyPKCS1v15(r, crypto.SHA256, h[:], env.Signature) != nil || json.Unmarshal(env.Payload, &u) != nil {
		return u, invalid
	}
	if u.Sequence < 1 || u.Sequence < previous.Sequence || now.Unix() >= u.Expires || (u.Sequence == previous.Sequence && digest(u.Root) != previous.Fingerprint) {
		return u, invalid
	}
	root, e := x509.ParseCertificate(u.Root)
	if e != nil || !root.IsCA || !bytes.Equal(root.RawIssuer, root.RawSubject) || root.CheckSignatureFrom(root) != nil {
		return u, invalid
	}
	inter, e := x509.ParseCertificate(u.Intermediate)
	if e != nil || !inter.IsCA || inter.CheckSignatureFrom(root) != nil {
		return u, invalid
	}
	for _, c := range []*x509.Certificate{root, inter} {
		if now.Before(c.NotBefore) || !now.Before(c.NotAfter) {
			return u, invalid
		}
	}
	return u, nil
}

func save(path string, data []byte) error {
	f, e := os.CreateTemp(filepath.Dir(path), "tf-")
	if e != nil {
		return e
	}
	defer os.Remove(f.Name())
	if _, e = f.Write(data); e != nil {
		f.Close()
		return e
	}
	if e = f.Close(); e != nil {
		return e
	}
	return os.Rename(f.Name(), path)
}

func trust(root []byte, dir string) error {
	if runtime.GOOS == "windows" {
		file := filepath.Join(dir, "root.cer")
		if e := save(file, root); e != nil {
			return e
		}
		exe := filepath.Join(os.Getenv("SystemRoot"), "System32", "certutil.exe")
		if e := exec.Command(exe, "-addstore", "-f", "Root", file).Run(); e != nil {
			return e
		}
		ps := filepath.Join(os.Getenv("SystemRoot"), "System32", "WindowsPowerShell", "v1.0", "powershell.exe")
		return exec.Command(ps, "-NoProfile", "-NonInteractive", "-Command", `$sha=[Security.Cryptography.SHA256]::Create(); if (!(Get-ChildItem Cert:\LocalMachine\Root | Where-Object { [BitConverter]::ToString($sha.ComputeHash($_.RawData)).Replace('-','') -eq '`+digest(root)+`' })) {exit 1}`).Run()
	}
	file := "/usr/local/share/ca-certificates/trustforge-" + digest(root) + ".crt"
	cert := pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: root})
	verifyInstalled := func() error {
		return exec.Command("/usr/bin/openssl", "verify", "-CAfile", "/etc/ssl/certs/ca-certificates.crt", file).Run()
	}
	if existing, err := os.ReadFile(file); err == nil && bytes.Equal(existing, cert) && verifyInstalled() == nil {
		return nil
	}
	if e := save(file, cert); e != nil {
		return e
	}
	if e := os.Chmod(file, 0644); e != nil {
		return e
	}
	if e := exec.Command("/usr/sbin/update-ca-certificates").Run(); e != nil {
		return e
	}
	return verifyInstalled()
}

func run() error {
	dir := "/etc/trustforge-agent"
	if runtime.GOOS == "windows" {
		dir = filepath.Join(os.Getenv("ProgramData"), "TrustForgeAgent")
	}
	data, e := os.ReadFile(filepath.Join(dir, "config.json"))
	if e != nil {
		return e
	}
	var cfg Config
	if json.Unmarshal(bytes.TrimPrefix(data, []byte{239, 187, 191}), &cfg) != nil || len(cfg.Token) != 64 {
		return errors.New("invalid configuration")
	}
	key, e := os.ReadFile(filepath.Join(dir, "signing.pem"))
	if e != nil || digest(key) != strings.ToLower(cfg.Pin) {
		return errors.New("signing pin mismatch")
	}
	if len(os.Args) == 2 {
		switch os.Args[1] {
		case "network", "diagnose", "restore":
			return network(dir, cfg, os.Args[1])
		default:
			return errors.New("expected network, diagnose, restore or import FILE")
		}
	}
	file := filepath.Join(dir, "state.json")
	var prev State
	if data, e = os.ReadFile(file); e == nil {
		if json.Unmarshal(data, &prev) != nil || prev.Sequence <= 0 || len(prev.Fingerprint) != 64 {
			return errors.New("invalid local state")
		}
	} else if !os.IsNotExist(e) {
		return e
	}
	if cfg.Minimum > prev.Sequence {
		prev = State{Sequence: cfg.Minimum - 1}
	}
	offline := len(os.Args) == 3 && os.Args[1] == "import"
	if offline {
		data, e = os.ReadFile(os.Args[2])
	} else {
		base, err := url.Parse(cfg.Portal)
		if err != nil || base.Scheme != "https" || base.Host == "" || base.User != nil || base.RawQuery != "" || base.Fragment != "" || (base.Path != "" && base.Path != "/") {
			return errors.New("invalid HTTPS origin")
		}
		client := http.Client{Timeout: 20 * time.Second, CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
		post := func(status string, s State) ([]byte, error) {
			b, _ := json.Marshal(map[string]any{"status": status, "fingerprint": s.Fingerprint, "sequence": s.Sequence})
			req, err := http.NewRequest("POST", "https://"+base.Host+"/api/v1/ca-agent", bytes.NewReader(b))
			if err != nil {
				return nil, err
			}
			req.Header.Set("Authorization", "Device "+cfg.Token)
			req.Header.Set("Content-Type", "application/json")
			resp, err := client.Do(req)
			if err != nil {
				return nil, err
			}
			defer resp.Body.Close()
			if resp.StatusCode != 200 && resp.StatusCode != 204 {
				return nil, fmt.Errorf("HTTP %d", resp.StatusCode)
			}
			return io.ReadAll(io.LimitReader(resp.Body, 65537))
		}
		data, e = post("check", prev)
		if e != nil || len(data) == 0 {
			return e
		}
		next, err := apply(data, key, prev, dir, file)
		if err != nil {
			post("failed", prev)
			return err
		}
		_, e = post("installed", next)
		return e
	}
	if e != nil {
		return e
	}
	_, e = apply(data, key, prev, dir, file)
	return e
}

func apply(data, key []byte, prev State, dir, file string) (State, error) {
	u, e := verify(data, key, prev, time.Now())
	if e != nil {
		return prev, e
	}
	next := State{u.Sequence, digest(u.Root)}
	if e = trust(u.Root, dir); e != nil {
		return prev, e
	}
	body, _ := json.Marshal(next)
	return next, save(file, body)
}
func main() {
	if e := run(); e != nil {
		fmt.Fprintln(os.Stderr, e)
		os.Exit(1)
	}
}
