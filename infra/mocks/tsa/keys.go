package main

import (
	"crypto"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/pem"
	"errors"
	"fmt"
	"math/big"
	"os"
	"time"
)

// Authority là bộ khoá của TSA giả lập: chứng thư gốc (người kiểm tin cậy chứng thư này) và
// chứng thư TSA (ExtKeyUsageTimeStamping) do gốc cấp. Mọi khoá là khoá GIẢ LẬP.
type Authority struct {
	RootCert *x509.Certificate
	RootPEM  []byte
	TSACert  *x509.Certificate
	TSAKey   crypto.Signer
	// Rogue là cặp chứng thư, khoá tự ký không thuộc gốc, dùng cho kịch bản untrusted_signer.
	RogueCert *x509.Certificate
	RogueKey  crypto.Signer
}

// certValidity là thời hạn chứng thư giả lập. Đủ dài để kiểm thử không phụ thuộc ngày chạy.
const certValidity = 20 * 365 * 24 * time.Hour

func serial() (*big.Int, error) {
	return rand.Int(rand.Reader, new(big.Int).Lsh(big.NewInt(1), 120))
}

func newKey() (*ecdsa.PrivateKey, error) {
	return ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
}

func selfSigned(cn string, key *ecdsa.PrivateKey, now time.Time, isCA bool) (*x509.Certificate, error) {
	sn, err := serial()
	if err != nil {
		return nil, err
	}
	tpl := &x509.Certificate{
		SerialNumber:          sn,
		Subject:               pkix.Name{CommonName: cn, Organization: []string{"GIẢ LẬP - không dùng thật"}, Country: []string{"VN"}},
		NotBefore:             now.Add(-time.Hour),
		NotAfter:              now.Add(certValidity),
		BasicConstraintsValid: true,
		IsCA:                  isCA,
	}
	if isCA {
		tpl.KeyUsage = x509.KeyUsageCertSign | x509.KeyUsageCRLSign
	} else {
		tpl.KeyUsage = x509.KeyUsageDigitalSignature
		tpl.ExtKeyUsage = []x509.ExtKeyUsage{x509.ExtKeyUsageTimeStamping}
	}
	der, err := x509.CreateCertificate(rand.Reader, tpl, tpl, &key.PublicKey, key)
	if err != nil {
		return nil, err
	}
	return x509.ParseCertificate(der)
}

func loadOrCreateRoot(certFile, keyFile string, now time.Time) (*x509.Certificate, *ecdsa.PrivateKey, error) {
	if certFile != "" && keyFile != "" {
		certPEM, errC := os.ReadFile(certFile)
		keyPEM, errK := os.ReadFile(keyFile)
		if errC == nil && errK == nil {
			return parseRoot(certPEM, keyPEM)
		}
		if !errors.Is(errC, os.ErrNotExist) && errC != nil {
			return nil, nil, errC
		}
		if !errors.Is(errK, os.ErrNotExist) && errK != nil {
			return nil, nil, errK
		}
	}
	key, err := newKey()
	if err != nil {
		return nil, nil, err
	}
	cert, err := selfSigned("TSA giả lập - chứng thư gốc", key, now, true)
	if err != nil {
		return nil, nil, err
	}
	if certFile != "" && keyFile != "" {
		der, err := x509.MarshalECPrivateKey(key)
		if err != nil {
			return nil, nil, err
		}
		if err := os.WriteFile(certFile, pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: cert.Raw}), 0o644); err != nil {
			return nil, nil, err
		}
		if err := os.WriteFile(keyFile, pem.EncodeToMemory(&pem.Block{Type: "EC PRIVATE KEY", Bytes: der}), 0o600); err != nil {
			return nil, nil, err
		}
	}
	return cert, key, nil
}

func parseRoot(certPEM, keyPEM []byte) (*x509.Certificate, *ecdsa.PrivateKey, error) {
	cb, _ := pem.Decode(certPEM)
	kb, _ := pem.Decode(keyPEM)
	if cb == nil || kb == nil {
		return nil, nil, errors.New("tệp PEM của chứng thư gốc giả lập hỏng")
	}
	cert, err := x509.ParseCertificate(cb.Bytes)
	if err != nil {
		return nil, nil, err
	}
	key, err := x509.ParseECPrivateKey(kb.Bytes)
	if err != nil {
		return nil, nil, err
	}
	return cert, key, nil
}

// NewAuthority dựng bộ khoá. certFile, keyFile rỗng thì sinh mới trong bộ nhớ; có giá trị thì
// đọc gốc từ tệp, chưa có tệp thì sinh rồi ghi ra (để bên kiểm tin cậy được qua các lần chạy).
func NewAuthority(certFile, keyFile string, now time.Time) (*Authority, error) {
	rootCert, rootKey, err := loadOrCreateRoot(certFile, keyFile, now)
	if err != nil {
		return nil, fmt.Errorf("chứng thư gốc giả lập: %w", err)
	}
	tsaKey, err := newKey()
	if err != nil {
		return nil, err
	}
	sn, err := serial()
	if err != nil {
		return nil, err
	}
	tpl := &x509.Certificate{
		SerialNumber: sn,
		Subject:      pkix.Name{CommonName: "TSA giả lập", Organization: []string{"GIẢ LẬP - không dùng thật"}, Country: []string{"VN"}},
		NotBefore:    now.Add(-time.Hour),
		NotAfter:     now.Add(certValidity),
		KeyUsage:     x509.KeyUsageDigitalSignature,
		ExtKeyUsage:  []x509.ExtKeyUsage{x509.ExtKeyUsageTimeStamping},
	}
	der, err := x509.CreateCertificate(rand.Reader, tpl, rootCert, &tsaKey.PublicKey, rootKey)
	if err != nil {
		return nil, err
	}
	tsaCert, err := x509.ParseCertificate(der)
	if err != nil {
		return nil, err
	}
	rogueKey, err := newKey()
	if err != nil {
		return nil, err
	}
	rogueCert, err := selfSigned("TSA không được tin cậy (giả lập)", rogueKey, now, false)
	if err != nil {
		return nil, err
	}
	return &Authority{
		RootCert: rootCert, RootPEM: pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: rootCert.Raw}),
		TSACert: tsaCert, TSAKey: tsaKey, RogueCert: rogueCert, RogueKey: rogueKey,
	}, nil
}
