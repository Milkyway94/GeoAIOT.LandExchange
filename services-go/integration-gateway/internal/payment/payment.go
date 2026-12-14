// Package payment là bộ chuyển đổi đầu nối payment_gateway — Cổng thanh toán Dịch vụ công quốc gia (docs/05 mục 5.4).
//
// Sàn không giữ tiền: tiền vào tài khoản Kho bạc. Kết quả thanh toán (trạng thái tra được ở đây hay webhook) chỉ là
// TẠM TIN; khoản thu chỉ thành paid sau khi đối soát Kho bạc khớp (docs/05 mục 5.4, docs/04 QT-F8) — việc đó của
// transaction-service, adapter này không quyết.
//
// Đường dẫn, trường là ĐỀ XUẤT phía sàn theo giả lập infra/mocks/payment-gateway.
// CẦN CHỐT: CC-16 — đặc tả kết nối của Văn phòng Chính phủ (thuật toán và khoá ký, định dạng chữ ký, chính sách
// idempotency key, quy trình xoay khoá). Đổi sang API thật chỉ sửa gói này.
package payment

import (
	"context"
	"net/http"
	"net/url"
	"strings"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
)

// EndpointCode là integration_endpoint.code.
const EndpointCode = "payment_gateway"

// Trạng thái phía cổng. succeeded, failed, expired khớp PaymentWebhookPayload.status của OpenAPI.
const (
	StatusPending   = "pending"
	StatusSucceeded = "succeeded"
	StatusFailed    = "failed"
	StatusExpired   = "expired"
)

var statuses = map[string]bool{StatusPending: true, StatusSucceeded: true, StatusFailed: true, StatusExpired: true}

// CreateRequest là yêu cầu thanh toán sàn gửi cổng (docs/05 mục 5.4 chiều sàn → cổng).
type CreateRequest struct {
	// OrderCode là payment_order.order_code; cũng là khoá idempotent phía cổng.
	OrderCode string `json:"order_code"`
	// AmountVND là số nguyên đồng.
	AmountVND int64 `json:"amount_vnd"`
	// TransferMemo là nội dung chuyển khoản chuẩn do sàn sinh (QT-F3).
	TransferMemo string `json:"transfer_memo"`
	// ExpiresAt là thời hạn hiệu lực của yêu cầu, kèm múi giờ.
	ExpiresAt time.Time `json:"expires_at"`
	// ReturnURL là địa chỉ quay về sau khi thanh toán; không dùng làm căn cứ đã thu tiền (docs/05 mục 5.4).
	ReturnURL string `json:"return_url,omitempty"`
}

// PaymentRequest là yêu cầu thanh toán theo cổng.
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

// Client là bộ chuyển đổi.
type Client struct {
	c *connector.Client
}

// New dựng bộ chuyển đổi trên client chung.
func New(c *connector.Client) *Client { return &Client{c: c} }

func (p PaymentRequest) validate() error {
	if strings.TrimSpace(p.ID) == "" || strings.TrimSpace(p.OrderCode) == "" || !statuses[p.Status] {
		return connector.SchemaError("thiếu payment_request_id, order_code hoặc status lạ %q", p.Status)
	}
	if p.AmountVND <= 0 {
		return connector.SchemaError("amount_vnd phải > 0")
	}
	if p.Status == StatusSucceeded && (p.ProviderTxnRef == nil || p.PaidAt == nil) {
		return connector.SchemaError("trạng thái succeeded thiếu provider_txn_ref hoặc paid_at")
	}
	return connector.RequireZone("expires_at", p.ExpiresAt)
}

func decode(body []byte) (PaymentRequest, error) {
	var w struct {
		Data PaymentRequest `json:"data"`
	}
	if err := connector.DecodeStrict(body, &w); err != nil {
		return PaymentRequest{}, err
	}
	return w.Data, w.Data.validate()
}

// Create gửi yêu cầu thanh toán. Cùng order_code cùng nội dung trả yêu cầu cũ; khác nội dung là BusinessError mã
// conflicting_request. Phản hồi lệch order_code hoặc số tiền so với yêu cầu là lỗi contract (không tin số tiền đối
// tác tự đổi).
func (cl *Client) Create(ctx context.Context, in CreateRequest) (PaymentRequest, error) {
	if strings.TrimSpace(in.OrderCode) == "" || in.AmountVND <= 0 || in.ExpiresAt.IsZero() || strings.TrimSpace(in.TransferMemo) == "" {
		return PaymentRequest{}, connector.SchemaError("yêu cầu thiếu order_code, transfer_memo, expires_at hoặc amount_vnd > 0")
	}
	const op = "create_payment_request"
	r, err := cl.c.Do(ctx, connector.Request{Operation: op, Method: http.MethodPost,
		Template: "/pg/v1/payment-requests", Path: "/pg/v1/payment-requests", Body: in, Accept: []int{http.StatusConflict}},
		func(status int, body []byte) (int, error) {
			if status == http.StatusConflict {
				return -1, nil
			}
			p, err := decode(body)
			if err != nil {
				return -1, err
			}
			if p.OrderCode != in.OrderCode || p.AmountVND != in.AmountVND {
				return -1, connector.SchemaError("phản hồi lệch order_code hoặc số tiền so với yêu cầu")
			}
			return 1, nil
		})
	if err != nil {
		return PaymentRequest{}, err
	}
	if r.Status == http.StatusConflict {
		return PaymentRequest{}, cl.c.Business(op, r)
	}
	return decode(r.Body)
}

// Get tra trạng thái một yêu cầu thanh toán. Kết quả chỉ là tạm tin (đối soát Kho bạc mới là căn cứ).
func (cl *Client) Get(ctx context.Context, id string) (PaymentRequest, error) {
	r, err := cl.c.Do(ctx, connector.Request{Operation: "get_payment_request", Method: http.MethodGet,
		Template: "/pg/v1/payment-requests/{payment_request_id}", Path: "/pg/v1/payment-requests/" + url.PathEscape(id)},
		func(_ int, body []byte) (int, error) { _, err := decode(body); return 1, err })
	if err != nil {
		return PaymentRequest{}, err
	}
	return decode(r.Body)
}
