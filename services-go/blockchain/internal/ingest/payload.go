package ingest

import (
	"bytes"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"regexp"
	"slices"
	"strings"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// Miền giá trị lấy đúng từ db/blockchain/migrations/V001__init.sql.
var (
	categories = []string{"auth", "case_decision", "data_edit", "export", "config_change",
		"permission_change", "integration", "data_access"}
	results = []string{"success", "failure", "needs_review"}
	// sourceServices là catalog.services của contracts/events/catalog.yaml (enum source_service của
	// audit.entry_recorded v1, thêm ở T2.C2).
	sourceServices = []string{"identity-service", "land-parcel-service", "transaction-service", "pricing-service",
		"blockchain-service", "notification-service", "reporting-service", "document-service", "integration-gateway"}
)

var (
	uuidRe       = regexp.MustCompile(`^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$`)
	actionCodeRe = regexp.MustCompile(`^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$`)
	identRe      = regexp.MustCompile(`^[a-z][a-z0-9_]*$`)
	hashRe       = regexp.MustCompile(`^[0-9a-f]{64}$`)
)

// LedgerRecord là phần ledger_record của audit.entry_recorded.
type LedgerRecord struct {
	RecordType  string `json:"record_type"`
	RecordID    string `json:"record_id"`
	SourceTable string `json:"source_table"`
	RecordHash  string `json:"record_hash"`
}

// Payload là payload của audit.entry_recorded v1 (contracts/events/schemas).
type Payload struct {
	Category      string          `json:"category"`
	ActionCode    string          `json:"action_code"`
	ActionLabel   string          `json:"action_label"`
	ActorRoleCode *string         `json:"actor_role_code"`
	TargetType    *string         `json:"target_type"`
	TargetID      *string         `json:"target_id"`
	TargetLabel   *string         `json:"target_label"`
	Result        string          `json:"result"`
	AdminUnitCode *string         `json:"admin_unit_code"`
	ClientIP      *string         `json:"client_ip"`
	UserAgent     *string         `json:"user_agent"`
	SessionID     *string         `json:"session_id"`
	Details       json.RawMessage `json:"details"`
	IsSensitive   bool            `json:"is_sensitive"`
	AnchorMode    string          `json:"anchor_mode"`
	LedgerRecord  *LedgerRecord   `json:"ledger_record"`
	// SourceService là service phát (tuỳ chọn trong v1 từ T2.C2); nil khi bên phát cũ không gửi.
	SourceService *string `json:"source_service"`
}

var requiredKeys = []string{"category", "action_code", "action_label", "actor_role_code", "target_type",
	"target_id", "target_label", "result", "admin_unit_code", "client_ip", "user_agent", "session_id",
	"details", "is_sensitive", "anchor_mode", "ledger_record"}

// ParsePayload đọc và kiểm payload theo schema. Trường lạ được bỏ qua (QT-E4).
func ParsePayload(raw json.RawMessage) (Payload, []byte, error) {
	var keys map[string]json.RawMessage
	if err := json.Unmarshal(raw, &keys); err != nil {
		return Payload{}, nil, fmt.Errorf("payload không phải đối tượng JSON: %w", err)
	}
	var problems []string
	for _, k := range requiredKeys {
		if _, ok := keys[k]; !ok {
			problems = append(problems, "thiếu "+k)
		}
	}
	if v, ok := keys["source_service"]; ok && bytes.Equal(bytes.TrimSpace(v), []byte("null")) {
		// Schema: source_service tuỳ chọn nhưng khi có phải là tên service, không nhận null.
		problems = append(problems, "source_service không được là null")
	}
	if len(problems) > 0 {
		return Payload{}, nil, errors.New(strings.Join(problems, "; "))
	}
	var p Payload
	if err := json.Unmarshal(raw, &p); err != nil {
		return Payload{}, nil, fmt.Errorf("payload sai kiểu: %w", err)
	}
	hash, err := p.validate()
	return p, hash, err
}

func optMatch(v *string, re *regexp.Regexp) bool { return v == nil || re.MatchString(*v) }

func (p Payload) validate() ([]byte, error) {
	var problems []string
	add := func(s string) { problems = append(problems, s) }
	if !slices.Contains(categories, p.Category) {
		add("category ngoài miền giá trị")
	}
	if !actionCodeRe.MatchString(p.ActionCode) {
		add("action_code sai dạng")
	}
	if strings.TrimSpace(p.ActionLabel) == "" {
		add("action_label rỗng")
	}
	if !slices.Contains(results, p.Result) {
		add("result ngoài miền giá trị")
	}
	if !optMatch(p.TargetType, identRe) {
		add("target_type sai dạng")
	}
	if !optMatch(p.TargetID, uuidRe) {
		add("target_id không phải UUID")
	}
	if p.ClientIP != nil && net.ParseIP(*p.ClientIP) == nil {
		add("client_ip không phải địa chỉ IP")
	}
	if p.SourceService != nil && !slices.Contains(sourceServices, *p.SourceService) {
		add("source_service không thuộc catalog.services")
	}
	if !bytes.HasPrefix(bytes.TrimSpace(p.Details), []byte("{")) {
		add("details phải là đối tượng")
	}
	if _, err := ledger.ParseMode(p.AnchorMode); err != nil {
		add(err.Error())
	}
	if p.Category == "case_decision" && p.LedgerRecord == nil {
		// contracts/events: nhóm quyết định hồ sơ bắt buộc mang bản ghi ghi mốc.
		add("category case_decision phải có ledger_record")
	}
	var hash []byte
	if lr := p.LedgerRecord; lr != nil {
		if _, err := ledger.ParseRecordType(lr.RecordType); err != nil {
			add(err.Error())
		}
		if !uuidRe.MatchString(lr.RecordID) {
			add("ledger_record.record_id không phải UUID")
		}
		if !identRe.MatchString(lr.SourceTable) {
			add("ledger_record.source_table sai dạng")
		}
		if !hashRe.MatchString(lr.RecordHash) {
			add("ledger_record.record_hash phải là 64 ký tự hex thường")
		} else {
			hash, _ = hex.DecodeString(lr.RecordHash)
		}
	}
	if len(problems) > 0 {
		return nil, errors.New(strings.Join(problems, "; "))
	}
	return hash, nil
}
