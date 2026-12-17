package masking

import (
	"encoding/json"
	"os"
	"path/filepath"
	"testing"
)

type vectorFile struct {
	Head     int    `json:"head"`
	Tail     int    `json:"tail"`
	MaskChar string `json:"mask_char"`
	Mask     []struct {
		Name     string `json:"name"`
		Input    string `json:"input"`
		Expected string `json:"expected"`
	} `json:"mask"`
	Normalize []struct {
		Name     string  `json:"name"`
		Input    string  `json:"input"`
		Expected *string `json:"expected"`
	} `json:"normalize"`
}

func loadVectors(t *testing.T) vectorFile {
	t.Helper()
	raw, err := os.ReadFile(filepath.Join("..", "..", "testdata", "masking", "national_id.json"))
	if err != nil {
		t.Fatalf("đọc vector: %v", err)
	}
	var v vectorFile
	if err := json.Unmarshal(raw, &v); err != nil {
		t.Fatalf("giải mã vector: %v", err)
	}
	if len(v.Mask) == 0 || len(v.Normalize) == 0 {
		t.Fatal("tệp vector thiếu ví dụ")
	}
	return v
}

func TestParametersMatchSharedVectors(t *testing.T) {
	v := loadVectors(t)
	if v.Head != NationalIDHead || v.Tail != NationalIDTail || v.MaskChar != string(MaskChar) {
		t.Fatalf("tham số lệch tệp dùng chung: tệp (%d, %d, %q), hằng (%d, %d, %q)",
			v.Head, v.Tail, v.MaskChar, NationalIDHead, NationalIDTail, string(MaskChar))
	}
}

func TestMaskNationalIDSharedVectors(t *testing.T) {
	for _, tc := range loadVectors(t).Mask {
		t.Run(tc.Name, func(t *testing.T) {
			if got := MaskNationalID(tc.Input); got != tc.Expected {
				t.Fatalf("MaskNationalID(%q) = %q, muốn %q", tc.Input, got, tc.Expected)
			}
		})
	}
}

func TestNormalizeMaskedNationalIDSharedVectors(t *testing.T) {
	for _, tc := range loadVectors(t).Normalize {
		t.Run(tc.Name, func(t *testing.T) {
			got, ok := NormalizeMaskedNationalID(tc.Input)
			if tc.Expected == nil {
				if ok {
					t.Fatalf("NormalizeMaskedNationalID(%q) = %q, muốn không đọc được", tc.Input, got)
				}
				return
			}
			if !ok || got != *tc.Expected {
				t.Fatalf("NormalizeMaskedNationalID(%q) = (%q, %v), muốn %q", tc.Input, got, ok, *tc.Expected)
			}
		})
	}
}

func TestMaskNationalIDWith(t *testing.T) {
	tests := []struct {
		name       string
		in         string
		head, tail int
		want       string
	}{
		{"tham số khác", "092012345417", 3, 2, "092•••••••17"},
		{"không giữ gì", "1234", 0, 0, "••••"},
		{"rỗng", "", 4, 3, ""},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			if got := MaskNationalIDWith(tc.in, tc.head, tc.tail); got != tc.want {
				t.Fatalf("MaskNationalIDWith(%q, %d, %d) = %q, muốn %q", tc.in, tc.head, tc.tail, got, tc.want)
			}
		})
	}
}

func TestMaskNationalIDWithNegativePanics(t *testing.T) {
	defer func() {
		if recover() == nil {
			t.Fatal("muốn panic khi head âm")
		}
	}()
	MaskNationalIDWith("092012345417", -1, 3)
}
