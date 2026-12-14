package store

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"strconv"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// ErrNotFound báo bản ghi không có hoặc nằm ngoài phạm vi của người gọi (hai trường hợp không phân
// biệt, docs/06 mục 7.1 chặng 3).
var ErrNotFound = errors.New("không có bản ghi")

// AuditScope là phạm vi dữ liệu áp ở tầng truy vấn cho audit_log (CLAUDE.md ràng buộc 10). Dòng thấy
// được khi thoả ít nhất một điều kiện; không điều kiện nào thì không thấy dòng nào.
type AuditScope struct {
	// All: không lọc theo địa bàn (phạm vi toàn thành phố hoặc vai trò không theo phạm vi).
	All bool
	// AdminUnits: mã phường, xã trong phạm vi; dòng có admin_unit_code thuộc danh sách.
	AdminUnits []string
	// OwnOfficerID: dòng do chính cán bộ này thực hiện (audit.read_own); rỗng là không áp.
	OwnOfficerID string
}

type sqlArgs struct{ vals []any }

func (a *sqlArgs) add(v any) string {
	a.vals = append(a.vals, v)
	return "$" + strconv.Itoa(len(a.vals))
}

func (sc AuditScope) where(a *sqlArgs) string {
	if sc.All {
		return "true"
	}
	var parts []string
	if len(sc.AdminUnits) > 0 {
		parts = append(parts, "a.admin_unit_code = ANY("+a.add(sc.AdminUnits)+"::text[])")
	}
	if sc.OwnOfficerID != "" {
		parts = append(parts, "a.actor_officer_id = "+a.add(sc.OwnOfficerID)+"::uuid")
	}
	if len(parts) == 0 {
		return "false"
	}
	return "(" + strings.Join(parts, " OR ") + ")"
}

// AuditCursor là vị trí phân trang theo (occurred_at, id) giảm dần.
type AuditCursor struct {
	OccurredAt time.Time
	ID         string
}

// AuditFilter là bộ lọc GET /admin/audit-logs.
type AuditFilter struct {
	Categories     []string
	Results        []string
	ActionCode     *string
	ActorOfficerID *string
	TargetType     *string
	TargetID       *string
	// TargetLabel: khớp đúng, không phân biệt hoa thường (T2.C5).
	TargetLabel *string
	// ActorKind: một giá trị chk_audit_actor_kind (T2.C5).
	ActorKind *string
	// ClientIP: địa chỉ hoặc dải CIDR dạng chuẩn (đã kiểm ở tầng HTTP); lọc a.client_ip <<= giá trị
	// (IP dạng rõ đã lưu, T2.C5). Dòng không có client_ip (cảnh báo bảo mật chỉ có băm) không khớp.
	ClientIP *string
	From, To *time.Time
	// Network: chỉ dòng có bản ghi ghi mốc đã vào một lô trên lớp này (anchor_record_link, T2.3c).
	Network *ledger.Network
	// AnchorStatus: "pending" (có bản ghi ghi mốc, chưa vào lô nào trên lớp primary) hoặc "anchored".
	AnchorStatus *string
	After        *AuditCursor
	Limit        int
}

// Hai biểu thức bản ghi ghi mốc của một dòng audit_log: cột (từ T2.3b) trước, khoá details sau (dòng cũ).
const (
	ledgerTypeExpr = `COALESCE(a.ledger_record_type::text, a.details->'ledger_record'->>'record_type')`
	ledgerIDExpr   = `COALESCE(a.ledger_record_id::text, a.details->'ledger_record'->>'record_id')`
)

// Giá trị lọc anchor_status (OpenAPI GET /admin/audit-logs).
const (
	AnchorStatusPending  = "pending"
	AnchorStatusAnchored = "anchored"
)

