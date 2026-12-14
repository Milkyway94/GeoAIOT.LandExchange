package main

import (
	"crypto"
	"crypto/rand"
	"crypto/rsa"
	"crypto/sha256"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/asn1"
	"encoding/pem"
	"fmt"
	"math/big"
	"regexp"
	"strings"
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

// officerAccount là tài khoản ký từ xa (signer_ref) của một cán bộ trong dev seed (task T2.20): mỗi cán bộ một khoá,
// một chứng thư riêng. Số sê-ri và hiệu lực cố định để dòng document.signer_certificate_binding của dev seed
// (infra/compose/gia-lap/du-lieu-gia-lap.sql) khớp chứng thư dù cây chứng thư sinh lại. DỮ LIỆU GIẢ LẬP.
type officerAccount struct {
	ref    string
	cn     string
	serial int64
}

// OfficerAccounts là tài khoản ký của cán bộ dev seed. Đổi ở đây thì đổi cùng du-lieu-gia-lap.sql (make smoke-v2
// đối chiếu hai bên).
var OfficerAccounts = []officerAccount{
	{"officer-gl-01", "CÁN BỘ GIẢ LẬP GL 01", 0x7a0001},
	{"officer-gl-02", "CÁN BỘ GIẢ LẬP GL 02", 0x7a0002},
	{"officer-gl-03", "CÁN BỘ GIẢ LẬP GH 03", 0x7a0003},
	// T3.13 (V3 G-08): lãnh đạo đơn vị phạm vi toàn thành phố của dev seed.
	{"officer-gl-04", "CÁN BỘ GIẢ LẬP GL 04", 0x7a0004},
}

// Hiệu lực cố định của chứng thư cán bộ dev seed (giả lập). Sau OfficerAccountNotAfter giả lập sinh lại cây chứng
// thư nhưng chứng thư vẫn hết hạn: đổi hai mốc này cùng du-lieu-gia-lap.sql.
var (
	OfficerAccountNotBefore = time.Date(2026, 1, 1, 0, 0, 0, 0, time.UTC)
	OfficerAccountNotAfter  = time.Date(2031, 1, 1, 0, 0, 0, 0, time.UTC)
)

// KeyOrder là thứ tự liệt kê hồ sơ khoá ở GET /ca/v1/keys (gồm tài khoản ký của cán bộ dev seed; không gồm tài khoản
// ký của công dân, sinh khi có yêu cầu ký).
var KeyOrder = func() []string {
	out := []string{KeyOfficerValid, KeyOfficerRevoked, KeyOfficerExpired, KeyOfficerNoUsage, KeyNotaryValid, KeyUntrusted, KeyRegistryOffice}
	for _, o := range OfficerAccounts {
		out = append(out, o.ref)
	}
	return out
}()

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
	stateFile    string    // rỗng: chỉ trong bộ nhớ
	generatedAt  time.Time // thời điểm sinh cây chứng thư (mốc thu hồi của officer-revoked)
	root         *issuer
	intermediate *issuer
	rogue        *issuer
	signers      map[string]*signer
	serial       int64
}

