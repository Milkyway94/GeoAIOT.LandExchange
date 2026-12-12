package main

import (
	"bytes"
	"crypto"
	"crypto/sha256"
	"crypto/x509"
	"io"
	"log/slog"
	"math/big"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/digitorus/pkcs7"
	"github.com/digitorus/timestamp"
)

func newTestServer(t *testing.T, cfg Config) (*httptest.Server, *Authority) {
	t.Helper()
	if cfg.DefaultScenario == "" {
		cfg.DefaultScenario = ScenarioNormal
	}
	auth, err := NewAuthority("", "", time.Now())
	if err != nil {
		t.Fatal(err)
	}
	srv := httptest.NewServer(NewServer(cfg, auth, slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	t.Cleanup(srv.Close)
	return srv, auth
}

func request(t *testing.T, digest []byte, nonce *big.Int) []byte {
	t.Helper()
	req := &timestamp.Request{HashAlgorithm: crypto.SHA256, HashedMessage: digest, Certificates: true, Nonce: nonce}
	b, err := req.Marshal()
	if err != nil {
		t.Fatal(err)
	}
	return b
}

func post(t *testing.T, url string, body []byte, scenario string) *http.Response {
	t.Helper()
	req, _ := http.NewRequest(http.MethodPost, url+"/tsa", bytes.NewReader(body))
	req.Header.Set("Content-Type", "application/timestamp-query")
	if scenario != "" {
		req.Header.Set("X-Mock-Scenario", scenario)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = resp.Body.Close() })
	return resp
}

func verifyChain(t *testing.T, auth *Authority, ts *timestamp.Timestamp) error {
	t.Helper()
	p7, err := pkcs7.Parse(ts.RawToken)
	if err != nil {
		return err
	}
	inter := x509.NewCertPool()
	for _, c := range p7.Certificates {
		inter.AddCert(c)
	}
	return p7.VerifyWithOpts(x509.VerifyOptions{Roots: auth.TrustPool(), Intermediates: inter,
		CurrentTime: ts.Time, KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageTimeStamping}})
}

func TestStampNormal(t *testing.T) {
	srv, auth := newTestServer(t, Config{})
	digest := sha256.Sum256([]byte("ban ghi gia lap"))
	nonce := big.NewInt(424242)
	resp := post(t, srv.URL, request(t, digest[:], nonce), "")
	if resp.StatusCode != http.StatusOK || resp.Header.Get("Content-Type") != "application/timestamp-reply" {
		t.Fatalf("status %d, content-type %q", resp.StatusCode, resp.Header.Get("Content-Type"))
	}
	body, _ := io.ReadAll(resp.Body)
	ts, err := timestamp.ParseResponse(body)
	if err != nil {
		t.Fatal(err)
	}
	if !bytes.Equal(ts.HashedMessage, digest[:]) || ts.Nonce.Cmp(nonce) != 0 {
		t.Fatal("mã băm hoặc nonce không khớp")
	}
	if err := verifyChain(t, auth, ts); err != nil {
		t.Fatalf("chuỗi chứng thư: %v", err)
	}
}

func TestScenarios(t *testing.T) {
	srv, auth := newTestServer(t, Config{})
	digest := sha256.Sum256([]byte("x"))
	nonce := big.NewInt(7)
	cases := []struct {
		scenario string
		check    func(t *testing.T, resp *http.Response)
	}{
		{ScenarioUnavailable, func(t *testing.T, resp *http.Response) {
			if resp.StatusCode != http.StatusServiceUnavailable {
				t.Fatalf("muốn 503, được %d", resp.StatusCode)
			}
		}},
		{ScenarioRejection, func(t *testing.T, resp *http.Response) {
			body, _ := io.ReadAll(resp.Body)
			if _, err := timestamp.ParseResponse(body); err == nil {
				t.Fatal("muốn lỗi rejection")
			}
		}},
		{ScenarioWrongNonce, func(t *testing.T, resp *http.Response) {
			body, _ := io.ReadAll(resp.Body)
			ts, err := timestamp.ParseResponse(body)
			if err != nil || ts.Nonce.Cmp(nonce) == 0 {
				t.Fatalf("muốn nonce lệch: %v", err)
			}
		}},
		{ScenarioWrongImprint, func(t *testing.T, resp *http.Response) {
			body, _ := io.ReadAll(resp.Body)
			ts, err := timestamp.ParseResponse(body)
			if err != nil || bytes.Equal(ts.HashedMessage, digest[:]) {
				t.Fatalf("muốn mã băm lệch: %v", err)
			}
		}},
		{ScenarioUntrustedSigner, func(t *testing.T, resp *http.Response) {
			body, _ := io.ReadAll(resp.Body)
			ts, err := timestamp.ParseResponse(body)
			if err != nil {
				t.Fatal(err)
			}
			if verifyChain(t, auth, ts) == nil {
				t.Fatal("chứng thư không thuộc gốc phải bị từ chối")
			}
		}},
	}
	for _, c := range cases {
		t.Run(c.scenario, func(t *testing.T) { c.check(t, post(t, srv.URL, request(t, digest[:], nonce), c.scenario)) })
	}
}

func TestFlakyThenRecovers(t *testing.T) {
	srv, _ := newTestServer(t, Config{DefaultScenario: ScenarioFlaky, FlakyFailCount: 2})
	digest := sha256.Sum256([]byte("y"))
	var got []int
	for i := 0; i < 3; i++ {
		got = append(got, post(t, srv.URL, request(t, digest[:], big.NewInt(1)), "").StatusCode)
	}
	if got[0] != 503 || got[1] != 503 || got[2] != 200 {
		t.Fatalf("muốn 503,503,200; được %v", got)
	}
}

func TestSetScenarioAndCA(t *testing.T) {
	srv, _ := newTestServer(t, Config{})
	req, _ := http.NewRequest(http.MethodPut, srv.URL+"/mock/scenario", strings.NewReader(`{"scenario":"unavailable"}`))
	resp, err := http.DefaultClient.Do(req)
	if err != nil || resp.StatusCode != 200 {
		t.Fatalf("đặt kịch bản: %v", err)
	}
	_ = resp.Body.Close()
	digest := sha256.Sum256([]byte("z"))
	if c := post(t, srv.URL, request(t, digest[:], big.NewInt(1)), "").StatusCode; c != 503 {
		t.Fatalf("muốn 503, được %d", c)
	}
	ca, err := http.Get(srv.URL + "/ca.pem")
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = ca.Body.Close() }()
	b, _ := io.ReadAll(ca.Body)
	if !strings.Contains(string(b), "BEGIN CERTIFICATE") {
		t.Fatal("thiếu chứng thư gốc")
	}
}

func TestRootPersisted(t *testing.T) {
	dir := t.TempDir()
	cf, kf := filepath.Join(dir, "ca.pem"), filepath.Join(dir, "ca.key")
	a1, err := NewAuthority(cf, kf, time.Now())
	if err != nil {
		t.Fatal(err)
	}
	a2, err := NewAuthority(cf, kf, time.Now())
	if err != nil {
		t.Fatal(err)
	}
	if !a1.RootCert.Equal(a2.RootCert) {
		t.Fatal("chứng thư gốc phải giữ nguyên qua các lần chạy")
	}
}
