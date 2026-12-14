package main

import (
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"strings"
	"sync"
	"time"
)

// Kịch bản lỗi của dịch vụ kiểm thu hồi (docs/05 mục 5.14: giả lập phải trả được lỗi).
const (
	ScenarioNormal         = "normal"
	ScenarioOCSPDown       = "ocsp_down"       // OCSP trả 503, CRL vẫn chạy: kiểm đường dự phòng CRL
	ScenarioRevocationDown = "revocation_down" // OCSP và CRL đều 503
	ScenarioSigningDown    = "signing_down"    // ký từ xa trả 503
)

var scenarios = map[string]bool{
	ScenarioNormal: true, ScenarioOCSPDown: true, ScenarioRevocationDown: true, ScenarioSigningDown: true,
	ScenarioSignDeclined: true, ScenarioSignProviderRejected: true, ScenarioSignExpired: true,
	ScenarioSignMismatch: true, ScenarioSignNoAccount: true, ScenarioSignTimeout: true,
	ScenarioCitizenNoNationalID: true,
}

const maxBody = 64 << 10

// Server phục vụ API giả lập của tổ chức chứng thực chữ ký số (docs/05 mục 5.16).
type Server struct {
	ca         *Authority
	token      string
	now        func() time.Time
	mu         sync.RWMutex
	scenario   string
	signatures map[string]signatureRecord
	sigOrder   []string
	// Yêu cầu ký có xác nhận (signrequests.go). signMu tuần tự hoá việc chuyển trạng thái của yêu cầu ký.
	signMu       sync.Mutex
	signRequests map[string]*signRequest
	signReqOrder []string
	signOpts     SignOptions
}

// DefaultSignOptions: tự xác nhận sau 1 giây; kịch bản sign_timeout trễ 20 giây (quá hạn chờ 10 giây mặc định của
// document-service, Signatures:HttpTimeout).
var DefaultSignOptions = SignOptions{ConfirmDelay: time.Second, TimeoutDelay: 20 * time.Second}

// SetSignOptions đổi cấu hình yêu cầu ký (gọi trước khi phục vụ).
func (s *Server) SetSignOptions(o SignOptions) { s.signOpts = o }

// NewServer tạo server với kịch bản mặc định.
func NewServer(ca *Authority, token, scenario string, now func() time.Time) *Server {
	if !scenarios[scenario] {
		scenario = ScenarioNormal
	}
	return &Server{ca: ca, token: token, scenario: scenario, now: now, signatures: map[string]signatureRecord{},
		signRequests: map[string]*signRequest{}, signOpts: DefaultSignOptions}
}

func (s *Server) currentScenario() string {
	s.mu.RLock()
	defer s.mu.RUnlock()
	return s.scenario
}

// Handler trả bộ định tuyến HTTP.
func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.HandleFunc("GET /ca/v1/scenario", s.getScenario)
	mux.HandleFunc("PUT /ca/v1/scenario", s.putScenario)
	mux.HandleFunc("GET /ca/v1/certs/{file}", s.getCert)
	mux.HandleFunc("GET /ca/v1/keys", s.listKeys)
	mux.HandleFunc("GET /ca/v1/keys/{key_id}", s.getKey)
	mux.HandleFunc("POST /ca/v1/signatures", s.sign)
	mux.HandleFunc("GET /ca/v1/signatures/{signature_id}", s.getSignature)
	mux.HandleFunc("POST /ca/v1/sign-requests", s.createSignRequest)
	mux.HandleFunc("GET /ca/v1/sign-requests/{request_id}", s.getSignRequest)
	mux.HandleFunc("POST /ca/v1/sign-requests/{request_id}/cancel", s.cancelSignRequest)
	mux.HandleFunc("GET /ca/v1/signers/{signer_ref}", s.getSigner)
	mux.HandleFunc("POST /ca/v1/ocsp", s.ocspPost)
	mux.HandleFunc("GET /ca/v1/crl/{file}", s.crl)
	return simulated(mux)
}

