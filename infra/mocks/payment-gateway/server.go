package main

// Đường dẫn của giả lập là ĐỀ XUẤT phía sàn theo docs/05 mục 5.4 và PaymentWebhookPayload của
// contracts/openapi/integration-gateway.openapi.yaml. Không phải API thật của Cổng thanh toán Dịch vụ công quốc gia.
// CẦN CHỐT: CC-16 — đặc tả kết nối, thuật toán và khoá ký, danh sách IP gửi webhook, chính sách idempotency.

import (
	"errors"
	"fmt"
	"log/slog"
	"net/http"
	"sync"
	"time"
)

// Kịch bản riêng của cổng thanh toán.
const (
	// ScenarioAmountMismatch: phản hồi tạo yêu cầu, tra trạng thái và webhook ghi số tiền lệch amountDriftVND.
	ScenarioAmountMismatch = "amount_mismatch"
	// amountDriftVND là độ lệch số tiền (giá trị giả lập).
	amountDriftVND = 50000
)

// Trạng thái yêu cầu thanh toán phía cổng; ba trạng thái cuối khớp PaymentWebhookPayload.status.
const (
	StatusPending   = "pending"
	StatusSucceeded = "succeeded"
	StatusFailed    = "failed"
	StatusExpired   = "expired"
)

var (
	errNotFound           = errors.New("không có")
	errConflictingRequest = errors.New("order_code đã dùng cho yêu cầu có nội dung khác")
	errFinal              = errors.New("yêu cầu đã ở trạng thái cuối")
)

// PaymentRequest là một yêu cầu thanh toán. Mọi mã là DỮ LIỆU GIẢ LẬP.
type PaymentRequest struct {
	ID             string     `json:"payment_request_id"`
	OrderCode      string     `json:"order_code"`
	AmountVND      int64      `json:"amount_vnd"`
	TransferMemo   string     `json:"transfer_memo"`
	Status         string     `json:"status"`
	RedirectURL    string     `json:"redirect_url"`
	ExpiresAt      time.Time  `json:"expires_at"`
	CreatedAt      time.Time  `json:"created_at"`
	ProviderTxnRef *string    `json:"provider_txn_ref"`
	PaidAt         *time.Time `json:"paid_at"`
	Channel        *string    `json:"channel"`
	ReceiptNo      *string    `json:"receipt_no"`
}

// Store giữ yêu cầu thanh toán trong bộ nhớ.
type Store struct {
	mu      sync.Mutex
	seq     int
	byID    map[string]*PaymentRequest
	byOrder map[string]string
}

func NewStore() *Store {
	return &Store{byID: map[string]*PaymentRequest{}, byOrder: map[string]string{}}
}

func (s *Store) Reset() {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.seq, s.byID, s.byOrder = 0, map[string]*PaymentRequest{}, map[string]string{}
}

// Create tạo yêu cầu; cùng order_code cùng nội dung trả yêu cầu cũ (created = false).
func (s *Store) Create(in PaymentRequest, now time.Time) (PaymentRequest, bool, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if id, ok := s.byOrder[in.OrderCode]; ok {
		old := s.byID[id]
		if old.AmountVND != in.AmountVND || old.TransferMemo != in.TransferMemo || !old.ExpiresAt.Equal(in.ExpiresAt) {
			return PaymentRequest{}, false, errConflictingRequest
		}
		return *old, false, nil
	}
	s.seq++
	in.ID = fmt.Sprintf("PG-GL-%06d", s.seq)
	in.Status = StatusPending
	in.RedirectURL = "https://thanh-toan.gia-lap.local/pay/" + in.ID
	in.CreatedAt = now
	s.byID[in.ID] = &in
	s.byOrder[in.OrderCode] = in.ID
	return in, true, nil
}

func (s *Store) Get(id string) (PaymentRequest, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	p, ok := s.byID[id]
	if !ok {
		return PaymentRequest{}, errNotFound
	}
	return *p, nil
}

// Complete chuyển yêu cầu sang trạng thái cuối.
func (s *Store) Complete(id, status, channel string, now time.Time) (PaymentRequest, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	p, ok := s.byID[id]
	if !ok {
		return PaymentRequest{}, errNotFound
	}
	if p.Status != StatusPending {
		return PaymentRequest{}, errFinal
	}
	p.Status = status
	ref := fmt.Sprintf("DVCQG-GL-%s-%s", now.UTC().Format("20060102150405"), p.ID[len(p.ID)-6:])
	p.ProviderTxnRef = &ref
	if status == StatusSucceeded {
		paid := now
		receipt := "BL-GL-" + p.ID[len(p.ID)-6:]
		p.PaidAt, p.ReceiptNo = &paid, &receipt
		if channel == "" {
			channel = "internet_banking"
		}
		p.Channel = &channel
	}
	return *p, nil
}

// Config là cấu hình của giả lập.
type Config struct {
	BaseConfig
}

// Server phục vụ HTTP.
type Server struct {
	*base
	store *Store
}

