package signature

import (
	"errors"
	"net/http"
	"strconv"
	"testing"
	"time"
)

func TestVerify(t *testing.T) {
	now := time.Unix(1_800_000_000, 0)
	body := []byte(`{"provider_txn_ref":"DVCQG-GL-1"}`)
	good := http.Header{}
	SignRequest(good, []byte("k2"), now.Add(-time.Minute), body)
	v := Verifier{Secrets: Secrets(" k1 , k2 ,"), Tolerance: 5 * time.Minute, Now: func() time.Time { return now }}

	tests := []struct {
		name string
		h    http.Header
		body []byte
		want error
	}{
		{"khoá thứ hai khi xoay khoá", good, body, nil},
		{"thân bị sửa", good, []byte(`{"provider_txn_ref":"DVCQG-GL-2"}`), ErrMismatch},
		{"thiếu header", http.Header{}, body, ErrMissing},
		{"mốc thời gian sai dạng", http.Header{HeaderSignature: {"sha256=00"}, HeaderTimestamp: {"abc"}}, body, ErrTimestamp},
		{"quá hạn chống phát lại", func() http.Header {
			h := http.Header{}
			SignRequest(h, []byte("k1"), now.Add(-10*time.Minute), body)
			return h
		}(), body, ErrTimestamp},
		{"khoá sai", func() http.Header {
			h := http.Header{}
			SignRequest(h, []byte("khac"), now, body)
			return h
		}(), body, ErrMismatch},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			if err := v.Verify(tc.h, tc.body); !errors.Is(err, tc.want) {
				t.Fatalf("muốn %v, được %v", tc.want, err)
			}
		})
	}
	if err := (Verifier{}).Verify(good, body); !errors.Is(err, ErrNoSecret) {
		t.Fatal("không có khoá phải từ chối")
	}
	if good.Get(HeaderTimestamp) != strconv.FormatInt(now.Add(-time.Minute).Unix(), 10) {
		t.Fatal("mốc thời gian")
	}
}
