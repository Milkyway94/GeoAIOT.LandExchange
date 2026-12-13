package main

import (
	"crypto"
	"crypto/x509"
	"encoding/json"
	"io"
	"log/slog"
	"math/big"
	"net/http"
	"slices"
	"sync"
	"time"

	"github.com/digitorus/timestamp"
)

// Kịch bản lỗi (docs/05 mục 5.9, 5.17). Chọn bằng header X-Mock-Scenario cho từng lời gọi, hoặc
// đặt mặc định toàn cục bằng TSA_MOCK_SCENARIO hay PUT /mock/scenario.
const (
	ScenarioNormal          = "normal"           // cấp dấu đúng
	ScenarioUnavailable     = "unavailable"      // HTTP 503 (nhóm transport)
	ScenarioRejection       = "rejection"        // PKIStatus rejection, failInfo systemFailure
	ScenarioWrongNonce      = "wrong_nonce"      // token mang nonce khác nonce yêu cầu
	ScenarioWrongImprint    = "wrong_imprint"    // token mang mã băm khác mã băm yêu cầu
	ScenarioUntrustedSigner = "untrusted_signer" // ký bằng chứng thư không thuộc gốc tin cậy
	ScenarioSlow            = "slow"             // trễ TSA_MOCK_SLOW_DELAY rồi cấp đúng
	ScenarioFlaky           = "flaky"            // 503 cho TSA_MOCK_FLAKY_FAIL_COUNT lời gọi đầu, sau đó đúng
)

// Scenarios là danh sách kịch bản.
var Scenarios = []string{ScenarioNormal, ScenarioUnavailable, ScenarioRejection, ScenarioWrongNonce,
	ScenarioWrongImprint, ScenarioUntrustedSigner, ScenarioSlow, ScenarioFlaky}

func isKnown(s string) bool { return slices.Contains(Scenarios, s) }

// Config là cấu hình của giả lập.
type Config struct {
	Addr            string
	DefaultScenario string
	SlowDelay       time.Duration
	FlakyFailCount  int
	CACertFile      string
	CAKeyFile       string
	TSACertFile     string
	TSAKeyFile      string
}

// Server phục vụ giao thức RFC 3161 qua HTTP (RFC 3161 mục 3.4: application/timestamp-query và
// application/timestamp-reply).
type Server struct {
	cfg  Config
	auth *Authority
	log  *slog.Logger
	now  func() time.Time

	mu        sync.Mutex
	scenario  string
	flakyLeft int
	issued    int
}

// NewServer dựng server.
func NewServer(cfg Config, auth *Authority, log *slog.Logger) *Server {
	return &Server{cfg: cfg, auth: auth, log: log, now: time.Now, scenario: cfg.DefaultScenario,
		flakyLeft: cfg.FlakyFailCount}
}

// maxRequestBytes giới hạn thân yêu cầu; TimeStampReq chỉ vài trăm byte.
const maxRequestBytes = 64 << 10

// Handler trả bộ định tuyến.
func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte("ok"))
	})
	mux.HandleFunc("GET /ca.pem", func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/x-pem-file")
		w.Header().Set("X-Mock-Simulated", "true")
		_, _ = w.Write(s.auth.RootPEM)
	})
	// Chứng thư ký của TSA (để bên kiểm ghim khi token không kèm chứng thư) và chuỗi ký + gốc.
	mux.HandleFunc("GET /tsa.pem", func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/x-pem-file")
		w.Header().Set("X-Mock-Simulated", "true")
		_, _ = w.Write(s.auth.TSAPEM())
	})
	mux.HandleFunc("GET /chain.pem", func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/x-pem-file")
		w.Header().Set("X-Mock-Simulated", "true")
		_, _ = w.Write(append(s.auth.TSAPEM(), s.auth.RootPEM...))
	})
	mux.HandleFunc("GET /mock/scenarios", func(w http.ResponseWriter, _ *http.Request) {
		s.mu.Lock()
		body := map[string]any{"current": s.scenario, "available": Scenarios, "issued": s.issued}
		s.mu.Unlock()
		writeJSON(w, http.StatusOK, body)
	})
	mux.HandleFunc("PUT /mock/scenario", s.setScenario)
	mux.HandleFunc("POST /tsa", s.stamp)
	return mux
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json")
	w.Header().Set("X-Mock-Simulated", "true")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

