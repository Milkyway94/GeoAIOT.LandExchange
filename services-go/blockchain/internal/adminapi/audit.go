package adminapi

import (
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"net/netip"
	"regexp"
	"slices"
	"strconv"
	"strings"
	"time"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Miền giá trị lấy đúng từ db/blockchain/migrations/V001__init.sql.
var (
	auditCategories = []string{"auth", "case_decision", "data_edit", "export", "config_change",
		"permission_change", "integration", "data_access"}
	auditResults = []string{"success", "failure", "needs_review"}
	// actorKinds: chk_audit_actor_kind của db/blockchain V001.
	actorKinds = []string{"officer", "citizen", "system", "unknown"}
	uuidRe     = regexp.MustCompile(`^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$`)
)

// Phân trang theo con trỏ (common.yaml Cursor, Limit).
const (
	defaultLimit = 50
	maxLimit     = 100
)

type cursorJSON struct {
	O string `json:"o"`
	I string `json:"i"`
}

func encodeCursor(e store.AuditEntry) string {
	b, _ := json.Marshal(cursorJSON{O: e.OccurredAt.UTC().Format(time.RFC3339Nano), I: e.ID})
	return base64.RawURLEncoding.EncodeToString(b)
}

func decodeCursor(s string) (*store.AuditCursor, error) {
	invalid := apperr.New(apperr.ValidationInvalidCursor)
	b, err := base64.RawURLEncoding.DecodeString(s)
	if err != nil {
		return nil, invalid
	}
	var c cursorJSON
	if err := json.Unmarshal(b, &c); err != nil || !uuidRe.MatchString(c.I) {
		return nil, invalid
	}
	at, err := time.Parse(time.RFC3339Nano, c.O)
	if err != nil {
		return nil, invalid
	}
	return &store.AuditCursor{OccurredAt: at, ID: strings.ToLower(c.I)}, nil
}

func enumList(raw, field string, allowed []string) ([]string, error) {
	if raw == "" {
		return nil, nil
	}
	var out []string
	for _, v := range strings.Split(raw, ",") {
		v = strings.TrimSpace(v)
		if !slices.Contains(allowed, v) {
			return nil, validation(field, "giá trị ngoài miền: "+strings.Join(allowed, ", "))
		}
		out = append(out, v)
	}
	return out, nil
}

func optUUID(q map[string][]string, field string) (*string, error) {
	v := strings.TrimSpace(first(q, field))
	if v == "" {
		return nil, nil
	}
	if !uuidRe.MatchString(v) {
		return nil, validation(field, "phải là UUID")
	}
	v = strings.ToLower(v)
	return &v, nil
}

func optTime(q map[string][]string, field string) (*time.Time, error) {
	v := first(q, field)
	if v == "" {
		return nil, nil
	}
	t, err := time.Parse(time.RFC3339Nano, v)
	if err != nil {
		return nil, validation(field, "thời điểm RFC 3339 có múi giờ")
	}
	return &t, nil
}

func first(q map[string][]string, k string) string {
	if v := q[k]; len(v) > 0 {
		return v[0]
	}
	return ""
}

func optString(q map[string][]string, k string) *string {
	v := strings.TrimSpace(first(q, k))
	if v == "" {
		return nil
	}
	return &v
}

func parseAuditFilter(r *http.Request) (store.AuditFilter, error) {
	if err := onlyParams(r, "category", "action_code", "actor_officer_id", "actor_kind", "target_type", "target_id",
		"target_label", "client_ip", "result", "occurred_from", "occurred_to", "network", "anchor_status", "cursor",
		"limit"); err != nil {
		return store.AuditFilter{}, err
	}
	q := r.URL.Query()
	f := store.AuditFilter{Limit: defaultLimit, ActionCode: optString(q, "action_code"), TargetType: optString(q, "target_type"),
		TargetLabel: optString(q, "target_label")}
	var err error
	if v := optString(q, "actor_kind"); v != nil {
		if !slices.Contains(actorKinds, *v) {
			return f, validation("actor_kind", "một trong "+strings.Join(actorKinds, ", "))
		}
		f.ActorKind = v
	}
	if f.ClientIP, err = optIPFilter(q, "client_ip"); err != nil {
		return f, err
	}
	if f.Categories, err = enumList(first(q, "category"), "category", auditCategories); err != nil {
		return f, err
	}
	if f.Results, err = enumList(first(q, "result"), "result", auditResults); err != nil {
		return f, err
	}
	if f.ActorOfficerID, err = optUUID(q, "actor_officer_id"); err != nil {
		return f, err
	}
	if f.TargetID, err = optUUID(q, "target_id"); err != nil {
		return f, err
	}
	if f.From, err = optTime(q, "occurred_from"); err != nil {
		return f, err
	}
	if f.To, err = optTime(q, "occurred_to"); err != nil {
		return f, err
	}
	if v := first(q, "network"); v != "" {
		n, err := ledger.ParseNetwork(v)
		if err != nil {
			return f, validation("network", "một trong local_hash_chain, besu, ndachain")
		}
		f.Network = &n
	}
	if v := first(q, "anchor_status"); v != "" {
		if v != store.AnchorStatusPending && v != store.AnchorStatusAnchored {
			return f, validation("anchor_status", "một trong pending, anchored")
		}
		f.AnchorStatus = &v
	}
	if v := first(q, "limit"); v != "" {
		if f.Limit, err = strconv.Atoi(v); err != nil || f.Limit < 1 || f.Limit > maxLimit {
			return f, validation("limit", "số nguyên từ 1 đến 100")
		}
	}
	if v := first(q, "cursor"); v != "" {
		if f.After, err = decodeCursor(v); err != nil {
			return f, err
		}
	}
	return f, nil
}

// optIPFilter đọc tham số địa chỉ IP hoặc dải CIDR (IPv4, IPv6) và trả dạng chuẩn để so bằng toán tử
// <<= của inet: địa chỉ đơn thành dải độ dài đầy đủ, dải CIDR bỏ bit phần máy (10.80.12.7/24 thành
// 10.80.12.0/24).
func optIPFilter(q map[string][]string, field string) (*string, error) {
	v := strings.TrimSpace(first(q, field))
	if v == "" {
		return nil, nil
	}
	invalid := validation(field, "địa chỉ IP hoặc dải CIDR (IPv4, IPv6)")
	var p netip.Prefix
	if strings.Contains(v, "/") {
		parsed, err := netip.ParsePrefix(v)
		if err != nil {
			return nil, invalid
		}
		p = parsed.Masked()
	} else {
		addr, err := netip.ParseAddr(v)
		if err != nil || addr.Zone() != "" {
			return nil, invalid
		}
		p = netip.PrefixFrom(addr, addr.BitLen())
	}
	out := p.String()
	return &out, nil
}

func (h *Handler) listAudit(w http.ResponseWriter, r *http.Request, c caller) {
	sc, ok := c.auditScope(true)
	if !ok {
		apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), c.requestID)
		return
	}
	f, err := parseAuditFilter(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	ctx := r.Context()
	entries, more, err := h.Store.ListAudit(ctx, sc, f)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc nhật ký kiểm toán", err)
		return
	}
	primary, err := h.primaryAnchors(r, entries)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc lô ghi mốc của nhật ký", err)
		return
	}
	data := make([]map[string]any, 0, len(entries))
	for _, e := range entries {
		data = append(data, auditDTO(e, primary, c.access.CanViewCaseContent))
	}
	action := actionAuditRead
	if !c.access.Has(access.PermAuditRead) {
		action = actionAuditReadOwn
	}
	if err := h.logRead(r, c, action, nil, map[string]any{"filters": queryDetails(r), "result_count": len(entries)}); err != nil {
		h.fail(ctx, w, c.requestID, "ghi nhật ký lần đọc nhật ký kiểm toán", err)
		return
	}
	meta := map[string]any{"limit": f.Limit, "next_cursor": nil}
	if more && len(entries) > 0 {
		meta["next_cursor"] = encodeCursor(entries[len(entries)-1])
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": meta})
}

