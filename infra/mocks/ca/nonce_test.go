package main

import (
	"bytes"
	"crypto/sha256"
	"crypto/x509/pkix"
	"encoding/asn1"
	"io"
	"net/http"
	"testing"

	"golang.org/x/crypto/ocsp"
)

// Yêu cầu OCSP có requestExtensions chứa nonce (như client của document-service gửi) phải được nhận
// và phản hồi phải trả lại đúng nonce.
func TestOCSPRequestWithNonceIsEchoed(t *testing.T) {
	ts, ca, _ := newTestServer(t)
	sg := ca.signers[KeyOfficerValid]

	var spki struct {
		Algorithm pkix.AlgorithmIdentifier
		PublicKey asn1.BitString
	}
	if _, err := asn1.Unmarshal(sg.issuer.cert.RawSubjectPublicKeyInfo, &spki); err != nil {
		t.Fatal(err)
	}
	nameHash := sha256.Sum256(sg.issuer.cert.RawSubject)
	keyHash := sha256.Sum256(spki.PublicKey.RightAlign())
	nonceValue, _ := asn1.Marshal([]byte("nonce-kiem-thu-0123456789abcdef"))

	req := ocspRequestASN1{TBSRequest: tbsRequestASN1{
		RequestList: []requestASN1{{Cert: certIDASN1{
			HashAlgorithm:  pkix.AlgorithmIdentifier{Algorithm: asn1.ObjectIdentifier{2, 16, 840, 1, 101, 3, 4, 2, 1}},
			IssuerNameHash: nameHash[:],
			IssuerKeyHash:  keyHash[:],
			SerialNumber:   sg.cert.SerialNumber,
		}}},
		Extensions: []pkix.Extension{{Id: oidOCSPNonce, Value: nonceValue}},
	}}
	der, err := asn1.Marshal(req)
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
	if parsed.Status != ocsp.Good {
		t.Fatalf("trạng thái %d", parsed.Status)
	}
	found := false
	for _, ext := range parsed.Extensions {
		if ext.Id.Equal(oidOCSPNonce) && bytes.Equal(ext.Value, nonceValue) {
			found = true
		}
	}
	if !found {
		t.Fatal("phản hồi không trả lại nonce")
	}
}
