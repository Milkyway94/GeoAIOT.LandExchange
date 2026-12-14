package main

import (
	"bytes"
	"crypto"
	"crypto/rsa"
	"crypto/sha256"
	"crypto/x509"
	"encoding/base64"
	"encoding/json"
	"encoding/pem"
	"math/big"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"sync"
	"testing"
	"time"
)

// Số định danh giả lập (không phải số của người thật), cùng dạng công dân vneid-gl-0001 của infra/mocks/vneid.
const testNationalID = "999000000001"

type clock struct {
	mu  sync.Mutex
	now time.Time
}

func (c *clock) Now() time.Time {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.now
}

func (c *clock) Add(d time.Duration) {
	c.mu.Lock()
	defer c.mu.Unlock()
	c.now = c.now.Add(d)
}

func newSignServer(t *testing.T) (*httptest.Server, *Authority, *clock) {
	t.Helper()
	clk := &clock{now: time.Now().UTC()}
	ca, err := NewAuthority("http://ca-mock.test", clk.Now())
	if err != nil {
		t.Fatal(err)
	}
	s := NewServer(ca, "tok", ScenarioNormal, clk.Now)
	s.SetSignOptions(SignOptions{ConfirmDelay: time.Second, TimeoutDelay: 50 * time.Millisecond})
	ts := httptest.NewServer(s.Handler())
	t.Cleanup(ts.Close)
	return ts, ca, clk
}

func call(t *testing.T, method, url string, body any, headers map[string]string, out any) int {
	t.Helper()
	var reader *bytes.Reader
	if body != nil {
		raw, _ := json.Marshal(body)
		reader = bytes.NewReader(raw)
	} else {
		reader = bytes.NewReader(nil)
	}
	req, _ := http.NewRequest(method, url, reader)
	req.Header.Set("Authorization", "Bearer tok")
	for k, v := range headers {
		req.Header.Set(k, v)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	if out != nil {
		_ = json.NewDecoder(resp.Body).Decode(out)
	}
	return resp.StatusCode
}

func digestOf(text string) (string, []byte) {
	d := sha256.Sum256([]byte(text))
	return base64.StdEncoding.EncodeToString(d[:]), d[:]
}

func createSignRequest(t *testing.T, ts *httptest.Server, ref, hash string, headers map[string]string) (int, signRequestView) {
	t.Helper()
	var v signRequestView
	st := call(t, http.MethodPost, ts.URL+"/ca/v1/sign-requests", map[string]any{
		"signer_ref": ref, "hash_algorithm": "SHA-256", "hash": hash, "display_text": "Ký duyệt hồ sơ (giả lập)",
		"expires_in_seconds": 300,
	}, headers, &v)
	return st, v
}

func poll(t *testing.T, ts *httptest.Server, id string) (int, signRequestView) {
	t.Helper()
	var v signRequestView
	st := call(t, http.MethodGet, ts.URL+"/ca/v1/sign-requests/"+id, nil, nil, &v)
	return st, v
}

func fetchSignature(t *testing.T, ts *httptest.Server, id string) signatureRecord {
	t.Helper()
	var rec signatureRecord
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signatures/"+id, nil, nil, &rec); st != http.StatusOK {
		t.Fatalf("GET signature: %d", st)
	}
	return rec
}

func parsePEM(t *testing.T, s string) *x509.Certificate {
	t.Helper()
	block, _ := pem.Decode([]byte(s))
	if block == nil {
		t.Fatal("PEM hỏng")
	}
	cert, err := x509.ParseCertificate(block.Bytes)
	if err != nil {
		t.Fatal(err)
	}
	return cert
}

// verifyRecord kiểm chữ ký RSA thật trên mã băm của bản ghi và chuỗi tới gốc của giả lập.
func verifyRecord(t *testing.T, ca *Authority, rec signatureRecord) *x509.Certificate {
	t.Helper()
	cert := parsePEM(t, rec.CertificatePEM)
	digest, _ := base64.StdEncoding.DecodeString(rec.Hash)
	sig, _ := base64.StdEncoding.DecodeString(rec.Signature)
	if err := rsa.VerifyPKCS1v15(cert.PublicKey.(*rsa.PublicKey), crypto.SHA256, digest, sig); err != nil {
		t.Fatalf("chữ ký không kiểm được: %v", err)
	}
	roots, inter := x509.NewCertPool(), x509.NewCertPool()
	roots.AddCert(ca.root.cert)
	for _, p := range rec.ChainPEM[1:] {
		inter.AddCert(parsePEM(t, p))
	}
	if _, err := cert.Verify(x509.VerifyOptions{Roots: roots, Intermediates: inter, CurrentTime: cert.NotBefore.Add(time.Hour),
		KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageAny}}); err != nil {
		t.Fatalf("chuỗi không tới gốc: %v", err)
	}
	return cert
}

