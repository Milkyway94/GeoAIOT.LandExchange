package main

// Đường dẫn của giả lập là ĐỀ XUẤT phía sàn theo docs/05 mục 5.5 (đối soát thu treasury_reconcile, đề nghị giải
// ngân, đề nghị hoàn trả) và các bảng escrow_deposit, escrow_movement, treasury_reconciliation ở db/transaction.
// Không phải API Kho bạc thật.
// CẦN CHỐT: CC-15 — đối soát qua API hay tệp sao kê, có thông báo biến động không, đề nghị chi có kèm văn bản
// ký số không. Nếu đối soát bằng tệp thì đầu nối và giả lập này phải dựng lại theo tệp.
// CẦN CHỐT: CC-12 — đi qua trục LGSP hay kênh riêng (ảnh hưởng xác thực).

import (
	"context"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"strconv"
	"strings"
	"sync"
	"time"
)

const (
	// retryAfterSeconds khớp giãn cách mặc định đầu tiên của nhóm rate_limit (docs/05 mục 5.9).
	retryAfterSeconds = 300
	// amountDriftVND là độ lệch số tiền của kịch bản amount_mismatch (giá trị giả lập).
	amountDriftVND = 50000
	maxBodyBytes   = 64 << 10
	maxFieldLength = 128
)

type Config struct {
	Addr            string
	DefaultScenario string
	Token           string // rỗng thì không kiểm xác thực
	TimeoutDelay    time.Duration
	SlowDelay       time.Duration
	FlakyFailCount  int
	// WebhookURL rỗng thì không gửi thông báo biến động, chỉ trả nội dung đã ký trong phản hồi /mock/deposits (T3.1).
	WebhookURL string
	// WebhookSecret là khoá ký thông báo biến động gửi sàn (T3.1).
	WebhookSecret string
	// Presets là tài khoản dùng chung mở sẵn (T3.13).
	Presets []PresetAccount
}

type Server struct {
	cfg      Config
	store    *Store
	flaky    *flakyCounter
	log      *slog.Logger
	now      func() time.Time
	mu       sync.RWMutex
	scenario string
}

func NewServer(cfg Config, store *Store, log *slog.Logger) *Server {
	return &Server{cfg: cfg, store: store, flaky: newFlakyCounter(), log: log, now: time.Now, scenario: cfg.DefaultScenario}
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

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.Handle("POST /treasury/v1/holding-accounts", s.wrap(s.createAccount))
	mux.Handle("GET /treasury/v1/holding-accounts/{no}", s.wrap(s.getAccount))
	mux.Handle("POST /treasury/v1/disbursement-requests", s.wrap(s.createDisbursement))
	mux.Handle("GET /treasury/v1/disbursement-requests/{id}", s.wrap(s.getDisbursement))
	mux.Handle("GET /treasury/v1/statements", s.wrap(s.statements))
	// Chỉ cho kiểm thử: không chịu kịch bản, không cần mã truy cập.
	mux.HandleFunc("GET /mock/scenarios", s.listScenarios)
	mux.HandleFunc("PUT /mock/scenario", s.setScenario)
	mux.HandleFunc("POST /mock/deposits", s.mockDeposit)
	mux.HandleFunc("DELETE /mock/state", func(w http.ResponseWriter, _ *http.Request) {
		s.store.Reset()
		w.WriteHeader(http.StatusNoContent)
	})
	return mux
}

func (s *Server) currentScenario() string {
	s.mu.RLock()
	defer s.mu.RUnlock()
	return s.scenario
}

type reqCtx struct {
	scenario string
	target   string
}

type handlerFunc func(w http.ResponseWriter, r *http.Request, rc reqCtx)