// anchoredOn là điều kiện "bản ghi ghi mốc của dòng a đã vào một lô thoả cond" (cond trên ba).
func anchoredOn(cond string) string {
	return `EXISTS (SELECT 1 FROM blockchain.anchor_record_link arl JOIN blockchain.blockchain_anchor ba ON ba.id = arl.anchor_id
		WHERE arl.record_type::text = ` + ledgerTypeExpr + ` AND arl.record_id::text = ` + ledgerIDExpr + ` AND ` + cond + `)`
}

// ledgerConds dựng điều kiện của hai bộ lọc network, anchor_status.
func (f AuditFilter) ledgerConds(a *sqlArgs) []string {
	var conds []string
	if f.Network != nil {
		conds = append(conds, anchoredOn("ba.network::text = "+a.add(string(*f.Network))))
	}
	if f.AnchorStatus != nil {
		primary := anchoredOn("ba.anchor_role = 'primary'")
		switch *f.AnchorStatus {
		case AnchorStatusPending:
			conds = append(conds, ledgerTypeExpr+" IS NOT NULL AND NOT "+primary)
		case AnchorStatusAnchored:
			conds = append(conds, primary)
		default:
			conds = append(conds, "false")
		}
	}
	return conds
}

// AuditEntry là một dòng audit_log trả cho cán bộ.
type AuditEntry struct {
	ID            string
	OccurredAt    time.Time
	Category      string
	ActionCode    string
	ActionLabel   string
	ActorKind     string
	ActorLabel    string
	ActorRoleCode *string
	TargetType    *string
	TargetID      *string
	TargetLabel   *string
	Result        string
	AdminUnitCode *string
	ClientIP      *string
	RequestID     *string
	IsSensitive   bool
	Details       json.RawMessage
	// LedgerRecordType, LedgerRecordID: bản ghi ghi mốc đi kèm, đọc từ cột (từ T2.3b) hoặc từ khoá
	// details.ledger_record của dòng ghi trước T2.3b (tương thích đọc).
	LedgerRecordType *string
	LedgerRecordID   *string
}

// auditSelect đọc các cột của AuditEntry; ledger_record lấy cột trước, khoá details sau.
const auditSelect = `SELECT a.id::text, a.occurred_at, a.category::text, a.action_code, a.action_label, a.actor_kind,
	a.actor_label, a.actor_role_code, a.target_type, a.target_id::text, a.target_label, a.result::text, a.admin_unit_code,
	host(a.client_ip), a.request_id, a.is_sensitive, a.details,
	COALESCE(a.ledger_record_type::text, a.details->'ledger_record'->>'record_type'),
	COALESCE(a.ledger_record_id::text, a.details->'ledger_record'->>'record_id')
	FROM blockchain.audit_log a`

func scanAudit(r pgx.Row) (AuditEntry, error) {
	var e AuditEntry
	var details []byte
	err := r.Scan(&e.ID, &e.OccurredAt, &e.Category, &e.ActionCode, &e.ActionLabel, &e.ActorKind, &e.ActorLabel,
		&e.ActorRoleCode, &e.TargetType, &e.TargetID, &e.TargetLabel, &e.Result, &e.AdminUnitCode, &e.ClientIP,
		&e.RequestID, &e.IsSensitive, &details, &e.LedgerRecordType, &e.LedgerRecordID)
	e.Details = details
	return e, err
}

