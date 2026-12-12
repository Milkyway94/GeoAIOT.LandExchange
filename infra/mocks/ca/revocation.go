package main

import (
	"bytes"
	"crypto"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/asn1"
	"errors"
	"fmt"
	"math/big"
	"time"

	"golang.org/x/crypto/ocsp"
)

var (
	errUnknownKey = errors.New("không có hồ sơ khoá này")
	errBadDigest  = errors.New("giá trị băm phải là SHA-256 đúng 32 byte")
	oidOCSPNonce  = asn1.ObjectIdentifier{1, 3, 6, 1, 5, 5, 7, 48, 1, 2}
)

// Cấu trúc OCSPRequest (RFC 6960 mục 4.1.1) đọc trực tiếp: ocsp.ParseRequest của x/crypto không nhận
// requestExtensions (nonce, RFC 8954) nên trả MalformedRequest cho yêu cầu có nonce.
type ocspRequestASN1 struct {
	TBSRequest tbsRequestASN1
	Signature  asn1.RawValue `asn1:"explicit,tag:0,optional"`
}

type tbsRequestASN1 struct {
	Version       int           `asn1:"explicit,tag:0,default:0,optional"`
	RequestorName asn1.RawValue `asn1:"explicit,tag:1,optional"`
	RequestList   []requestASN1
	Extensions    []pkix.Extension `asn1:"explicit,tag:2,optional"`
}

type requestASN1 struct {
	Cert       certIDASN1
	Extensions []pkix.Extension `asn1:"explicit,tag:0,optional"`
}

type certIDASN1 struct {
	HashAlgorithm  pkix.AlgorithmIdentifier
	IssuerNameHash []byte
	IssuerKeyHash  []byte
	SerialNumber   *big.Int
}

var hashByOID = map[string]crypto.Hash{
	"1.3.14.3.2.26":          crypto.SHA1,
	"2.16.840.1.101.3.4.2.1": crypto.SHA256,
	"2.16.840.1.101.3.4.2.2": crypto.SHA384,
	"2.16.840.1.101.3.4.2.3": crypto.SHA512,
}

// parseOCSPRequest đọc CertID đầu tiên và nonce (nếu có) của yêu cầu.
func parseOCSPRequest(der []byte) (*ocsp.Request, []byte, error) {
	var req ocspRequestASN1
	rest, err := asn1.Unmarshal(der, &req)
	if err != nil {
		return nil, nil, err
	}
	if len(rest) > 0 || len(req.TBSRequest.RequestList) == 0 {
		return nil, nil, errors.New("yêu cầu OCSP sai cấu trúc")
	}
	id := req.TBSRequest.RequestList[0].Cert
	hash, ok := hashByOID[id.HashAlgorithm.Algorithm.String()]
	if !ok || id.SerialNumber == nil {
		return nil, nil, errors.New("thuật toán băm của CertID không hỗ trợ")
	}
	var nonce []byte
	for _, ext := range req.TBSRequest.Extensions {
		if ext.Id.Equal(oidOCSPNonce) {
			nonce = ext.Value
		}
	}
	return &ocsp.Request{
		HashAlgorithm:  hash,
		IssuerNameHash: id.IssuerNameHash,
		IssuerKeyHash:  id.IssuerKeyHash,
		SerialNumber:   id.SerialNumber,
	}, nonce, nil
}

// issuerForRequest tìm CA phát hành theo băm khoá công khai trong CertID.
func (a *Authority) issuerForRequest(req *ocsp.Request) (*issuer, error) {
	for _, iss := range []*issuer{a.intermediate, a.root, a.rogue} {
		var spki struct {
			Algorithm pkix.AlgorithmIdentifier
			PublicKey asn1.BitString
		}
		if _, err := asn1.Unmarshal(iss.cert.RawSubjectPublicKeyInfo, &spki); err != nil {
			return nil, fmt.Errorf("đọc khoá công khai CA: %w", err)
		}
		if !req.HashAlgorithm.Available() {
			return nil, errors.New("thuật toán băm của CertID không hỗ trợ")
		}
		h := req.HashAlgorithm.New()
		h.Write(spki.PublicKey.RightAlign())
		if bytes.Equal(h.Sum(nil), req.IssuerKeyHash) {
			return iss, nil
		}
	}
	return nil, nil
}

// OCSPResponse trả phản hồi OCSP đã ký bằng khoá của CA phát hành (không dùng chứng thư uỷ quyền).
// Serial không do CA đó phát hành thì trả trạng thái unknown; CA không nhận ra thì trả unauthorized.
func (a *Authority) OCSPResponse(der []byte, now time.Time) ([]byte, error) {
	req, nonce, err := parseOCSPRequest(der)
	if err != nil {
		return ocsp.MalformedRequestErrorResponse, nil
	}
	iss, err := a.issuerForRequest(req)
	if err != nil {
		return nil, err
	}
	if iss == nil {
		return ocsp.UnauthorizedErrorResponse, nil
	}

	a.mu.RLock()
	defer a.mu.RUnlock()
	tmpl := ocsp.Response{
		Status:       ocsp.Unknown,
		SerialNumber: req.SerialNumber,
		ThisUpdate:   now.Add(-time.Minute),
		NextUpdate:   now.Add(time.Hour),
		IssuerHash:   req.HashAlgorithm,
	}
	if a.issued(iss, req.SerialNumber) {
		tmpl.Status = ocsp.Good
		if rev, ok := iss.revoked[req.SerialNumber.String()]; ok {
			tmpl.Status = ocsp.Revoked
			tmpl.RevokedAt = rev.at
			tmpl.RevocationReason = rev.reason
		}
	}
	if nonce != nil {
		tmpl.ExtraExtensions = []pkix.Extension{{Id: oidOCSPNonce, Value: nonce}}
	}
	return ocsp.CreateResponse(iss.cert, iss.cert, tmpl, iss.key)
}

func (a *Authority) issued(iss *issuer, serial *big.Int) bool {
	if iss == a.root {
		return a.intermediate.cert.SerialNumber.Cmp(serial) == 0
	}
	for _, s := range a.signers {
		if s.issuer == iss && s.cert.SerialNumber.Cmp(serial) == 0 {
			return true
		}
	}
	return false
}

// CRL trả danh sách thu hồi DER của CA, ký bằng khoá của CA đó.
func (a *Authority) CRL(iss *issuer, now time.Time) ([]byte, error) {
	a.mu.RLock()
	defer a.mu.RUnlock()
	var entries []x509.RevocationListEntry
	for serial, rev := range iss.revoked {
		n, ok := new(big.Int).SetString(serial, 10)
		if !ok {
			continue
		}
		entries = append(entries, x509.RevocationListEntry{SerialNumber: n, RevocationTime: rev.at, ReasonCode: rev.reason})
	}
	return x509.CreateRevocationList(rand.Reader, &x509.RevocationList{
		Number:                    big.NewInt(now.Unix()),
		ThisUpdate:                now.Add(-time.Minute),
		NextUpdate:                now.Add(time.Hour),
		RevokedCertificateEntries: entries,
		SignatureAlgorithm:        x509.SHA256WithRSA,
	}, iss.cert, iss.key)
}