func TestOfficerSignRequestConfirmsAfterDelayWithRealSignature(t *testing.T) {
	ts, ca, clk := newSignServer(t)
	hash, _ := digestOf("doi tuong ky gia lap")
	st, v := createSignRequest(t, ts, "officer-gl-01", hash, nil)
	if st != http.StatusCreated || v.Status != signPending || v.RequestID == "" || v.SignatureID != nil {
		t.Fatalf("tạo: %d %+v", st, v)
	}
	if _, v = poll(t, ts, v.RequestID); v.Status != signPending {
		t.Fatalf("trước nhịp xác nhận phải pending: %+v", v)
	}
	clk.Add(1500 * time.Millisecond)
	st, v = poll(t, ts, v.RequestID)
	if st != http.StatusOK || v.Status != signSigned || v.SignatureID == nil {
		t.Fatalf("sau nhịp xác nhận: %d %+v", st, v)
	}
	rec := fetchSignature(t, ts, *v.SignatureID)
	if rec.Hash != hash || rec.KeyID != "officer-gl-01" {
		t.Fatalf("bản ghi chữ ký sai: %+v", rec)
	}
	cert := verifyRecord(t, ca, rec)
	if cert.SerialNumber.Cmp(big.NewInt(0x7a0001)) != 0 || !cert.NotAfter.Equal(OfficerAccountNotAfter) {
		t.Fatalf("chứng thư cán bộ dev seed phải có số sê-ri, hiệu lực cố định: %x %s", cert.SerialNumber, cert.NotAfter)
	}
	// Trạng thái cuối không đổi; gọi lại trả cùng signature_id.
	clk.Add(time.Hour)
	if _, again := poll(t, ts, v.RequestID); again.Status != signSigned || *again.SignatureID != *v.SignatureID {
		t.Fatalf("trạng thái cuối bị đổi: %+v", again)
	}
}

func TestEachOfficerAccountHasOwnKeyAndCertificate(t *testing.T) {
	_, ca, _ := newSignServer(t)
	seen := map[string]bool{}
	for _, o := range OfficerAccounts {
		sg, ok := ca.signerByRef(o.ref)
		if !ok {
			t.Fatalf("thiếu tài khoản %s", o.ref)
		}
		fp := sg.cert.SerialNumber.Text(16) + string(sg.cert.SubjectKeyId)
		if seen[fp] {
			t.Fatalf("%s dùng chung khoá hoặc chứng thư", o.ref)
		}
		seen[fp] = true
		if sg.cert.Issuer.String() != ca.intermediate.cert.Subject.String() {
			t.Fatalf("%s không do CA cấp 2 cấp", o.ref)
		}
	}
}

func TestCitizenSignRequestUsesCertificateWithNationalIDInUID(t *testing.T) {
	ts, ca, clk := newSignServer(t)
	hash, _ := digestOf("nop ho so gia lap")
	st, v := createSignRequest(t, ts, testNationalID, hash, nil)
	if st != http.StatusCreated {
		t.Fatalf("tạo: %d", st)
	}
	clk.Add(2 * time.Second)
	_, v = poll(t, ts, v.RequestID)
	if v.Status != signSigned {
		t.Fatalf("%+v", v)
	}
	cert := verifyRecord(t, ca, fetchSignature(t, ts, *v.SignatureID))
	var uid string
	for _, n := range cert.Subject.Names {
		if n.Type.Equal(oidUID) {
			uid, _ = n.Value.(string)
		}
	}
	if uid != "CCCD:"+testNationalID {
		t.Fatalf("UID = %q", uid)
	}
	// Tài khoản dùng lại: lần ký thứ hai cùng chứng thư; OCSP biết số sê-ri này.
	_, v2 := createSignRequest(t, ts, testNationalID, hash, nil)
	clk.Add(2 * time.Second)
	_, v2 = poll(t, ts, v2.RequestID)
	cert2 := parsePEM(t, fetchSignature(t, ts, *v2.SignatureID).CertificatePEM)
	if cert2.SerialNumber.Cmp(cert.SerialNumber) != 0 {
		t.Fatal("công dân phải dùng lại tài khoản ký")
	}
	if !ca.issued(ca.intermediate, cert.SerialNumber) {
		t.Fatal("OCSP phải nhận chứng thư công dân là do CA cấp 2 cấp")
	}
	var signerView keyView
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signers/"+testNationalID, nil, nil, &signerView); st != http.StatusOK ||
		signerView.SerialNumber != cert.SerialNumber.Text(16) {
		t.Fatalf("GET signers công dân: %d %+v", st, signerView)
	}
}

