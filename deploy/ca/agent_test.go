package main

import (
	"net"
	"os"
	"testing"
	"time"
)

func TestTunnelLifecycle(t *testing.T) {
	p := Policy{"wg0", "10.8.0.0/24", "corp.test", "10.0.0.11", "10.0.0.16", "10.0.0.11"}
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