func recordKey(e store.AuditEntry) (store.RecordKey, bool) {
	if e.LedgerRecordType == nil || e.LedgerRecordID == nil {
		return store.RecordKey{}, false
	}
	rt, err := ledger.ParseRecordType(*e.LedgerRecordType)
	if err != nil || !uuidRe.MatchString(*e.LedgerRecordID) {
		return store.RecordKey{}, false
	}
	return store.RecordKey{RecordType: rt, RecordID: strings.ToLower(*e.LedgerRecordID)}, true
}

// primaryAnchors trả lô primary (dòng anchor_role = primary) của bản ghi ghi mốc mỗi dòng nhật ký.
func (h *Handler) primaryAnchors(r *http.Request, entries []store.AuditEntry) (map[store.RecordKey]store.AnchorDetail, error) {
	var keys []store.RecordKey
	for _, e := range entries {
		if k, ok := recordKey(e); ok {
			keys = append(keys, k)
		}
	}
	all, err := h.Store.AnchorsOfRecords(r.Context(), keys)
	if err != nil {
		return nil, err
	}
	out := map[store.RecordKey]store.AnchorDetail{}
	for _, a := range all {
		k := store.RecordKey{RecordType: ledger.RecordType(a.RecordType), RecordID: a.RecordID}
		if _, seen := out[k]; !seen && a.Role == ledger.RolePrimary {
			out[k] = a
		}
	}
	return out, nil
}

