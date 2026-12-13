package store

import (
	"regexp"
	"testing"
)

// chk_vc_code_format của db/blockchain V005: base64url không đệm của đúng 16 byte.
var vcFormat = regexp.MustCompile(`^[A-Za-z0-9_-]{21}[AQgw]$`)

func TestNewVerificationCodeFormatAndUniqueness(t *testing.T) {
	seen := map[string]bool{}
	for i := 0; i < 2000; i++ {
		c, err := NewVerificationCode()
		if err != nil {
			t.Fatal(err)
		}
		if len(c) != 22 || !vcFormat.MatchString(c) {
			t.Fatalf("mã sai định dạng QT-VC3: %q", c)
		}
		if seen[c] {
			t.Fatalf("mã trùng: %q", c)
		}
		seen[c] = true
	}
}
