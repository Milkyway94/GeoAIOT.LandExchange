// Package tax là bộ chuyển đổi đầu nối tax — cơ quan thuế (docs/05 mục 5.6): gửi tờ khai, nhận thông báo nghĩa vụ tài
// chính, gửi xác nhận đã nộp.
//
// Sàn KHÔNG tự tính thuế: số tiền lấy nguyên từ thông báo của cơ quan thuế (QT-15). Gói này không có công thức thuế.
//
// Đường dẫn, trường là ĐỀ XUẤT phía sàn theo giả lập infra/mocks/tax.
// CẦN CHỐT: CC-17 — sàn gửi tờ khai điện tử hay chỉ gửi dữ liệu; định danh các bên gửi dạng nào; thời gian trả lời cam
// kết; có kênh bất đồng bộ không. CC-12 — trục LGSP hay kênh riêng.
package tax

import (
	"context"
	"net/http"
	"net/url"
	"strings"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
)

// EndpointCode là integration_endpoint.code.
const EndpointCode = "tax"

// Trạng thái tờ khai.
const (
	StatusProcessing = "processing"
	StatusDetermined = "determined"
	StatusRejected   = "rejected"
)

// feeTypes, payerRoles lấy đúng enum fee_type, fee_payer_role của db/transaction/migrations (V009, task T3.C2).
var (
	feeTypes = map[string]bool{"personal_income_tax": true, "registration_fee": true, "appraisal_fee": true,
		"change_registration_fee": true, "notary_fee": true, "other": true, "mortgage_registration_fee": true}
	payerRoles = map[string]bool{"transferor": true, "transferee": true, "donor": true, "donee": true, "heir": true,
		"mortgagor": true, "mortgagee": true, "lessor": true, "lessee": true}
	caseTypes = map[string]bool{"transfer": true, "gift": true, "mortgage": true, "inheritance": true, "lease": true}
	// zeroPriceCaseTypes là hình thức được khai giá 0 (các bên không khai giá): tặng cho, thừa kế
	// (tax_service.proto trường 5, task T3.C2, đề xuất; cách khai với Chi cục Thuế: CẦN CHỐT: CC-211).
	zeroPriceCaseTypes = map[string]bool{"gift": true, "inheritance": true}
)

// ValidDeclaredPrice cho biết giá khai hợp lệ với hình thức: tặng cho, thừa kế >= 0; hình thức khác > 0.
func ValidDeclaredPrice(caseType string, price int64) bool {
	if zeroPriceCaseTypes[caseType] {
		return price >= 0
	}
	return price > 0
}

// PartyRef là một bên ở dạng tham chiếu (không có số định danh rõ trên đường truyền của giả lập).
type PartyRef struct {
	Role string `json:"role"`
	Ref  string `json:"ref"`
}

// DeclarationRequest là tờ khai sàn gửi.
type DeclarationRequest struct {
	DeclarationRef    string     `json:"declaration_ref"`
	CaseCode          string     `json:"case_code"`
	CaseType          string     `json:"case_type"`
	ParcelRef         string     `json:"parcel_ref"`
	DeclaredPriceVND  int64      `json:"declared_price_vnd"`
	ReferencePriceVND int64      `json:"reference_price_vnd"`
	Parties           []PartyRef `json:"parties"`
}

// NoticeItem là một khoản trên thông báo.
type NoticeItem struct {
	FeeType       string `json:"fee_type"`
	PayerRole     string `json:"payer_role"`
	AmountVND     int64  `json:"amount_vnd"`
	BudgetSubItem string `json:"budget_sub_item"`
	// RateDesc, WaiveReason: mô tả cách tính và lý do miễn giảm của khoản nếu cơ quan thuế báo (tax_service.proto
	// TaxNoticeItem; giả lập T3.1 chưa trả). CẦN CHỐT: CC-17.
	RateDesc    *string `json:"rate_desc,omitempty"`
	WaiveReason *string `json:"waive_reason,omitempty"`
}

// Notice là thông báo nghĩa vụ tài chính.
type Notice struct {
	TaxNoticeNo  string       `json:"tax_notice_no"`
	DeterminedAt time.Time    `json:"determined_at"`
	DueAt        time.Time    `json:"due_at"`
	Items        []NoticeItem `json:"items"`
	TotalVND     int64        `json:"total_vnd"`
	Exemption    *string      `json:"exemption"`
}

// Declaration là tờ khai và kết quả xử lý.
type Declaration struct {
	ID           string    `json:"declaration_id"`
	Ref          string    `json:"declaration_ref"`
	CaseCode     string    `json:"case_code"`
	Status       string    `json:"status"`
	ReceivedAt   time.Time `json:"received_at"`
	Notice       *Notice   `json:"notice"`
	RejectReason *string   `json:"reject_reason"`
}

// Confirmation là xác nhận đã nộp.
type Confirmation struct {
	ConfirmationRef string    `json:"confirmation_ref"`
	TaxNoticeNo     string    `json:"tax_notice_no"`
	AmountVND       int64     `json:"amount_vnd"`
	TreasuryRef     string    `json:"treasury_ref"`
	PaidAt          time.Time `json:"paid_at"`
	Status          string    `json:"status"`
	ConfirmedAt     time.Time `json:"confirmed_at"`
}

// ConfirmRequest là xác nhận đã nộp sàn gửi.
type ConfirmRequest struct {
	ConfirmationRef string    `json:"confirmation_ref"`
	AmountVND       int64     `json:"amount_vnd"`
	TreasuryRef     string    `json:"treasury_ref"`
	PaidAt          time.Time `json:"paid_at"`
}

// Client là bộ chuyển đổi.
type Client struct {
	c *connector.Client
}

