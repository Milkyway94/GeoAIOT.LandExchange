package main

// Phần dùng chung của giả lập: chọn kịch bản lỗi theo header (như infra/mocks/treasury), xác thực lời gọi của sàn
// (Bearer và chữ ký trên thân), ký và gửi webhook. Chỉ thư viện chuẩn Go.
//
// Chữ ký trên thân (đề xuất phía sàn, CẦN CHỐT: CC-16 — thuật toán, khoá, định dạng chữ ký thật của Cổng thanh toán
// Dịch vụ công quốc gia): HMAC-SHA256 trên chuỗi "<unix giây>.<thân thô>", khoá bí mật dùng chung; header
// X-Signature: sha256=<hex>, X-Signature-Timestamp: <unix giây>. Cùng một cách cho hai chiều: sàn ký yêu cầu gửi
// cổng (khoá REQUEST_SECRET), cổng ký webhook gửi sàn (khoá WEBHOOK_SECRET).

import (
	"bytes"
	"context"
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
)

const (
	HeaderScenario           = "X-Mock-Scenario"
	HeaderTarget             = "X-Mock-Target"
	HeaderFailCount          = "X-Mock-Fail-Count"
	HeaderRequestID          = "X-Request-Id"
	HeaderSignature          = "X-Signature"
	HeaderSignatureTimestamp = "X-Signature-Timestamp"

	ScenarioNormal   = "normal"
	ScenarioTimeout  = "timeout"
	ScenarioSlow     = "slow"
	ScenarioHTTP500  = "http_500"
	ScenarioHTTP502  = "http_502"
	ScenarioHTTP503  = "http_503"
	ScenarioHTTP504  = "http_504"
	ScenarioFlaky    = "flaky"
	ScenarioHTTP429  = "http_429"
	ScenarioHTTP401  = "http_401"
	ScenarioHTTP403  = "http_403"
	ScenarioContract = "contract"

	// Kịch bản của đường gửi webhook (/mock/*): chữ ký sai, gửi trùng hai lần.
	ScenarioWebhookBadSignature = "webhook_bad_signature"
	ScenarioWebhookDuplicate    = "webhook_duplicate"

	// retryAfterSeconds khớp giãn cách mặc định đầu tiên của nhóm rate_limit (docs/05 mục 5.9).
	retryAfterSeconds = 300
	maxBodyBytes      = 64 << 10
	maxFieldLength    = 256
	// signatureTolerance là độ lệch đồng hồ chấp nhận khi kiểm chữ ký yêu cầu của sàn (giả lập).
	signatureTolerance = 5 * time.Minute
)

// transportScenarios là kịch bản lỗi kỹ thuật chung, ánh xạ sang nhóm lỗi docs/05 mục 5.9.
var transportScenarios = map[string]string{
	ScenarioNormal: "", ScenarioSlow: "",
	ScenarioTimeout: "transport", ScenarioHTTP500: "transport", ScenarioHTTP502: "transport",
	ScenarioHTTP503: "transport", ScenarioHTTP504: "transport", ScenarioFlaky: "transport",
	ScenarioHTTP429: "rate_limit",
	ScenarioHTTP401: "auth", ScenarioHTTP403: "auth",
	ScenarioContract:            "contract",
	ScenarioWebhookBadSignature: "",
	ScenarioWebhookDuplicate:    "",
}

var statusOf = map[string]int{
	ScenarioHTTP500: http.StatusInternalServerError,
	ScenarioHTTP502: http.StatusBadGateway,
	ScenarioHTTP503: http.StatusServiceUnavailable,
	ScenarioHTTP504: http.StatusGatewayTimeout,
}

// BaseConfig là phần cấu hình chung.
type BaseConfig struct {
	Addr            string
	DefaultScenario string
	// Token rỗng thì không kiểm Bearer.
	Token string
	// RequestSecret rỗng thì không kiểm chữ ký thân yêu cầu của sàn.
	RequestSecret string
	// WebhookSecret là khoá ký webhook gửi sàn; rỗng thì webhook không có chữ ký (sàn sẽ từ chối).
	WebhookSecret string
	// WebhookURL rỗng thì không gửi, chỉ trả nội dung đã ký trong phản hồi /mock/*.
	WebhookURL     string
	TimeoutDelay   time.Duration
	SlowDelay      time.Duration
	FlakyFailCount int
}

