package events

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"strings"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/template"
)

// PartyLinkedTemplate là mẫu thông báo của case.party_linked (dữ liệu khởi tạo seed/case_party_linked.json).
const PartyLinkedTemplate = "case_party_linked"

// caseTypeLabels là nhãn hiển thị (viết thường, đứng sau "hồ sơ") của enum case_type (docs/03 mục danh mục enum).
var caseTypeLabels = map[string]string{
	"transfer":    "chuyển nhượng",
	"gift":        "tặng cho",
	"mortgage":    "thế chấp",
	"inheritance": "thừa kế",
	"lease":       "cho thuê",
}

// partyRoleLabels là nhãn hiển thị (viết thường) của enum case_party_role (db/common V001, docs/03 mục danh mục enum).
var partyRoleLabels = map[string]string{
	"transferor":    "bên chuyển nhượng",
	"transferee":    "bên nhận chuyển nhượng",
	"co_owner":      "người đồng sử dụng",
	"delegate":      "người được uỷ quyền",
	"notary_office": "tổ chức công chứng",
	"donor":         "bên tặng cho",
	"donee":         "bên được tặng cho",
	"decedent":      "người để lại di sản",
	"heir":          "người nhận thừa kế",
	"mortgagor":     "bên thế chấp",
	"mortgagee":     "bên nhận thế chấp",
	"lessor":        "bên cho thuê",
	"lessee":        "bên thuê",
}

type partyLinkedPayload struct {
	CaseID        string    `json:"case_id"`
	CaseCode      string    `json:"case_code"`
	CaseType      string    `json:"case_type"`
	CasePartyID   string    `json:"case_party_id"`
	PartyRole     string    `json:"party_role"`
	CitizenID     string    `json:"citizen_id"`
	LinkedAt      time.Time `json:"linked_at"`
	AdminUnitCode string    `json:"admin_unit_code"`
}

func (p partyLinkedPayload) validate() error {
	switch {
	case uuid.Validate(p.CaseID) != nil, uuid.Validate(p.CasePartyID) != nil, uuid.Validate(p.CitizenID) != nil:
		return errors.New("case_id, case_party_id, citizen_id phải là UUID")
	case strings.TrimSpace(p.CaseCode) == "":
		return errors.New("thiếu case_code")
	case caseTypeLabels[p.CaseType] == "":
		return fmt.Errorf("case_type không thuộc enum: %q", p.CaseType)
	case partyRoleLabels[p.PartyRole] == "":
		return fmt.Errorf("party_role không thuộc case_party_role: %q", p.PartyRole)
	case p.LinkedAt.IsZero():
		return errors.New("thiếu linked_at")
	}
	return nil
}

// partyLinked xử lý case.party_linked v1 (contracts/events/schemas, docs/04 QT-C19; task T3.C2, đề xuất): tạo thông
// báo TRONG ỨNG DỤNG cho đúng công dân vừa được gắn (payload.citizen_id), không báo các bên khác. Biến mẫu chỉ có mã
// hồ sơ, nhãn hình thức và nhãn vai; sự kiện không mang họ tên, số định danh và handler không tra thêm.
//
// Chống trùng hai lớp như các consumer khác: libs/go/kafka.Consumer khử trùng theo event_id; dedup_key theo
// (case_party_id, citizen_id) nên một lần gắn chỉ sinh một thông báo, kể cả khi bên phát phát lại với event_id mới;
// message_id ổn định theo (sự kiện, mẫu, người nhận, kênh).
func (h *Handler) partyLinked(ctx context.Context, env kafka.Envelope) error {
	if env.EventVersion != 1 {
		return retry.Permanent(fmt.Errorf("case.party_linked phiên bản %d chưa hỗ trợ", env.EventVersion))
	}
	var pl partyLinkedPayload
	if err := decode(env, &pl); err != nil {
		return retry.Permanent(fmt.Errorf("case.party_linked: %w", err))
	}
	if err := pl.validate(); err != nil {
		return retry.Permanent(fmt.Errorf("case.party_linked: %w", err))
	}
	if _, _, err := h.Templates.TemplateTopic(ctx, PartyLinkedTemplate); err != nil {
		if template.IsDataError(err) {
			return retry.Permanent(err)
		}
		return err
	}
	caseID, citizenID := strings.ToLower(pl.CaseID), strings.ToLower(pl.CitizenID)
	link := "/ho-so/" + caseID // CẦN CHỐT: T2.4-DEEP-LINK — đường dẫn màn CitizenCaseDetail.
	t := dispatch.Task{SchemaVersion: dispatch.TaskSchemaVersion,
		DedupKey:     PartyLinkedTemplate + ":" + strings.ToLower(pl.CasePartyID) + ":" + citizenID,
		TemplateCode: PartyLinkedTemplate, Channel: "in_app",
		Recipient: dispatch.Recipient{Kind: "citizen", ID: citizenID},
		Variables: map[string]string{"case_code": strings.TrimSpace(pl.CaseCode),
			"case_type_label": caseTypeLabels[pl.CaseType], "party_role_label": partyRoleLabels[pl.PartyRole]},
		CaseID: &caseID, DeepLink: &link}
	if err := enqueue(ctx, h.Publisher, env.EventID, PartyLinkedTemplate, citizenID, t); err != nil {
		return err
	}
	h.Logger.InfoContext(ctx, "đã xếp thông báo gắn bên giao dịch", slog.String("event_id", env.EventID),
		slog.String("case_id", caseID), slog.String("citizen_id", citizenID))
	return nil
}