// New dựng bộ chuyển đổi.
func New(c *connector.Client) *Client { return &Client{c: c} }

func (n Notice) validate() error {
	if n.TaxNoticeNo == "" || len(n.Items) == 0 {
		return connector.SchemaError("thông báo thiếu tax_notice_no hoặc items")
	}
	var sum int64
	for _, it := range n.Items {
		if !feeTypes[it.FeeType] || !payerRoles[it.PayerRole] || it.AmountVND < 0 {
			return connector.SchemaError("khoản thu có fee_type, payer_role lạ hoặc số tiền âm")
		}
		sum += it.AmountVND
	}
	if sum != n.TotalVND {
		return connector.SchemaError("total_vnd không bằng tổng các khoản")
	}
	if err := connector.RequireZone("determined_at", n.DeterminedAt); err != nil {
		return err
	}
	return connector.RequireZone("due_at", n.DueAt)
}

func (d Declaration) validate() error {
	if d.ID == "" || d.Ref == "" {
		return connector.SchemaError("tờ khai thiếu declaration_id hoặc declaration_ref")
	}
	switch d.Status {
	case StatusProcessing:
	case StatusDetermined:
		if d.Notice == nil {
			return connector.SchemaError("tờ khai determined thiếu notice")
		}
		if err := d.Notice.validate(); err != nil {
			return err
		}
	case StatusRejected:
		if d.RejectReason == nil || *d.RejectReason == "" {
			return connector.SchemaError("tờ khai rejected thiếu reject_reason")
		}
	default:
		return connector.SchemaError("trạng thái tờ khai lạ %q", d.Status)
	}
	return connector.RequireZone("received_at", d.ReceivedAt)
}

func (c Confirmation) validate() error {
	if c.ConfirmationRef == "" || c.TaxNoticeNo == "" || c.AmountVND <= 0 || c.Status == "" {
		return connector.SchemaError("xác nhận thiếu trường bắt buộc")
	}
	return connector.RequireZone("confirmed_at", c.ConfirmedAt)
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

// SubmitDeclaration gửi tờ khai. Kết quả thường là processing; tra lại bằng GetDeclaration.
func (cl *Client) SubmitDeclaration(ctx context.Context, in DeclarationRequest) (Declaration, error) {
	if strings.TrimSpace(in.DeclarationRef) == "" || strings.TrimSpace(in.CaseCode) == "" || !caseTypes[in.CaseType] ||
		!ValidDeclaredPrice(in.CaseType, in.DeclaredPriceVND) || in.ReferencePriceVND < 0 || len(in.Parties) == 0 {
		return Declaration{}, connector.SchemaError("tờ khai thiếu trường bắt buộc, case_type lạ hoặc giá không hợp lệ")
	}
	const op = "submit_declaration"
	r, err := cl.c.Do(ctx, connector.Request{Operation: op, Method: http.MethodPost, Template: "/tax/v1/declarations",
		Path: "/tax/v1/declarations", Body: in, Accept: []int{http.StatusConflict}}, validator[Declaration](http.StatusConflict))
	if err != nil {
		return Declaration{}, err
	}
	if r.Status == http.StatusConflict {
		return Declaration{}, cl.c.Business(op, r)
	}
	d, err := decodeData[Declaration](r.Body)
	if err == nil && (d.Ref != in.DeclarationRef || d.CaseCode != in.CaseCode) {
		return Declaration{}, connector.SchemaError("phản hồi lệch declaration_ref hoặc case_code")
	}
	return d, err
}

// GetDeclaration tra tờ khai; status determined thì có thông báo nghĩa vụ.
func (cl *Client) GetDeclaration(ctx context.Context, id string) (Declaration, error) {
	r, err := cl.c.Do(ctx, connector.Request{Operation: "get_declaration", Method: http.MethodGet,
		Template: "/tax/v1/declarations/{declaration_id}", Path: "/tax/v1/declarations/" + url.PathEscape(id)}, validator[Declaration]())
	if err != nil {
		return Declaration{}, err
	}
	return decodeData[Declaration](r.Body)
}

// ConfirmPayment gửi xác nhận đã nộp theo bút toán Kho bạc. Số tiền lệch thông báo (422) hay trùng mã khác nội dung
// (409) là BusinessError: không ghi đè, cán bộ xử lý.
func (cl *Client) ConfirmPayment(ctx context.Context, noticeNo string, in ConfirmRequest) (Confirmation, error) {
	if strings.TrimSpace(noticeNo) == "" || strings.TrimSpace(in.ConfirmationRef) == "" || strings.TrimSpace(in.TreasuryRef) == "" ||
		in.AmountVND <= 0 || in.PaidAt.IsZero() {
		return Confirmation{}, connector.SchemaError("xác nhận thiếu trường bắt buộc")
	}
	const op = "confirm_payment"
	accept := []int{http.StatusConflict, http.StatusUnprocessableEntity}
	r, err := cl.c.Do(ctx, connector.Request{Operation: op, Method: http.MethodPost,
		Template: "/tax/v1/notices/{tax_notice_no}/payment-confirmations",
		Path:     "/tax/v1/notices/" + url.PathEscape(noticeNo) + "/payment-confirmations", Body: in, Accept: accept},
		validator[Confirmation](accept...))
	if err != nil {
		return Confirmation{}, err
	}
	if r.Status == http.StatusConflict || r.Status == http.StatusUnprocessableEntity {
		return Confirmation{}, cl.c.Business(op, r)
	}
	c, err := decodeData[Confirmation](r.Body)
	if err == nil && (c.AmountVND != in.AmountVND || c.TaxNoticeNo != noticeNo) {
		return Confirmation{}, connector.SchemaError("phản hồi lệch số tiền hoặc số thông báo")
	}
	return c, err
}
