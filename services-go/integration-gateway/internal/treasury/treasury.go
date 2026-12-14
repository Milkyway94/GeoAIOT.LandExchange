// Package treasury là bộ chuyển đổi đầu nối treasury — Kho bạc Nhà nước (docs/05 mục 5.5, "Đầu nối Kho bạc phía sàn
// — đề xuất của tài liệu"): tài khoản tạm giữ cọc, đề nghị chi (giải ngân, hoàn trả), sao kê cho đối soát.
//
// Sàn KHÔNG có quyền rút tiền: chỉ gửi ĐỀ NGHỊ, Kho bạc quyết định thực hiện hay từ chối. Gói này không có thao tác
// nào tự gửi đề nghị hoàn trả khi hồ sơ tạm dừng (QD-COC-01) và không có khái niệm tranh chấp (CLAUDE.md ràng buộc 5):
// mọi đề nghị chi do bên gọi (transaction-service, theo lệnh cán bộ có thẩm quyền) quyết.
//
// CẦN CHỐT: CC-15 — đối soát qua API hay tệp sao kê; có thông báo biến động không; đề nghị chi có kèm văn bản ký số
// không. CC-12 — trục LGSP hay kênh riêng. Nếu Kho bạc chỉ có tệp sao kê thì dựng lại gói này, service gọi không đổi.
package treasury

import (
	"context"
	"net/http"
	"net/url"
	"strings"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
)

// EndpointCode là integration_endpoint.code.
const EndpointCode = "treasury"

// Loại đề nghị chi: release ứng escrow_movement release_out, refund ứng refund_out.
const (
	KindRelease = "release"
	KindRefund  = "refund"
)

// Trạng thái đề nghị chi và tài khoản theo đề xuất docs/05 mục 5.5.
const (
	DisbursementExecuted = "executed"
	DisbursementRejected = "rejected"
	AccountOpen          = "open"
	AccountClosed        = "closed"
)

// Account là tài khoản tạm giữ cọc.
type Account struct {
	AccountNo         string     `json:"account_no"`
	AccountMasked     string     `json:"account_masked"`
	CaseCode          string     `json:"case_code"`
	ExpectedAmountVND int64      `json:"expected_amount_vnd"`
	BalanceVND        int64      `json:"balance_vnd"`
	Status            string     `json:"status"`
	ClientRef         string     `json:"client_ref"`
	CreatedAt         time.Time  `json:"created_at"`
	ClosedAt          *time.Time `json:"closed_at"`
}

// Entry là một bút toán sao kê.
type Entry struct {
	TreasuryRef string    `json:"treasury_ref"`
	AccountNo   string    `json:"account_no"`
	Direction   string    `json:"direction"`
	AmountVND   int64     `json:"amount_vnd"`
	Memo        string    `json:"memo"`
	ValueDate   string    `json:"value_date"`
	OccurredAt  time.Time `json:"occurred_at"`
}

// Disbursement là một đề nghị chi.
type Disbursement struct {
	RequestID      string     `json:"request_id"`
	RequestRef     string     `json:"request_ref"`
	AccountNo      string     `json:"account_no"`
	Kind           string     `json:"kind"`
	AmountVND      int64      `json:"amount_vnd"`
	BeneficiaryRef string     `json:"beneficiary_ref"`
	LegalBasis     string     `json:"legal_basis"`
	Status         string     `json:"status"`
	RejectReason   *string    `json:"reject_reason"`
	TreasuryRef    *string    `json:"treasury_ref"`
	CreatedAt      time.Time  `json:"created_at"`
	ExecutedAt     *time.Time `json:"executed_at"`
}

// DisbursementRequest là đề nghị chi sàn gửi.
type DisbursementRequest struct {
	RequestRef     string `json:"request_ref"`
	AccountNo      string `json:"account_no"`
	Kind           string `json:"kind"`
	AmountVND      int64  `json:"amount_vnd"`
	BeneficiaryRef string `json:"beneficiary_ref"`
	LegalBasis     string `json:"legal_basis"`
}