func TestSignRequestScenarios(t *testing.T) {
	cases := []struct {
		scenario, status, reason string
		advance                  time.Duration
	}{
		{ScenarioSignDeclined, signRejected, "declined_by_signer", 2 * time.Second},
		{ScenarioSignProviderRejected, signRejected, "provider_rejected", 2 * time.Second},
		{ScenarioSignExpired, signPending, "", 2 * time.Second},
		{ScenarioSignExpired, signExpired, "expired_unconfirmed", 301 * time.Second},
	}
	for _, c := range cases {
		t.Run(c.scenario+"/"+c.status, func(t *testing.T) {
			ts, _, clk := newSignServer(t)
			hash, _ := digestOf("kich ban " + c.scenario)
			st, v := createSignRequest(t, ts, "officer-gl-02", hash, map[string]string{HeaderScenario: c.scenario})
			if st != http.StatusCreated {
				t.Fatalf("tạo: %d", st)
			}
			clk.Add(c.advance)
			_, v = poll(t, ts, v.RequestID)
			reason := ""
			if v.Reason != nil {
				reason = *v.Reason
			}
			if v.Status != c.status || reason != c.reason || v.SignatureID != nil {
				t.Fatalf("muốn %s/%s, được %+v", c.status, c.reason, v)
			}
		})
	}
}

func TestSignMismatchSignsDifferentHash(t *testing.T) {
	ts, ca, clk := newSignServer(t)
	hash, _ := digestOf("du lieu lech")
	_, v := createSignRequest(t, ts, "officer-gl-01", hash, map[string]string{HeaderScenario: ScenarioSignMismatch})
	clk.Add(2 * time.Second)
	_, v = poll(t, ts, v.RequestID)
	if v.Status != signSigned {
		t.Fatalf("%+v", v)
	}
	rec := fetchSignature(t, ts, *v.SignatureID)
	if rec.Hash == hash {
		t.Fatal("kịch bản lệch phải ký mã băm khác")
	}
	verifyRecord(t, ca, rec) // chữ ký vẫn thật trên mã băm của bản ghi
}

func TestSignRequestErrors(t *testing.T) {
	ts, _, _ := newSignServer(t)
	hash, _ := digestOf("loi")
	if st, _ := createSignRequest(t, ts, "khong-co-tai-khoan", hash, nil); st != http.StatusNotFound {
		t.Fatalf("signer_ref lạ: %d", st)
	}
	if st, _ := createSignRequest(t, ts, testNationalID, hash, map[string]string{HeaderScenario: ScenarioSignNoAccount}); st != http.StatusNotFound {
		t.Fatalf("sign_no_account: %d", st)
	}
	if st, _ := createSignRequest(t, ts, "officer-gl-01", "YWJj", nil); st != http.StatusBadRequest {
		t.Fatalf("mã băm sai: %d", st)
	}
	if st, _ := createSignRequest(t, ts, "officer-gl-01", hash, map[string]string{HeaderScenario: ScenarioSigningDown}); st != http.StatusServiceUnavailable {
		t.Fatalf("signing_down: %d", st)
	}
	if st, _ := createSignRequest(t, ts, "officer-gl-01", hash, map[string]string{HeaderScenario: ScenarioSignTimeout}); st != http.StatusGatewayTimeout {
		t.Fatalf("sign_timeout: %d", st)
	}
	if st, _ := poll(t, ts, "khong-co"); st != http.StatusNotFound {
		t.Fatalf("yêu cầu không có: %d", st)
	}
	req, _ := http.NewRequest(http.MethodPost, ts.URL+"/ca/v1/sign-requests", bytes.NewReader([]byte(`{}`)))
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	if resp.StatusCode != http.StatusUnauthorized {
		t.Fatalf("thiếu token: %d", resp.StatusCode)
	}
}

