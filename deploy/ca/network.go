package main

import (
	"bytes"
	"context"
	"crypto/tls"
	_ "embed"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"strings"
	"time"
)

// An empty Mode preserves the per-profile native flags of pre-0.3.3 policies.
type Policy struct {
	Interface        string
	CIDR             string
	Domain           string
	Primary          string
	Secondary        string
	PortalIP         string
	SangforInterface string
	SangforCIDR      string
	SangforNative    bool
	HuaweiInterface  string
	HuaweiCIDR       string
	HuaweiNative     bool
	OpenVPNNative    bool
	Mode             string
	vendor           string
	bootstrap        bool
}
type Binding struct {
	Policy
	Index  int
	Server string
}
type Distribution struct {
	Revision        int64
	Policy          *Policy
	UpgradeRequired bool
}
type Report struct {
	Revision                          int64
	Adapter, Prefix                   string
	VPN                               string
	HasBackup                         bool
	OS                                string
	Mode                              string
	Primary, Secondary, System, HTTPS bool
	Ticket                            string
}

type tunnel struct {
	name, iface, cidr string
	native            bool
}

func (p Policy) tunnels() []tunnel {
	return []tunnel{
		{"openvpn", p.Interface, p.CIDR, p.OpenVPNNative},
		{"sangfor", p.SangforInterface, p.SangforCIDR, p.SangforNative},
		{"huawei", p.HuaweiInterface, p.HuaweiCIDR, p.HuaweiNative},
	}
}
func validPolicy(p Policy, host string) bool {
	switch p.Mode {
	case "", "native", "auto", "managed":
	default:
		return false
	}
	seen := map[string][]netip.Prefix{}
	for _, t := range p.tunnels() {
		if t.iface == "" && t.cidr == "" && !t.native {
			continue
		}
		if t.iface == "auto" && t.cidr == "auto" {
			seen[t.name+"-auto"] = nil
			continue
		}
		prefix, e := netip.ParsePrefix(t.cidr)
		if e != nil || !prefix.Addr().Is4() || prefix.Bits() < 8 || prefix != prefix.Masked() || t.iface == "" || len(t.iface) > 128 || strings.ContainsAny(t.iface, "\x00\r\n") {
			return false
		}
		if t.iface == "auto" {
			seen[t.name+"-auto"] = nil
			continue
		}
		for _, other := range seen[t.iface] {
			if prefix.Overlaps(other) {
				return false
			}
		}
		seen[t.iface] = append(seen[t.iface], prefix)
	}
	if len(seen) == 0 {
		return false
	}
	if p.Domain != strings.ToLower(p.Domain) || !strings.Contains(p.Domain, ".") || !strings.HasSuffix(strings.ToLower(host), "."+p.Domain) {
		return false
	}
	for _, part := range strings.Split(p.Domain, ".") {
		if len(part) == 0 || len(part) > 63 || part[0] == '-' || part[len(part)-1] == '-' || strings.Trim(part, "abcdefghijklmnopqrstuvwxyz0123456789-") != "" {
			return false
		}
	}
	ips := []string{p.Primary, p.PortalIP}
	if p.Secondary != "" {
		ips = append(ips, p.Secondary)
	}
	for _, ip := range ips {
		a, err := netip.ParseAddr(ip)
		if err != nil || !a.Is4() || !a.IsGlobalUnicast() {
			return false
		}
	}
	return p.Primary != p.Secondary
}
func matchTunnel(p Policy, iface net.Interface, addresses []net.Addr) bool {
	if (p.Interface != "auto" && iface.Name != p.Interface) || iface.Flags&net.FlagUp == 0 || iface.Flags&net.FlagLoopback != 0 {
		return false
	}
	prefix, _ := netip.ParsePrefix(p.CIDR)
	for _, addr := range addresses {
		a, e := netip.ParsePrefix(addr.String())
		if e == nil && a.Addr().Is4() && a.Addr().IsGlobalUnicast() && (prefix.Contains(a.Addr()) || (p.Interface == "auto" && p.CIDR == "auto")) {
			return true
		}
	}
	return false
}
func resolves(host, expected, server string, link *net.Interface) bool {
	ctx, cancel := context.WithTimeout(context.Background(), 2300*time.Millisecond)
	defer cancel()
	r := net.DefaultResolver
	if server != "" {
		r = &net.Resolver{PreferGo: true, Dial: func(ctx context.Context, network, _ string) (net.Conn, error) {
			c, e := (&net.Dialer{}).DialContext(ctx, network, net.JoinHostPort(server, "53"))
			if e != nil {
				return nil, e
			}
			local, _, _ := net.SplitHostPort(c.LocalAddr().String())
			addrs, _ := link.Addrs()
			for _, addr := range addrs {
				if strings.Split(addr.String(), "/")[0] == local {
					return c, nil
				}
			}
			c.Close()
			return nil, errors.New("DNS route outside VPN")
		}}
	}
	ips, _ := r.LookupHost(ctx, host+".")
	for _, ip := range ips {
		if ip == expected || expected == "" {
			return true
		}
	}
	return false
}