// Client là bộ chuyển đổi.
type Client struct {
	c *connector.Client
}

// New dựng bộ chuyển đổi.
func New(c *connector.Client) *Client { return &Client{c: c} }

func (a Account) validate() error {
	if a.AccountNo == "" || a.CaseCode == "" || (a.Status != AccountOpen && a.Status != AccountClosed) || a.BalanceVND < 0 {
		return connector.SchemaError("tài khoản thiếu account_no, case_code, status hợp lệ hoặc số dư âm")
	}
	return connector.RequireZone("created_at", a.CreatedAt)
}

func (e Entry) validate() error {
	if e.TreasuryRef == "" || e.AccountNo == "" || (e.Direction != "credit" && e.Direction != "debit") || e.AmountVND <= 0 {
		return connector.SchemaError("bút toán thiếu treasury_ref, account_no, direction hợp lệ hoặc amount_vnd > 0")
	}
	if _, err := time.Parse(time.DateOnly, e.ValueDate); err != nil {
		return connector.SchemaError("value_date phải dạng YYYY-MM-DD")
	}
	return connector.RequireZone("occurred_at", e.OccurredAt)
}

func (d Disbursement) validate() error {
	if d.RequestID == "" || d.RequestRef == "" || (d.Status != DisbursementExecuted && d.Status != DisbursementRejected) || d.AmountVND <= 0 {
		return connector.SchemaError("đề nghị chi thiếu request_id, request_ref, status hợp lệ hoặc amount_vnd > 0")
	}
	if d.Status == DisbursementExecuted && (d.TreasuryRef == nil || *d.TreasuryRef == "") {
		return connector.SchemaError("đề nghị đã thực hiện thiếu treasury_ref")
	}
	if d.Status == DisbursementRejected && (d.RejectReason == nil || *d.RejectReason == "") {
		return connector.SchemaError("đề nghị bị từ chối thiếu reject_reason")
	}
	return nil
}

func decodeData[T interface{ validate() error }](body []byte) (T, error) {
	var w struct {
		Data T `json:"data"`
	}
	if err := connector.DecodeStrict(body, &w); err != nil {
		return w.Data, err
	}
	return w.Data, w.Data.validate()
}

func validator[T interface{ validate() error }](accept ...int) connector.Validator {
	return func(status int, body []byte) (int, error) {
		for _, a := range accept {
			if status == a {
				return -1, nil
			}
		}
		_, err := decodeData[T](body)
		return 1, err
	}
}

// OpenHoldingAccount mở tài khoản tạm giữ cọc cho một hồ sơ. Cùng client_ref cùng nội dung trả tài khoản cũ.
func (cl *Client) OpenHoldingAccount(ctx context.Context, caseCode string, expectedAmountVND int64, clientRef string) (Account, error) {
	if strings.TrimSpace(caseCode) == "" || strings.TrimSpace(clientRef) == "" || expectedAmountVND <= 0 {
		return Account{}, connector.SchemaError("cần case_code, client_ref và expected_amount_vnd > 0")
	}
	const op = "open_holding_account"
	r, err := cl.c.Do(ctx, connector.Request{Operation: op, Method: http.MethodPost, Template: "/treasury/v1/holding-accounts",
		Path: "/treasury/v1/holding-accounts", Accept: []int{http.StatusConflict},
		Body: map[string]any{"case_code": caseCode, "expected_amount_vnd": expectedAmountVND, "client_ref": clientRef}},
		validator[Account](http.StatusConflict))
	if err != nil {
		return Account{}, err
	}
	if r.Status == http.StatusConflict {
		return Account{}, cl.c.Business(op, r)
	}
	return decodeData[Account](r.Body)
}