func (s *Server) setScenario(w http.ResponseWriter, r *http.Request) {
	var body struct {
		Scenario       string `json:"scenario"`
		FlakyFailCount *int   `json:"flaky_fail_count"`
	}
	if err := json.NewDecoder(io.LimitReader(r.Body, 4096)).Decode(&body); err != nil || !isKnown(body.Scenario) {
		writeJSON(w, http.StatusBadRequest, map[string]any{"error": "kịch bản không có", "available": Scenarios})
		return
	}
	s.mu.Lock()
	s.scenario = body.Scenario
	s.flakyLeft = s.cfg.FlakyFailCount
	if body.FlakyFailCount != nil && *body.FlakyFailCount >= 0 {
		s.flakyLeft = *body.FlakyFailCount
	}
	s.mu.Unlock()
	writeJSON(w, http.StatusOK, map[string]any{"current": body.Scenario})
}

// pick chọn kịch bản cho một lời gọi; flaky trả unavailable cho các lời gọi đầu.
func (s *Server) pick(r *http.Request) string {
	s.mu.Lock()
	defer s.mu.Unlock()
	sc := s.scenario
	if h := r.Header.Get("X-Mock-Scenario"); h != "" && isKnown(h) {
		sc = h
	}
	if sc == ScenarioFlaky {
		if s.flakyLeft > 0 {
			s.flakyLeft--
			return ScenarioUnavailable
		}
		return ScenarioNormal
	}
	return sc
}

func (s *Server) stamp(w http.ResponseWriter, r *http.Request) {
	sc := s.pick(r)
	w.Header().Set("X-Mock-Simulated", "true")
	w.Header().Set("X-Mock-Scenario", sc)
	switch sc {
	case ScenarioUnavailable:
		http.Error(w, "TSA giả lập: tạm ngừng", http.StatusServiceUnavailable)
		return
	case ScenarioSlow:
		select {
		case <-time.After(s.cfg.SlowDelay):
		case <-r.Context().Done():
			return
		}
	}
	raw, err := io.ReadAll(io.LimitReader(r.Body, maxRequestBytes))
	if err != nil {
		http.Error(w, "đọc yêu cầu lỗi", http.StatusBadRequest)
		return
	}
	req, err := timestamp.ParseRequest(raw)
	if err != nil {
		s.reply(w, mustError(timestamp.Rejection, timestamp.BadDataFormat))
		return
	}
	if req.HashAlgorithm != crypto.SHA256 && req.HashAlgorithm != crypto.SHA384 && req.HashAlgorithm != crypto.SHA512 {
		// docs/05 mục 5.17: SHA-256 hoặc mạnh hơn, không SHA-1.
		s.reply(w, mustError(timestamp.Rejection, timestamp.BadAlgorithm))
		return
	}
	if sc == ScenarioRejection {
		s.reply(w, mustError(timestamp.Rejection, timestamp.SystemFailure))
		return
	}
	ts := &timestamp.Timestamp{
		HashAlgorithm:     req.HashAlgorithm,
		HashedMessage:     req.HashedMessage,
		Time:              s.now().UTC().Truncate(time.Second),
		Nonce:             req.Nonce,
		Policy:            mockPolicy,
		AddTSACertificate: req.Certificates,
	}
	switch sc {
	case ScenarioWrongNonce:
		ts.Nonce = new(big.Int).Add(nonceOrZero(req.Nonce), big.NewInt(1))
	case ScenarioWrongImprint:
		h := append([]byte(nil), req.HashedMessage...)
		h[0] ^= 0xff
		ts.HashedMessage = h
	}
	cert, key := s.auth.TSACert, s.auth.TSAKey
	if sc == ScenarioUntrustedSigner {
		cert, key = s.auth.RogueCert, s.auth.RogueKey
	}
	resp, err := ts.CreateResponseWithOpts(cert, key, crypto.SHA256)
	if err != nil {
		s.log.Error("tạo dấu thời gian", "err", err)
		s.reply(w, mustError(timestamp.Rejection, timestamp.SystemFailure))
		return
	}
	s.mu.Lock()
	s.issued++
	s.mu.Unlock()
	s.reply(w, resp)
}

// mockPolicy là OID chính sách giả lập (nhánh 2.25 theo UUID, không thuộc tổ chức nào).
var mockPolicy = []int{2, 25, 1, 2026, 12, 3161}

func nonceOrZero(n *big.Int) *big.Int {
	if n == nil {
		return big.NewInt(0)
	}
	return n
}

func mustError(st timestamp.Status, fi timestamp.FailureInfo) []byte {
	b, err := timestamp.CreateErrorResponse(st, fi)
	if err != nil {
		return nil
	}
	return b
}

func (s *Server) reply(w http.ResponseWriter, body []byte) {
	w.Header().Set("Content-Type", "application/timestamp-reply")
	w.WriteHeader(http.StatusOK)
	_, _ = w.Write(body)
}

// TrustPool là bể chứng thư gốc cho kiểm thử.
func (a *Authority) TrustPool() *x509.CertPool {
	p := x509.NewCertPool()
	p.AddCert(a.RootCert)
	return p
}