//go:embed nrpt.ps1
var nrpt string

func configure(b Binding, remove bool) error {
	ctx, cancel := context.WithTimeout(context.Background(), 15*time.Second)
	defer cancel()
	if runtime.GOOS == "windows" {
		ps := filepath.Join(os.Getenv("SystemRoot"), "System32", "WindowsPowerShell", "v1.0", "powershell.exe")
		cmd := exec.CommandContext(ctx, ps, "-NoProfile", "-NonInteractive", "-Command", nrpt)
		server := b.Server
		if remove {
			server = ""
		}
		cmd.Env = append(os.Environ(), "TF_ZONE="+b.Domain, "TF_DNS="+server)
		cmd.Stderr = os.Stderr
		return cmd.Run()
	}
	iface, e := net.InterfaceByIndex(b.Index)
	if e != nil || iface.Name != b.Interface {
		if remove {
			return nil
		}
		return errors.New("link changed")
	}
	link := fmt.Sprint(b.Index)
	run := func(args ...string) (string, error) {
		cmd := exec.CommandContext(ctx, "/usr/bin/resolvectl", args...)
		cmd.Env = append(os.Environ(), "LC_ALL=C")
		out, e := cmd.Output()
		_, value, _ := strings.Cut(string(out), ":")
		return strings.TrimSpace(value), e
	}
	dns, e := run("dns", link)
	if e != nil {
		return e
	}
	zone, e := run("domain", link)
	if e != nil {
		return e
	}
	if remove && dns == "" && zone == "" {
		return nil
	}
	if (dns != "" && dns != b.Primary && dns != b.Secondary) || (zone != "" && zone != "~"+b.Domain) {
		return errors.New("VPN DNS changed externally")
	}
	if remove {
		// Clear only our DNS and route-only suffix. Do not revert unrelated link settings.
		if _, e = run("dns", link, ""); e == nil {
			_, e = run("domain", link, "")
		}
		return e
	}
	if zone == "" {
		if _, e = run("domain", link, "~"+b.Domain); e != nil {
			return e
		}
	}
	if dns != b.Server {
		_, e = run("dns", link, b.Server)
	}
	return e
}

type networkOps struct {
	detect func(Policy) (*net.Interface, error)
	probe  func(string, string, string, *net.Interface) bool
	apply  func(Binding, bool) error
	empty  func(int) error
}

func autoIndexes(vendor string) (map[int]bool, error) {
	indexes := map[int]bool{}
	if runtime.GOOS != "windows" {
		return indexes, nil
	}
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	ps := filepath.Join(os.Getenv("SystemRoot"), "System32", "WindowsPowerShell", "v1.0", "powershell.exe")
	// Only fixed, local expressions are passed to PowerShell. Vendor aliases can be localized.
	filter := `$_.InterfaceDescription -match 'OpenVPN|TAP-Windows|ovpn-dco' -or ($_.InterfaceDescription -match 'Wintun' -and $_.Name -match 'OpenVPN|ovpn')`
	switch vendor {
	case "sangfor":
		filter = `($_.InterfaceDescription+' '+$_.Name) -match 'Sangfor|EasyConnect|深信服'`
	case "huawei":
		filter = `($_.InterfaceDescription+' '+$_.Name) -match 'SecoClient|((Huawei|华为).*(VPN|Virtual|Tunnel|虚拟))'`
	}
	out, e := exec.CommandContext(ctx, ps, "-NoProfile", "-NonInteractive", "-Command",
		`$ErrorActionPreference='Stop'; Get-NetAdapter -IncludeHidden | Where-Object { `+filter+` } | ForEach-Object { $_.ifIndex }`).Output()
	if e != nil {
		return nil, e
	}
	for _, value := range strings.Fields(string(out)) {
		i, err := strconv.Atoi(value)
		if err != nil {
			return nil, err
		}
		indexes[i] = true
	}
	return indexes, nil
}

