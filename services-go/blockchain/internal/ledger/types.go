// Package ledger định nghĩa interface ghi mốc sổ cái theo pattern Adapter/Strategy (docs/09 mục
// 9.6, ADR-005) và ba hiện thực tương ứng ba lớp: chuỗi băm nội bộ (LocalHashStore), Besu
// (BesuAdapter) và NDAChain (NDAChainAdapter).
//
// Ràng buộc 6 của CLAUDE.md: không có hiện thực, giá trị hay nhánh nào bỏ qua việc ghi mốc. Cấu
// hình chỉ CHỌN lớp nào là primary, lớp nào ghi kép; lớp chưa hiện thực trả ErrNotImplemented và
// bản ghi nằm chờ ở trạng thái pending, không bao giờ sinh mã giả.
//
// Mọi giá trị enum dưới đây lấy đúng từ db/blockchain/migrations/V001__init.sql.
package ledger

import (
	"fmt"
	"slices"
)

// Network là enum anchor_network.
type Network string

// Ba lớp sổ cái theo một lộ trình (không phải ba phương án để chọn một).
const (
	NetworkLocalHashChain Network = "local_hash_chain"
	NetworkBesu           Network = "besu"
	NetworkNDAChain       Network = "ndachain"
)

// Networks là đúng ba giá trị của anchor_network, theo thứ tự trong lược đồ.
var Networks = []Network{NetworkLocalHashChain, NetworkBesu, NetworkNDAChain}

// ParseNetwork kiểm giá trị anchor_network.
func ParseNetwork(s string) (Network, error) {
	n := Network(s)
	if !slices.Contains(Networks, n) {
		return "", fmt.Errorf("anchor_network không có giá trị %q", s)
	}
	return n, nil
}

// besuValidatorCount là số validator của mạng Besu cấp thành phố theo bản chốt (docs/09 mục 9.6:
// 4 validator cộng 1 boot node không tham gia đồng thuận).
const besuValidatorCount = 4

// besuConsensus là cơ chế đồng thuận của mạng Besu theo bản chốt (docs/09 mục 9.6).
const besuConsensus = "IBFT 2.0"

// Consensus trả cơ chế đồng thuận và số validator của một lớp (QT-AL5, docs/04 mục 3.13). nil với
// local_hash_chain (lớp 1 không phải mạng blockchain, hiển thị số validator là sai sự thật) và với
// ndachain (thông tin do mạng quốc gia cung cấp, chưa có đầu nối: CC-10).
func (n Network) Consensus() (*string, *int) {
	if n == NetworkBesu {
		c, v := besuConsensus, besuValidatorCount
		return &c, &v
	}
	return nil, nil
}

// Role là enum anchor_role.
type Role string

// Vai trò của một lớp trong một lô ghi mốc.
const (
	RolePrimary   Role = "primary"
	RoleSecondary Role = "secondary"
	RoleArchive   Role = "archive"
)

// Status là enum anchor_status.
type Status string

// Trạng thái ghi mốc trên một lớp. Pending là "đang chờ ghi mốc".
const (
	StatusPending   Status = "pending"
	StatusSubmitted Status = "submitted"
	StatusConfirmed Status = "confirmed"
	StatusFailed    Status = "failed"
)

// Mode là enum anchor_mode. Không có giá trị nào nghĩa là "không ghi mốc".
type Mode string

// Hai cách gom bản ghi lên sổ cái.
const (
	ModeBatch     Mode = "batch"
	ModeImmediate Mode = "immediate"
)

// ParseMode kiểm giá trị anchor_mode.
func ParseMode(s string) (Mode, error) {
	switch Mode(s) {
	case ModeBatch, ModeImmediate:
		return Mode(s), nil
	}
	return "", fmt.Errorf("anchor_mode không có giá trị %q", s)
}

// CrossCheck là enum anchor_cross_check_status.
type CrossCheck string

// Kết quả đối chiếu lớp secondary với lớp primary.
const (
	CrossNotApplicable CrossCheck = "not_applicable"
	CrossPending       CrossCheck = "pending"
	CrossMatched       CrossCheck = "matched"
	CrossMismatched    CrossCheck = "mismatched"
)

// RecordType là enum ledger_record_type: danh sách đóng mười ba loại bản ghi bắt buộc ghi mốc (blockchain V008).
type RecordType string