// wrap kiểm xác thực, chọn kịch bản và áp các kịch bản lỗi kỹ thuật trước khi vào handler.
func (s *Server) wrap(h handlerFunc) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		start := s.now()
		rc := reqCtx{scenario: s.currentScenario(), target: r.Header.Get(HeaderTarget)}
		if v := strings.TrimSpace(r.Header.Get(HeaderScenario)); v != "" {
			rc.scenario = v
		}
		rec := &statusRecorder{ResponseWriter: w, status: http.StatusOK}
		defer func() {
			// Không ghi thân thông điệp: số tài khoản, người thụ hưởng không vào nhật ký.
			s.log.Info("treasury-mock", "method", r.Method, "path", r.Pattern, "scenario", rc.scenario,
				"status", rec.status, "duration_ms", time.Since(start).Milliseconds())
		}()
		if !isKnown(rc.scenario) {
			writeError(rec, http.StatusBadRequest, "mock_unknown_scenario", "Kịch bản giả lập không có: "+rc.scenario)
			return
		}
		rec.Header().Set("X-Mock-Simulated", "true")
		if c := errorClass[rc.scenario]; c != "" {
			rec.Header().Set("X-Mock-Error-Class", c)
		}
		if !s.authorized(r) {
			writeError(rec, http.StatusUnauthorized, "unauthorized", "Thiếu hoặc sai mã truy cập (giả lập)")
			return
		}
		if s.applyTransport(rec, r, rc) {
			return
		}
		h(rec, r, rc)
	})
}

func (s *Server) authorized(r *http.Request) bool {
	if s.cfg.Token == "" {
		return true
	}
	// CẦN CHỐT: CC-15, CC-12 — cách xác thực thật với Kho bạc. Giả lập dùng Bearer.
	return r.Header.Get("Authorization") == "Bearer "+s.cfg.Token
}

