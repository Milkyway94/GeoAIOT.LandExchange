package jcs

import (
	"encoding/binary"
	"encoding/hex"
	"encoding/json"
	"errors"
	"math"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

// vectors là tệp dùng chung với libs/dotnet/tests/Gddd.Signing.Tests: đạt cả hai phía nghĩa là bản Go và bản
// .NET cho cùng chuỗi byte (kiểm chéo, task T2.15).
type vectors struct {
	Canonicalize []struct{ Name, Input, Expected string } `json:"canonicalize"`
	Numbers      []struct {
		IEEEHex  string `json:"ieee_hex"`
		Expected string `json:"expected"`
	} `json:"numbers"`
	Invalid      []struct{ Name, Input string }   `json:"invalid"`
	DepthOK      struct{ Input, Expected string } `json:"depth_ok"`
	SignedAction []struct {
		Name       string  `json:"name"`
		ActionCode string  `json:"action_code"`
		TargetType string  `json:"target_type"`
		TargetID   string  `json:"target_id"`
		IfMatch    *string `json:"if_match"`
		Body       *string `json:"body"`
		Expected   string  `json:"expected"`
		SHA256     string  `json:"sha256"`
	} `json:"signed_action"`
	TargetVersion struct {
		Valid []struct {
			IfMatch  string  `json:"if_match"`
			Expected *string `json:"expected"`
		} `json:"valid"`
		Invalid []string `json:"invalid"`
	} `json:"target_version"`
}

func load(t *testing.T) vectors {
	t.Helper()
	data, err := os.ReadFile(filepath.Join("..", "..", "testdata", "jcs", "vectors.json"))
	if err != nil {
		t.Fatal(err)
	}
	var v vectors
	if err := json.Unmarshal(data, &v); err != nil {
		t.Fatal(err)
	}
	return v
}

func TestCanonicalizeVectors(t *testing.T) {
	for _, tc := range load(t).Canonicalize {
		t.Run(tc.Name, func(t *testing.T) {
			got, err := Canonicalize([]byte(tc.Input))
			if err != nil {
				t.Fatal(err)
			}
			if string(got) != tc.Expected {
				t.Fatalf("got  %q\nwant %q", got, tc.Expected)
			}
			again, err := Canonicalize(got)
			if err != nil || string(again) != tc.Expected {
				t.Fatalf("dạng chuẩn không phải điểm bất động: %q, %v", again, err)
			}
		})
	}
}

func TestNumbersAppendixB(t *testing.T) {
	for _, tc := range load(t).Numbers {
		raw, err := hex.DecodeString(tc.IEEEHex)
		if err != nil {
			t.Fatal(err)
		}
		got, err := FormatNumber(math.Float64frombits(binary.BigEndian.Uint64(raw)))
		if err != nil || got != tc.Expected {
			t.Errorf("%s: got %q (%v), want %q", tc.IEEEHex, got, err, tc.Expected)
		}
	}
}

func TestInvalidVectors(t *testing.T) {
	for _, tc := range load(t).Invalid {
		t.Run(tc.Name, func(t *testing.T) {
			if _, err := Canonicalize([]byte(tc.Input)); !errors.Is(err, ErrInvalid) {
				t.Fatalf("muốn ErrInvalid, được %v", err)
			}
		})
	}
}

func TestDepthLimit(t *testing.T) {
	v := load(t).DepthOK
	got, err := Canonicalize([]byte(v.Input))
	if err != nil || string(got) != v.Expected {
		t.Fatalf("got %q, %v", got, err)
	}
}

func TestSignedActionVectors(t *testing.T) {
	for _, tc := range load(t).SignedAction {
		t.Run(tc.Name, func(t *testing.T) {
			ifMatch := ""
			if tc.IfMatch != nil {
				ifMatch = *tc.IfMatch
			}
			var body []byte
			if tc.Body != nil {
				body = []byte(*tc.Body)
			}
			a, err := NewSignedActionFromIfMatch(tc.ActionCode, tc.TargetType, tc.TargetID, ifMatch, body)
			if err != nil {
				t.Fatal(err)
			}
			got, err := a.CanonicalJSON()
			if err != nil || string(got) != tc.Expected {
				t.Fatalf("got  %q (%v)\nwant %q", got, err, tc.Expected)
			}
			sum, err := a.Digest()
			if err != nil || hex.EncodeToString(sum[:]) != tc.SHA256 {
				t.Fatalf("sha256 %x (%v), want %s", sum, err, tc.SHA256)
			}
		})
	}
}

func TestTargetVersionVectors(t *testing.T) {
	v := load(t).TargetVersion
	for _, tc := range v.Valid {
		got, err := NormalizeTargetVersion(tc.IfMatch)
		if err != nil {
			t.Fatalf("%q: %v", tc.IfMatch, err)
		}
		if (got == nil) != (tc.Expected == nil) || (got != nil && *got != *tc.Expected) {
			t.Errorf("%q: got %v, want %v", tc.IfMatch, got, tc.Expected)
		}
	}
	for _, in := range v.Invalid {
		if _, err := NormalizeTargetVersion(in); !errors.Is(err, ErrInvalid) {
			t.Errorf("%q: muốn ErrInvalid, được %v", in, err)
		}
	}
}

func TestSignedActionRejectsBadInput(t *testing.T) {
	bad, leadingZero := "W/3", "007"
	cases := map[string]SignedAction{
		"version có số 0 đứng đầu":  {ActionCode: "a", TargetType: "t", TargetID: "i", TargetVersion: &leadingZero},
		"thiếu action_code":         {TargetType: "t", TargetID: "i"},
		"version chưa chuẩn hoá":    {ActionCode: "a", TargetType: "t", TargetID: "i", TargetVersion: &bad},
		"body không phải đối tượng": {ActionCode: "a", TargetType: "t", TargetID: "i", Body: []byte(`[1]`)},
		"body khoá trùng":           {ActionCode: "a", TargetType: "t", TargetID: "i", Body: []byte(`{"a":1,"a":2}`)},
		"UTF-8 hỏng ở target_id":    {ActionCode: "a", TargetType: "t", TargetID: "\xc3\x28"},
	}
	for name, a := range cases {
		if _, err := a.CanonicalJSON(); !errors.Is(err, ErrInvalid) {
			t.Errorf("%s: muốn ErrInvalid, được %v", name, err)
		}
	}
}

func TestSignatureOnlyDroppedAtTopLevel(t *testing.T) {
	a := SignedAction{ActionCode: "a", TargetType: "t", TargetID: "i", Body: []byte(`{"signature":1,"x":{"signature":2}}`)}
	got, err := a.CanonicalJSON()
	if err != nil {
		t.Fatal(err)
	}
	if want := `"body":{"x":{"signature":2}}`; !strings.Contains(string(got), want) {
		t.Fatalf("got %s", got)
	}
}

func TestInvalidUTF8AndNonFinite(t *testing.T) {
	if _, err := Canonicalize([]byte{'"', 0xc3, 0x28, '"'}); !errors.Is(err, ErrInvalid) {
		t.Fatalf("UTF-8 hỏng: %v", err)
	}
	for _, f := range []float64{math.NaN(), math.Inf(1), math.Inf(-1)} {
		if _, err := FormatNumber(f); !errors.Is(err, ErrInvalid) {
			t.Fatalf("%v: %v", f, err)
		}
	}
}
