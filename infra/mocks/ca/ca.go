package main

import (
	"crypto"
	"crypto/rand"
	"crypto/rsa"
	"crypto/sha256"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/pem"
	"fmt"
	"math/big"
	"sync"
	"time"
)

// Hồ sơ chứng thư cuối của giả lập. Mọi tên, số hiệu là DỮ LIỆU GIẢ LẬP, không phải chứng thư thật.
const (
	KeyOfficerValid   = "officer-valid"
	KeyOfficerRevoked = "officer-revoked"
	KeyOfficerExpired = "officer-expired"
	KeyOfficerNoUsage = "officer-no-signing-usage"
	KeyNotaryValid    = "notary-valid"
	KeyUntrusted      = "untrusted"
	// KeyRegistryOffice là chứng thư TỔ CHỨC của Văn phòng Đăng ký đất đai (giả lập), dùng ký phiếu quyết định.
	// CẦN CHỐT: CC-150 — chứng thư cá nhân của cán bộ ra quyết định hay chứng thư tổ chức, khoá đặt ở HSM nào.
	KeyRegistryOffice = "registry-office-org"
)

// KeyOrder là thứ tự liệt kê hồ sơ khoá ở GET /ca/v1/keys.
var KeyOrder = []string{KeyOfficerValid, KeyOfficerRevoked, KeyOfficerExpired, KeyOfficerNoUsage, KeyNotaryValid, KeyUntrusted, KeyRegistryOffice}

// issuer là một CA của giả lập: khoá, chứng thư và danh sách thu hồi.
type issuer struct {
	name    string
	key     *rsa.PrivateKey
	cert    *x509.Certificate
	der     []byte
	revoked map[string]revocation // khoá: serial dạng thập phân
}

type revocation struct {
	at     time.Time
	reason int
}

// signer là một chứng thư cuối dùng để ký từ xa.
type signer struct {
	keyID  string
	key    *rsa.PrivateKey
	cert   *x509.Certificate
	der    []byte
	issuer *issuer
}

// Authority giữ toàn bộ cây chứng thư giả lập, sinh lần đầu khởi động; có CA_MOCK_STATE_FILE thì lưu ra tệp và
// dùng lại ở các lần sau (persist.go).
type Authority struct {
	mu           sync.RWMutex
	publicURL    string
	root         *issuer
	intermediate *issuer
	rogue        *issuer
	signers      map[string]*signer
	serial       int64
}

// NewAuthority sinh gốc, CA cấp 2, CA lạ (không được tin cậy) và các chứng thư cuối.
// publicURL là địa chỉ mà service gọi tới, ghi vào AIA/CDP của chứng thư.
func NewAuthority(publicURL string, now time.Time) (*Authority, error) {
	a := &Authority{publicURL: publicURL, signers: map[string]*signer{}, serial: 1000}
	var err error
	if a.root, err = a.newCA("CA GIẢ LẬP - GỐC", nil, now, false); err != nil {
		return nil, fmt.Errorf("sinh CA gốc: %w", err)
	}
	if a.intermediate, err = a.newCA("CA GIẢ LẬP - CẤP 2", a.root, now, true); err != nil {
		return nil, fmt.Errorf("sinh CA cấp 2: %w", err)
	}
	if a.rogue, err = a.newCA("CA LẠ GIẢ LẬP - KHÔNG TIN CẬY", nil, now, false); err != nil {
		return nil, fmt.Errorf("sinh CA lạ: %w", err)
	}

	day := 24 * time.Hour
	signing := x509.KeyUsageDigitalSignature | x509.KeyUsageContentCommitment
	profiles := []struct {
		id        string
		cn        string
		org       string
		notBefore time.Time
		notAfter  time.Time
		usage     x509.KeyUsage
		issuer    *issuer
	}{
		{KeyOfficerValid, "CÁN BỘ GIẢ LẬP 01", "VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP", now.Add(-30 * day), now.Add(365 * day), signing, a.intermediate},
		{KeyOfficerRevoked, "CÁN BỘ GIẢ LẬP 02", "VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP", now.Add(-30 * day), now.Add(365 * day), signing, a.intermediate},
		{KeyOfficerExpired, "CÁN BỘ GIẢ LẬP 03", "VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP", now.Add(-730 * day), now.Add(-1 * day), signing, a.intermediate},
		{KeyOfficerNoUsage, "CÁN BỘ GIẢ LẬP 04", "VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP", now.Add(-30 * day), now.Add(365 * day), x509.KeyUsageKeyEncipherment, a.intermediate},
		{KeyNotaryValid, "TỔ CHỨC CÔNG CHỨNG GIẢ LẬP", "TỔ CHỨC CÔNG CHỨNG GIẢ LẬP", now.Add(-30 * day), now.Add(365 * day), signing, a.intermediate},
		{KeyUntrusted, "NGƯỜI KÝ GIẢ LẬP KHÔNG TIN CẬY", "CA LẠ GIẢ LẬP", now.Add(-30 * day), now.Add(365 * day), signing, a.rogue},
		{KeyRegistryOffice, "VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI THÀNH PHỐ CẦN THƠ (GIẢ LẬP)", "VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP", now.Add(-30 * day), now.Add(365 * day), signing, a.intermediate},
	}
	for _, p := range profiles {
		s, err := a.newSigner(p.id, p.cn, p.org, p.notBefore, p.notAfter, p.usage, p.issuer)
		if err != nil {
			return nil, fmt.Errorf("sinh chứng thư %s: %w", p.id, err)
		}
		a.signers[p.id] = s
	}
	a.markRevoked(now)
	return a, nil
}

