package main

import (
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"log/slog"
	"net/http"
	"regexp"
	"strings"
	"sync"
	"time"
)

// Kịch bản lỗi chọn được lúc chạy qua PUT /mock/scenario (hoặc SMS_MOCK_SCENARIO lúc khởi động).
const (
	ScenarioNormal = "normal"
	// ScenarioUnavailable: mọi lời gửi trả HTTP 503 (lỗi tạm thời).
	ScenarioUnavailable = "unavailable"
	// ScenarioFlaky: FailCount lời gửi đầu trả 503, sau đó bình thường.
	ScenarioFlaky = "flaky"
	// ScenarioRejected: mọi lời gửi trả HTTP 422 (thuê bao chặn tin quảng cáo, sai brandname...),
	// lỗi không thử lại được.
	ScenarioRejected = "rejected"
)

var scenarios = []string{ScenarioNormal, ScenarioUnavailable, ScenarioFlaky, ScenarioRejected}

func isKnown(s string) bool {
	for _, k := range scenarios {
		if k == s {
			return true
		}
	}
	return false
}

// Config là cấu hình giả lập.
type Config struct {
	Addr      string
	Token     string
	Brandname string
	Scenario  string
	FailCount int
	// MaxLength là số ký tự tối đa của một tin (tin dài nhiều phần). CẦN CHỐT: T2.4-SMS-PROVIDER.
	MaxLength int
}

// SendRequest là thân POST /sms/v1/messages. Đề xuất phía sàn theo dạng chung của dịch vụ
// SMS brandname: số nhận, brandname đã đăng ký, nội dung, mã tham chiếu của bên gửi.
// CẦN CHỐT: T2.4-SMS-PROVIDER — nhà cung cấp và hợp đồng API thật chưa có.
type SendRequest struct {
	To        string `json:"to"`
	Brandname string `json:"brandname"`
	Text      string `json:"text"`
	ClientRef string `json:"client_ref"`
}

// Message là tin đã nhận, đọc lại qua GET /mock/messages (chỉ cho kiểm thử).
type Message struct {
	MessageID  string    `json:"message_id"`
	To         string    `json:"to"`
	Brandname  string    `json:"brandname"`
	Text       string    `json:"text"`
	ClientRef  string    `json:"client_ref"`
	ReceivedAt time.Time `json:"received_at"`
}

// Server giữ trạng thái trong bộ nhớ.
type Server struct {
	cfg      Config
	log      *slog.Logger
	mu       sync.Mutex
	scenario string
	failLeft int
	attempts int
	byRef    map[string]*Message
	messages []*Message
}

// NewServer dựng giả lập.
func NewServer(cfg Config, log *slog.Logger) *Server {
	if cfg.MaxLength <= 0 {
		cfg.MaxLength = 612
	}
	return &Server{cfg: cfg, log: log, scenario: cfg.Scenario, failLeft: cfg.FailCount, byRef: map[string]*Message{}}
}

var phonePattern = regexp.MustCompile(`^(\+?84|0)[35789][0-9]{8}$`)

// Handler trả bộ định tuyến HTTP.
func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) { w.WriteHeader(http.StatusOK) })
	mux.HandleFunc("POST /sms/v1/messages", s.send)
	mux.HandleFunc("GET /mock/messages", s.list)
	mux.HandleFunc("DELETE /mock/messages", s.clear)
	mux.HandleFunc("PUT /mock/scenario", s.setScenario)
	return mux
}

func writeJSON(w http.ResponseWriter, code int, v any) {
	w.Header().Set("Content-Type", "application/json")
	w.Header().Set("X-Mock-Simulated", "true")
	w.WriteHeader(code)
	_ = json.NewEncoder(w).Encode(v)
}

func smsError(w http.ResponseWriter, httpCode int, code, msg string) {
	writeJSON(w, httpCode, map[string]any{"error": map[string]any{"code": code, "message": msg, "simulated": true}})
}

func newID() string {
	b := make([]byte, 12)
	_, _ = rand.Read(b)
	return hex.EncodeToString(b)
}

