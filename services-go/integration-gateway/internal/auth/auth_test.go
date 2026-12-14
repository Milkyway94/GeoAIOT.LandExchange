package auth

import (
	"crypto/rand"
	"crypto/rsa"
	"errors"
	"maps"
	"net/http/httptest"
	"testing"
	"time"

	"github.com/golang-jwt/jwt/v5"
)

func TestVerifier(t *testing.T) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		t.Fatal(err)
	}
	other, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		t.Fatal(err)
	}
	v := NewVerifierWithKeyfunc(Realm{Issuer: "iss", Audience: "gddd-admin-api"},
		func(*jwt.Token) (any, error) { return &key.PublicKey, nil })
	sign := func(k *rsa.PrivateKey, c jwt.MapClaims) string {
		s, err := jwt.NewWithClaims(jwt.SigningMethodRS256, c).SignedString(k)
		if err != nil {
			t.Fatal(err)
		}
		return s
	}
	good := jwt.MapClaims{"iss": "iss", "aud": []string{"officer-portal", "gddd-admin-api"}, "sub": "kc-1",
		"sid": "s-1", "name": "Nguyễn Văn A", "exp": time.Now().Add(time.Minute).Unix()}
	req := httptest.NewRequest("GET", "/", nil)
	req.Header.Set("Authorization", "Bearer "+sign(key, good))
	p, err := v.FromRequest(req)
	if err != nil || p.SessionID != "s-1" ||
		p.Subject != "kc-1" || p.Name != "Nguyễn Văn A" {
		t.Fatalf("token đúng: %+v %v", p, err)
	}
	mut := func(k string, val any) jwt.MapClaims {
		c := maps.Clone(good)
		if val == nil {
			delete(c, k)
		} else {
			c[k] = val
		}
		return c
	}
	// Không có sid: vẫn nhận, gói access không kiểm phiên (GetOfficerAccessContextByExternalId).
	noSid := httptest.NewRequest("GET", "/", nil)
	noSid.Header.Set("Authorization", "Bearer "+sign(key, mut("sid", nil)))
	if p, err := v.FromRequest(noSid); err != nil || p.SessionID != "" || p.Subject != "kc-1" {
		t.Fatalf("token không sid: %+v %v", p, err)
	}
	bad := map[string]string{
		"sai issuer":           sign(key, mut("iss", "khac")),
		"sai audience":         sign(key, mut("aud", "officer-portal")),
		"thiếu exp":            sign(key, mut("exp", nil)),
		"hết hạn":              sign(key, mut("exp", time.Now().Add(-time.Minute).Unix())),
		"thiếu sub":            sign(key, mut("sub", nil)),
		"sub rỗng":             sign(key, mut("sub", "  ")),
		"sub không phải chuỗi": sign(key, mut("sub", 42)),
		"sai chữ ký":           sign(other, good),
	}
	for name, tok := range bad {
		r := httptest.NewRequest("GET", "/", nil)
		r.Header.Set("Authorization", "Bearer "+tok)
		if _, err := v.FromRequest(r); !errors.Is(err, ErrInvalidToken) {
			t.Errorf("%s: muốn ErrInvalidToken, được %v", name, err)
		}
	}
	hs, err := jwt.NewWithClaims(jwt.SigningMethodHS256, good).SignedString([]byte("k"))
	if err != nil {
		t.Fatal(err)
	}
	r := httptest.NewRequest("GET", "/", nil)
	r.Header.Set("Authorization", "Bearer "+hs)
	if _, err := v.FromRequest(r); !errors.Is(err, ErrInvalidToken) {
		t.Errorf("HS256 phải bị từ chối: %v", err)
	}
	for _, h := range []string{"", "Bearer ", "Basic abc"} {
		r := httptest.NewRequest("GET", "/", nil)
		if h != "" {
			r.Header.Set("Authorization", h)
		}
		if _, err := v.FromRequest(r); !errors.Is(err, ErrMissingToken) {
			t.Errorf("header %q: muốn ErrMissingToken, được %v", h, err)
		}
	}
}