type apiError struct {
	Code      string `json:"code"`
	Message   string `json:"message"`
	Simulated bool   `json:"simulated"`
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

func writeError(w http.ResponseWriter, status int, code, msg string) {
	writeJSON(w, status, map[string]apiError{"error": {Code: code, Message: msg, Simulated: true}})
}

// base giữ kịch bản và các hàm bọc chung.
type base struct {
	name     string
	cfg      BaseConfig
	known    map[string]string
	flaky    *flakyCounter
	log      *slog.Logger
	now      func() time.Time
	client   *http.Client
	mu       sync.RWMutex
	scenario string
	// contractBody là phản hồi sai lược đồ của kịch bản contract.
	contractBody any
	// schemaHeader là header phiên bản lược đồ đặt giá trị lạ ở kịch bản contract.
	schemaHeader string
}

func newBase(name string, cfg BaseConfig, extra map[string]string, log *slog.Logger) *base {
	known := map[string]string{}
	for k, v := range transportScenarios {
		known[k] = v
	}
	for k, v := range extra {
		known[k] = v
	}
	return &base{name: name, cfg: cfg, known: known, flaky: newFlakyCounter(), log: log, now: time.Now,
		client: &http.Client{Timeout: 5 * time.Second}, scenario: cfg.DefaultScenario}
}

func (b *base) isKnown(s string) bool { _, ok := b.known[s]; return ok }

func (b *base) knownScenarios() []string {
	out := make([]string, 0, len(b.known))
	for k := range b.known {
		out = append(out, k)
	}
	sort.Strings(out)
	return out
}

func (b *base) currentScenario() string {
	b.mu.RLock()
	defer b.mu.RUnlock()
	return b.scenario
}

type reqCtx struct {
	scenario string
	target   string
	body     []byte
}

type handlerFunc func(w http.ResponseWriter, r *http.Request, rc reqCtx)

// pickScenario đọc kịch bản của lời gọi: header ưu tiên, rồi kịch bản mặc định lúc chạy.
func (b *base) pickScenario(r *http.Request) reqCtx {
	rc := reqCtx{scenario: b.currentScenario(), target: r.Header.Get(HeaderTarget)}
	if v := strings.TrimSpace(r.Header.Get(HeaderScenario)); v != "" {
		rc.scenario = v
	}
	return rc
}

// wrap kiểm xác thực, chọn kịch bản và áp kịch bản lỗi kỹ thuật trước khi vào handler. Thân yêu cầu đọc một lần
// (tối đa 64 KiB) để kiểm chữ ký; handler nhận lại qua rc.body.
func (b *base) wrap(h handlerFunc) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		start := b.now()
		rc := b.pickScenario(r)
		rec := &statusRecorder{ResponseWriter: w, status: http.StatusOK}
		defer func() {
			// Không ghi thân thông điệp vào nhật ký.
			b.log.Info(b.name, "method", r.Method, "path", r.Pattern, "scenario", rc.scenario,
				"status", rec.status, "duration_ms", time.Since(start).Milliseconds())
		}()
		if !b.isKnown(rc.scenario) {
			writeError(rec, http.StatusBadRequest, "mock_unknown_scenario", "Kịch bản giả lập không có: "+rc.scenario)
			return
		}
		rec.Header().Set("X-Mock-Simulated", "true")
		if c := b.known[rc.scenario]; c != "" {
			rec.Header().Set("X-Mock-Error-Class", c)
		}
		body, err := io.ReadAll(http.MaxBytesReader(rec, r.Body, maxBodyBytes))
		if err != nil {
			writeError(rec, http.StatusBadRequest, "invalid_request", "Thân yêu cầu quá lớn hoặc đọc lỗi")
			return
		}
		rc.body = body
		if !b.authorized(r, body) {
			writeError(rec, http.StatusUnauthorized, "unauthorized", "Thiếu hoặc sai mã truy cập hay chữ ký (giả lập)")
			return
		}
		if b.applyTransport(rec, r, rc) {
			return
		}
		h(rec, r, rc)
	})
}

// authorized kiểm Bearer (khi đặt Token) và chữ ký thân (khi đặt RequestSecret, chỉ với lời gọi có thân).
func (b *base) authorized(r *http.Request, body []byte) bool {
	if b.cfg.Token != "" && r.Header.Get("Authorization") != "Bearer "+b.cfg.Token {
		return false
	}
	if b.cfg.RequestSecret == "" || r.Method == http.MethodGet {
		return true
	}
	return verifyBody(b.cfg.RequestSecret, r.Header.Get(HeaderSignature), r.Header.Get(HeaderSignatureTimestamp),
		body, b.now(), signatureTolerance)
}