func maskPhone(p string) string {
	if len(p) < 6 {
		return "•••"
	}
	return p[:3] + strings.Repeat("•", len(p)-6) + p[len(p)-3:]
}

func (s *Server) send(w http.ResponseWriter, r *http.Request) {
	if s.cfg.Token != "" && r.Header.Get("Authorization") != "Bearer "+s.cfg.Token {
		smsError(w, http.StatusUnauthorized, "unauthorized", "token không hợp lệ")
		return
	}
	var req SendRequest
	dec := json.NewDecoder(http.MaxBytesReader(w, r.Body, 16<<10))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&req); err != nil {
		smsError(w, http.StatusBadRequest, "bad_request", "thân yêu cầu sai: "+err.Error())
		return
	}
	switch {
	case !phonePattern.MatchString(req.To):
		smsError(w, http.StatusBadRequest, "invalid_msisdn", "số nhận không hợp lệ")
		return
	case req.ClientRef == "" || strings.TrimSpace(req.Text) == "":
		smsError(w, http.StatusBadRequest, "bad_request", "thiếu client_ref hoặc text")
		return
	case s.cfg.Brandname != "" && req.Brandname != s.cfg.Brandname:
		smsError(w, http.StatusUnprocessableEntity, "brandname_not_registered", "brandname chưa đăng ký")
		return
	case len([]rune(req.Text)) > s.cfg.MaxLength:
		smsError(w, http.StatusUnprocessableEntity, "text_too_long", fmt.Sprintf("nội dung quá %d ký tự", s.cfg.MaxLength))
		return
	}

	s.mu.Lock()
	defer s.mu.Unlock()
	s.attempts++
	switch s.scenario {
	case ScenarioUnavailable:
		smsError(w, http.StatusServiceUnavailable, "unavailable", "dịch vụ tạm gián đoạn (giả lập)")
		return
	case ScenarioFlaky:
		if s.failLeft > 0 {
			s.failLeft--
			smsError(w, http.StatusServiceUnavailable, "unavailable", "dịch vụ tạm gián đoạn (giả lập)")
			return
		}
	case ScenarioRejected:
		smsError(w, http.StatusUnprocessableEntity, "subscriber_blocked", "thuê bao từ chối nhận tin (giả lập)")
		return
	}
	if m, ok := s.byRef[req.ClientRef]; ok {
		writeJSON(w, http.StatusAccepted, map[string]any{"message_id": m.MessageID, "status": "accepted"})
		return
	}
	m := &Message{MessageID: newID(), To: req.To, Brandname: req.Brandname, Text: req.Text,
		ClientRef: req.ClientRef, ReceivedAt: time.Now().UTC()}
	s.byRef[req.ClientRef] = m
	s.messages = append(s.messages, m)
	s.log.Info("nhận tin SMS", "message_id", m.MessageID, "to", maskPhone(req.To))
	writeJSON(w, http.StatusAccepted, map[string]any{"message_id": m.MessageID, "status": "accepted"})
}

func (s *Server) list(w http.ResponseWriter, _ *http.Request) {
	s.mu.Lock()
	defer s.mu.Unlock()
	out := make([]Message, 0, len(s.messages))
	for _, m := range s.messages {
		out = append(out, *m)
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": out, "attempts": s.attempts})
}

func (s *Server) clear(w http.ResponseWriter, _ *http.Request) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.messages, s.byRef, s.attempts = nil, map[string]*Message{}, 0
	w.WriteHeader(http.StatusNoContent)
}

func (s *Server) setScenario(w http.ResponseWriter, r *http.Request) {
	var body struct {
		Scenario  string `json:"scenario"`
		FailCount int    `json:"fail_count"`
	}
	if err := json.NewDecoder(http.MaxBytesReader(w, r.Body, 4<<10)).Decode(&body); err != nil || !isKnown(body.Scenario) {
		writeJSON(w, http.StatusBadRequest, map[string]any{"error": fmt.Sprintf("kịch bản phải thuộc %v", scenarios)})
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.scenario, s.failLeft = body.Scenario, body.FailCount
	writeJSON(w, http.StatusOK, map[string]any{"scenario": s.scenario, "fail_count": s.failLeft})
}
