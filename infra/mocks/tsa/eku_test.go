package main

import (
	"bytes"
	"crypto/sha256"
	"crypto/x509"
	"encoding/pem"
	"io"
	"math/big"
	"net/http"
	"os"
	"path/filepath"
	"testing"
	"time"

	"github.com/digitorus/pkcs7"
	"github.com/digitorus/timestamp"
)

// RFC 3161 mục 2.3: chứng thư TSA phải có đúng một EKU timeStamping, đánh dấu critical.
func TestTSACertificateHasOnlyCriticalTimeStampingEKU(t *testing.T) {
	auth, err := NewAuthority("", "", time.Now())
	if err != nil {
		t.Fatal(err)
	}
	for name, c := range map[string]*x509.Certificate{"tsa": auth.TSACert, "rogue": auth.RogueCert} {
		if !hasCriticalTimeStampingEKU(c) {
			t.Fatalf("%s: EKU không phải timeStamping critical duy nhất: %+v", name, c.Extensions)
		}
	}
	if err := auth.TSACert.CheckSignatureFrom(auth.RootCert); err != nil {
		t.Fatalf("chứng thư TSA không do gốc cấp: %v", err)
	}
}

// Token xin với certReq = true phải kèm chứng thư ký, giải mã và kiểm được chuỗi tới gốc với EKU timeStamping.
func TestCertReqTrueTokenCarriesCriticalEKUSignerCertificate(t *testing.T) {
	srv, auth := newTestServer(t, Config{})
	digest := sha256.Sum256([]byte("certreq true"))
	resp := post(t, srv.URL, request(t, digest[:], big.NewInt(7)), "")
	body, _ := io.ReadAll(resp.Body)
	ts, err := timestamp.ParseResponse(body)
	if err != nil {
		t.Fatal(err)
	}
	p7, err := pkcs7.Parse(ts.RawToken)
	if err != nil {
		t.Fatal(err)
	}
	if len(p7.Certificates) != 1 || !bytes.Equal(p7.Certificates[0].Raw, auth.TSACert.Raw) {
		t.Fatalf("token phải kèm đúng chứng thư ký TSA, có %d chứng thư", len(p7.Certificates))
	}
	if !hasCriticalTimeStampingEKU(p7.Certificates[0]) {
		t.Fatal("chứng thư kèm token không có EKU timeStamping critical")
	}
	if err := verifyChain(t, auth, ts); err != nil {
		t.Fatalf("chuỗi chứng thư: %v", err)
	}
}

func TestTSAAndChainPEMEndpoints(t *testing.T) {
	srv, auth := newTestServer(t, Config{})
	get := func(path string) []byte {
		resp, err := http.Get(srv.URL + path)
		if err != nil {
			t.Fatal(err)
		}
		defer resp.Body.Close()
		if resp.StatusCode != http.StatusOK || resp.Header.Get("X-Mock-Simulated") != "true" {
			t.Fatalf("%s: status %d", path, resp.StatusCode)
		}
		b, _ := io.ReadAll(resp.Body)
		return b
	}
	block, rest := pem.Decode(get("/tsa.pem"))
	if block == nil || !bytes.Equal(block.Bytes, auth.TSACert.Raw) || len(bytes.TrimSpace(rest)) != 0 {
		t.Fatal("/tsa.pem phải là đúng chứng thư ký TSA")
	}
	var ders [][]byte
	for b, r := pem.Decode(get("/chain.pem")); b != nil; b, r = pem.Decode(r) {
		ders = append(ders, b.Bytes)
	}
	if len(ders) != 2 || !bytes.Equal(ders[0], auth.TSACert.Raw) || !bytes.Equal(ders[1], auth.RootCert.Raw) {
		t.Fatal("/chain.pem phải gồm chứng thư ký TSA rồi gốc")
	}
}

func TestLeafPersistedAcrossRestarts(t *testing.T) {
	dir := t.TempDir()
	cf, kf := filepath.Join(dir, "ca.pem"), filepath.Join(dir, "ca.key")
	tf, tk := filepath.Join(dir, "tsa.pem"), filepath.Join(dir, "tsa.key")
	a1, err := NewAuthorityWithLeaf(cf, kf, tf, tk, time.Now())
	if err != nil {
		t.Fatal(err)
	}
	a2, err := NewAuthorityWithLeaf(cf, kf, tf, tk, time.Now())
	if err != nil {
		t.Fatal(err)
	}
	if !bytes.Equal(a1.TSACert.Raw, a2.TSACert.Raw) || !bytes.Equal(a1.RootCert.Raw, a2.RootCert.Raw) {
		t.Fatal("chứng thư ký TSA và gốc phải giữ nguyên qua các lần khởi động khi có tệp")
	}
	// Gốc đổi (xoá tệp gốc): chứng thư ký cũ không còn do gốc cấp nên phải cấp lại.
	for _, p := range []string{cf, kf} {
		if err := os.Remove(p); err != nil {
			t.Fatal(err)
		}
	}
	a3, err := NewAuthorityWithLeaf(cf, kf, tf, tk, time.Now())
	if err != nil {
		t.Fatal(err)
	}
	if bytes.Equal(a3.TSACert.Raw, a1.TSACert.Raw) || a3.TSACert.CheckSignatureFrom(a3.RootCert) != nil {
		t.Fatal("gốc mới thì chứng thư ký phải cấp lại từ gốc mới")
	}
}