func autoCandidate(i net.Interface, indexes map[int]bool, vendor string) bool {
	if runtime.GOOS == "windows" {
		return indexes[i.Index]
	}
	name := strings.ToLower(i.Name)
	switch vendor {
	case "sangfor":
		return strings.HasPrefix(name, "sangfor") || strings.HasPrefix(name, "easyconnect")
	case "huawei":
		return strings.HasPrefix(name, "secoclient") || strings.HasPrefix(name, "huaweivpn")
	}
	return strings.HasPrefix(i.Name, "tun") || strings.HasPrefix(i.Name, "tap") || strings.HasPrefix(i.Name, "ovpn") || strings.HasPrefix(i.Name, "openvpn")
}

func observedPrefix(i *net.Interface, p Policy) string {
	addresses, _ := i.Addrs()
	for _, a := range addresses {
		if matchTunnel(p, *i, []net.Addr{a}) {
			prefix, _ := netip.ParsePrefix(a.String())
			return prefix.Masked().String()
		}
	}
	return ""
}

func detect(p Policy) (*net.Interface, error) {
	ifaces, e := net.Interfaces()
	if e != nil {
		return nil, e
	}
	var found *net.Interface
	var indexes map[int]bool
	if p.Interface == "auto" {
		indexes, e = autoIndexes(p.vendor)
		if e != nil {
			return nil, e
		}
	}
	for _, i := range ifaces {
		if p.Interface == "auto" && !autoCandidate(i, indexes, p.vendor) {
			continue
		}
		if p.Interface != "auto" && i.Name != p.Interface {
			continue
		}
		addrs, e := i.Addrs()
		if e != nil {
			return nil, e
		}
		if matchTunnel(p, i, addrs) {
			if found != nil {
				return nil, errors.New("multiple VPN adapters")
			}
			found = &i
		}
	}
	return found, nil
}

func empty(index int) error {
	if runtime.GOOS == "windows" {
		return nil
	}
	for _, field := range []string{"dns", "domain"} {
		out, e := exec.Command("/usr/bin/resolvectl", field, fmt.Sprint(index)).Output()
		_, s, ok := strings.Cut(string(out), ":")
		if e != nil || !ok || strings.TrimSpace(s) != "" {
			return errors.New("need an unmanaged DNS link and systemd-resolved")
		}
	}
	return nil
}

// Profile names reflect the administrator's adapter mapping, not a vendor process guess.
func (ops networkOps) selectVPN(p Policy, r *Report) (Policy, *net.Interface, error) {
	var found *net.Interface
	selected := p
	native := false
	for _, t := range p.tunnels() {
		if t.iface == "" {
			continue
		}
		candidate := Policy{vendor: t.name, Mode: p.Mode, Interface: t.iface, CIDR: t.cidr, Primary: p.Primary, Secondary: p.Secondary, Domain: p.Domain, PortalIP: p.PortalIP}
		link, err := ops.detect(candidate)
		if err != nil {
			return p, nil, err
		}
		if link == nil {
			continue
		}
		if found != nil {
			r.VPN = "multiple"
			return p, nil, nil
		}
		r.Adapter = link.Name
		r.Prefix = observedPrefix(link, candidate)
		if candidate.Interface == "auto" {
			candidate.Interface = link.Name
			if candidate.CIDR == "auto" {
				// Persist a binding to this link only. A point-to-point prefix is not the server pool.
				candidate.CIDR = r.Prefix
				if prefix, err := netip.ParsePrefix(candidate.CIDR); err != nil || prefix.Bits() < 8 {
					return p, nil, errors.New("missing tunnel address")
				}
			}
		}
		candidate.vendor = ""
		selected, found, r.VPN, native = candidate, link, t.name, p.Mode == "native" || (p.Mode == "" && t.native)
	}
	if native {
		r.VPN += "-native"
		return p, nil, nil
	}
	return selected, found, nil
}