// ListAudit trả tối đa f.Limit dòng theo (occurred_at, id) giảm dần và cờ còn trang sau.
func (s *Store) ListAudit(ctx context.Context, sc AuditScope, f AuditFilter) ([]AuditEntry, bool, error) {
	a := &sqlArgs{}
	conds := []string{sc.where(a)}
	if len(f.Categories) > 0 {
		conds = append(conds, "a.category::text = ANY("+a.add(f.Categories)+"::text[])")
	}
	if len(f.Results) > 0 {
		conds = append(conds, "a.result::text = ANY("+a.add(f.Results)+"::text[])")
	}
	for col, v := range map[string]*string{"a.action_code": f.ActionCode, "a.target_type": f.TargetType} {
		if v != nil {
			conds = append(conds, col+" = "+a.add(*v))
		}
	}
	if f.ActorOfficerID != nil {
		conds = append(conds, "a.actor_officer_id = "+a.add(*f.ActorOfficerID)+"::uuid")
	}
	if f.TargetID != nil {
		conds = append(conds, "a.target_id = "+a.add(*f.TargetID)+"::uuid")
	}
	if f.TargetLabel != nil {
		conds = append(conds, "lower(a.target_label) = lower("+a.add(*f.TargetLabel)+")")
	}
	if f.ActorKind != nil {
		conds = append(conds, "a.actor_kind = "+a.add(*f.ActorKind))
	}
	if f.ClientIP != nil {
		conds = append(conds, "a.client_ip <<= "+a.add(*f.ClientIP)+"::inet")
	}
	if f.From != nil {
		conds = append(conds, "a.occurred_at >= "+a.add(*f.From))
	}
	if f.To != nil {
		conds = append(conds, "a.occurred_at < "+a.add(*f.To))
	}
	conds = append(conds, f.ledgerConds(a)...)
	if f.After != nil {
		conds = append(conds, "(a.occurred_at, a.id) < ("+a.add(f.After.OccurredAt)+", "+a.add(f.After.ID)+"::uuid)")
	}
	q := auditSelect + " WHERE " + strings.Join(conds, " AND ") +
		" ORDER BY a.occurred_at DESC, a.id DESC LIMIT " + a.add(f.Limit+1)
	rows, err := s.read.Query(ctx, q, a.vals...)
	if err != nil {
		return nil, false, fmt.Errorf("đọc nhật ký kiểm toán: %w", err)
	}
	defer rows.Close()
	var out []AuditEntry
	for rows.Next() {
		e, err := scanAudit(rows)
		if err != nil {
			return nil, false, err
		}
		out = append(out, e)
	}
	if err := rows.Err(); err != nil {
		return nil, false, err
	}
	more := len(out) > f.Limit
	if more {
		out = out[:f.Limit]
	}
	return out, more, nil
}

// GetAudit trả một dòng audit_log trong phạm vi; ErrNotFound khi không có hoặc ngoài phạm vi.
func (s *Store) GetAudit(ctx context.Context, sc AuditScope, id string) (AuditEntry, error) {
	a := &sqlArgs{}
	where := sc.where(a)
	q := auditSelect + " WHERE a.id = " + a.add(id) + "::uuid AND " + where + " ORDER BY a.occurred_at LIMIT 1"
	e, err := scanAudit(s.read.QueryRow(ctx, q, a.vals...))
	if errors.Is(err, pgx.ErrNoRows) {
		return AuditEntry{}, ErrNotFound
	}
	if err != nil {
		return AuditEntry{}, fmt.Errorf("đọc bản ghi kiểm toán: %w", err)
	}
	return e, nil
}

// AuditCounts là số liệu một khoảng thời gian của audit_log trong phạm vi.
type AuditCounts struct {
	Events       int64
	FailedLogins int64
	Sensitive    int64
}

// CountAudit đếm dòng audit_log có occurred_at trong [from, to) trong phạm vi.
func (s *Store) CountAudit(ctx context.Context, sc AuditScope, from, to time.Time) (AuditCounts, error) {
	a := &sqlArgs{}
	where := sc.where(a)
	q := `SELECT count(*), count(*) FILTER (WHERE a.category = 'auth' AND a.result = 'failure'),
		count(*) FILTER (WHERE a.is_sensitive) FROM blockchain.audit_log a
		WHERE ` + where + ` AND a.occurred_at >= ` + a.add(from) + ` AND a.occurred_at < ` + a.add(to)
	var c AuditCounts
	if err := s.read.QueryRow(ctx, q, a.vals...).Scan(&c.Events, &c.FailedLogins, &c.Sensitive); err != nil {
		return AuditCounts{}, fmt.Errorf("đếm nhật ký kiểm toán: %w", err)
	}
	return c, nil
}

