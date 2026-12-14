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

// Kịch bản lỗi chọn được lúc chạy qua PUT /mock/scenario (hoặc ZALO_MOCK_SCENARIO lúc khởi động).
const (
	ScenarioNormal = "normal"
	// ScenarioUnavailable: mọi lời gửi trả HTTP 503 (lỗi tạm thời, bên gọi thử lại).
	ScenarioUnavailable = "unavailable"
	// ScenarioFlaky: FailCount lời gửi đầu trả 503, sau đó bình thường.
	ScenarioFlaky = "flaky"
	// ScenarioRejected: mọi lời gửi trả HTTP 200 với error khác 0 (số không dùng Zalo), lỗi không
	// thử lại được, cùng dạng phản hồi ZNS thật.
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
	Addr        string
	AccessToken string
	Scenario    string
	FailCount   int
}

// SendRequest là thân POST /message/template. Đề xuất theo dạng Zalo Notification Service:
// gửi theo số điện thoại, mẫu đăng ký trước với Zalo (template_id), tham số mẫu, mã theo dõi
// của bên gửi. CẦN CHỐT: T2.4-ZALO-API — hợp đồng ZNS thật của Sở chưa có.
type SendRequest struct {
	Phone        string            `json:"phone"`
	TemplateID   string            `json:"template_id"`
	TemplateData map[string]string `json:"template_data"`
	TrackingID   string            `json:"tracking_id"`
}

// Message là một tin đã nhận, đọc lại qua GET /mock/messages (chỉ cho kiểm thử).
type Message struct {
	MsgID        string            `json:"msg_id"`
	Phone        string            `json:"phone"`
	TemplateID   string            `json:"template_id"`
	TemplateData map[string]string `json:"template_data"`
	TrackingID   string            `json:"tracking_id"`
	ReceivedAt   time.Time         `json:"received_at"`
}

// Server giữ trạng thái trong bộ nhớ.
type Server struct {
	cfg      Config
	log      *slog.Logger
	mu       sync.Mutex
	scenario string
	failLeft int
	attempts int
	byTrack  map[string]*Message
	messages []*Message
}

// NewServer dựng giả lập.
func NewServer(cfg Config, log *slog.Logger) *Server {
	return &Server{cfg: cfg, log: log, scenario: cfg.Scenario, failLeft: cfg.FailCount, byTrack: map[string]*Message{}}
}

var phonePattern = regexp.MustCompile(`^(84|0)[35789][0-9]{8}$`)

// Handler trả bộ định tuyến HTTP.
func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) { w.WriteHeader(http.StatusOK) })
	mux.HandleFunc("POST /message/template", s.send)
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

func zaloError(w http.ResponseWriter, httpCode, code int, msg string) {
	writeJSON(w, httpCode, map[string]any{"error": code, "message": msg, "simulated": true})
}

func newID() string {
	b := make([]byte, 12)
	_, _ = rand.Read(b)
	return hex.EncodeToString(b)
}

// maskPhone che số điện thoại trong nhật ký của giả lập.
func maskPhone(p string) string {
	if len(p) < 6 {
		return "•••"
	}
	return p[:3] + strings.Repeat("•", len(p)-6) + p[len(p)-3:]
}

func (s *Server) send(w http.ResponseWriter, r *http.Request) {
	if s.cfg.AccessToken != "" && r.Header.Get("access_token") != s.cfg.AccessToken {
		zaloError(w, http.StatusUnauthorized, -124, "access_token không hợp lệ")
		return
	}
	var req SendRequest
	dec := json.NewDecoder(http.MaxBytesReader(w, r.Body, 64<<10))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&req); err != nil {
		zaloError(w, http.StatusBadRequest, -100, "thân yêu cầu sai: "+err.Error())
		return
	}
	if !phonePattern.MatchString(req.Phone) || req.TemplateID == "" || req.TrackingID == "" {
		zaloError(w, http.StatusOK, -108, "phone, template_id, tracking_id không hợp lệ")
		return
	}

	s.mu.Lock()
	defer s.mu.Unlock()
	s.attempts++
	switch s.scenario {
	case ScenarioUnavailable:
		zaloError(w, http.StatusServiceUnavailable, -32, "dịch vụ tạm gián đoạn (giả lập)")
		return
	case ScenarioFlaky:
		if s.failLeft > 0 {
			s.failLeft--
			zaloError(w, http.StatusServiceUnavailable, -32, "dịch vụ tạm gián đoạn (giả lập)")
			return
		}
	case ScenarioRejected:
		zaloError(w, http.StatusOK, -118, "tài khoản Zalo không tồn tại hoặc đã bị vô hiệu (giả lập)")
		return
	}
	// Cùng tracking_id: trả lại tin đã nhận, không ghi thêm (bên gửi thử lại sau khi mất phản hồi).
	if m, ok := s.byTrack[req.TrackingID]; ok {
		writeJSON(w, http.StatusOK, map[string]any{"error": 0, "message": "Success",
			"data": map[string]any{"msg_id": m.MsgID, "sent_time": m.ReceivedAt.UnixMilli()}})
		return
	}
	m := &Message{MsgID: newID(), Phone: req.Phone, TemplateID: req.TemplateID, TemplateData: req.TemplateData,
		TrackingID: req.TrackingID, ReceivedAt: time.Now().UTC()}
	s.byTrack[req.TrackingID] = m
	s.messages = append(s.messages, m)
	s.log.Info("nhận tin ZNS", "msg_id", m.MsgID, "phone", maskPhone(req.Phone), "template_id", req.TemplateID)
	writeJSON(w, http.StatusOK, map[string]any{"error": 0, "message": "Success",
		"data": map[string]any{"msg_id": m.MsgID, "sent_time": m.ReceivedAt.UnixMilli()}})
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
	s.messages, s.byTrack, s.attempts = nil, map[string]*Message{}, 0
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
