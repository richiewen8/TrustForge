package main

import (
	"net"
	"os"
	"testing"
	"time"
)

func TestAutomaticVPN(t *testing.T) {
	p := Policy{Interface: "auto", CIDR: "auto", Domain: "corp.test", Primary: "10.0.0.11", PortalIP: "10.0.0.11"}
	i := net.Interface{Name: "Ethernet 9", Flags: net.FlagUp}
	addr := []net.Addr{&net.IPNet{IP: net.ParseIP("10.8.0.10"), Mask: net.CIDRMask(32, 32)}}
	if !validPolicy(p, "portal.corp.test") || !matchTunnel(p, i, addr) {
		t.Fatal("point-to-point tunnel")
	}
	p.CIDR = "10.9.0.0/24"
	if matchTunnel(p, i, addr) {
		t.Fatal("wrong pool")
	}
	p.CIDR = "10.8.0.0/24"
	if !matchTunnel(p, i, addr) {
		t.Fatal("configured pool")
	}
	i.Flags = 0
	if matchTunnel(p, i, addr) {
		t.Fatal("disconnected")
	}
	p.Interface = "manual"
	p.CIDR = "auto"
	if validPolicy(p, "portal.corp.test") {
		t.Fatal("allow auto only for automatic adapter selection")
	}
}

func TestTunnelLifecycle(t *testing.T) {
	p := Policy{Interface: "wg0", CIDR: "10.8.0.0/24", Domain: "corp.test", Primary: "10.0.0.11", Secondary: "10.0.0.16", PortalIP: "10.0.0.11"}
	host := "portal.corp.test"
	if !validPolicy(p, host) || validPolicy(p, "notcorp.test") {
		t.Fatal("suffix")
	}
	link := &net.Interface{Name: "wg0", Index: 10, Flags: net.FlagUp}
	address := func(ip string) []net.Addr {
		return []net.Addr{&net.IPNet{IP: net.ParseIP(ip), Mask: net.CIDRMask(32, 32)}}
	}
	if !matchTunnel(p, *link, address("10.8.0.2")) || matchTunnel(p, *link, address("10.9.0.2")) {
		t.Fatal("tunnel")
	}
	primary, secondary := true, true
	selected := ""
	ops := networkOps{
		func(Policy) (*net.Interface, error) { return link, nil },
		func(_, _, s string, _ *net.Interface) bool {
			if s == p.Primary {
				return primary
			}
			return secondary
		},
		func(b Binding, remove bool) error {
			selected = b.Server
			if remove {
				selected = ""
			}
			return nil
		},
		func(int) error { return nil },
	}
	dir := t.TempDir()
	check := func(mode, ip string) {
		t.Helper()
		r := Report{}
		if e := ops.reconcile(dir, p, host, &r, false); e != nil || r.Mode != mode || selected != ip {
			t.Fatal(e, r, selected)
		}
	}
	check("primary", p.Primary)
	primary = false
	check("secondary", p.Secondary)
	secondary = false
	check("unreachable", p.Primary)
	primary = true
	check("primary", p.Primary)
	link = nil
	check("offline", "")
	check("offline", "")
}

func TestVPNProfiles(t *testing.T) {
	p := Policy{Interface: "tun0", CIDR: "10.8.0.0/24", SangforInterface: "EasyConnect", SangforCIDR: "10.9.0.0/24", Domain: "corp.test", Primary: "10.0.0.11", Secondary: "10.0.0.16", PortalIP: "10.0.0.11"}
	if !validPolicy(p, "portal.corp.test") {
		t.Fatal("two profiles")
	}
	for _, c := range []struct {
		first, second, native bool
		want                  string
		manage                bool
	}{
		{true, false, false, "openvpn", true}, {false, true, false, "sangfor", true}, {false, true, true, "sangfor-native", false}, {true, true, false, "multiple", false}, {false, false, false, "", false},
	} {
		p.SangforNative = c.native
		ops := networkOps{detect: func(q Policy) (*net.Interface, error) {
			if (q.Interface == p.Interface && c.first) || (q.Interface == p.SangforInterface && c.second) {
				return &net.Interface{Name: q.Interface}, nil
			}
			return nil, nil
		}}
		r := Report{}
		selected, link, e := ops.selectVPN(p, &r)
		if e != nil || r.VPN != c.want || (link != nil) != c.manage || (link != nil && link.Name != selected.Interface) {
			t.Fatal(c, r)
		}
	}
	p.HuaweiInterface, p.HuaweiCIDR = "Huawei VPN", "10.10.0.0/24"
	for _, native := range []bool{true, false} {
		p.HuaweiNative = native
		r := Report{}
		ops := networkOps{detect: func(q Policy) (*net.Interface, error) {
			if q.Interface == p.HuaweiInterface {
				return &net.Interface{Name: q.Interface}, nil
			}
			return nil, nil
		}}
		_, link, e := ops.selectVPN(p, &r)
		if e != nil || (link == nil) != native || (native && r.VPN != "huawei-native") || (!native && r.VPN != "huawei") {
			t.Fatal(r)
		}
	}
	p.HuaweiInterface, p.HuaweiCIDR, p.HuaweiNative = "", "", false
	p.Interface, p.CIDR = "", ""
	if !validPolicy(p, "portal.corp.test") {
		t.Fatal("standalone Sangfor")
	}
	p.SangforCIDR = "0.0.0.0/0"
	if validPolicy(p, "portal.corp.test") {
		t.Fatal("invalid address pool")
	}
}

