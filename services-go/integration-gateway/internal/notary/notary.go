// Package notary là bộ chuyển đổi đầu nối notary — tổ chức công chứng (docs/05 mục 5.7): chuyển hồ sơ đã kiểm điều
// kiện sang công chứng và tra kết quả; kết quả công chứng về sàn qua webhook (gói webhook).
//
// Điều 55 đúng bốn khoản; "không bị hạn chế quyền" là kiểm bổ sung thứ năm, gửi riêng (NotRestricted), không gộp vào
// bốn khoản. Hồ sơ chỉ gửi khi kết quả kiểm lại ngăn chặn ngay trước đó là clear (recheck_before_notary, docs/05 mục
// 5.12); sàn không thay công chứng viên kết luận (notary_disclaimer).
//
// CẦN CHỐT: CC-18 — liên thông qua hệ thống công chứng tập trung hay từng tổ chức; định dạng chữ ký số trên hợp đồng.
package notary

import (
	"context"
	"net/http"
	"net/url"
	"strings"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
)

// EndpointCode là integration_endpoint.code.
const EndpointCode = "notary"

// Trạng thái hồ sơ phía công chứng.
const (
	StatusReceived  = "received"
	StatusNotarized = "notarized"
	StatusRefused   = "refused"
)

// RecheckClear là kết quả kiểm lại ngăn chặn cho phép gửi.
const RecheckClear = "clear"

// checkValues là enum verification_result của sàn (db/transaction/migrations), giả lập dùng đúng ba giá trị (T3.C2).
var checkValues = map[string]bool{"pass": true, "fail": true, "manual_check": true}

// Article55Result là kết quả bốn khoản Điều 55 cộng kiểm bổ sung thứ năm.
type Article55Result struct {
	Clause1        string `json:"clause_1"`
	Clause2        string `json:"clause_2"`
	Clause3        string `json:"clause_3"`
	Clause4        string `json:"clause_4"`
	NotRestricted  string `json:"not_restricted"`
	CourtDataAsOf  string `json:"court_data_as_of"`
	CourtDataNotes string `json:"court_data_note"`
}

// DossierRequest là hồ sơ chuyển công chứng.
type DossierRequest struct {
	DossierRef          string          `json:"dossier_ref"`
	CaseCode            string          `json:"case_code"`
	CaseType            string          `json:"case_type"`
	ParcelRef           string          `json:"parcel_ref"`
	PriceVND            int64           `json:"price_vnd"`
	Article55           Article55Result `json:"article55"`
	RestrictionRecheck  string          `json:"restriction_recheck_result"`
	RestrictionCheckAt  time.Time       `json:"restriction_recheck_at"`
	PartyRefs           []string        `json:"party_refs"`
	AuthorizationDocRef string          `json:"authorization_document_ref"`
}

// Dossier là hồ sơ phía công chứng.
type Dossier struct {
	ID            string     `json:"dossier_id"`
	Ref           string     `json:"dossier_ref"`
	CaseCode      string     `json:"case_code"`
	Status        string     `json:"status"`
	ReceivedAt    time.Time  `json:"received_at"`
	NotaryRef     *string    `json:"notary_ref"`
	ContractNo    *string    `json:"contract_no"`
	NotarizedAt   *time.Time `json:"notarized_at"`
	RefusalReason *string    `json:"refusal_reason"`
}

// Client là bộ chuyển đổi.
type Client struct {
	c *connector.Client
}

// New dựng bộ chuyển đổi.
func New(c *connector.Client) *Client { return &Client{c: c} }

func (d Dossier) validate() error {
	if d.ID == "" || d.Ref == "" {
		return connector.SchemaError("hồ sơ thiếu dossier_id hoặc dossier_ref")
	}
	switch d.Status {
	case StatusReceived:
	case StatusNotarized:
		if d.ContractNo == nil || d.NotarizedAt == nil {
			return connector.SchemaError("hồ sơ notarized thiếu contract_no hoặc notarized_at")
		}
	case StatusRefused:
		if d.RefusalReason == nil || *d.RefusalReason == "" {
			return connector.SchemaError("hồ sơ refused thiếu refusal_reason")
		}
	default:
		return connector.SchemaError("trạng thái hồ sơ lạ %q", d.Status)
	}
	return connector.RequireZone("received_at", d.ReceivedAt)
}

func decode(body []byte) (Dossier, error) {
	var w struct {
		Data Dossier `json:"data"`
	}
	if err := connector.DecodeStrict(body, &w); err != nil {
		return Dossier{}, err
	}
	return w.Data, w.Data.validate()
}

// ErrNotClear là lỗi gửi hồ sơ khi kết quả kiểm lại ngăn chặn không phải clear: chặn ngay phía sàn.
var ErrNotClear = connector.SchemaError("kết quả kiểm lại ngăn chặn không phải clear, không gửi công chứng")

func (in DossierRequest) check() error {
	a := in.Article55
	if strings.TrimSpace(in.DossierRef) == "" || strings.TrimSpace(in.CaseCode) == "" || strings.TrimSpace(in.ParcelRef) == "" ||
		in.PriceVND < 0 || in.RestrictionCheckAt.IsZero() || len(in.PartyRefs) < 2 ||
		!checkValues[a.Clause1] || !checkValues[a.Clause2] || !checkValues[a.Clause3] || !checkValues[a.Clause4] || !checkValues[a.NotRestricted] {
		return connector.SchemaError("hồ sơ thiếu trường bắt buộc hoặc kết quả kiểm Điều 55 không hợp lệ")
	}
	if in.RestrictionRecheck != RecheckClear {
		return ErrNotClear
	}
	return nil
}

// SubmitDossier chuyển hồ sơ sang công chứng. Cùng dossier_ref cùng nội dung trả hồ sơ cũ; đối tác báo ngăn chặn (422)
// hay trùng mã khác nội dung (409) là BusinessError.
func (cl *Client) SubmitDossier(ctx context.Context, in DossierRequest) (Dossier, error) {
	if err := in.check(); err != nil {
		return Dossier{}, err
	}
	const op = "submit_dossier"
	accept := []int{http.StatusConflict, http.StatusUnprocessableEntity}
	r, err := cl.c.Do(ctx, connector.Request{Operation: op, Method: http.MethodPost, Template: "/notary/v1/dossiers",
		Path: "/notary/v1/dossiers", Body: in, Accept: accept},
		func(status int, body []byte) (int, error) {
			if status == http.StatusConflict || status == http.StatusUnprocessableEntity {
				return -1, nil
			}
			_, err := decode(body)
			return 1, err
		})
	if err != nil {
		return Dossier{}, err
	}
	if r.Status == http.StatusConflict || r.Status == http.StatusUnprocessableEntity {
		return Dossier{}, cl.c.Business(op, r)
	}
	d, err := decode(r.Body)
	if err == nil && (d.Ref != in.DossierRef || d.CaseCode != in.CaseCode) {
		return Dossier{}, connector.SchemaError("phản hồi lệch dossier_ref hoặc case_code")
	}
	return d, err
}

// GetDossier tra hồ sơ.
func (cl *Client) GetDossier(ctx context.Context, id string) (Dossier, error) {
	r, err := cl.c.Do(ctx, connector.Request{Operation: "get_dossier", Method: http.MethodGet,
		Template: "/notary/v1/dossiers/{dossier_id}", Path: "/notary/v1/dossiers/" + url.PathEscape(id)},
		func(_ int, body []byte) (int, error) { _, err := decode(body); return 1, err })
	if err != nil {
		return Dossier{}, err
	}
	return decode(r.Body)
}
