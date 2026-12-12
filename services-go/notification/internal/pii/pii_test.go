package pii

import "testing"

func TestContains(t *testing.T) {
	cases := map[string]bool{
		"HS-2026-000123": false,
		"case_rejected:0193b8a4-7c1e-7d2a-9f3b-123456789012:e": false,
		"/ho-so/0193B8A4-7C1E-7D2A-9F3B-123456789012":          false,
		"092012345417":   true,
		"gọi 0912345678": true,
		"a@b.vn":         true,
		"Điều 55 Luật Kinh doanh bất động sản 2023": false,
	}
	for s, want := range cases {
		if got := Contains(s); got != want {
			t.Errorf("Contains(%q) = %v, muốn %v", s, got, want)
		}
	}
}
