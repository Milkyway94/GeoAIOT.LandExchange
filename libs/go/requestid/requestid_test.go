package requestid

import (
	"context"
	"strings"
	"testing"
)

func TestEnsure(t *testing.T) {
	tests := []struct {
		name     string
		incoming string
		keep     bool
	}{
		{"ulid của client được giữ", "01JF8K2M4QX7V9ZB3N6T5R8W1A", true},
		{"uuid của client được giữ", "0193b8a4-7c1e-7d2a-9f3b-1a2b3c4d5e6f", true},
		{"rỗng thì sinh mới", "", false},
		{"có xuống dòng thì sinh mới", "abc\ninjected", false},
		{"quá dài thì sinh mới", strings.Repeat("a", 129), false},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			got := Ensure(tc.incoming)
			if tc.keep && got != tc.incoming {
				t.Fatalf("muốn giữ %q, được %q", tc.incoming, got)
			}
			if !tc.keep && (got == tc.incoming || !Valid(got)) {
				t.Fatalf("muốn sinh mã mới hợp lệ, được %q", got)
			}
		})
	}
}

func TestContextRoundTrip(t *testing.T) {
	if From(context.Background()) != "" {
		t.Fatal("context rỗng phải trả chuỗi rỗng")
	}
	ctx := With(context.Background(), "req-1")
	if From(ctx) != "req-1" {
		t.Fatalf("được %q", From(ctx))
	}
}
