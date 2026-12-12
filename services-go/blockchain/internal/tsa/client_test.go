package tsa

import (
	"context"
	"crypto"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/sha256"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/pem"
	"errors"
	"io"
	"math/big"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
	"time"

	"github.com/digitorus/timestamp"
)

type authority struct {
	root     *x509.Certificate
	tsaCert  *x509.Certificate
	tsaKey   *ecdsa.PrivateKey
	selfCert *x509.Certificate
	selfKey  *ecdsa.PrivateKey
}

func mustCert(t *testing.T, tpl, parent *x509.Certificate, pub, priv any) *x509.Certificate {
	t.Helper()
	der, err := x509.CreateCertificate(rand.Reader, tpl, parent, pub, priv)
	if err != nil {
		t.Fatal(err)
	}
	c, err := x509.ParseCertificate(der)
	if err != nil {
		t.Fatal(err)
	}
	return c
}

func newAuthority(t *testing.T) authority {
	t.Helper()
	now := time.Now()
	rootKey, _ := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	rootTpl := &x509.Certificate{SerialNumber: big.NewInt(1), Subject: pkix.Name{CommonName: "gốc kiểm thử"},
		NotBefore: now.Add(-time.Hour), NotAfter: now.Add(time.Hour * 24), IsCA: true, BasicConstraintsValid: true,
		KeyUsage: x509.KeyUsageCertSign}
	root := mustCert(t, rootTpl, rootTpl, &rootKey.PublicKey, rootKey)
	tsaKey, _ := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	tsaTpl := &x509.Certificate{SerialNumber: big.NewInt(2), Subject: pkix.Name{CommonName: "TSA kiểm thử"},
		NotBefore: now.Add(-time.Hour), NotAfter: now.Add(time.Hour * 24), KeyUsage: x509.KeyUsageDigitalSignature,
		ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageTimeStamping}}
	selfKey, _ := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	selfTpl := *tsaTpl
	selfTpl.SerialNumber = big.NewInt(3)
	return authority{root: root, tsaCert: mustCert(t, tsaTpl, root, &tsaKey.PublicKey, rootKey), tsaKey: tsaKey,
		selfCert: mustCert(t, &selfTpl, &selfTpl, &selfKey.PublicKey, selfKey), selfKey: selfKey}
}

func (a authority) server(t *testing.T, mode string) *httptest.Server {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if mode == "down" {
			w.WriteHeader(http.StatusServiceUnavailable)
			return
		}
		body, _ := io.ReadAll(r.Body)
		req, err := timestamp.ParseRequest(body)
		if err != nil {
			t.Error(err)
			return
		}
		ts := &timestamp.Timestamp{HashAlgorithm: req.HashAlgorithm, HashedMessage: req.HashedMessage,
			Time: time.Now().UTC().Truncate(time.Second), Nonce: req.Nonce, Policy: []int{2, 25, 1},
			AddTSACertificate: true}
		cert, key := a.tsaCert, a.tsaKey
		switch mode {
		case "nonce":
			ts.Nonce = new(big.Int).Add(req.Nonce, big.NewInt(1))
		case "imprint":
			ts.HashedMessage = make([]byte, 32)
		case "untrusted":
			cert, key = a.selfCert, a.selfKey
		}
		resp, err := ts.CreateResponseWithOpts(cert, key, crypto.SHA256)
		if err != nil {
			t.Error(err)
			return
		}
		_, _ = w.Write(resp)
	}))
	t.Cleanup(srv.Close)
	return srv
}

func (a authority) pool() *x509.CertPool {
	p := x509.NewCertPool()
	p.AddCert(a.root)
	return p
}

func TestStampVerifiesAllFourChecks(t *testing.T) {
	a := newAuthority(t)
	digest := sha256.Sum256([]byte("ban ghi"))
	cases := []struct {
		mode    string
		wantErr error
	}{
		{"ok", nil},
		{"down", ErrUnavailable},
		{"nonce", ErrInvalidResponse},
		{"imprint", ErrInvalidResponse},
		{"untrusted", ErrInvalidResponse},
	}
	for _, c := range cases {
		t.Run(c.mode, func(t *testing.T) {
			cl := &Client{URL: a.server(t, c.mode).URL, HTTP: http.DefaultClient, Trust: a.pool()}
			st, err := cl.Stamp(context.Background(), digest[:])
			if c.wantErr != nil {
				if !errors.Is(err, c.wantErr) {
					t.Fatalf("muốn %v, được %v", c.wantErr, err)
				}
				return
			}
			if err != nil {
				t.Fatal(err)
			}
			if len(st.Token) == 0 || st.Authority == "" || st.Time.IsZero() {
				t.Fatal("thiếu token, tổ chức cấp hoặc thời điểm")
			}
			if _, err := VerifyToken(st.Token, digest[:], a.pool()); err != nil {
				t.Fatalf("token đã lưu phải kiểm lại được: %v", err)
			}
			other := sha256.Sum256([]byte("khac"))
			if _, err := VerifyToken(st.Token, other[:], a.pool()); err == nil {
				t.Fatal("token không được khớp mã băm khác")
			}
		})
	}
}

func TestStampRejectsWrongDigestLength(t *testing.T) {
	cl := &Client{URL: "http://127.0.0.1:1", HTTP: http.DefaultClient}
	if _, err := cl.Stamp(context.Background(), []byte{1}); err == nil {
		t.Fatal("phải từ chối mã băm sai độ dài")
	}
}

func TestLoadTrustPool(t *testing.T) {
	a := newAuthority(t)
	dir := t.TempDir()
	p := filepath.Join(dir, "ca.pem")
	if err := os.WriteFile(p, pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: a.root.Raw}), 0o600); err != nil {
		t.Fatal(err)
	}
	if _, err := LoadTrustPool(p); err != nil {
		t.Fatal(err)
	}
	empty := filepath.Join(dir, "rong.pem")
	_ = os.WriteFile(empty, []byte("khong co"), 0o600)
	if _, err := LoadTrustPool(empty); err == nil {
		t.Fatal("tệp không có chứng thư phải lỗi")
	}
}