// applyTransport xử lý kịch bản không cần dữ liệu. Trả true khi đã trả lời.
func (b *base) applyTransport(w http.ResponseWriter, r *http.Request, rc reqCtx) bool {
	switch rc.scenario {
	case ScenarioTimeout:
		if !sleepCtx(r.Context(), b.cfg.TimeoutDelay) {
			return true
		}
		writeError(w, http.StatusGatewayTimeout, "upstream_timeout", "Hệ thống đối tác không phản hồi trong thời hạn (giả lập)")
		return true
	case ScenarioSlow:
		return !sleepCtx(r.Context(), b.cfg.SlowDelay)
	case ScenarioHTTP429:
		w.Header().Set("Retry-After", strconv.Itoa(retryAfterSeconds))
		writeError(w, http.StatusTooManyRequests, "rate_limited", "Vượt giới hạn tần suất gọi (giả lập)")
		return true
	case ScenarioHTTP401:
		writeError(w, http.StatusUnauthorized, "unauthorized", "Chứng thư hoặc mã truy cập không hợp lệ (giả lập)")
		return true
	case ScenarioHTTP403:
		writeError(w, http.StatusForbidden, "forbidden", "Tài khoản kết nối không có quyền (giả lập)")
		return true
	case ScenarioHTTP500, ScenarioHTTP502, ScenarioHTTP503, ScenarioHTTP504:
		writeError(w, statusOf[rc.scenario], "upstream_error", "Lỗi phía đối tác (giả lập)")
		return true
	case ScenarioFlaky:
		id := r.Header.Get(HeaderRequestID)
		n := parseFailCount(r.Header.Get(HeaderFailCount), b.cfg.FlakyFailCount)
		if id != "" && b.flaky.shouldFail(id, n) {
			writeError(w, http.StatusServiceUnavailable, "upstream_unavailable", "Đối tác tạm thời không phục vụ (giả lập)")
			return true
		}
	case ScenarioContract:
		if b.schemaHeader != "" {
			w.Header().Set(b.schemaHeader, "999")
		}
		writeJSON(w, http.StatusOK, b.contractBody)
		return true
	}
	return false
}

func (b *base) listScenarios(w http.ResponseWriter, _ *http.Request) {
	writeJSON(w, http.StatusOK, map[string]any{"current": b.currentScenario(), "scenarios": b.knownScenarios()})
}

func (b *base) setScenario(w http.ResponseWriter, r *http.Request) {
	var in struct {
		Scenario string `json:"scenario"`
	}
	if !decodeReader(w, r.Body, &in) {
		return
	}
	if !b.isKnown(in.Scenario) {
		writeError(w, http.StatusBadRequest, "mock_unknown_scenario", "Kịch bản giả lập không có: "+in.Scenario)
		return
	}
	b.mu.Lock()
	b.scenario = in.Scenario
	b.mu.Unlock()
	writeJSON(w, http.StatusOK, map[string]string{"current": in.Scenario})
}

// Delivery là kết quả một lần gửi webhook.
type Delivery struct {
	StatusCode int    `json:"status_code"`
	Error      string `json:"error,omitempty"`
}

// SignedWebhook là webhook đã ký: thân, header và kết quả gửi (nếu có địa chỉ nhận).
type SignedWebhook struct {
	Body       json.RawMessage   `json:"body"`
	Headers    map[string]string `json:"headers"`
	Deliveries []Delivery        `json:"deliveries"`
}

// emitWebhook ký thân và gửi tới WebhookURL. Kịch bản webhook_bad_signature ký bằng khoá sai; webhook_duplicate
// gửi hai lần cùng nội dung. Không có WebhookURL thì chỉ trả nội dung đã ký để bên kiểm thử tự gửi.
func (b *base) emitWebhook(ctx context.Context, scenario string, payload any) (SignedWebhook, error) {
	body, err := json.Marshal(payload)
	if err != nil {
		return SignedWebhook{}, err
	}
	ts := b.now()
	secret := b.cfg.WebhookSecret
	if scenario == ScenarioWebhookBadSignature {
		secret = "khoa-sai-gia-lap"
	}
	out := SignedWebhook{Body: body, Headers: map[string]string{
		HeaderSignature:          signBody(secret, ts, body),
		HeaderSignatureTimestamp: strconv.FormatInt(ts.Unix(), 10),
		"Content-Type":           "application/json",
	}, Deliveries: []Delivery{}}
	if b.cfg.WebhookURL == "" {
		return out, nil
	}
	times := 1
	if scenario == ScenarioWebhookDuplicate {
		times = 2
	}
	for i := 0; i < times; i++ {
		out.Deliveries = append(out.Deliveries, b.deliver(ctx, out))
	}
	return out, nil
}