// Mười ba loại bản ghi bắt buộc ghi mốc (docs/09 mục 9.6, docs/04 QT-LG4b).
const (
	RecordCaseApproval           RecordType = "case_approval"
	RecordCaseRejection          RecordType = "case_rejection"
	RecordCaseStepChange         RecordType = "case_step_change"
	RecordLegalDataChange        RecordType = "legal_data_change"
	RecordRestrictionAdd         RecordType = "restriction_add"
	RecordRestrictionRemove      RecordType = "restriction_remove"
	RecordSyncErrorResolution    RecordType = "sync_error_resolution"
	RecordRetentionDestruction   RecordType = "retention_destruction"
	RecordPeriodicReportFinalize RecordType = "periodic_report_finalize"
	// RecordPrivacyRequestDecision: quyết định trả lời hoặc từ chối yêu cầu của chủ thể dữ liệu (QT-PR12;
	// db/blockchain V006, task T4.C0, đề xuất của tài liệu).
	RecordPrivacyRequestDecision RecordType = "privacy_request_decision"
	// RecordRetentionLegalHold: quyết định đặt hoặc gỡ cờ giữ lại vì lý do pháp lý của một hồ sơ (QT-RT9;
	// db/blockchain V007, task T4.C1, đề xuất của tài liệu). Ghi theo lô.
	RecordRetentionLegalHold RecordType = "retention_legal_hold"
	// RecordSettingChange: thay đổi cấu hình có hiệu lực, phê duyệt hoặc từ chối đề nghị thay đổi cấu hình
	// (system_setting_history change_kind applied, approved, rejected; QT-S9; db/blockchain V008, task T4.C2, đề
	// xuất của tài liệu, CẦN CHỐT: CC-233). Ghi theo lô.
	RecordSettingChange RecordType = "setting_change"
	// RecordComplaintResponse: văn bản trả lời cuối cùng của phản ánh, khiếu nại, tố cáo (complaint_response
	// is_final = true; QT-K8; db/blockchain V008, task T4.C2, đề xuất, CẦN CHỐT: CC-233). Ghi theo lô; chỉ mã băm,
	// không có danh tính người tố cáo.
	RecordComplaintResponse RecordType = "complaint_response"
)

// RecordTypes là đúng mười ba giá trị của ledger_record_type, theo thứ tự trong lược đồ.
var RecordTypes = []RecordType{RecordCaseApproval, RecordCaseRejection, RecordCaseStepChange,
	RecordLegalDataChange, RecordRestrictionAdd, RecordRestrictionRemove, RecordSyncErrorResolution,
	RecordRetentionDestruction, RecordPeriodicReportFinalize, RecordPrivacyRequestDecision, RecordRetentionLegalHold,
	RecordSettingChange, RecordComplaintResponse}

// ParseRecordType kiểm giá trị ledger_record_type.
func ParseRecordType(s string) (RecordType, error) {
	t := RecordType(s)
	if !slices.Contains(RecordTypes, t) {
		return "", fmt.Errorf("ledger_record_type không có giá trị %q", s)
	}
	return t, nil
}

// MandatoryImmediate là năm loại bản ghi luôn ghi mốc tức thời: đúng tập tối thiểu của khoá
// anchor_immediate mà trigger guard_system_setting giữ (db/transaction, docs/03 mục 10.6, docs/09
// QT-R5; kiểm bằng kiem-tra-ghi-moc-tuc-thoi.py). Danh sách chỉ được thêm, không được bớt.
// privacy_request_decision vào tập ở task T4.C1 (db/transaction V011, docs/09 mục 9.6).
var MandatoryImmediate = []RecordType{RecordCaseApproval, RecordCaseRejection, RecordLegalDataChange, RecordRestrictionAdd,
	RecordPrivacyRequestDecision}

// Layer là một lớp được ghi trong mỗi lô, kèm vai trò của nó ở pha hiện tại.
type Layer struct {
	Network Network
	Role    Role
}

// Layers tính các lớp được ghi cho mỗi lô từ hai khoá cấu hình ledger_primary_network và
// ledger_secondary_network (secondary rỗng ứng với giá trị "none"). Chuỗi băm nội bộ luôn được
// ghi: khi không là primary hay secondary thì là archive (docs/05 mục 5.19: "vẫn ghi").
// Kết quả luôn có đúng một lớp primary (uq_anchor_group_primary).
func Layers(primary Network, secondary *Network) ([]Layer, error) {
	if !slices.Contains(Networks, primary) {
		return nil, fmt.Errorf("lớp primary %q không hợp lệ", primary)
	}
	out := []Layer{{Network: primary, Role: RolePrimary}}
	if secondary != nil {
		if !slices.Contains(Networks, *secondary) {
			return nil, fmt.Errorf("lớp secondary %q không hợp lệ", *secondary)
		}
		if *secondary == primary {
			return nil, fmt.Errorf("lớp secondary trùng lớp primary %q", primary)
		}
		out = append(out, Layer{Network: *secondary, Role: RoleSecondary})
	}
	hasLocal := slices.ContainsFunc(out, func(l Layer) bool { return l.Network == NetworkLocalHashChain })
	if !hasLocal {
		out = append(out, Layer{Network: NetworkLocalHashChain, Role: RoleArchive})
	}
	return out, nil
}