func NewServer(cfg Config, store *Store, log *slog.Logger) *Server {
	b := newBase("payment-gateway-mock", cfg.BaseConfig, map[string]string{ScenarioAmountMismatch: "data_conflict"}, log)
	b.schemaHeader = "X-Pg-Schema-Version"
	b.contractBody = map[string]any{"data": map[string]any{"amount_vnd": "năm mươi nghìn", "status": 7}}
	return &Server{base: b, store: store}
}

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.Handle("POST /pg/v1/payment-requests", s.wrap(s.create))
	mux.Handle("GET /pg/v1/payment-requests/{id}", s.wrap(s.get))
	// Chỉ cho kiểm thử: không chịu kịch bản lỗi kỹ thuật, không cần mã truy cập.
	mux.HandleFunc("GET /mock/scenarios", s.listScenarios)
	mux.HandleFunc("PUT /mock/scenario", s.setScenario)
	mux.HandleFunc("POST /mock/payment-requests/{id}/complete", s.complete)
	mux.HandleFunc("DELETE /mock/state", func(w http.ResponseWriter, _ *http.Request) {
		s.store.Reset()
		w.WriteHeader(http.StatusNoContent)
	})
	return mux
}

// view áp kịch bản lệch số tiền lên bản sao trả ra.
func view(p PaymentRequest, scenario string) PaymentRequest {
	if scenario == ScenarioAmountMismatch {
		p.AmountVND -= amountDriftVND
	}
	return p
}

func (s *Server) create(w http.ResponseWriter, _ *http.Request, rc reqCtx) {
	var in struct {
		OrderCode    string    `json:"order_code"`
		AmountVND    int64     `json:"amount_vnd"`
		TransferMemo string    `json:"transfer_memo"`
		ExpiresAt    time.Time `json:"expires_at"`
		ReturnURL    string    `json:"return_url"`
	}
	if !decodeBytes(w, rc.body, &in) {
		return
	}
	if !validText(in.OrderCode) || !validText(in.TransferMemo) || in.AmountVND <= 0 || in.ExpiresAt.IsZero() {
		writeError(w, http.StatusBadRequest, "invalid_request", "Cần order_code, transfer_memo, amount_vnd > 0 và expires_at")
		return
	}
	p, created, err := s.store.Create(PaymentRequest{OrderCode: in.OrderCode, AmountVND: in.AmountVND,
		TransferMemo: in.TransferMemo, ExpiresAt: in.ExpiresAt}, s.now())
	if err != nil {
		s.storeError(w, err)
		return
	}
	status := http.StatusOK
	if created {
		status = http.StatusCreated
	}
	writeJSON(w, status, map[string]any{"data": view(p, rc.scenario)})
}

func (s *Server) get(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	p, err := s.store.Get(r.PathValue("id"))
	if err != nil {
		s.storeError(w, err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": view(p, rc.scenario)})
}

// complete giả lập công dân trả tiền xong (hoặc thất bại, hết hạn) rồi cổng gửi webhook kết quả có chữ ký.
// Kịch bản (header X-Mock-Scenario): webhook_bad_signature, webhook_duplicate, amount_mismatch.
func (s *Server) complete(w http.ResponseWriter, r *http.Request) {
	rc := s.pickScenario(r)
	if !s.isKnown(rc.scenario) {
		writeError(w, http.StatusBadRequest, "mock_unknown_scenario", "Kịch bản giả lập không có: "+rc.scenario)
		return
	}
	var in struct {
		Status  string `json:"status"`
		Channel string `json:"channel"`
	}
	if !decodeReader(w, r.Body, &in) {
		return
	}
	if in.Status != StatusSucceeded && in.Status != StatusFailed && in.Status != StatusExpired {
		writeError(w, http.StatusBadRequest, "invalid_request", "status phải là succeeded, failed hoặc expired")
		return
	}
	p, err := s.store.Complete(r.PathValue("id"), in.Status, in.Channel, s.now())
	if err != nil {
		s.storeError(w, err)
		return
	}
	payload := webhookPayload(view(p, rc.scenario))
	wh, err := s.emitWebhook(r.Context(), rc.scenario, payload)
	if err != nil {
		writeError(w, http.StatusInternalServerError, "internal", "Không dựng được webhook (giả lập)")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": map[string]any{"payment_request": p, "webhook": wh}})
}

// webhookPayload dựng PaymentWebhookPayload (contracts/openapi/integration-gateway.openapi.yaml).
func webhookPayload(p PaymentRequest) map[string]any {
	m := map[string]any{"provider_txn_ref": *p.ProviderTxnRef, "order_code": p.OrderCode,
		"amount_vnd": p.AmountVND, "status": p.Status}
	if p.PaidAt != nil {
		m["paid_at"] = p.PaidAt.Format(time.RFC3339)
	}
	if p.Channel != nil {
		m["channel"] = *p.Channel
	}
	if p.ReceiptNo != nil {
		m["receipt_no"] = *p.ReceiptNo
	}
	return m
}

func (s *Server) storeError(w http.ResponseWriter, err error) {
	switch {
	case errors.Is(err, errNotFound):
		writeError(w, http.StatusNotFound, "not_found", "Không có yêu cầu thanh toán (giả lập)")
	case errors.Is(err, errConflictingRequest):
		writeError(w, http.StatusConflict, "conflicting_request", "order_code đã dùng cho yêu cầu có nội dung khác (giả lập)")
	case errors.Is(err, errFinal):
		writeError(w, http.StatusConflict, "already_final", "Yêu cầu đã ở trạng thái cuối (giả lập)")
	default:
		writeError(w, http.StatusInternalServerError, "internal", "Lỗi giả lập")
	}
}