// detailsVisibleCategories là các nhóm mà details trả nguyên cho người gọi không có vai trò xem nội dung
// hồ sơ (docs/09 mục 9.5, T2.C5, đề xuất của tài liệu): lọc theo nhóm chứ không theo tên khoá.
var detailsVisibleCategories = []string{"auth", "permission_change", "config_change", "integration"}

// detailsVisible cho biết details của dòng có trả nguyên cho người gọi không có can_view_case_content:
// bốn nhóm trên và dòng data_access có target_type audit_log (ghi lần đọc nhật ký); mọi dòng khác —
// case_decision, data_edit, export, data_access còn lại — trả {} (CLAUDE.md ràng buộc 9).
func detailsVisible(e store.AuditEntry) bool {
	if slices.Contains(detailsVisibleCategories, e.Category) {
		return true
	}
	return e.Category == readCategory && e.TargetType != nil && *e.TargetType == readTargetType
}

// auditDTO dựng AuditLogEntry. Cán bộ không có vai trò xem nội dung hồ sơ (quản trị hệ thống) vẫn nhận
// target_label (mã hồ sơ); details che theo nhóm (detailsVisible).
// anchor là lô primary, null khi bản ghi không thuộc diện ghi mốc hoặc chưa vào lô; anchor_status cho biết
// lý do (T2.C3). Không bao giờ có mã giả.
func auditDTO(e store.AuditEntry, primary map[store.RecordKey]store.AnchorDetail, canViewContent bool) map[string]any {
	details := json.RawMessage(e.Details)
	if len(details) == 0 || (!canViewContent && !detailsVisible(e)) {
		details = json.RawMessage("{}")
	}
	out := map[string]any{"id": e.ID, "occurred_at": ts(e.OccurredAt), "category": e.Category,
		"action_code": e.ActionCode, "action_label": e.ActionLabel, "actor_kind": e.ActorKind, "actor_label": e.ActorLabel,
		"actor_role_code": e.ActorRoleCode, "target_type": e.TargetType, "target_id": e.TargetID, "target_label": e.TargetLabel,
		"result": e.Result, "admin_unit_code": e.AdminUnitCode, "client_ip": e.ClientIP, "request_id": e.RequestID,
		"is_sensitive": e.IsSensitive, "details": details, "anchor": nil, "anchor_status": anchorNotApplicable}
	if k, ok := recordKey(e); ok {
		out["anchor_status"] = store.AnchorStatusPending
		if a, ok := primary[k]; ok {
			out["anchor"], out["anchor_status"] = anchorRefDTO(a), store.AnchorStatusAnchored
		}
	}
	return out
}

