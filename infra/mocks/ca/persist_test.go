package main

import (
	"bytes"
	"os"
	"path/filepath"
	"testing"
	"time"
)

func TestStateFileKeepsTrustRootAcrossRestarts(t *testing.T) {
	file := filepath.Join(t.TempDir(), "state.json")
	now := time.Now().UTC()
	first, reason, err := LoadOrCreateAuthority(file, "http://ca-mock.test", now)
	if err != nil || reason == "" {
		t.Fatalf("lần đầu phải sinh mới: %q, %v", reason, err)
	}
	info, err := os.Stat(file)
	if err != nil {
		t.Fatal(err)
	}
	if info.Mode().Perm() != 0o600 {
		t.Fatalf("quyền tệp %v, muốn 0600", info.Mode().Perm())
	}

	second, reason, err := LoadOrCreateAuthority(file, "http://ca-mock.test", now.Add(time.Hour))
	if err != nil || reason != "" {
		t.Fatalf("lần sau phải dùng lại: %q, %v", reason, err)
	}
	if !bytes.Equal(first.root.der, second.root.der) || !bytes.Equal(first.intermediate.der, second.intermediate.der) {
		t.Fatal("gốc hoặc CA cấp 2 đổi sau khởi động lại")
	}
	for _, id := range KeyOrder {
		if !bytes.Equal(first.signers[id].der, second.signers[id].der) {
			t.Fatalf("chứng thư %s đổi sau khởi động lại", id)
		}
	}
	revoked := second.signers[KeyOfficerRevoked].cert.SerialNumber.String()
	if got, want := second.intermediate.revoked[revoked], first.intermediate.revoked[revoked]; !got.at.Equal(want.at) || got.reason != 1 {
		t.Fatalf("thu hồi lệch: %+v, muốn %+v", got, want)
	}
	digest := make([]byte, 32)
	if _, _, err := second.Sign(KeyOfficerValid, digest); err != nil {
		t.Fatalf("khoá đọc lại không ký được: %v", err)
	}
}

func TestStateFileRegeneratedWhenInvalid(t *testing.T) {
	file := filepath.Join(t.TempDir(), "state.json")
	now := time.Now().UTC()
	first, _, err := LoadOrCreateAuthority(file, "http://ca-mock.test", now)
	if err != nil {
		t.Fatal(err)
	}
	cases := []struct {
		name      string
		prepare   func()
		publicURL string
		at        time.Time
	}{
		{"đổi public URL", func() {}, "http://khac.test", now},
		{"chứng thư hợp lệ đã hết hạn", func() {}, "http://khac.test", now.Add(400 * 24 * time.Hour)},
		{"tệp hỏng", func() { _ = os.WriteFile(file, []byte("{"), 0o600) }, "http://khac.test", now},
	}
	prev := first.root.der
	for _, tc := range cases {
		tc.prepare()
		a, reason, err := LoadOrCreateAuthority(file, tc.publicURL, tc.at)
		if err != nil || reason == "" {
			t.Fatalf("%s: phải sinh lại, được %q, %v", tc.name, reason, err)
		}
		if bytes.Equal(prev, a.root.der) {
			t.Fatalf("%s: gốc không đổi", tc.name)
		}
		prev = a.root.der
	}
}

func TestEmptyStateFileKeepsInMemoryBehaviour(t *testing.T) {
	a, reason, err := LoadOrCreateAuthority("", "http://ca-mock.test", time.Now().UTC())
	if err != nil || a == nil || reason == "" {
		t.Fatalf("%q, %v", reason, err)
	}
}