func simulated(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if strings.HasPrefix(r.URL.Path, "/ca/") {
			w.Header().Set("X-Mock-Simulated", "true")
		}
		next.ServeHTTP(w, r)
	})
}

func (s *Server) getScenario(w http.ResponseWriter, _ *http.Request) {
	writeJSON(w, http.StatusOK, map[string]any{"scenario": s.currentScenario(), "available": scenarioList()})
}

func (s *Server) putScenario(w http.ResponseWriter, r *http.Request) {
	var body struct {
		Scenario string `json:"scenario"`
	}
	if err := json.NewDecoder(io.LimitReader(r.Body, maxBody)).Decode(&body); err != nil || !scenarios[body.Scenario] {
		writeError(w, http.StatusBadRequest, "bad_scenario", "Kịch bản không hợp lệ")
		return
	}
	s.mu.Lock()
	s.scenario = body.Scenario
	s.mu.Unlock()
	writeJSON(w, http.StatusOK, map[string]string{"scenario": body.Scenario})
}

func (s *Server) getCert(w http.ResponseWriter, r *http.Request) {
	file := r.PathValue("file")
	name, ext, ok := strings.Cut(file, ".")
	iss := s.ca.issuerByName(name)
	if !ok || iss == nil || (ext != "cer" && ext != "pem") {
		writeError(w, http.StatusNotFound, "not_found", "Không có chứng thư")
		return
	}
	if ext == "pem" {
		w.Header().Set("Content-Type", "application/x-pem-file")
		_, _ = io.WriteString(w, toPEM(iss.der))
		return
	}
	w.Header().Set("Content-Type", "application/pkix-cert")
	_, _ = w.Write(iss.der)
}

type keyView struct {
	KeyID          string   `json:"key_id"`
	SerialNumber   string   `json:"serial_number"`
	Subject        string   `json:"subject"`
	Issuer         string   `json:"issuer"`
	NotBefore      string   `json:"not_before"`
	NotAfter       string   `json:"not_after"`
	CertificatePEM string   `json:"certificate_pem"`
	ChainPEM       []string `json:"chain_pem"`
}

func (s *Server) view(sg *signer) keyView {
	return keyView{
		KeyID:          sg.keyID,
		SerialNumber:   sg.cert.SerialNumber.Text(16),
		Subject:        sg.cert.Subject.String(),
		Issuer:         sg.cert.Issuer.String(),
		NotBefore:      sg.cert.NotBefore.UTC().Format(time.RFC3339),
		NotAfter:       sg.cert.NotAfter.UTC().Format(time.RFC3339),
		CertificatePEM: toPEM(sg.der),
		ChainPEM:       s.ca.chainPEM(sg),
	}
}

