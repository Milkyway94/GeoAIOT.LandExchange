// Package canon tuần tự hoá chuẩn bản ghi audit_log để tính audit_log.record_hash, và tính
// decided_by_ref.
//
// Cách tuần tự hoá phiên bản 1 (đề xuất của task T2.3; docs/09 mục 9.6 yêu cầu tài liệu hoá và
// không đổi): đối tượng JSON, khoá sắp theo thứ tự byte, không khoảng trắng, chuỗi UTF-8 theo
// encoding/json của Go (không thoát HTML), thời điểm dạng RFC 3339 giờ UTC đến nano giây, giá trị
// rỗng là null, details tuần tự hoá lại theo cùng quy tắc (số giữ nguyên dạng văn bản). Băm là
// SHA-256 của chuỗi byte đó.
//
// Phiên bản 2 (task T2.3b, đề xuất): bản ghi có cột ledger_record_type, ledger_record_id
// (db/blockchain V003) thêm hai khoá cùng tên vào đối tượng trên và canonicalization_version = 2.
// Bản ghi không mang bản ghi ghi mốc vẫn tuần tự hoá đúng phiên bản 1, nên mọi dòng ghi trước
// T2.3b (ledger_record nằm trong details) băm lại được bằng phiên bản 1. Chọn phiên bản theo dữ
// liệu của chính dòng: hai cột có giá trị thì phiên bản 2, rỗng thì phiên bản 1 (audit_log không có
// cột canonicalization_version).
package canon

import (
	"bytes"
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"time"
)

// Version là phiên bản cách tuần tự hoá audit_log khi bản ghi không mang bản ghi ghi mốc.
const Version = 1

// VersionLedgerColumns là phiên bản cho bản ghi có ledger_record_type, ledger_record_id.
const VersionLedgerColumns = 2

// AuditRow là các cột của audit_log đi vào mã băm (mọi cột trừ record_hash, anchor_id,
// merkle_proof: ba cột đó là kết quả, không phải nội dung).
type AuditRow struct {
	ID             string
	OccurredAt     time.Time
	Category       string
	ActionCode     string
	ActionLabel    string
	ActorKind      string
	ActorOfficerID *string
	ActorCitizenID *string
	ActorLabel     string
	ActorRoleCode  *string
	TargetType     *string
	TargetID       *string
	TargetLabel    *string
	Result         string
	AdminUnitCode  *string
	ClientIP       *string
	UserAgent      *string
	SessionID      *string
	RequestID      *string
	SourceService  string
	SourceEventID  *string
	Details        json.RawMessage
	IsSensitive    bool
	AnchorMode     string
	// LedgerRecordType, LedgerRecordID: bản ghi ghi mốc đi kèm (cột V003); rỗng cả hai hoặc có cả hai.
	LedgerRecordType *string
	LedgerRecordID   *string
}

// Normalize tuần tự hoá lại một giá trị JSON theo quy tắc chuẩn.
func Normalize(raw json.RawMessage) (json.RawMessage, error) {
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.UseNumber()
	var v any
	if err := dec.Decode(&v); err != nil {
		return nil, fmt.Errorf("canon: JSON hỏng: %w", err)
	}
	return marshal(v)
}

func marshal(v any) ([]byte, error) {
	var buf bytes.Buffer
	enc := json.NewEncoder(&buf)
	enc.SetEscapeHTML(false)
	if err := enc.Encode(v); err != nil {
		return nil, err
	}
	return bytes.TrimRight(buf.Bytes(), "\n"), nil
}

// AuditBytes trả bản tuần tự hoá chuẩn của bản ghi.
func AuditBytes(r AuditRow) ([]byte, error) {
	details := json.RawMessage("{}")
	if len(r.Details) > 0 {
		d, err := Normalize(r.Details)
		if err != nil {
			return nil, err
		}
		details = d
	}
	m := map[string]any{
		"id": r.ID, "occurred_at": r.OccurredAt.UTC().Format(time.RFC3339Nano), "category": r.Category,
		"action_code": r.ActionCode, "action_label": r.ActionLabel, "actor_kind": r.ActorKind,
		"actor_officer_id": r.ActorOfficerID, "actor_citizen_id": r.ActorCitizenID, "actor_label": r.ActorLabel,
		"actor_role_code": r.ActorRoleCode, "target_type": r.TargetType, "target_id": r.TargetID,
		"target_label": r.TargetLabel, "result": r.Result, "admin_unit_code": r.AdminUnitCode,
		"client_ip": r.ClientIP, "user_agent": r.UserAgent, "session_id": r.SessionID,
		"request_id": r.RequestID, "source_service": r.SourceService, "source_event_id": r.SourceEventID,
		"details": details, "is_sensitive": r.IsSensitive, "anchor_mode": r.AnchorMode,
		"canonicalization_version": Version,
	}
	if r.LedgerRecordType != nil && r.LedgerRecordID != nil {
		m["ledger_record_type"], m["ledger_record_id"] = *r.LedgerRecordType, *r.LedgerRecordID
		m["canonicalization_version"] = VersionLedgerColumns
	}
	return marshal(m)
}

// AuditHash trả SHA-256 của bản tuần tự hoá chuẩn.
func AuditHash(r AuditRow) ([]byte, error) {
	b, err := AuditBytes(r)
	if err != nil {
		return nil, err
	}
	h := sha256.Sum256(b)
	return h[:], nil
}

// DecidedByRef là mã người quyết định không nhận dạng được từ bên ngoài: HMAC-SHA256 của
// officer.id với muối hệ thống, dạng hex (docs/09 mục 9.6, transaction_hash_chain.decided_by_ref).
func DecidedByRef(pepper []byte, officerID string) string {
	m := hmac.New(sha256.New, pepper)
	m.Write([]byte(officerID))
	return hex.EncodeToString(m.Sum(nil))
}
