package main

import (
	"crypto"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/asn1"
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
		eku, err := criticalTimeStampingEKU()
		if err != nil {
			return nil, err
		}
		tpl.KeyUsage = x509.KeyUsageDigitalSignature
		tpl.ExtraExtensions = []pkix.Extension{eku}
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
// Chứng thư ký của TSA sinh mới mỗi lần; muốn giữ qua các lần chạy dùng NewAuthorityWithLeaf.
func NewAuthority(certFile, keyFile string, now time.Time) (*Authority, error) {
	return NewAuthorityWithLeaf(certFile, keyFile, "", "", now)
}

// NewAuthorityWithLeaf như NewAuthority, thêm tệp chứng thư và khoá ký của TSA: có tệp hợp lệ (do gốc hiện
// tại cấp, EKU timeStamping critical) thì dùng lại, không thì sinh rồi ghi ra. Bên kiểm ghim chứng thư ký
// (document-service Signatures:TsaCertificatesPem) không phải đổi cấu hình khi giả lập khởi động lại.
func NewAuthorityWithLeaf(certFile, keyFile, tsaCertFile, tsaKeyFile string, now time.Time) (*Authority, error) {
	rootCert, rootKey, err := loadOrCreateRoot(certFile, keyFile, now)
	if err != nil {
		return nil, fmt.Errorf("chứng thư gốc giả lập: %w", err)
	}
	tsaCert, tsaKey, err := loadOrCreateLeaf(tsaCertFile, tsaKeyFile, rootCert, rootKey, now)
	if err != nil {
		return nil, fmt.Errorf("chứng thư ký TSA giả lập: %w", err)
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

// TSAPEM là chứng thư ký của TSA (PEM).
func (a *Authority) TSAPEM() []byte {
	return pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: a.TSACert.Raw})
}

func loadOrCreateLeaf(certFile, keyFile string, root *x509.Certificate, rootKey crypto.Signer, now time.Time) (*x509.Certificate, crypto.Signer, error) {
	persist := certFile != "" && keyFile != ""
	if persist {
		certPEM, errC := os.ReadFile(certFile)
		keyPEM, errK := os.ReadFile(keyFile)
		if errC == nil && errK == nil {
			cert, key, err := parseRoot(certPEM, keyPEM)
			// Tệp cũ không do gốc hiện tại cấp, hoặc EKU chưa critical (bản trước T2.12): cấp lại.
			if err == nil && cert.CheckSignatureFrom(root) == nil && hasCriticalTimeStampingEKU(cert) {
				return cert, key, nil
			}
		}
	}
	key, err := newKey()
	if err != nil {
		return nil, nil, err
	}
	sn, err := serial()
	if err != nil {
		return nil, nil, err
	}
	eku, err := criticalTimeStampingEKU()
	if err != nil {
		return nil, nil, err
	}
	tpl := &x509.Certificate{
		SerialNumber:    sn,
		Subject:         pkix.Name{CommonName: "TSA giả lập", Organization: []string{"GIẢ LẬP - không dùng thật"}, Country: []string{"VN"}},
		NotBefore:       now.Add(-time.Hour),
		NotAfter:        now.Add(certValidity),
		KeyUsage:        x509.KeyUsageDigitalSignature,
		ExtraExtensions: []pkix.Extension{eku},
	}
	der, err := x509.CreateCertificate(rand.Reader, tpl, root, &key.PublicKey, rootKey)
	if err != nil {
		return nil, nil, err
	}
	cert, err := x509.ParseCertificate(der)
	if err != nil {
		return nil, nil, err
	}
	if persist {
		kder, err := x509.MarshalECPrivateKey(key)
		if err != nil {
			return nil, nil, err
		}
		if err := os.WriteFile(certFile, pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: der}), 0o644); err != nil {
			return nil, nil, err
		}
		if err := os.WriteFile(keyFile, pem.EncodeToMemory(&pem.Block{Type: "EC PRIVATE KEY", Bytes: kder}), 0o600); err != nil {
			return nil, nil, err
		}
	}
	return cert, key, nil
}

// oidExtKeyUsage, oidTimeStamping: id-ce-extKeyUsage (2.5.29.37), id-kp-timeStamping (1.3.6.1.5.5.7.3.8).
var (
	oidExtKeyUsage  = asn1.ObjectIdentifier{2, 5, 29, 37}
	oidTimeStamping = asn1.ObjectIdentifier{1, 3, 6, 1, 5, 5, 7, 3, 8}
)

// criticalTimeStampingEKU dựng phần mở rộng EKU chỉ gồm timeStamping, đánh dấu critical (RFC 3161 mục 2.3).
// crypto/x509 luôn ghi ExtKeyUsage là non-critical nên phải tự dựng qua ExtraExtensions; .NET
// Rfc3161TimestampToken từ chối chứng thư TSA có EKU không critical.
func criticalTimeStampingEKU() (pkix.Extension, error) {
	val, err := asn1.Marshal([]asn1.ObjectIdentifier{oidTimeStamping})
	if err != nil {
		return pkix.Extension{}, err
	}
	return pkix.Extension{Id: oidExtKeyUsage, Critical: true, Value: val}, nil
}

func hasCriticalTimeStampingEKU(c *x509.Certificate) bool {
	for _, e := range c.Extensions {
		if e.Id.Equal(oidExtKeyUsage) {
			return e.Critical && len(c.ExtKeyUsage) == 1 && c.ExtKeyUsage[0] == x509.ExtKeyUsageTimeStamping &&
				len(c.UnknownExtKeyUsage) == 0
		}
	}
	return false
}