// markRevoked ghi chứng thư officer-revoked bị thu hồi vì lộ khoá (keyCompromise = 1) từ 10 ngày trước thời điểm
// sinh cây chứng thư (generatedAt; đọc lại từ tệp trạng thái thì vẫn là thời điểm sinh ban đầu).
func (a *Authority) markRevoked(generatedAt time.Time) {
	a.intermediate.revoked[a.signers[KeyOfficerRevoked].cert.SerialNumber.String()] = revocation{at: generatedAt.Add(-10 * 24 * time.Hour), reason: 1}
}

func (a *Authority) nextSerial() *big.Int {
	a.serial++
	return big.NewInt(a.serial)
}

func (a *Authority) newCA(cn string, parent *issuer, now time.Time, withRevocationURLs bool) (*issuer, error) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		return nil, err
	}
	tmpl := &x509.Certificate{
		SerialNumber:          a.nextSerial(),
		Subject:               pkix.Name{CommonName: cn, Organization: []string{"TỔ CHỨC CHỨNG THỰC GIẢ LẬP"}, Country: []string{"VN"}},
		NotBefore:             now.Add(-365 * 24 * time.Hour),
		NotAfter:              now.Add(10 * 365 * 24 * time.Hour),
		KeyUsage:              x509.KeyUsageCertSign | x509.KeyUsageCRLSign | x509.KeyUsageDigitalSignature,
		BasicConstraintsValid: true,
		IsCA:                  true,
		SubjectKeyId:          keyID(&key.PublicKey),
	}
	signerCert, signerKey := tmpl, key
	if parent != nil {
		signerCert, signerKey = parent.cert, parent.key
		tmpl.MaxPathLen = 0
		tmpl.MaxPathLenZero = true
	}
	if withRevocationURLs {
		tmpl.OCSPServer = []string{a.publicURL + "/ca/v1/ocsp"}
		tmpl.IssuingCertificateURL = []string{a.publicURL + "/ca/v1/certs/root.cer"}
		tmpl.CRLDistributionPoints = []string{a.publicURL + "/ca/v1/crl/root.crl"}
	}
	der, err := x509.CreateCertificate(rand.Reader, tmpl, signerCert, &key.PublicKey, signerKey)
	if err != nil {
		return nil, err
	}
	cert, err := x509.ParseCertificate(der)
	if err != nil {
		return nil, err
	}
	return &issuer{name: cn, key: key, cert: cert, der: der, revoked: map[string]revocation{}}, nil
}

func (a *Authority) newSigner(id, cn, org string, notBefore, notAfter time.Time, usage x509.KeyUsage, iss *issuer) (*signer, error) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		return nil, err
	}
	issuerFile := "intermediate"
	if iss == a.rogue {
		issuerFile = "rogue"
	}
	tmpl := &x509.Certificate{
		SerialNumber:          a.nextSerial(),
		Subject:               pkix.Name{CommonName: cn, Organization: []string{org}, Country: []string{"VN"}},
		NotBefore:             notBefore,
		NotAfter:              notAfter,
		KeyUsage:              usage,
		BasicConstraintsValid: true,
		OCSPServer:            []string{a.publicURL + "/ca/v1/ocsp"},
		IssuingCertificateURL: []string{a.publicURL + "/ca/v1/certs/" + issuerFile + ".cer"},
		CRLDistributionPoints: []string{a.publicURL + "/ca/v1/crl/" + issuerFile + ".crl"},
		SubjectKeyId:          keyID(&key.PublicKey),
	}
	der, err := x509.CreateCertificate(rand.Reader, tmpl, iss.cert, &key.PublicKey, iss.key)
	if err != nil {
		return nil, err
	}
	cert, err := x509.ParseCertificate(der)
	if err != nil {
		return nil, err
	}
	return &signer{keyID: id, key: key, cert: cert, der: der, issuer: iss}, nil
}

func keyID(pub *rsa.PublicKey) []byte {
	der, _ := x509.MarshalPKIXPublicKey(pub)
	sum := sha256.Sum256(der)
	return sum[:20]
}

// Sign ký giá trị băm SHA-256 bằng khoá của hồ sơ keyID (RSASSA-PKCS1-v1_5). Khoá không rời giả lập,
// giống ký số từ xa: bên gọi chỉ gửi giá trị băm.
func (a *Authority) Sign(keyID string, digest []byte) ([]byte, *signer, error) {
	a.mu.RLock()
	s, ok := a.signers[keyID]
	a.mu.RUnlock()
	if !ok {
		return nil, nil, errUnknownKey
	}
	if len(digest) != sha256.Size {
		return nil, nil, errBadDigest
	}
	sig, err := rsa.SignPKCS1v15(rand.Reader, s.key, crypto.SHA256, digest)
	if err != nil {
		return nil, nil, fmt.Errorf("ký: %w", err)
	}
	return sig, s, nil
}

// issuerByName trả CA theo tên tệp (root, intermediate, rogue).
func (a *Authority) issuerByName(name string) *issuer {
	switch name {
	case "root":
		return a.root
	case "intermediate":
		return a.intermediate
	case "rogue":
		return a.rogue
	}
	return nil
}

// chainPEM trả chứng thư cuối kèm các CA tới gốc (không gồm gốc với CA được tin cậy).
func (a *Authority) chainPEM(s *signer) []string {
	out := []string{toPEM(s.der)}
	if s.issuer == a.intermediate {
		out = append(out, toPEM(a.intermediate.der))
	} else {
		out = append(out, toPEM(s.issuer.der))
	}
	return out
}

func toPEM(der []byte) string {
	return string(pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: der}))
}