// AnchorDetail là một dòng blockchain_anchor đủ trường của AnchorRef (contracts/openapi/common.yaml),
// kèm vị trí của một bản ghi trong lô khi đọc qua anchor_record_link.
type AnchorDetail struct {
	Anchor
	BlockNumber    *int64
	SubmittedAt    *time.Time
	LastError      *string
	CrossCheckNote *string
	CrossCheckedAt *time.Time
	// Ba trường dưới chỉ có khi đọc theo bản ghi.
	RecordType   string
	RecordID     string
	LeafIndex    *int
	MerkleProof  json.RawMessage
	HashChainSeq *int64
}

const anchorDetailCols = `ba.id::text, ba.anchor_group_id::text, ba.anchor_mode::text, ba.network::text,
	ba.anchor_role::text, ba.status::text, ba.merkle_root, ba.event_count, ba.tx_hash, ba.chain_id, ba.retry_count,
	ba.updated_at, ba.created_at, ba.cross_check_status::text, ba.confirmed_at, ba.block_number, ba.submitted_at,
	ba.last_error, ba.cross_check_note, ba.cross_checked_at`

func anchorDetailDest(d *AnchorDetail, mode, network, role, status, cross *string) []any {
	return []any{&d.ID, &d.GroupID, mode, network, role, status, &d.MerkleRoot, &d.EventCount, &d.TxHash, &d.ChainID,
		&d.RetryCount, &d.UpdatedAt, &d.CreatedAt, cross, &d.ConfirmedAt, &d.BlockNumber, &d.SubmittedAt, &d.LastError,
		&d.CrossCheckNote, &d.CrossCheckedAt}
}

func setEnums(d *AnchorDetail, mode, network, role, status, cross string) {
	d.Mode, d.Network, d.Role, d.Status, d.CrossCheck = ledger.Mode(mode), ledger.Network(network),
		ledger.Role(role), ledger.Status(status), ledger.CrossCheck(cross)
}

// AnchorsOfRecords trả mọi lô chứa các bản ghi đã cho (mỗi lớp một dòng), theo thời điểm tạo lô.
func (s *Store) AnchorsOfRecords(ctx context.Context, keys []RecordKey) ([]AnchorDetail, error) {
	if len(keys) == 0 {
		return nil, nil
	}
	types := make([]string, len(keys))
	ids := make([]string, len(keys))
	for i, k := range keys {
		types[i], ids[i] = string(k.RecordType), k.RecordID
	}
	rows, err := s.read.Query(ctx, `SELECT `+anchorDetailCols+`, arl.record_type::text, arl.record_id::text,
		arl.leaf_index, arl.merkle_proof, arl.hash_chain_seq
		FROM blockchain.anchor_record_link arl JOIN blockchain.blockchain_anchor ba ON ba.id = arl.anchor_id
		WHERE (arl.record_type::text, arl.record_id::text) IN (SELECT * FROM unnest($1::text[], $2::text[]))
		ORDER BY ba.created_at, ba.network`, types, ids)
	if err != nil {
		return nil, fmt.Errorf("đọc lô của bản ghi: %w", err)
	}
	defer rows.Close()
	var out []AnchorDetail
	for rows.Next() {
		var d AnchorDetail
		var mode, network, role, status, cross string
		var proof []byte
		dest := append(anchorDetailDest(&d, &mode, &network, &role, &status, &cross),
			&d.RecordType, &d.RecordID, &d.LeafIndex, &proof, &d.HashChainSeq)
		if err := rows.Scan(dest...); err != nil {
			return nil, err
		}
		setEnums(&d, mode, network, role, status, cross)
		d.MerkleProof = proof
		out = append(out, d)
	}
	return out, rows.Err()
}

