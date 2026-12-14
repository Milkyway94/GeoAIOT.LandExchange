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
	other, _ := rsa.GenerateKey(rand.Reader, 2048)
	v := NewVerifierWithKeyfunc(Realm{Issuer: "iss", Audience: "aud", SubjectClaim: "vneid_subject_id"},
		func(*jwt.Token) (any, error) { return &key.PublicKey, nil })
	sign := func(k *rsa.PrivateKey, claims jwt.MapClaims) string {
		s, err := jwt.NewWithClaims(jwt.SigningMethodRS256, claims).SignedString(k)
		if err != nil {
			t.Fatal(err)
		}
		return s
	}
	good := jwt.MapClaims{"iss": "iss", "aud": "aud", "exp": time.Now().Add(time.Minute).Unix(),
		"vneid_subject_id": "vneid-123", "sid": "s-1", "preferred_username": "cb01"}
	req := httptest.NewRequest("GET", "/", nil)
	req.Header.Set("Authorization", "Bearer "+sign(key, good))
	p, err := v.FromRequest(req)
	if err != nil || p.Subject != "vneid-123" || p.SessionID != "s-1" || p.Name != "cb01" {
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
	bad := map[string]string{
		"sai issuer":           sign(key, mut("iss", "khac")),
		"sai audience":         sign(key, mut("aud", "khac")),
		"thiếu exp":            sign(key, mut("exp", nil)),
		"thiếu khoá tra":       sign(key, mut("vneid_subject_id", nil)),
		"khoá tra rỗng":        sign(key, mut("vneid_subject_id", " ")),
		"khoá tra không chuỗi": sign(key, mut("vneid_subject_id", 42)),
		"sai chữ ký":           sign(other, good),
		"hết hạn":              sign(key, mut("exp", time.Now().Add(-time.Minute).Unix())),
	}
	for name, tok := range bad {
		r := httptest.NewRequest("GET", "/", nil)
		r.Header.Set("Authorization", "Bearer "+tok)
		if _, err := v.FromRequest(r); !errors.Is(err, ErrInvalidToken) {
			t.Errorf("%s: muốn ErrInvalidToken, được %v", name, err)
		}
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
	hs, _ := jwt.NewWithClaims(jwt.SigningMethodHS256, good).SignedString([]byte("k"))
	r := httptest.NewRequest("GET", "/", nil)
	r.Header.Set("Authorization", "Bearer "+hs)
	if _, err := v.FromRequest(r); !errors.Is(err, ErrInvalidToken) {
		t.Errorf("HS256 phải bị từ chối: %v", err)
	}
	// Realm cán bộ mặc định tra theo sub.
	off := NewVerifierWithKeyfunc(Realm{Issuer: "iss"}, func(*jwt.Token) (any, error) { return &key.PublicKey, nil })
	r = httptest.NewRequest("GET", "/", nil)
	r.Header.Set("Authorization", "Bearer "+sign(key, mut("sub", "kc-1")))
	if p, err := off.FromRequest(r); err != nil || p.Subject != "kc-1" {
		t.Fatalf("realm cán bộ: %+v %v", p, err)
	}
}
