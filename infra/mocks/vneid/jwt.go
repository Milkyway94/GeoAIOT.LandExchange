package main

// Ký và kiểm JWT RS256 bằng thư viện chuẩn. Khoá sinh mới mỗi lần khởi động, chỉ nằm trong bộ
// nhớ: không có khoá nào trong kho mã.

import (
	"crypto"
	"crypto/rand"
	"crypto/rsa"
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"errors"
	"math/big"
	"strings"
)

var b64 = base64.RawURLEncoding

type signer struct {
	key *rsa.PrivateKey
	kid string
}

func newSigner() (*signer, error) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		return nil, err
	}
	sum := sha256.Sum256(key.PublicKey.N.Bytes())
	return &signer{key: key, kid: b64.EncodeToString(sum[:8])}, nil
}

func (s *signer) sign(claims map[string]any) (string, error) {
	header, err := json.Marshal(map[string]string{"alg": "RS256", "typ": "JWT", "kid": s.kid})
	if err != nil {
		return "", err
	}
	payload, err := json.Marshal(claims)
	if err != nil {
		return "", err
	}
	input := b64.EncodeToString(header) + "." + b64.EncodeToString(payload)
	digest := sha256.Sum256([]byte(input))
	sig, err := rsa.SignPKCS1v15(rand.Reader, s.key, crypto.SHA256, digest[:])
	if err != nil {
		return "", err
	}
	return input + "." + b64.EncodeToString(sig), nil
}

// verify kiểm chữ ký và trả claim. Không kiểm hạn, bên phát hành: việc của người gọi.
func (s *signer) verify(token string) (map[string]any, error) {
	parts := strings.Split(token, ".")
	if len(parts) != 3 {
		return nil, errors.New("JWT không đủ ba phần")
	}
	sig, err := b64.DecodeString(parts[2])
	if err != nil {
		return nil, errors.New("chữ ký không phải base64url")
	}
	digest := sha256.Sum256([]byte(parts[0] + "." + parts[1]))
	if err := rsa.VerifyPKCS1v15(&s.key.PublicKey, crypto.SHA256, digest[:], sig); err != nil {
		return nil, errors.New("chữ ký không hợp lệ")
	}
	raw, err := b64.DecodeString(parts[1])
	if err != nil {
		return nil, errors.New("payload không phải base64url")
	}
	var claims map[string]any
	if err := json.Unmarshal(raw, &claims); err != nil {
		return nil, errors.New("payload không phải JSON")
	}
	return claims, nil
}

func (s *signer) jwk() map[string]string {
	pub := s.key.PublicKey
	return map[string]string{
		"kty": "RSA",
		"use": "sig",
		"alg": "RS256",
		"kid": s.kid,
		"n":   b64.EncodeToString(pub.N.Bytes()),
		"e":   b64.EncodeToString(big.NewInt(int64(pub.E)).Bytes()),
	}
}

// pkceS256 tính code_challenge từ code_verifier theo RFC 7636.
func pkceS256(verifier string) string {
	sum := sha256.Sum256([]byte(verifier))
	return b64.EncodeToString(sum[:])
}

func randomToken(n int) string {
	buf := make([]byte, n)
	if _, err := rand.Read(buf); err != nil {
		panic(err) // crypto/rand không lỗi trên Linux; lỗi ở đây là hỏng môi trường
	}
	return b64.EncodeToString(buf)
}
