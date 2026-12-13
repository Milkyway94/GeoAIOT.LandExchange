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
	"net/http"
	"strings"
	"testing"
)

func postSign(t *testing.T, url, keyID, token string, digest []byte) *http.Response {
	t.Helper()
	body, _ := json.Marshal(map[string]string{"key_id": keyID, "hash_algorithm": "SHA-256", "hash": base64.StdEncoding.EncodeToString(digest)})
	req, _ := http.NewRequest(http.MethodPost, url+"/ca/v1/signatures", bytes.NewReader(body))
	req.Header.Set("Authorization", "Bearer "+token)
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	return resp
}

func getSig(t *testing.T, url, id, token string) *http.Response {
	t.Helper()
	req, _ := http.NewRequest(http.MethodGet, url+"/ca/v1/signatures/"+id, nil)
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	return resp
}

func TestSignReturnsSignatureIDAndGetReturnsSameRecord(t *testing.T) {
	ts, _, _ := newTestServer(t)
	digest := sha256.Sum256([]byte("phieu quyet dinh gia lap"))
	resp := postSign(t, ts.URL, KeyRegistryOffice, "tok", digest[:])
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("ký: status %d", resp.StatusCode)
	}
	var signed map[string]any
	if err := json.NewDecoder(resp.Body).Decode(&signed); err != nil {
		t.Fatal(err)
	}
	id, _ := signed["signature_id"].(string)
	if len(id) != 36 || strings.Count(id, "-") != 4 {
		t.Fatalf("signature_id không dạng UUID: %q", id)
	}

	got := getSig(t, ts.URL, id, "tok")
	defer got.Body.Close()
	if got.StatusCode != http.StatusOK {
		t.Fatalf("tra: status %d", got.StatusCode)
	}
	var rec signatureRecord
	if err := json.NewDecoder(got.Body).Decode(&rec); err != nil {
		t.Fatal(err)
	}
	if rec.SignatureID != id || rec.KeyID != KeyRegistryOffice || rec.HashAlgorithm != "SHA-256" ||
		rec.Hash != base64.StdEncoding.EncodeToString(digest[:]) || rec.Signature != signed["signature"] ||
		rec.CertificatePEM != signed["certificate_pem"] || len(rec.ChainPEM) != 2 || rec.SignedAt == "" {
		t.Fatalf("bản ghi không khớp lần ký: %+v", rec)
	}
	block, _ := pem.Decode([]byte(rec.CertificatePEM))
	cert, err := x509.ParseCertificate(block.Bytes)
	if err != nil {
		t.Fatal(err)
	}
	sig, _ := base64.StdEncoding.DecodeString(rec.Signature)
	if err := rsa.VerifyPKCS1v15(cert.PublicKey.(*rsa.PublicKey), crypto.SHA256, digest[:], sig); err != nil {
		t.Fatalf("chữ ký tra lại không kiểm được: %v", err)
	}
}

func TestGetSignatureRequiresTokenAndUnknownIs404(t *testing.T) {
	ts, _, _ := newTestServer(t)
	digest := sha256.Sum256([]byte("x"))
	resp := postSign(t, ts.URL, KeyOfficerValid, "tok", digest[:])
	var signed map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&signed)
	resp.Body.Close()

	noTok := getSig(t, ts.URL, signed["signature_id"].(string), "")
	noTok.Body.Close()
	if noTok.StatusCode != http.StatusUnauthorized {
		t.Fatalf("không mã: muốn 401, có %d", noTok.StatusCode)
	}
	missing := getSig(t, ts.URL, "00000000-0000-4000-8000-000000000000", "tok")
	missing.Body.Close()
	if missing.StatusCode != http.StatusNotFound {
		t.Fatalf("không có: muốn 404, có %d", missing.StatusCode)
	}
}

func TestRegistryOfficeOrganizationKeyIsTrustedSigningProfile(t *testing.T) {
	ts, ca, _ := newTestServer(t)
	sg, ok := ca.signers[KeyRegistryOffice]
	if !ok {
		t.Fatal("thiếu hồ sơ khoá tổ chức Văn phòng Đăng ký đất đai")
	}
	if sg.issuer != ca.intermediate || sg.cert.KeyUsage&x509.KeyUsageDigitalSignature == 0 ||
		!strings.Contains(sg.cert.Subject.CommonName, "VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI") {
		t.Fatalf("hồ sơ khoá tổ chức sai: %s", sg.cert.Subject)
	}
	resp, err := http.Get(ts.URL + "/ca/v1/keys")
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	var list struct {
		Data []keyView `json:"data"`
	}
	_ = json.NewDecoder(resp.Body).Decode(&list)
	found := false
	for _, k := range list.Data {
		found = found || k.KeyID == KeyRegistryOffice
	}
	if !found || len(list.Data) != len(KeyOrder) {
		t.Fatalf("GET /ca/v1/keys thiếu hồ sơ tổ chức: %d mục", len(list.Data))
	}
}