// NewAuthority sinh gốc, CA cấp 2, CA lạ (không được tin cậy) và các chứng thư cuối.
// publicURL là địa chỉ mà service gọi tới, ghi vào AIA/CDP của chứng thư.
func NewAuthority(publicURL string, now time.Time) (*Authority, error) {
	a := &Authority{publicURL: publicURL, signers: map[string]*signer{}, serial: 1000, generatedAt: now}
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
	for _, o := range OfficerAccounts {
		s, err := a.newCert(o.ref, pkix.Name{CommonName: o.cn, Organization: []string{"VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP"}, Country: []string{"VN"}},
			big.NewInt(o.serial), OfficerAccountNotBefore, OfficerAccountNotAfter, signing, a.intermediate)
		if err != nil {
			return nil, fmt.Errorf("sinh chứng thư %s: %w", o.ref, err)
		}
		a.signers[o.ref] = s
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
	subject := pkix.Name{CommonName: cn, Organization: []string{org}, Country: []string{"VN"}}
	return a.newCert(id, subject, a.nextSerial(), notBefore, notAfter, usage, iss)
}

// newCert sinh khoá và chứng thư cuối do iss cấp, với chủ thể và số sê-ri cho trước.
func (a *Authority) newCert(id string, subject pkix.Name, serial *big.Int, notBefore, notAfter time.Time, usage x509.KeyUsage, iss *issuer) (*signer, error) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		return nil, err
	}
	issuerFile := "intermediate"
	if iss == a.rogue {
		issuerFile = "rogue"
	}
	tmpl := &x509.Certificate{
		SerialNumber:          serial,
		Subject:               subject,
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
	s, ok := a.signer(keyID)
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

// signer trả hồ sơ khoá theo key_id (gồm tài khoản ký của công dân đã sinh); an toàn khi chạy song song.
func (a *Authority) signer(keyID string) (*signer, bool) {
	a.mu.RLock()
	defer a.mu.RUnlock()
	s, ok := a.signers[keyID]
	return s, ok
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

// Tài khoản ký từ xa của công dân (task T2.20, docs/05 mục 5.16): signer_ref là số định danh 12 chữ số; chứng thư
// mang số định danh trong thuộc tính UID dạng "CCCD:<12 chữ số>" để document-service kiểm được QT-SIG6 (dạng thuộc
// tính thật theo từng tổ chức cấp: CẦN CHỐT: CC-192). Sinh khi có yêu cầu ký đầu tiên. DỮ LIỆU GIẢ LẬP.
const citizenKeyPrefix = "citizen:"

var (
	oidUID           = asn1.ObjectIdentifier{0, 9, 2342, 19200300, 100, 1, 1}
	nationalIDFormat = regexp.MustCompile(`^[0-9]{12}$`)
)

// citizenValidity là hiệu lực chứng thư công dân giả lập tính từ lúc sinh.
const citizenValidity = 2 * 365 * 24 * time.Hour

// IsNationalID cho biết signer_ref có dạng số định danh cá nhân 12 chữ số.
func IsNationalID(ref string) bool { return nationalIDFormat.MatchString(ref) }

// citizenNoIDKeyPrefix là tiền tố tài khoản ký công dân KHÔNG mang số định danh trong chứng thư (task T2.22, kịch bản
// citizen_no_national_id): để document-service kiểm nhánh (c) của QT-SIG6 (signer_identity_unverifiable). DỮ LIỆU GIẢ LẬP.
const citizenNoIDKeyPrefix = "citizen-noid:"

// isCitizenKey cho biết key_id nội bộ thuộc tài khoản ký công dân (có hoặc không có số định danh trong chứng thư).
func isCitizenKey(id string) bool {
	return strings.HasPrefix(id, citizenKeyPrefix) || strings.HasPrefix(id, citizenNoIDKeyPrefix)
}

// CitizenSigner trả tài khoản ký của công dân theo số định danh, sinh khoá và chứng thư khi chưa có (lưu vào tệp
// trạng thái nếu có). Số định danh sai dạng trả errUnknownKey.
func (a *Authority) CitizenSigner(nationalID string, now time.Time) (*signer, error) {
	return a.citizenAccount(citizenKeyPrefix, nationalID, pkix.Name{
		CommonName: "CÔNG DÂN GIẢ LẬP",
		Country:    []string{"VN"},
		ExtraNames: []pkix.AttributeTypeAndValue{{Type: oidUID, Value: "CCCD:" + nationalID}},
	}, now)
}

// CitizenSignerWithoutNationalID trả tài khoản ký thứ hai của cùng công dân, chứng thư do CA cấp 2 cấp, hợp lệ về
// chuỗi, hiệu lực, thu hồi nhưng chủ thể KHÔNG có UID hay serialNumber mang số định danh (kịch bản
// citizen_no_national_id). Tách khỏi tài khoản thường nên không làm hỏng các lần ký khác của công dân đó.
func (a *Authority) CitizenSignerWithoutNationalID(nationalID string, now time.Time) (*signer, error) {
	return a.citizenAccount(citizenNoIDKeyPrefix, nationalID, pkix.Name{
		CommonName: "CÔNG DÂN GIẢ LẬP (KHÔNG SỐ ĐỊNH DANH)",
		Country:    []string{"VN"},
	}, now)
}

func (a *Authority) citizenAccount(prefix, nationalID string, subject pkix.Name, now time.Time) (*signer, error) {
	if !IsNationalID(nationalID) {
		return nil, errUnknownKey
	}
	id := prefix + nationalID
	if s, ok := a.signer(id); ok {
		return s, nil
	}
	a.mu.Lock()
	defer a.mu.Unlock()
	if s, ok := a.signers[id]; ok {
		return s, nil
	}
	s, err := a.newCert(id, subject, a.nextSerial(), now.Add(-time.Hour), now.Add(citizenValidity),
		x509.KeyUsageDigitalSignature|x509.KeyUsageContentCommitment, a.intermediate)
	if err != nil {
		return nil, fmt.Errorf("sinh chứng thư công dân: %w", err)
	}
	a.signers[id] = s
	if a.stateFile != "" {
		if err := a.save(a.stateFile, a.generatedAt); err != nil {
			delete(a.signers, id)
			return nil, fmt.Errorf("lưu tài khoản ký công dân: %w", err)
		}
	}
	return s, nil
}

// signerByRef tìm tài khoản ký theo signer_ref: hồ sơ khoá (cán bộ, tổ chức) hoặc công dân đã có tài khoản.
func (a *Authority) signerByRef(ref string) (*signer, bool) {
	if IsNationalID(ref) {
		return a.signer(citizenKeyPrefix + ref)
	}
	if isCitizenKey(ref) {
		return nil, false
	}
	return a.signer(ref)
}

// citizenSignerWithoutNationalIDByRef tìm tài khoản ký công dân không số định danh đã sinh (kịch bản
// citizen_no_national_id ở GET /ca/v1/signers).
func (a *Authority) citizenSignerWithoutNationalIDByRef(ref string) (*signer, bool) {
	if !IsNationalID(ref) {
		return nil, false
	}
	return a.signer(citizenNoIDKeyPrefix + ref)
}