// ListAnchors trả một trang lô ghi mốc (mới trước), lọc theo lớp khi network khác nil, kèm tổng số.
func (s *Store) ListAnchors(ctx context.Context, network *ledger.Network, page, size int) ([]AnchorDetail, int, error) {
	var filter any
	if network != nil {
		filter = string(*network)
	}
	var total int
	if err := s.read.QueryRow(ctx, `SELECT count(*) FROM blockchain.blockchain_anchor
		WHERE $1::text IS NULL OR network::text = $1::text`, filter).Scan(&total); err != nil {
		return nil, 0, fmt.Errorf("đếm lô ghi mốc: %w", err)
	}
	rows, err := s.read.Query(ctx, `SELECT `+anchorDetailCols+` FROM blockchain.blockchain_anchor ba
		WHERE $1::text IS NULL OR ba.network::text = $1::text
		ORDER BY ba.created_at DESC, ba.id DESC LIMIT $2 OFFSET $3`, filter, size, (page-1)*size)
	if err != nil {
		return nil, 0, fmt.Errorf("đọc lô ghi mốc: %w", err)
	}
	defer rows.Close()
	var out []AnchorDetail
	for rows.Next() {
		var d AnchorDetail
		var mode, nw, role, status, cross string
		if err := rows.Scan(anchorDetailDest(&d, &mode, &nw, &role, &status, &cross)...); err != nil {
			return nil, 0, err
		}
		setEnums(&d, mode, nw, role, status, cross)
		out = append(out, d)
	}
	return out, total, rows.Err()
}

// LayerStats là tình trạng ghi mốc của một lớp.
type LayerStats struct {
	// PendingRecords là số bản ghi trong các lô chưa xác nhận của lớp.
	PendingRecords int64
	OldestPending  *time.Time
	LastAnchored   *time.Time
	// ChainID là chain_id của lô mới nhất có giá trị này (null với local_hash_chain).
	ChainID *string
}

// UnbatchedStats là hàng chờ chưa vào lô nào (chung cho mọi lớp đang ghi).
type UnbatchedStats struct {
	Records int64
	Oldest  *time.Time
}

// LedgerStats trả tình trạng từng lớp có lô và hàng chờ chưa vào lô.
func (s *Store) LedgerStats(ctx context.Context) (map[ledger.Network]LayerStats, UnbatchedStats, error) {
	rows, err := s.read.Query(ctx, `SELECT network::text,
		COALESCE(sum(event_count) FILTER (WHERE status <> 'confirmed'), 0),
		min(created_at) FILTER (WHERE status <> 'confirmed'), max(confirmed_at),
		(array_agg(chain_id ORDER BY created_at DESC) FILTER (WHERE chain_id IS NOT NULL))[1]
		FROM blockchain.blockchain_anchor GROUP BY network`)
	if err != nil {
		return nil, UnbatchedStats{}, fmt.Errorf("đọc tình trạng lớp sổ cái: %w", err)
	}
	defer rows.Close()
	out := map[ledger.Network]LayerStats{}
	for rows.Next() {
		var n string
		var st LayerStats
		if err := rows.Scan(&n, &st.PendingRecords, &st.OldestPending, &st.LastAnchored, &st.ChainID); err != nil {
			return nil, UnbatchedStats{}, err
		}
		out[ledger.Network(n)] = st
	}
	if err := rows.Err(); err != nil {
		return nil, UnbatchedStats{}, err
	}
	var ub UnbatchedStats
	err = s.read.QueryRow(ctx, `SELECT count(*), min(thc.created_at) FROM blockchain.transaction_hash_chain thc
		WHERE NOT EXISTS (SELECT 1 FROM blockchain.anchor_record_link arl
		                  WHERE arl.record_type = thc.record_type AND arl.record_id = thc.record_id)`).Scan(&ub.Records, &ub.Oldest)
	if err != nil {
		return nil, UnbatchedStats{}, fmt.Errorf("đọc hàng chờ gom lô: %w", err)
	}
	return out, ub, nil
}