func TestCancelSignRequest(t *testing.T) {
	ts, _, clk := newSignServer(t)
	hash, _ := digestOf("huy")
	_, v := createSignRequest(t, ts, "officer-gl-01", hash, nil)
	var out signRequestView
	if st := call(t, http.MethodPost, ts.URL+"/ca/v1/sign-requests/"+v.RequestID+"/cancel", nil, nil, &out); st != http.StatusOK ||
		out.Status != signExpired || out.Reason == nil || *out.Reason != "cancelled_by_relying_party" {
		t.Fatalf("huỷ: %d %+v", st, out)
	}
	clk.Add(2 * time.Second)
	if _, again := poll(t, ts, v.RequestID); again.Status != signExpired {
		t.Fatalf("đã huỷ thì không ký nữa: %+v", again)
	}
	_, signed := createSignRequest(t, ts, "officer-gl-01", hash, nil)
	clk.Add(2 * time.Second)
	poll(t, ts, signed.RequestID)
	call(t, http.MethodPost, ts.URL+"/ca/v1/sign-requests/"+signed.RequestID+"/cancel", nil, nil, &out)
	if out.Status != signSigned {
		t.Fatalf("huỷ yêu cầu đã ký phải giữ nguyên: %+v", out)
	}
}

func TestGetSignerByRefReturnsCertificateFields(t *testing.T) {
	ts, ca, _ := newSignServer(t)
	var v keyView
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signers/officer-gl-03", nil, nil, &v); st != http.StatusOK {
		t.Fatalf("%d", st)
	}
	if v.KeyID != "officer-gl-03" || v.SerialNumber != "7a0003" || v.Issuer != ca.intermediate.cert.Subject.String() ||
		v.Issuer != "CN=CA GIẢ LẬP - CẤP 2,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,C=VN" || len(v.ChainPEM) != 2 {
		t.Fatalf("%+v", v)
	}
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signers/000000000000", nil, nil, nil); st != http.StatusNotFound {
		t.Fatalf("công dân chưa có tài khoản: %d", st)
	}
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signers/citizen:"+testNationalID, nil, nil, nil); st != http.StatusNotFound {
		t.Fatalf("khoá nội bộ không được lộ: %d", st)
	}
}

func TestCitizenAccountsAndOfficerSerialsSurviveRestart(t *testing.T) {
	file := filepath.Join(t.TempDir(), "state.json")
	now := time.Now().UTC()
	first, _, err := LoadOrCreateAuthority(file, "http://ca-mock.test", now)
	if err != nil {
		t.Fatal(err)
	}
	citizen, err := first.CitizenSigner(testNationalID, now)
	if err != nil {
		t.Fatal(err)
	}
	second, reason, err := LoadOrCreateAuthority(file, "http://ca-mock.test", now)
	if err != nil || reason != "" {
		t.Fatalf("đọc lại: %v %q", err, reason)
	}
	again, ok := second.signerByRef(testNationalID)
	if !ok || !bytes.Equal(again.der, citizen.der) {
		t.Fatal("tài khoản ký công dân mất sau khi khởi động lại")
	}
	next, err := second.CitizenSigner("999000000002", now)
	if err != nil || next.cert.SerialNumber.Cmp(citizen.cert.SerialNumber) <= 0 {
		t.Fatal("số sê-ri mới phải lớn hơn số đã cấp")
	}
	// Sinh lại cả cây (URL khác): chứng thư cán bộ dev seed giữ số sê-ri, tổ chức cấp, hiệu lực.
	regen, reason, err := LoadOrCreateAuthority(file, "http://ca-mock-khac.test", now)
	if err != nil || reason == "" {
		t.Fatalf("phải sinh lại: %v", err)
	}
	for _, o := range OfficerAccounts {
		a, _ := first.signerByRef(o.ref)
		b, _ := regen.signerByRef(o.ref)
		if a.cert.SerialNumber.Cmp(b.cert.SerialNumber) != 0 || a.cert.Issuer.String() != b.cert.Issuer.String() ||
			!a.cert.NotAfter.Equal(b.cert.NotAfter) || bytes.Equal(a.der, b.der) {
			t.Fatalf("%s: dữ liệu gắn của dev seed phải khớp sau khi sinh lại", o.ref)
		}
	}
}

// subjectCarriesNationalID cho biết chủ thể chứng thư có UID hoặc serialNumber chứa số định danh (QT-SIG6 bước b).
func subjectCarriesNationalID(cert *x509.Certificate, nationalID string) bool {
	for _, n := range cert.Subject.Names {
		if v, ok := n.Value.(string); ok && bytes.Contains([]byte(v), []byte(nationalID)) {
			return true
		}
	}
	return cert.Subject.SerialNumber != ""
}