// anchorNotApplicable là anchor_status của dòng không có bản ghi ghi mốc.
const anchorNotApplicable = "not_applicable"

// anchorRefDTO dựng AnchorRef (common.yaml). Trường lớp sổ cái không trả về thì null, không giả.
func anchorRefDTO(a store.AnchorDetail) map[string]any {
	return map[string]any{"id": a.ID, "anchor_group_id": a.GroupID, "anchor_mode": string(a.Mode),
		"network": string(a.Network), "anchor_role": string(a.Role), "merkle_root": hex.EncodeToString(a.MerkleRoot),
		"chain_id": a.ChainID, "tx_hash": a.TxHash, "block_number": a.BlockNumber, "event_count": a.EventCount,
		"status": string(a.Status), "cross_check_status": string(a.CrossCheck), "cross_check_note": a.CrossCheckNote,
		"cross_checked_at": tsPtr(a.CrossCheckedAt), "confirmed_at": tsPtr(a.ConfirmedAt),
		"submitted_at": tsPtr(a.SubmittedAt), "retry_count": a.RetryCount, "last_error": a.LastError}
}

// verificationHint là gợi ý kiểm chứng độc lập (docs/04 mục 3.13, ví dụ phản hồi proof).
const verificationHint = "So khớp record_hash với merkle_root qua merkle_proof (RFC 9162), rồi đối chiếu merkle_root trên lớp sổ cái tương ứng: với besu và ndachain đối chiếu tx_hash qua JSON-RPC của mạng có chain_id tương ứng; với local_hash_chain đối chiếu mắt chuỗi tại hash_chain_seq trong transaction_hash_chain."

