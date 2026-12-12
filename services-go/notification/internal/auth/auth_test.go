package auth

import (
	"crypto/rand"
	"crypto/rsa"
	"errors"
	"net/http/httptest"
	"testing"
	"time"

	"github.com/golang-jwt/jwt/v5"
)

const citizen = "0193B8A4-7C1E-7D2A-9F3B-0000000000C1"

func TestVerifier(t *testing.T) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		t.Fatal(err)
	}
	other, _ := rsa.GenerateKey(rand.Reader, 2048)
	v := NewVerifierWithKeyfunc(Realm{Kind: "citizen", Issuer: "iss", Audience: "aud", IDClaim: "citizen_id"},
		func(*jwt.Token) (any, error) { return &key.PublicKey, nil })
	sign := func(k *rsa.PrivateKey, claims jwt.MapClaims) string {
		s, err := jwt.NewWithClaims(jwt.SigningMethodRS256, claims).SignedString(k)
		if err != nil {
			t.Fatal(err)
		}
		return s
	}
	good := jwt.MapClaims{"iss": "iss", "aud": "aud", "exp": time.Now().Add(time.Minute).Unix(), "citizen_id": citizen}
	req := httptest.NewRequest("GET", "/", nil)
	req.Header.Set("Authorization", "Bearer "+sign(key, good))
	id, err := v.FromRequest(req)
	if err != nil || id != "0193b8a4-7c1e-7d2a-9f3b-0000000000c1" || v.Kind() != "citizen" {
		t.Fatalf("token đúng: %q %v", id, err)
	}
	mut := func(k, val string) jwt.MapClaims {
		c := jwt.MapClaims{}
		for kk, vv := range good {
			c[kk] = vv
		}
		if val == "" {
			delete(c, k)
		} else {
			c[k] = val
		}
		return c
	}
	bad := map[string]string{
		"sai issuer":       sign(key, mut("iss", "khac")),
		"sai audience":     sign(key, mut("aud", "khac")),
		"thiếu exp":        sign(key, mut("exp", "")),
		"thiếu mã nội bộ":  sign(key, mut("citizen_id", "")),
		"mã không là UUID": sign(key, mut("citizen_id", "abc")),
		"sai chữ ký":       sign(other, good),
		"hết hạn":          sign(key, jwt.MapClaims{"iss": "iss", "aud": "aud", "exp": time.Now().Add(-time.Minute).Unix(), "citizen_id": citizen}),
	}
	for name, tok := range bad {
		r := httptest.NewRequest("GET", "/", nil)
		r.Header.Set("Authorization", "Bearer "+tok)
		if _, err := v.FromRequest(r); !errors.Is(err, ErrInvalidToken) {
			t.Errorf("%s: muốn ErrInvalidToken, được %v", name, err)
		}
	}
	if _, err := v.FromRequest(httptest.NewRequest("GET", "/", nil)); !errors.Is(err, ErrMissingToken) {
		t.Errorf("thiếu token: %v", err)
	}
	hs, _ := jwt.NewWithClaims(jwt.SigningMethodHS256, good).SignedString([]byte("k"))
	r := httptest.NewRequest("GET", "/", nil)
	r.Header.Set("Authorization", "Bearer "+hs)
	if _, err := v.FromRequest(r); !errors.Is(err, ErrInvalidToken) {
		t.Errorf("HS256 phải bị từ chối: %v", err)
	}
}