func TestCitizenNoNationalIDScenarioSignsWithCertificateWithoutNationalID(t *testing.T) {
	ts, ca, clk := newSignServer(t)
	hash, _ := digestOf("nop ho so gia lap, chung thu khong so dinh danh")
	noID := map[string]string{HeaderScenario: ScenarioCitizenNoNationalID}
	// Chưa có tài khoản không số định danh: GET signers theo kịch bản trả 404.
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signers/"+testNationalID, nil, noID, nil); st != http.StatusNotFound {
		t.Fatalf("chưa sinh tài khoản: %d", st)
	}
	st, v := createSignRequest(t, ts, testNationalID, hash, noID)
	if st != http.StatusCreated {
		t.Fatalf("tạo: %d", st)
	}
	clk.Add(2 * time.Second)
	_, v = poll(t, ts, v.RequestID)
	if v.Status != signSigned || v.SignatureID == nil {
		t.Fatalf("%+v", v)
	}
	cert := verifyRecord(t, ca, fetchSignature(t, ts, *v.SignatureID))
	if subjectCarriesNationalID(cert, testNationalID) {
		t.Fatalf("chủ thể không được mang số định danh: %s", cert.Subject)
	}
	if !ca.issued(ca.intermediate, cert.SerialNumber) {
		t.Fatal("chứng thư không số định danh vẫn do CA cấp 2 cấp (chỉ thiếu số định danh)")
	}
	var view keyView
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signers/"+testNationalID, nil, noID, &view); st != http.StatusOK ||
		view.SerialNumber != cert.SerialNumber.Text(16) {
		t.Fatalf("GET signers theo kịch bản: %d %+v", st, view)
	}
	// Không kịch bản: công dân ký bằng tài khoản thường, chứng thư mang CCCD:<số>, khác số sê-ri.
	_, v2 := createSignRequest(t, ts, testNationalID, hash, nil)
	clk.Add(2 * time.Second)
	_, v2 = poll(t, ts, v2.RequestID)
	normal := parsePEM(t, fetchSignature(t, ts, *v2.SignatureID).CertificatePEM)
	if !subjectCarriesNationalID(normal, testNationalID) || normal.SerialNumber.Cmp(cert.SerialNumber) == 0 {
		t.Fatalf("tài khoản thường phải mang số định danh và khác chứng thư không số định danh: %s", normal.Subject)
	}
	// Kịch bản không áp cho cán bộ: officer-gl-01 vẫn ký bằng chứng thư của mình.
	_, v3 := createSignRequest(t, ts, "officer-gl-01", hash, noID)
	clk.Add(2 * time.Second)
	_, v3 = poll(t, ts, v3.RequestID)
	if officer := parsePEM(t, fetchSignature(t, ts, *v3.SignatureID).CertificatePEM); officer.SerialNumber.Text(16) != "7a0001" {
		t.Fatalf("cán bộ: %s", officer.SerialNumber.Text(16))
	}
	// Khoá nội bộ không lộ qua signer_ref.
	if st := call(t, http.MethodGet, ts.URL+"/ca/v1/signers/"+citizenNoIDKeyPrefix+testNationalID, nil, nil, nil); st != http.StatusNotFound {
		t.Fatalf("khoá nội bộ không được lộ: %d", st)
	}
}

func TestCitizenAccountWithoutNationalIDSurvivesRestart(t *testing.T) {
	file := filepath.Join(t.TempDir(), "state.json")
	now := time.Now().UTC()
	first, _, err := LoadOrCreateAuthority(file, "http://ca-mock.test", now)
	if err != nil {
		t.Fatal(err)
	}
	noID, err := first.CitizenSignerWithoutNationalID(testNationalID, now)
	if err != nil {
		t.Fatal(err)
	}
	second, reason, err := LoadOrCreateAuthority(file, "http://ca-mock.test", now)
	if err != nil || reason != "" {
		t.Fatalf("đọc lại: %v %q", err, reason)
	}
	again, ok := second.citizenSignerWithoutNationalIDByRef(testNationalID)
	if !ok || !bytes.Equal(again.der, noID.der) {
		t.Fatal("tài khoản ký công dân không số định danh mất sau khi khởi động lại")
	}
	if _, ok := second.signerByRef(testNationalID); ok {
		t.Fatal("tài khoản không số định danh không được thay tài khoản thường")
	}
}