func (h *Handler) auditProof(w http.ResponseWriter, r *http.Request, c caller) {
	sc, ok := c.auditScope(true)
	if !ok {
		apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), c.requestID)
		return
	}
	if err := onlyParams(r); err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	id := r.PathValue("id")
	if !uuidRe.MatchString(id) {
		apperr.WriteHTTP(w, validation("id", "phải là UUID"), c.requestID)
		return
	}
	ctx := r.Context()
	e, err := h.Store.GetAudit(ctx, sc, strings.ToLower(id))
	if errors.Is(err, store.ErrNotFound) {
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), c.requestID)
		return
	}
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc bản ghi kiểm toán", err)
		return
	}
	k, ok := recordKey(e)
	if !ok {
		// Hành động không thuộc danh sách bắt buộc ghi mốc: không có bằng chứng (T2.C3).
		apperr.WriteHTTP(w, apperr.New(apperr.LedgerRecordNotApplicable), c.requestID)
		return
	}
	chainRow, err := h.Store.FindChain(ctx, k.RecordType, k.RecordID)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc chuỗi băm", err)
		return
	}
	if chainRow == nil {
		// Dòng nhật ký có bản ghi ghi mốc mà chuỗi băm không có mắt: không dựng bằng chứng (không có
		// record_hash thật để trả). Ghi lỗi để vận hành đối chiếu (docs/09 mục 9.10).
		h.Logger.ErrorContext(ctx, "bản ghi ghi mốc không có mắt chuỗi", slog.String("audit_log_id", e.ID),
			slog.String("record_type", string(k.RecordType)), slog.String("record_id", k.RecordID))
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), c.requestID)
		return
	}
	anchors, err := h.Store.AnchorsOfRecords(ctx, []store.RecordKey{k})
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc lô ghi mốc", err)
		return
	}
	if err := h.logRead(r, c, actionProofRead, &e.ID, nil); err != nil {
		h.fail(ctx, w, c.requestID, "ghi nhật ký lần đọc bằng chứng", err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": proofDTO(e, k, chainRow, anchors, h.primaryNetwork())})
}

// proofDTO dựng AnchorProof. Chưa có lô trên lớp primary: anchor_status pending, anchors chỉ chứa lô thật
// (rỗng khi chưa vào lô nào), primary_network là lớp primary hiện hành; không phần tử giả (T2.C3).
func proofDTO(e store.AuditEntry, k store.RecordKey, chainRow *store.ChainRow, anchors []store.AnchorDetail,
	currentPrimary ledger.Network) map[string]any {
	items := make([]map[string]any, 0, len(anchors))
	var primaryNetwork, groupID any
	for _, a := range anchors {
		item := anchorRefDTO(a)
		proof := a.MerkleProof
		if len(proof) == 0 {
			proof = json.RawMessage("[]")
		}
		leaf := a.LeafIndex
		if leaf == nil && a.EventCount == 1 {
			zero := 0
			leaf = &zero // lô một bản ghi: lá duy nhất ở vị trí 0 (QT-AP3)
		}
		item["leaf_index"], item["merkle_proof"], item["hash_chain_seq"] = leaf, proof, a.HashChainSeq
		items = append(items, item)
		if a.Role == ledger.RolePrimary && primaryNetwork == nil {
			primaryNetwork, groupID = string(a.Network), a.GroupID
		}
	}
	status := store.AnchorStatusAnchored
	if primaryNetwork == nil {
		status, primaryNetwork = store.AnchorStatusPending, string(currentPrimary)
	}
	return map[string]any{"audit_log_id": e.ID, "record_type": string(k.RecordType),
		"record_hash": hex.EncodeToString(chainRow.RecordHash), "primary_network": primaryNetwork,
		"anchor_group_id": groupID, "anchors": items, "verification_hint": verificationHint,
		"anchor_status": status, "hash_chain_seq": chainRow.Seq}
}

// AuditLogSummary (docs/04 mục 3.13).
func (h *Handler) auditSummary(w http.ResponseWriter, r *http.Request, c caller) {
	if !c.access.Has(access.PermAuditRead) {
		apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), c.requestID)
		return
	}
	sc, _ := c.auditScope(false)
	if err := onlyParams(r, "day"); err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	now := h.now()
	day := now.In(displayZone)
	if v := r.URL.Query().Get("day"); v != "" {
		d, err := time.ParseInLocation("2006-01-02", v, displayZone)
		if err != nil {
			apperr.WriteHTTP(w, validation("day", "ngày dạng YYYY-MM-DD"), c.requestID)
			return
		}
		day = d
	}
	from := time.Date(day.Year(), day.Month(), day.Day(), 0, 0, 0, 0, displayZone)
	ctx := r.Context()
	counts, err := h.Store.CountAudit(ctx, sc, from, from.AddDate(0, 0, 1))
	if err != nil {
		h.fail(ctx, w, c.requestID, "đếm nhật ký kiểm toán", err)
		return
	}
	// anomaly_alert_count: số cảnh báo phát sinh trong ngày trong phạm vi cảnh báo người gọi xem được, kể
	// cả đã ghi nhận đã xem; null khi người gọi không có security.alert.read (docs/04 mục 3.13, đề xuất
	// T2.C5). CẦN CHỐT: CC-182 — đếm cảnh báo phát sinh trong ngày hay cảnh báo chưa xử lý.
	var anomaly any
	if asc, ok := c.alertScope(); ok {
		n, err := h.Store.CountSecurityAlerts(ctx, asc, from, from.AddDate(0, 0, 1))
		if err != nil {
			h.fail(ctx, w, c.requestID, "đếm cảnh báo bảo mật", err)
			return
		}
		anomaly = n
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": map[string]any{
		"day": from.Format("2006-01-02"), "event_count": counts.Events, "failed_login_count": counts.FailedLogins,
		"anomaly_alert_count": anomaly, "sensitive_action_count": counts.Sensitive, "computed_at": ts(now)}})
}
