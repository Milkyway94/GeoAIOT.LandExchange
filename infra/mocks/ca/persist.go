package main

import (
	"crypto/rsa"
	"crypto/x509"
	"encoding/json"
	"encoding/pem"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"time"
)

// Lưu cây chứng thư giả lập ra một tệp (CA_MOCK_STATE_FILE, thường nằm trên volume) để khởi động lại giả lập
// không đổi gốc tin cậy: trust-init và tập tin cậy của service không lệch (task T2.15). Khoá trong tệp là
// khoá GIẢ LẬP; tệp chỉ nằm trên volume của máy phát triển, không bao giờ commit.

const stateFormat = "ca-mock-state-v1"

type persistedEntry struct {
	KeyPEM  string `json:"key_pem"`
	CertPEM string `json:"cert_pem"`
	// Issuer là tên tệp của CA phát hành (intermediate, rogue); chỉ có ở chứng thư cuối.
	Issuer string `json:"issuer,omitempty"`
}

type persistedState struct {
	Format      string                    `json:"format"`
	PublicURL   string                    `json:"public_url"`
	GeneratedAt time.Time                 `json:"generated_at"`
	Issuers     map[string]persistedEntry `json:"issuers"`
	Signers     map[string]persistedEntry `json:"signers"`
}

// LoadOrCreateAuthority đọc cây chứng thư từ stateFile; chưa có tệp, tệp hỏng, khác publicURL hoặc chứng thư hợp
// lệ đã hết hạn thì sinh mới rồi ghi đè. stateFile rỗng thì chỉ sinh trong bộ nhớ (như trước T2.15). Trả thêm
// lý do sinh mới ("" khi dùng lại tệp) để ghi nhật ký.
func LoadOrCreateAuthority(stateFile, publicURL string, now time.Time) (*Authority, string, error) {
	if stateFile == "" {
		a, err := NewAuthority(publicURL, now)
		return a, "không đặt CA_MOCK_STATE_FILE", err
	}
	a, reason, err := loadOrCreate(stateFile, publicURL, now)
	if a != nil {
		a.stateFile = stateFile
	}
	return a, reason, err
}

func loadOrCreate(stateFile, publicURL string, now time.Time) (*Authority, string, error) {
	reason := "chưa có tệp trạng thái"
	data, err := os.ReadFile(stateFile)
	switch {
	case err == nil:
		a, loadErr := loadAuthority(data, publicURL, now)
		if loadErr == nil {
			return a, "", nil
		}
		reason = loadErr.Error()
	case !errors.Is(err, os.ErrNotExist):
		return nil, "", fmt.Errorf("đọc %s: %w", stateFile, err)
	}
	a, err := NewAuthority(publicURL, now)
	if err != nil {
		return nil, "", err
	}
	if err := a.save(stateFile, now); err != nil {
		return nil, "", fmt.Errorf("ghi %s: %w", stateFile, err)
	}
	return a, reason, nil
}