// Only the initial Windows policy can fall back to a directly attached office LAN.
// Confirm the workspace identity even on an unrelated LAN with the same subnet.
func officeLink(p Policy, host string) *net.Interface {
	conn, err := tls.DialWithDialer(&net.Dialer{Timeout: 4 * time.Second}, "tcp", net.JoinHostPort(p.PortalIP, "443"),
		&tls.Config{ServerName: host, MinVersion: tls.VersionTLS12})
	if err != nil {
		return nil
	}
	defer conn.Close()
	local, _, _ := net.SplitHostPort(conn.LocalAddr().String())
	interfaces, _ := net.Interfaces()
	for _, link := range interfaces {
		addrs, _ := link.Addrs()
		for _, addr := range addrs {
			ip, prefix, err := net.ParseCIDR(addr.String())
			if err == nil && ip.String() == local && prefix.Contains(net.ParseIP(p.PortalIP)) {
				return &link
			}
		}
	}
	return nil
}

func (ops networkOps) reconcile(dir string, p Policy, host string, r *Report, disabled bool) error {
	path := filepath.Join(dir, "binding.json")
	var old Binding
	data, err := os.ReadFile(path)
	exists := err == nil
	if exists && (json.Unmarshal(data, &old) != nil || !validPolicy(old.Policy, host)) {
		return errors.New("invalid binding")
	}
	if !exists && !os.IsNotExist(err) {
		return err
	}
	automatic := p.Interface == "auto" || p.Mode != ""
	var link *net.Interface
	if !disabled {
		initial := p.bootstrap
		p, link, err = ops.selectVPN(p, r)
		if initial && err == nil && link == nil && r.VPN == "" {
			p.bootstrap = false
			link = officeLink(p, host)
			if link != nil {
				r.Adapter = link.Name
			}
		}
		if err != nil {
			r.VPN = "multiple"
			link = nil
		}
	}
	if exists && (link == nil || old.Policy != p || old.Index != link.Index) {
		if err = ops.apply(old, true); err != nil {
			return err
		}
		if err = os.Remove(path); err != nil {
			return err
		}
		exists = false
	}
	if link == nil {
		r.Mode = "offline"
		if r.VPN == "multiple" {
			return errors.New("multiple matching VPN tunnels")
		}
		if strings.HasSuffix(r.VPN, "-native") {
			r.Mode = "native"
			r.System = ops.probe(host, p.PortalIP, "", nil)
		}
		if disabled {
			r.Mode = "disabled"
		}
		return nil
	}
	// Never mistake our own active NRPT/resolved binding for a working native resolver.
	if p.Mode == "auto" && !exists && ops.probe(host, p.PortalIP, "", nil) {
		r.System = true
		r.Mode = "native"
		if r.VPN != "" {
			r.VPN += "-native"
		}
		return nil
	}
	r.Primary = ops.probe(host, p.PortalIP, p.Primary, link)
	r.Secondary = p.Secondary != "" && ops.probe(host, p.PortalIP, p.Secondary, link)
	b := Binding{p, link.Index, p.Primary}
	r.Mode = "primary"
	if !r.Primary {
		if r.Secondary {
			b.Server = p.Secondary
			r.Mode = "secondary"
		} else {
			r.Mode = "unreachable"
			if automatic && !exists {
				return nil
			}
		}
	}
	if !exists {
		if err = ops.empty(link.Index); err != nil {
			return err
		}
	}
	if !exists || b != old {
		data, _ = json.Marshal(b)
		if err = save(path, data); err != nil {
			return err
		}
	}
	return ops.apply(b, false)
}