func (s *Server) listKeys(w http.ResponseWriter, _ *http.Request) {
	out := []keyView{}
	for _, id := range KeyOrder {
		sg, _ := s.ca.signer(id)
		out = append(out, s.view(sg))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": out})
}

func (s *Server) getKey(w http.ResponseWriter, r *http.Request) {
	sg, ok := s.ca.signer(r.PathValue("key_id"))
	if !ok {
		writeError(w, http.StatusNotFound, "not_found", "Không có hồ sơ khoá")
		return
	}
	writeJSON(w, http.StatusOK, s.view(sg))
}

// sign: ký số từ xa. Bên gọi gửi giá trị băm SHA-256 (base64), giả lập trả chữ ký PKCS#1 v1.5 và chuỗi
// chứng thư. Dữ liệu không bao giờ gửi đi, chỉ gửi giá trị băm.
func (s *Server) sign(w http.ResponseWriter, r *http.Request) {
	if !s.authorized(w, r) {
		return
	}
	if s.currentScenario() == ScenarioSigningDown {
		writeError(w, http.StatusServiceUnavailable, "unavailable", "Dịch vụ ký từ xa giả lập đang lỗi")
		return
	}
	var body struct {
		KeyID         string `json:"key_id"`
		HashAlgorithm string `json:"hash_algorithm"`
		Hash          string `json:"hash"`
	}
	if err := json.NewDecoder(io.LimitReader(r.Body, maxBody)).Decode(&body); err != nil {
		writeError(w, http.StatusBadRequest, "bad_request", "Thân yêu cầu không hợp lệ")
		return
	}
	if body.HashAlgorithm != "SHA-256" {
		writeError(w, http.StatusBadRequest, "bad_hash_algorithm", "Chỉ nhận SHA-256")
		return
	}
	digest, err := base64.StdEncoding.DecodeString(body.Hash)
	if err != nil || len(digest) != sha256.Size {
		writeError(w, http.StatusBadRequest, "bad_hash", errBadDigest.Error())
		return
	}
	sig, sg, err := s.ca.Sign(body.KeyID, digest)
	if errors.Is(err, errUnknownKey) {
		writeError(w, http.StatusNotFound, "not_found", err.Error())
		return
	}
	if err != nil {
		writeError(w, http.StatusInternalServerError, "sign_failed", "Ký thất bại")
		return
	}
	v := s.view(sg)
	rec, err := s.remember(body.KeyID, body.HashAlgorithm, body.Hash, sig, v)
	if err != nil {
		writeError(w, http.StatusInternalServerError, "sign_failed", "Ký thất bại")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{
		"signature_id":        rec.SignatureID,
		"signature":           base64.StdEncoding.EncodeToString(sig),
		"signature_algorithm": "RSASSA-PKCS1-v1_5",
		"certificate_pem":     v.CertificatePEM,
		"chain_pem":           v.ChainPEM,
		"serial_number":       v.SerialNumber,
	})
}

func (s *Server) ocspPost(w http.ResponseWriter, r *http.Request) {
	sc := s.currentScenario()
	if sc == ScenarioOCSPDown || sc == ScenarioRevocationDown {
		writeError(w, http.StatusServiceUnavailable, "unavailable", "OCSP giả lập đang lỗi")
		return
	}
	der, err := io.ReadAll(io.LimitReader(r.Body, maxBody))
	if err != nil {
		writeError(w, http.StatusBadRequest, "bad_request", "Không đọc được yêu cầu OCSP")
		return
	}
	resp, err := s.ca.OCSPResponse(der, s.now())
	if err != nil {
		writeError(w, http.StatusInternalServerError, "ocsp_failed", "Không tạo được phản hồi OCSP")
		return
	}
	w.Header().Set("Content-Type", "application/ocsp-response")
	_, _ = w.Write(resp)
}

func (s *Server) crl(w http.ResponseWriter, r *http.Request) {
	if s.currentScenario() == ScenarioRevocationDown {
		writeError(w, http.StatusServiceUnavailable, "unavailable", "CRL giả lập đang lỗi")
		return
	}
	name, ext, ok := strings.Cut(r.PathValue("file"), ".")
	iss := s.ca.issuerByName(name)
	if !ok || ext != "crl" || iss == nil {
		writeError(w, http.StatusNotFound, "not_found", "Không có CRL")
		return
	}
	der, err := s.ca.CRL(iss, s.now())
	if err != nil {
		writeError(w, http.StatusInternalServerError, "crl_failed", "Không tạo được CRL")
		return
	}
	w.Header().Set("Content-Type", "application/pkix-crl")
	_, _ = w.Write(der)
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

func writeError(w http.ResponseWriter, status int, code, message string) {
	writeJSON(w, status, map[string]any{"error": map[string]any{"code": code, "message": message, "simulated": true}})
}

func scenarioList() []string {
	return []string{ScenarioNormal, ScenarioOCSPDown, ScenarioRevocationDown, ScenarioSigningDown,
		ScenarioSignDeclined, ScenarioSignProviderRejected, ScenarioSignExpired, ScenarioSignMismatch,
		ScenarioSignNoAccount, ScenarioSignTimeout, ScenarioCitizenNoNationalID}
}
