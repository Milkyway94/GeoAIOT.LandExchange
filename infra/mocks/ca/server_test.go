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
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"golang.org/x/crypto/ocsp"
)

func newTestServer(t *testing.T) (*httptest.Server, *Authority, *Server) {
	t.Helper()
	ca, err := NewAuthority("http://ca-mock.test", time.Now().UTC())
	if err != nil {
		t.Fatal(err)
	}
	s := NewServer(ca, "tok", ScenarioNormal, func() time.Time { return time.Now().UTC() })
	ts := httptest.NewServer(s.Handler())
	t.Cleanup(ts.Close)
	return ts, ca, s
}

func TestSignReturnsVerifiableSignature(t *testing.T) {
	ts, _, _ := newTestServer(t)
	digest := sha256.Sum256([]byte("noi dung gia lap"))
	body, _ := json.Marshal(map[string]string{"key_id": KeyOfficerValid, "hash_algorithm": "SHA-256", "hash": base64.StdEncoding.EncodeToString(digest[:])})
	req, _ := http.NewRequest(http.MethodPost, ts.URL+"/ca/v1/signatures", bytes.NewReader(body))
	req.Header.Set("Authorization", "Bearer tok")
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("status %d", resp.StatusCode)
	}
	var out struct {
		Signature      string   `json:"signature"`
		CertificatePEM string   `json:"certificate_pem"`
		ChainPEM       []string `json:"chain_pem"`
	}
	if err := json.NewDecoder(resp.Body).Decode(&out); err != nil {
		t.Fatal(err)
	}
	block, _ := pem.Decode([]byte(out.CertificatePEM))
	cert, err := x509.ParseCertificate(block.Bytes)
	if err != nil {
		t.Fatal(err)
	}
	sig, _ := base64.StdEncoding.DecodeString(out.Signature)
	if err := rsa.VerifyPKCS1v15(cert.PublicKey.(*rsa.PublicKey), crypto.SHA256, digest[:], sig); err != nil {
		t.Fatalf("chữ ký không kiểm được: %v", err)
	}
	if len(out.ChainPEM) != 2 {
		t.Fatalf("chuỗi phải có 2 chứng thư, có %d", len(out.ChainPEM))
	}
}

func TestSignRejectsMissingToken(t *testing.T) {
	ts, _, _ := newTestServer(t)
	resp, err := http.Post(ts.URL+"/ca/v1/signatures", "application/json", strings.NewReader(`{}`))
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	if resp.StatusCode != http.StatusUnauthorized {
		t.Fatalf("status %d", resp.StatusCode)
	}
}

func ocspStatus(t *testing.T, ts *httptest.Server, ca *Authority, keyID string) int {
	t.Helper()
	sg := ca.signers[keyID]
	der, err := ocsp.CreateRequest(sg.cert, sg.issuer.cert, &ocsp.RequestOptions{Hash: crypto.SHA256})
	if err != nil {
		t.Fatal(err)
	}
	resp, err := http.Post(ts.URL+"/ca/v1/ocsp", "application/ocsp-request", bytes.NewReader(der))
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	raw, _ := io.ReadAll(resp.Body)
	parsed, err := ocsp.ParseResponseForCert(raw, sg.cert, sg.issuer.cert)
	if err != nil {
		t.Fatalf("phản hồi OCSP lỗi: %v", err)
	}
	return parsed.Status
}

func TestOCSPStatuses(t *testing.T) {
	ts, ca, _ := newTestServer(t)
	cases := []struct {
		key  string
		want int
	}{
		{KeyOfficerValid, ocsp.Good},
		{KeyOfficerRevoked, ocsp.Revoked},
		{KeyOfficerExpired, ocsp.Good},
		{KeyUntrusted, ocsp.Good},
	}
	for _, c := range cases {
		if got := ocspStatus(t, ts, ca, c.key); got != c.want {
			t.Errorf("%s: trạng thái %d, mong %d", c.key, got, c.want)
		}
	}
}

func TestCRLListsRevokedSerial(t *testing.T) {
	ts, ca, _ := newTestServer(t)
	resp, err := http.Get(ts.URL + "/ca/v1/crl/intermediate.crl")
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	raw, _ := io.ReadAll(resp.Body)
	crl, err := x509.ParseRevocationList(raw)
	if err != nil {
		t.Fatal(err)
	}
	if err := crl.CheckSignatureFrom(ca.intermediate.cert); err != nil {
		t.Fatal(err)
	}
	want := ca.signers[KeyOfficerRevoked].cert.SerialNumber
	if len(crl.RevokedCertificateEntries) != 1 || crl.RevokedCertificateEntries[0].SerialNumber.Cmp(want) != 0 {
		t.Fatalf("CRL không có đúng serial bị thu hồi")
	}
}

func TestScenarioOCSPDown(t *testing.T) {
	ts, _, _ := newTestServer(t)
	req, _ := http.NewRequest(http.MethodPut, ts.URL+"/ca/v1/scenario", strings.NewReader(`{"scenario":"ocsp_down"}`))
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	resp, err = http.Post(ts.URL+"/ca/v1/ocsp", "application/ocsp-request", strings.NewReader("x"))
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	if resp.StatusCode != http.StatusServiceUnavailable {
		t.Fatalf("status %d", resp.StatusCode)
	}
	resp, err = http.Get(ts.URL + "/ca/v1/crl/intermediate.crl")
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("CRL phải còn chạy, status %d", resp.StatusCode)
	}
}

func TestCertificatesCarryRevocationURLs(t *testing.T) {
	_, ca, _ := newTestServer(t)
	leaf := ca.signers[KeyOfficerValid].cert
	if len(leaf.OCSPServer) != 1 || leaf.OCSPServer[0] != "http://ca-mock.test/ca/v1/ocsp" {
		t.Fatalf("AIA OCSP sai: %v", leaf.OCSPServer)
	}
	if len(leaf.CRLDistributionPoints) != 1 {
		t.Fatalf("thiếu CDP")
	}
	pool := x509.NewCertPool()
	pool.AddCert(ca.root.cert)
	inter := x509.NewCertPool()
	inter.AddCert(ca.intermediate.cert)
	if _, err := leaf.Verify(x509.VerifyOptions{Roots: pool, Intermediates: inter, KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageAny}}); err != nil {
		t.Fatalf("chuỗi không hợp lệ: %v", err)
	}
}