func TestEnterpriseModes(t *testing.T) {
	for _, vendor := range []string{"openvpn", "sangfor", "huawei"} {
		t.Run(vendor, func(t *testing.T) {
			p := Policy{Interface: "auto", CIDR: "auto", SangforInterface: "auto", SangforCIDR: "auto", HuaweiInterface: "auto", HuaweiCIDR: "auto", Mode: "auto", Domain: "corp.test", Primary: "192.168.77.11", PortalIP: "192.168.77.11"}
			const host = "portal.corp.test"
			if !validPolicy(p, host) {
				t.Fatal("auto profiles")
			}
			dir := t.TempDir()
			link := &net.Interface{Index: 23, Name: "VPN"}
			system, dns, owned := true, true, false
			ops := networkOps{
				detect: func(q Policy) (*net.Interface, error) {
					if q.vendor == vendor {
						return link, nil
					}
					return nil, nil
				},
				probe: func(_, _, server string, _ *net.Interface) bool {
					if server == "" {
						return system
					}
					return dns
				},
				apply: func(_ Binding, remove bool) error { owned = !remove; return nil },
				empty: func(int) error { return nil },
			}
			// Fixed pools keep this test independent of the host's actual interfaces.
			p.CIDR = "172.27.224.0/20"
			p.SangforCIDR = p.CIDR
			p.HuaweiCIDR = p.CIDR
			check := func(want string, rule bool) {
				t.Helper()
				r := Report{}
				if e := ops.reconcile(dir, p, host, &r, false); e != nil || r.Mode != want || owned != rule {
					t.Fatal(e, r, owned)
				}
			}
			check("native", false)
			system = false
			dns = false
			check("unreachable", false)
			dns = true
			check("primary", true)
			system = true
			check("primary", true)
			p.Mode = "native"
			check("native", false)
			p.Mode = "managed"
			check("primary", true)
			link = nil
			check("offline", false)
			p.Mode = "bogus"
			if validPolicy(p, host) {
				t.Fatal("invalid mode accepted")
			}
		})
	}
}

func TestOffline(t *testing.T) {
	read := func(name string) []byte {
		b, e := os.ReadFile(os.Getenv("FIXTURE") + "/" + name)
		if e != nil {
			t.Fatal(e)
		}
		return b
	}
	blob, key := read("update.json"), read("signing.pem")
	u, e := verify(blob, key, State{}, time.Now())
	if e != nil {
		t.Fatal(e)
	}
	if _, e = verify(read("bad.json"), key, State{}, time.Now()); e == nil {
		t.Fatal("tamper accepted")
	}
	if _, e = verify(blob, key, State{u.Sequence + 1, ""}, time.Now()); e == nil {
		t.Fatal("rollback accepted")
	}
	if _, e = verify(blob, key, State{u.Sequence, "wrong"}, time.Now()); e == nil {
		t.Fatal("duplicate accepted")
	}
	if _, e = verify(blob, key, State{}, time.Unix(u.Expires, 0)); e == nil {
		t.Fatal("expired accepted")
	}
	if _, e = verify(blob, key, State{u.Sequence, digest(u.Root)}, time.Now()); e != nil {
		t.Fatal(e)
	}
}
