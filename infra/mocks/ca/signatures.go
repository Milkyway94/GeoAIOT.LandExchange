package main

import (
	"crypto/rand"
	"crypto/subtle"
	"encoding/base64"
	"fmt"
	"net/http"
	"strings"
	"time"
)

// maxSignatureRecords giới hạn số chữ ký giả lập giữ trong bộ nhớ; quá thì bỏ bản cũ nhất.
const maxSignatureRecords = 10000

// signatureRecord là một lần ký từ xa, tra lại được bằng GET /ca/v1/signatures/{signature_id}
// (đề xuất của task T2.12 theo yêu cầu của document-service T2.5b; docs/05 chưa mô tả). DỮ LIỆU GIẢ LẬP.
type signatureRecord struct {
	SignatureID    string   `json:"signature_id"`
	KeyID          string   `json:"key_id"`
	HashAlgorithm  string   `json:"hash_algorithm"`
	Hash           string   `json:"hash"`
	Signature      string   `json:"signature"`
	CertificatePEM string   `json:"certificate_pem"`
	ChainPEM       []string `json:"chain_pem"`
	SignedAt       string   `json:"signed_at"`
}

// authorized kiểm mã Bearer khi giả lập đặt CA_MOCK_TOKEN; sai thì trả 401.
func (s *Server) authorized(w http.ResponseWriter, r *http.Request) bool {
	if s.token == "" {
		return true
	}
	got := strings.TrimPrefix(r.Header.Get("Authorization"), "Bearer ")
	if subtle.ConstantTimeCompare([]byte(got), []byte(s.token)) != 1 {
		writeError(w, http.StatusUnauthorized, "unauthorized", "Thiếu hoặc sai mã truy cập")
		return false
	}
	return true
}

func newSignatureID() (string, error) {
	b := make([]byte, 16)
	if _, err := rand.Read(b); err != nil {
		return "", err
	}
	b[6] = (b[6] & 0x0f) | 0x40 // UUID phiên bản 4
	b[8] = (b[8] & 0x3f) | 0x80
	return fmt.Sprintf("%x-%x-%x-%x-%x", b[0:4], b[4:6], b[6:8], b[8:10], b[10:16]), nil
}

func (s *Server) remember(keyID, alg, hash string, sig []byte, v keyView) (signatureRecord, error) {
	id, err := newSignatureID()
	if err != nil {
		return signatureRecord{}, err
	}
	rec := signatureRecord{
		SignatureID: id, KeyID: keyID, HashAlgorithm: alg, Hash: hash,
		Signature:      base64.StdEncoding.EncodeToString(sig),
		CertificatePEM: v.CertificatePEM, ChainPEM: v.ChainPEM,
		SignedAt: s.now().UTC().Format(time.RFC3339),
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.signatures[id] = rec
	s.sigOrder = append(s.sigOrder, id)
	if len(s.sigOrder) > maxSignatureRecords {
		delete(s.signatures, s.sigOrder[0])
		s.sigOrder = s.sigOrder[1:]
	}
	return rec, nil
}

func (s *Server) getSignature(w http.ResponseWriter, r *http.Request) {
	if !s.authorized(w, r) {
		return
	}
	s.mu.RLock()
	rec, ok := s.signatures[r.PathValue("signature_id")]
	s.mu.RUnlock()
	if !ok {
		writeError(w, http.StatusNotFound, "not_found", "Không có chữ ký")
		return
	}
	writeJSON(w, http.StatusOK, rec)
}