func (b *base) deliver(ctx context.Context, wh SignedWebhook) Delivery {
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, b.cfg.WebhookURL, bytes.NewReader(wh.Body))
	if err != nil {
		return Delivery{Error: "dựng yêu cầu lỗi"}
	}
	for k, v := range wh.Headers {
		req.Header.Set(k, v)
	}
	resp, err := b.client.Do(req)
	if err != nil {
		return Delivery{Error: "gửi webhook lỗi vận chuyển"}
	}
	defer func() { _ = resp.Body.Close() }()
	_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, maxBodyBytes))
	return Delivery{StatusCode: resp.StatusCode}
}

// signBody trả "sha256=<hex HMAC-SHA256(secret, '<unix>.' + body)>".
func signBody(secret string, ts time.Time, body []byte) string {
	m := hmac.New(sha256.New, []byte(secret))
	_, _ = m.Write([]byte(strconv.FormatInt(ts.Unix(), 10) + "."))
	_, _ = m.Write(body)
	return "sha256=" + hex.EncodeToString(m.Sum(nil))
}

// verifyBody kiểm chữ ký theo signBody, so sánh thời gian hằng, mốc thời gian trong độ lệch cho phép.
func verifyBody(secret, sig, tsRaw string, body []byte, now time.Time, tolerance time.Duration) bool {
	sec, err := strconv.ParseInt(strings.TrimSpace(tsRaw), 10, 64)
	if err != nil {
		return false
	}
	ts := time.Unix(sec, 0)
	if d := now.Sub(ts); d > tolerance || d < -tolerance {
		return false
	}
	want := signBody(secret, ts, body)
	return hmac.Equal([]byte(want), []byte(strings.TrimSpace(sig)))
}

func sleepCtx(ctx context.Context, d time.Duration) bool {
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-t.C:
		return true
	case <-ctx.Done():
		return false
	}
}

// decodeBytes đọc JSON từ thân đã đọc, không nhận trường lạ.
func decodeBytes(w http.ResponseWriter, body []byte, dst any) bool {
	return decodeReader(w, io.NopCloser(bytes.NewReader(body)), dst)
}

func decodeReader(w http.ResponseWriter, r io.ReadCloser, dst any) bool {
	dec := json.NewDecoder(io.LimitReader(r, maxBodyBytes))
	dec.DisallowUnknownFields()
	if err := dec.Decode(dst); err != nil {
		writeError(w, http.StatusBadRequest, "invalid_request", "Thân yêu cầu không hợp lệ: "+err.Error())
		return false
	}
	return true
}

func validText(v string) bool {
	v = strings.TrimSpace(v)
	return v != "" && len(v) <= maxFieldLength
}

// flakyCounter đếm số lần đã gọi theo X-Request-Id cho kịch bản flaky.
type flakyCounter struct {
	mu   sync.Mutex
	seen map[string]int
}

func newFlakyCounter() *flakyCounter { return &flakyCounter{seen: map[string]int{}} }

func (f *flakyCounter) shouldFail(requestID string, failCount int) bool {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.seen[requestID]++
	return f.seen[requestID] <= failCount
}

func parseFailCount(raw string, def int) int {
	if raw == "" {
		return def
	}
	n, err := strconv.Atoi(raw)
	if err != nil || n < 0 {
		return def
	}
	return n
}

type statusRecorder struct {
	http.ResponseWriter
	status int
}

func (r *statusRecorder) WriteHeader(code int) {
	r.status = code
	r.ResponseWriter.WriteHeader(code)
}

// healthcheck gọi /healthz trên cổng cục bộ.
func healthcheck(addr string) int {
	port := addr[strings.LastIndex(addr, ":")+1:]
	client := http.Client{Timeout: 2 * time.Second}
	resp, err := client.Get("http://127.0.0.1:" + port + "/healthz")
	if err != nil {
		return 1
	}
	defer func() { _ = resp.Body.Close() }()
	if resp.StatusCode != http.StatusOK {
		return 1
	}
	return 0
}