// GetHoldingAccount đọc số dư, trạng thái tài khoản. Số tài khoản bị che trong nhật ký gọi kết nối.
func (cl *Client) GetHoldingAccount(ctx context.Context, accountNo string) (Account, error) {
	r, err := cl.c.Do(ctx, connector.Request{Operation: "get_holding_account", Method: http.MethodGet,
		Template: "/treasury/v1/holding-accounts/{account_no}", Path: "/treasury/v1/holding-accounts/" + url.PathEscape(accountNo)},
		validator[Account]())
	if err != nil {
		return Account{}, err
	}
	return decodeData[Account](r.Body)
}

// RequestDisbursement gửi ĐỀ NGHỊ chi. Kho bạc từ chối (422) trả Disbursement status rejected, không phải lỗi; số dư
// không đủ, tài khoản đóng, trùng mã khác nội dung (409) là BusinessError.
func (cl *Client) RequestDisbursement(ctx context.Context, in DisbursementRequest) (Disbursement, error) {
	if strings.TrimSpace(in.RequestRef) == "" || strings.TrimSpace(in.AccountNo) == "" || strings.TrimSpace(in.BeneficiaryRef) == "" ||
		strings.TrimSpace(in.LegalBasis) == "" || (in.Kind != KindRelease && in.Kind != KindRefund) || in.AmountVND <= 0 {
		return Disbursement{}, connector.SchemaError("đề nghị chi thiếu trường bắt buộc hoặc kind, amount_vnd sai")
	}
	const op = "request_disbursement"
	r, err := cl.c.Do(ctx, connector.Request{Operation: op, Method: http.MethodPost, Template: "/treasury/v1/disbursement-requests",
		Path: "/treasury/v1/disbursement-requests", Body: in, Accept: []int{http.StatusConflict, http.StatusUnprocessableEntity}},
		validator[Disbursement](http.StatusConflict))
	if err != nil {
		return Disbursement{}, err
	}
	if r.Status == http.StatusConflict {
		return Disbursement{}, cl.c.Business(op, r)
	}
	d, err := decodeData[Disbursement](r.Body)
	if err != nil {
		return d, err
	}
	if d.RequestRef != in.RequestRef || d.AmountVND != in.AmountVND || d.Kind != in.Kind {
		return Disbursement{}, connector.SchemaError("phản hồi lệch request_ref, kind hoặc số tiền so với đề nghị")
	}
	return d, nil
}

// GetDisbursement tra trạng thái một đề nghị chi.
func (cl *Client) GetDisbursement(ctx context.Context, requestID string) (Disbursement, error) {
	r, err := cl.c.Do(ctx, connector.Request{Operation: "get_disbursement", Method: http.MethodGet,
		Template: "/treasury/v1/disbursement-requests/{request_id}", Path: "/treasury/v1/disbursement-requests/" + url.PathEscape(requestID)},
		validator[Disbursement]())
	if err != nil {
		return Disbursement{}, err
	}
	return decodeData[Disbursement](r.Body)
}

// Statement đọc sao kê theo ngày giá trị (giờ Việt Nam) cho tác vụ treasury_reconcile (06:00 và 18:00).
func (cl *Client) Statement(ctx context.Context, from, to time.Time) ([]Entry, error) {
	q := url.Values{"from": {from.Format(time.DateOnly)}, "to": {to.Format(time.DateOnly)}}
	var items []Entry
	_, err := cl.c.Do(ctx, connector.Request{Operation: "list_statements", Method: http.MethodGet, Template: "/treasury/v1/statements",
		Path: "/treasury/v1/statements", Query: q, KeptQuery: map[string]bool{"from": true, "to": true}},
		func(_ int, body []byte) (int, error) {
			var w struct {
				Items []Entry `json:"items"`
			}
			if err := connector.DecodeStrict(body, &w); err != nil {
				return -1, err
			}
			if w.Items == nil {
				return -1, connector.SchemaError("thiếu items")
			}
			for _, e := range w.Items {
				if err := e.validate(); err != nil {
					return -1, err
				}
			}
			items = w.Items
			return len(items), nil
		})
	if err != nil {
		return nil, err
	}
	return items, nil
}
