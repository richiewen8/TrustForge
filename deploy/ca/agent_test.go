package main

import (
	"os"
	"testing"
	"time"
)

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