func loadAuthority(data []byte, publicURL string, now time.Time) (*Authority, error) {
	var st persistedState
	if err := json.Unmarshal(data, &st); err != nil {
		return nil, fmt.Errorf("tệp trạng thái hỏng: %w", err)
	}
	if st.Format != stateFormat {
		return nil, fmt.Errorf("định dạng tệp trạng thái %q không hỗ trợ", st.Format)
	}
	if st.PublicURL != publicURL {
		return nil, fmt.Errorf("CA_MOCK_PUBLIC_URL đổi từ %q sang %q (AIA, CDP trong chứng thư phải theo)", st.PublicURL, publicURL)
	}
	a := &Authority{publicURL: publicURL, signers: map[string]*signer{}, generatedAt: st.GeneratedAt}
	issuers := map[string]**issuer{"root": &a.root, "intermediate": &a.intermediate, "rogue": &a.rogue}
	for name, dst := range issuers {
		e, ok := st.Issuers[name]
		if !ok {
			return nil, fmt.Errorf("thiếu CA %s", name)
		}
		key, cert, err := parseEntry(e)
		if err != nil {
			return nil, fmt.Errorf("CA %s: %w", name, err)
		}
		*dst = &issuer{name: cert.Subject.CommonName, key: key, cert: cert, der: cert.Raw, revoked: map[string]revocation{}}
	}
	for _, id := range KeyOrder {
		e, ok := st.Signers[id]
		if !ok {
			return nil, fmt.Errorf("thiếu hồ sơ khoá %s", id)
		}
		key, cert, err := parseEntry(e)
		if err != nil {
			return nil, fmt.Errorf("hồ sơ khoá %s: %w", id, err)
		}
		iss := a.issuerByName(e.Issuer)
		if iss == nil || iss == a.root || cert.CheckSignatureFrom(iss.cert) != nil {
			return nil, fmt.Errorf("hồ sơ khoá %s không do CA %q cấp", id, e.Issuer)
		}
		a.signers[id] = &signer{keyID: id, key: key, cert: cert, der: cert.Raw, issuer: iss}
		if s := cert.SerialNumber.Int64(); s > a.serial {
			a.serial = s
		}
	}
	// Tài khoản ký của công dân đã sinh ở lần chạy trước (tuỳ có).
	for id, e := range st.Signers {
		if !strings.HasPrefix(id, citizenKeyPrefix) {
			continue
		}
		key, cert, err := parseEntry(e)
		if err != nil {
			return nil, fmt.Errorf("tài khoản ký công dân %s: %w", id, err)
		}
		if cert.CheckSignatureFrom(a.intermediate.cert) != nil {
			return nil, fmt.Errorf("tài khoản ký công dân %s không do CA cấp 2 cấp", id)
		}
		a.signers[id] = &signer{keyID: id, key: key, cert: cert, der: cert.Raw, issuer: a.intermediate}
		if s := cert.SerialNumber.Int64(); s > a.serial {
			a.serial = s
		}
	}
	if a.intermediate.cert.CheckSignatureFrom(a.root.cert) != nil {
		return nil, errors.New("CA cấp 2 không do gốc cấp")
	}
	// Chứng thư "hợp lệ" phải còn hạn, nếu không kịch bản officer-valid sai nghĩa: sinh lại cả cây.
	valid := []*x509.Certificate{a.root.cert, a.intermediate.cert, a.signers[KeyOfficerValid].cert, a.signers[KeyRegistryOffice].cert}
	for _, o := range OfficerAccounts {
		valid = append(valid, a.signers[o.ref].cert)
	}
	for _, c := range valid {
		if now.After(c.NotAfter) {
			return nil, fmt.Errorf("chứng thư %q đã hết hạn", c.Subject.CommonName)
		}
	}
	a.markRevoked(st.GeneratedAt)
	return a, nil
}

func parseEntry(e persistedEntry) (*rsa.PrivateKey, *x509.Certificate, error) {
	kb, _ := pem.Decode([]byte(e.KeyPEM))
	cb, _ := pem.Decode([]byte(e.CertPEM))
	if kb == nil || cb == nil {
		return nil, nil, errors.New("PEM hỏng")
	}
	key, err := x509.ParsePKCS1PrivateKey(kb.Bytes)
	if err != nil {
		return nil, nil, err
	}
	cert, err := x509.ParseCertificate(cb.Bytes)
	if err != nil {
		return nil, nil, err
	}
	if !key.PublicKey.Equal(cert.PublicKey) {
		return nil, nil, errors.New("khoá không khớp chứng thư")
	}
	return key, cert, nil
}

// save ghi cây chứng thư ra stateFile (quyền 0600, ghi tệp tạm rồi đổi tên để không để lại tệp dở).
func (a *Authority) save(stateFile string, generatedAt time.Time) error {
	entry := func(key *rsa.PrivateKey, der []byte, issuer string) persistedEntry {
		return persistedEntry{
			KeyPEM:  string(pem.EncodeToMemory(&pem.Block{Type: "RSA PRIVATE KEY", Bytes: x509.MarshalPKCS1PrivateKey(key)})),
			CertPEM: toPEM(der),
			Issuer:  issuer,
		}
	}
	st := persistedState{
		Format:      stateFormat,
		PublicURL:   a.publicURL,
		GeneratedAt: generatedAt,
		Issuers: map[string]persistedEntry{
			"root":         entry(a.root.key, a.root.der, ""),
			"intermediate": entry(a.intermediate.key, a.intermediate.der, ""),
			"rogue":        entry(a.rogue.key, a.rogue.der, ""),
		},
		Signers: map[string]persistedEntry{},
	}
	for id, s := range a.signers {
		name := "intermediate"
		if s.issuer == a.rogue {
			name = "rogue"
		}
		st.Signers[id] = entry(s.key, s.der, name)
	}
	data, err := json.MarshalIndent(st, "", "  ")
	if err != nil {
		return err
	}
	tmp, err := os.CreateTemp(filepath.Dir(stateFile), ".ca-mock-state-*")
	if err != nil {
		return err
	}
	defer func() { _ = os.Remove(tmp.Name()) }()
	if err := tmp.Chmod(0o600); err != nil {
		_ = tmp.Close()
		return err
	}
	if _, err := tmp.Write(data); err != nil {
		_ = tmp.Close()
		return err
	}
	if err := tmp.Close(); err != nil {
		return err
	}
	return os.Rename(tmp.Name(), stateFile)
}