// applyTransport xử lý kịch bản không cần dữ liệu. Trả true khi đã trả lời.
func (s *Server) applyTransport(w http.ResponseWriter, r *http.Request, rc reqCtx) bool {
	switch rc.scenario {
	case ScenarioTimeout:
		if !sleepCtx(r.Context(), s.cfg.TimeoutDelay) {
			return true
		}
		writeError(w, http.StatusGatewayTimeout, "upstream_timeout", "Kho bạc không phản hồi trong thời hạn (giả lập)")
		return true
	case ScenarioSlow:
		return !sleepCtx(r.Context(), s.cfg.SlowDelay)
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
		writeError(w, statusOf[rc.scenario], "upstream_error", "Lỗi phía Kho bạc (giả lập)")
		return true
	case ScenarioFlaky:
		id := r.Header.Get(HeaderRequestID)
		n := parseFailCount(r.Header.Get(HeaderFailCount), s.cfg.FlakyFailCount)
		if id != "" && s.flaky.shouldFail(id, n) {
			writeError(w, http.StatusServiceUnavailable, "upstream_unavailable", "Kho bạc tạm thời không phục vụ (giả lập)")
			return true
		}
	case ScenarioContract:
		// Sai lược đồ: số tiền dạng chuỗi, thiếu mã giao dịch, phiên bản lạ. Adapter phải phân loại contract.
		w.Header().Set("X-Treasury-Schema-Version", "999")
		writeJSON(w, http.StatusOK, map[string]any{
			"items": []any{map[string]any{"amount_vnd": "một triệu", "value_date": 20261213}},
		})
		return true
	}
	return false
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

func decode(w http.ResponseWriter, r *http.Request, dst any) bool {
	dec := json.NewDecoder(http.MaxBytesReader(w, r.Body, maxBodyBytes))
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

func (s *Server) createAccount(w http.ResponseWriter, r *http.Request, _ reqCtx) {
	var in struct {
		CaseCode          string `json:"case_code"`
		ExpectedAmountVND int64  `json:"expected_amount_vnd"`
		ClientRef         string `json:"client_ref"`
	}
	if !decode(w, r, &in) {
		return
	}
	if !validText(in.CaseCode) || !validText(in.ClientRef) || in.ExpectedAmountVND <= 0 {
		writeError(w, http.StatusBadRequest, "invalid_request", "Cần case_code, client_ref và expected_amount_vnd > 0")
		return
	}
	a, created, err := s.store.CreateAccount(in.CaseCode, in.ClientRef, in.ExpectedAmountVND, s.now().UTC())
	if err != nil {
		s.storeError(w, err)
		return
	}
	status := http.StatusOK
	if created {
		status = http.StatusCreated
	}
	writeJSON(w, status, map[string]any{"data": a})
}

func (s *Server) getAccount(w http.ResponseWriter, r *http.Request, _ reqCtx) {
	a, entries, err := s.store.Account(r.PathValue("no"))
	if err != nil {
		s.storeError(w, err)
		return
	}
	if entries == nil {
		entries = []Entry{}
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": a, "entries": entries})
}

func (s *Server) createDisbursement(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	var in struct {
		RequestRef     string `json:"request_ref"`
		AccountNo      string `json:"account_no"`
		Kind           string `json:"kind"`
		AmountVND      int64  `json:"amount_vnd"`
		BeneficiaryRef string `json:"beneficiary_ref"`
		LegalBasis     string `json:"legal_basis"`
	}
	if !decode(w, r, &in) {
		return
	}
	if !validText(in.RequestRef) || !validText(in.AccountNo) || !validText(in.BeneficiaryRef) ||
		!validText(in.LegalBasis) || (in.Kind != KindRelease && in.Kind != KindRefund) || in.AmountVND <= 0 {
		writeError(w, http.StatusBadRequest, "invalid_request",
			"Cần request_ref, account_no, beneficiary_ref, legal_basis, kind (release, refund) và amount_vnd > 0")
		return
	}
	reject := ""
	if rc.scenario == ScenarioDisbursementRejected {
		reject = "Kho bạc từ chối đề nghị: hồ sơ chứng từ chưa đủ (giả lập)"
	}
	d, created, err := s.store.RequestDisbursement(DisbursementInput{
		RequestRef: in.RequestRef, AccountNo: in.AccountNo, Kind: in.Kind, AmountVND: in.AmountVND,
		BeneficiaryRef: in.BeneficiaryRef, LegalBasis: in.LegalBasis,
	}, reject, s.now().UTC())
	if err != nil {
		s.storeError(w, err)
		return
	}
	status := http.StatusOK
	switch {
	case d.Status == DisbursementRejected:
		status = http.StatusUnprocessableEntity
	case created:
		status = http.StatusCreated
	}
	writeJSON(w, status, map[string]any{"data": d})
}

func (s *Server) getDisbursement(w http.ResponseWriter, r *http.Request, _ reqCtx) {
	d, err := s.store.Disbursement(r.PathValue("id"))
	if err != nil {
		s.storeError(w, err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": d})
}

// statements phục vụ treasury_reconcile: sao kê bút toán theo ngày giá trị, áp kịch bản lệch dữ liệu nếu có.
func (s *Server) statements(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	from, to := r.URL.Query().Get("from"), r.URL.Query().Get("to")
	for _, d := range []string{from, to} {
		if d == "" {
			continue
		}
		if _, err := time.Parse(time.DateOnly, d); err != nil {
			writeError(w, http.StatusBadRequest, "invalid_request", "from, to phải dạng YYYY-MM-DD")
			return
		}
	}
	items := applyDrift(s.store.Statement(from, to), rc)
	writeJSON(w, http.StatusOK, map[string]any{"items": items, "generated_at": s.now().UTC().Format(time.RFC3339)})
}

// applyDrift sửa bản sao của sao kê theo kịch bản data_conflict; chỉ chạm bút toán ghi có (tiền nộp vào).
// Có X-Mock-Target thì chỉ chạm bút toán có treasury_ref đó; không có thì missing_entry bỏ bút toán ghi có đầu tiên,
// hai kịch bản còn lại sửa mọi bút toán ghi có.
func applyDrift(in []Entry, rc reqCtx) []Entry {
	out := make([]Entry, 0, len(in))
	dropped := false
	for _, e := range in {
		hit := e.Direction == "credit" && (rc.target == "" || rc.target == e.TreasuryRef)
		switch {
		case hit && rc.scenario == ScenarioMemoMismatch:
			e.Memo = "NOP TIEN"
		case hit && rc.scenario == ScenarioAmountMismatch:
			e.AmountVND -= amountDriftVND
		case hit && rc.scenario == ScenarioMissingEntry && !dropped:
			dropped = rc.target == ""
			continue
		}
		out = append(out, e)
	}
	return out
}

func (s *Server) storeError(w http.ResponseWriter, err error) {
	switch {
	case errors.Is(err, errNotFound):
		writeError(w, http.StatusNotFound, "not_found", "Không có tài khoản hoặc đề nghị (giả lập)")
	case errors.Is(err, errAccountClosed):
		writeError(w, http.StatusConflict, "account_closed", "Tài khoản tạm giữ đã đóng (giả lập)")
	case errors.Is(err, errInsufficientBalance):
		writeError(w, http.StatusConflict, "insufficient_balance", "Số dư tài khoản tạm giữ không đủ (giả lập)")
	case errors.Is(err, errConflictingRequest):
		writeError(w, http.StatusConflict, "conflicting_request", "Mã tham chiếu đã dùng cho yêu cầu có nội dung khác (giả lập)")
	default:
		writeError(w, http.StatusInternalServerError, "internal", "Lỗi giả lập")
	}
}

func (s *Server) listScenarios(w http.ResponseWriter, _ *http.Request) {
	writeJSON(w, http.StatusOK, map[string]any{"current": s.currentScenario(), "scenarios": KnownScenarios()})
}

func (s *Server) setScenario(w http.ResponseWriter, r *http.Request) {
	var in struct {
		Scenario string `json:"scenario"`
	}
	if !decode(w, r, &in) {
		return
	}
	if !isKnown(in.Scenario) {
		writeError(w, http.StatusBadRequest, "mock_unknown_scenario", "Kịch bản giả lập không có: "+in.Scenario)
		return
	}
	s.mu.Lock()
	s.scenario = in.Scenario
	s.mu.Unlock()
	writeJSON(w, http.StatusOK, map[string]string{"current": in.Scenario})
}

// mockDeposit giả lập tiền về tài khoản tạm giữ (từ Cổng thanh toán). memo rỗng thì dùng nội dung chuẩn.
func (s *Server) mockDeposit(w http.ResponseWriter, r *http.Request) {
	var in struct {
		AccountNo string `json:"account_no"`
		AmountVND int64  `json:"amount_vnd"`
		Memo      string `json:"memo"`
	}
	if !decode(w, r, &in) {
		return
	}
	if !validText(in.AccountNo) || in.AmountVND <= 0 || len(in.Memo) > maxFieldLength {
		writeError(w, http.StatusBadRequest, "invalid_request", "Cần account_no và amount_vnd > 0")
		return
	}
	scenario := strings.TrimSpace(r.Header.Get(HeaderScenario))
	e, err := s.store.Deposit(in.AccountNo, in.AmountVND, in.Memo, s.now().UTC())
	if err != nil {
		s.storeError(w, err)
		return
	}
	// Thông báo biến động có chữ ký gửi sàn (T3.1); kịch bản webhook_bad_signature, webhook_duplicate.
	wh, err := s.notifyDeposit(r.Context(), scenario, e)
	if err != nil {
		writeError(w, http.StatusInternalServerError, "internal", "Không dựng được thông báo (giả lập)")
		return
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": e, "webhook": wh})
}

type statusRecorder struct {
	http.ResponseWriter
	status int
}

func (r *statusRecorder) WriteHeader(code int) {
	r.status = code
	r.ResponseWriter.WriteHeader(code)
}