func network(dir string, cfg Config, action string) error {
	base, e := url.Parse(cfg.Portal)
	if e != nil || base.Scheme != "https" || base.Hostname() == "" || base.User != nil || base.RawQuery != "" || base.Fragment != "" || (base.Path != "" && base.Path != "/") {
		return errors.New("invalid portal")
	}
	var p Policy
	data, e := os.ReadFile(filepath.Join(dir, "network.json"))
	if os.IsNotExist(e) && runtime.GOOS == "windows" {
		data, e = os.ReadFile(filepath.Join(dir, "bootstrap.json"))
		p.bootstrap = e == nil
	}
	var current Distribution
	cache := filepath.Join(dir, "managed.json")
	if raw, err := os.ReadFile(cache); err == nil {
		p.bootstrap = false
		if json.Unmarshal(raw, &current) != nil || current.Revision < 1 {
			return errors.New("invalid managed policy")
		}
		if current.UpgradeRequired {
			current.Revision = 0
		}
		if current.Policy == nil {
			e = os.ErrNotExist
		} else {
			data, e = json.Marshal(current.Policy)
		}
	} else if !os.IsNotExist(err) {
		return err
	}
	disabled := os.IsNotExist(e) || action == "restore"
	if !disabled && (e != nil || json.Unmarshal(data, &p) != nil || !validPolicy(p, base.Hostname())) {
		if action != "diagnose" {
			if err := (networkOps{detect, resolves, configure, empty}).reconcile(dir, Policy{}, base.Hostname(), &Report{}, true); err != nil {
				return err
			}
		}
		return errors.New("invalid network.json")
	}
	r := Report{Revision: current.Revision, OS: runtime.GOOS, HasBackup: p.Secondary != ""}
	if action != "diagnose" {
		e = (networkOps{detect, resolves, configure, empty}).reconcile(dir, p, base.Hostname(), &r, disabled)
		if e != nil {
			r.Mode = "conflict"
			fmt.Fprintln(os.Stderr, e)
		}
		if action == "restore" {
			return e
		}
	} else {
		r.Mode = "manual"
	}
	client := http.Client{Timeout: 6 * time.Second, Transport: &http.Transport{}, CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
	diagnose := func() {
		r.System = resolves(base.Hostname(), p.PortalIP, "", nil)
		resp, err := client.Head("https://" + base.Host + "/")
		if err == nil {
			resp.Body.Close()
			r.HTTPS = true
		}
		out, _ := json.Marshal(r)
		fmt.Println(string(out))
	}
	if action == "diagnose" {
		if !disabled {
			_, link, err := (networkOps{detect: detect}).selectVPN(p, &r)
			if err != nil {
				return err
			}
			if link != nil {
				r.Primary = resolves(base.Hostname(), p.PortalIP, p.Primary, link)
				r.Secondary = p.Secondary != "" && resolves(base.Hostname(), p.PortalIP, p.Secondary, link)
			}
		}
		diagnose()
		if !r.System || !r.HTTPS {
			return errors.New("portal check failed")
		}
		return nil
	}
	for attempt := 0; attempt < 2; attempt++ {
		body, _ := json.Marshal(r)
		req, err := http.NewRequest("POST", "https://"+base.Host+"/api/v1/endpoint", bytes.NewReader(body))
		if err != nil {
			return err
		}
		_, employeeErr := os.Stat(filepath.Join(dir, "employee.enabled"))
		managed := employeeErr == nil
		if managed {
			req.Header.Set("X-TrustForge-Policy", "2")
		}
		req.Header.Set("Content-Type", "application/json")
		req.Header.Set("Authorization", "Device "+cfg.Token)
		resp, err := client.Do(req)
		if err != nil {
			return err
		}
		if managed && resp.StatusCode == 200 {
			defer resp.Body.Close()
			var next Distribution
			body, err := io.ReadAll(io.LimitReader(resp.Body, 4097))
			if err != nil || len(body) > 4096 || json.Unmarshal(body, &next) != nil || next.Revision <= current.Revision ||
				(next.Policy != nil && (!validPolicy(*next.Policy, base.Hostname()))) {
				return errors.New("invalid managed DNS policy")
			}
			if err = save(cache, body); err != nil {
				return err
			}
			applied := Policy{}
			if next.Policy != nil {
				applied = *next.Policy
			}
			return (networkOps{detect, resolves, configure, empty}).reconcile(dir, applied, base.Hostname(), &Report{}, next.Policy == nil)
		}
		resp.Body.Close()
		if resp.StatusCode == 204 {
			return e
		}
		ticket := resp.Header.Get("X-TrustForge-Diagnostic")
		if resp.StatusCode != 202 || len(ticket) != 32 {
			return fmt.Errorf("endpoint HTTP %d", resp.StatusCode)
		}
		r.Ticket = ticket
		diagnose()
	}
	return errors.New("diagnostic pending")
}
