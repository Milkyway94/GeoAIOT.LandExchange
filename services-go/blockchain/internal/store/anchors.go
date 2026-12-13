package store

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

// BuildBatch gom tối đa maxRecords mắt chuỗi chưa thuộc lô nào (theo seq tăng dần) thành một lô
// batch trên mọi lớp. Trả số bản ghi đã gom; 0 khi không có gì hoặc bản sao khác đang gom.
// Hàng chờ batch lấy từ transaction_hash_chain đối chiếu anchor_record_link (db/blockchain V001).
func (s *Store) BuildBatch(ctx context.Context, maxRecords int, layers []ledger.Layer) (int, error) {
	n := 0
	err := s.tx(ctx, func(t pgx.Tx) error {
		var got bool
		if err := t.QueryRow(ctx, `SELECT pg_try_advisory_xact_lock($1)`, int64(batchLockKey)).Scan(&got); err != nil {
			return fmt.Errorf("khoá gom lô: %w", err)
		}
		if !got {
			return nil
		}
		rows, err := t.Query(ctx, `SELECT thc.seq, thc.record_type::text, thc.record_id::text, thc.record_hash, thc.occurred_at
			FROM blockchain.transaction_hash_chain thc
			WHERE NOT EXISTS (SELECT 1 FROM blockchain.anchor_record_link arl
			                  WHERE arl.record_type = thc.record_type AND arl.record_id = thc.record_id)
			ORDER BY thc.seq LIMIT $1`, maxRecords)
		if err != nil {
			return fmt.Errorf("đọc hàng chờ gom lô: %w", err)
		}
		var leaves []ledger.Leaf
		var from, to time.Time
		for rows.Next() {
			var l ledger.Leaf
			var rt string
			var at time.Time
			if err := rows.Scan(&l.Seq, &rt, &l.RecordID, &l.RecordHash, &at); err != nil {
				rows.Close()
				return err
			}
			l.RecordType = ledger.RecordType(rt)
			if len(leaves) == 0 || at.Before(from) {
				from = at
			}
			if len(leaves) == 0 || at.After(to) {
				to = at
			}
			leaves = append(leaves, l)
		}
		rows.Close()
		if err := rows.Err(); err != nil {
			return err
		}
		if len(leaves) == 0 {
			return nil
		}
		// Dấu thời gian mức lô không lấy trong giao dịch giữ khoá gom lô: TSA chậm hay ngừng không được
		// chặn việc đóng lô. Tác vụ StampGroups của worker đóng dấu merkle_root sau khi lô đã tạo.
		if _, err := createGroup(ctx, t, ledger.ModeBatch, leaves, from, to, layers, nil); err != nil {
			return err
		}
		n = len(leaves)
		return nil
	})
	return n, err
}

// GroupRoot là một lô logic chưa có dấu thời gian TSA mức lô.
type GroupRoot struct {
	GroupID    string
	MerkleRoot []byte
}

// UnstampedGroups trả các lô logic chưa đóng dấu thời gian mức lô, lô cũ trước.
func (s *Store) UnstampedGroups(ctx context.Context, limit int) ([]GroupRoot, error) {
	rows, err := s.pool.Query(ctx, `SELECT anchor_group_id::text, merkle_root FROM blockchain.blockchain_anchor
		WHERE tsa_token IS NULL GROUP BY anchor_group_id, merkle_root ORDER BY min(created_at) LIMIT $1`, limit)
	if err != nil {
		return nil, fmt.Errorf("đọc lô chưa đóng dấu thời gian: %w", err)
	}
	defer rows.Close()
	var out []GroupRoot
	for rows.Next() {
		var g GroupRoot
		if err := rows.Scan(&g.GroupID, &g.MerkleRoot); err != nil {
			return nil, err
		}
		out = append(out, g)
	}
	return out, rows.Err()
}

// StampGroup ghi dấu thời gian RFC 3161 của merkle_root vào mọi dòng của lô logic chưa có dấu
// (chỉ đặt một lần: dòng đã có tsa_token không bị ghi đè). Trả số dòng đã ghi.
func (s *Store) StampGroup(ctx context.Context, g GroupRoot, st tsa.Stamp) (int, error) {
	tag, err := s.pool.Exec(ctx, `UPDATE blockchain.blockchain_anchor SET tsa_token = $3, tsa_authority = $4,
		tsa_timestamp = $5, version = version + 1
		WHERE anchor_group_id = $1 AND merkle_root = $2 AND tsa_token IS NULL`,
		g.GroupID, g.MerkleRoot, st.Token, st.Authority, st.Time)
	if err != nil {
		return 0, fmt.Errorf("ghi dấu thời gian mức lô: %w", err)
	}
	return int(tag.RowsAffected()), nil
}

// AnchorStamp là dấu thời gian mức lô đã lưu của một dòng blockchain_anchor.
type AnchorStamp struct {
	AnchorID   string
	MerkleRoot []byte
	Token      []byte
}

// WalkAnchorStamps duyệt mọi dòng blockchain_anchor theo thứ tự tạo, từng trang pageSize dòng.
func (s *Store) WalkAnchorStamps(ctx context.Context, pageSize int, fn func(AnchorStamp) error) (int, error) {
	n := 0
	var afterAt time.Time
	afterID := ""
	for {
		rows, err := s.read.Query(ctx, `SELECT id::text, merkle_root, tsa_token, created_at FROM blockchain.blockchain_anchor
			WHERE (created_at, id::text) > ($1, $2) ORDER BY created_at, id::text LIMIT $3`, afterAt, afterID, pageSize)
		if err != nil {
			return n, err
		}
		page := 0
		for rows.Next() {
			var a AnchorStamp
			if err := rows.Scan(&a.AnchorID, &a.MerkleRoot, &a.Token, &afterAt); err != nil {
				rows.Close()
				return n, err
			}
			afterID = a.AnchorID
			if err := fn(a); err != nil {
				rows.Close()
				return n, err
			}
			page++
			n++
		}
		rows.Close()
		if err := rows.Err(); err != nil {
			return n, err
		}
		if page < pageSize {
			return n, nil
		}
	}
}

// Anchor là một dòng blockchain_anchor cần gửi hoặc đối chiếu.
type Anchor struct {
	ID          string
	GroupID     string
	Mode        ledger.Mode
	Network     ledger.Network
	Role        ledger.Role
	Status      ledger.Status
	MerkleRoot  []byte
	EventCount  int
	TxHash      *string
	ChainID     *string
	RetryCount  int
	UpdatedAt   time.Time
	CreatedAt   time.Time
	CrossCheck  ledger.CrossCheck
	ConfirmedAt *time.Time
	// Stamped cho biết lô đã có dấu thời gian TSA mức lô (tsa_token khác NULL).
	Stamped bool
}

const anchorCols = `id::text, anchor_group_id::text, anchor_mode::text, network::text, anchor_role::text, status::text,
	merkle_root, event_count, tx_hash, chain_id, retry_count, updated_at, created_at, cross_check_status::text, confirmed_at,
	tsa_token IS NOT NULL`

func scanAnchor(r pgx.Row) (Anchor, error) {
	var a Anchor
	var mode, network, role, status, cross string
	err := r.Scan(&a.ID, &a.GroupID, &mode, &network, &role, &status, &a.MerkleRoot, &a.EventCount, &a.TxHash,
		&a.ChainID, &a.RetryCount, &a.UpdatedAt, &a.CreatedAt, &cross, &a.ConfirmedAt, &a.Stamped)
	a.Mode, a.Network, a.Role, a.Status, a.CrossCheck = ledger.Mode(mode), ledger.Network(network),
		ledger.Role(role), ledger.Status(status), ledger.CrossCheck(cross)
	return a, err
}

func collectAnchors(rows pgx.Rows, err error) ([]Anchor, error) {
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []Anchor
	for rows.Next() {
		a, err := scanAnchor(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, a)
	}
	return out, rows.Err()
}

// UnconfirmedAnchors trả các lô chưa xác nhận của một lớp, theo thứ tự tạo (thứ tự quyết định,
// docs/09 mục 9.6 "Xử lý khi sổ cái không khả dụng" điểm 6).
func (s *Store) UnconfirmedAnchors(ctx context.Context, network ledger.Network, limit int) ([]Anchor, error) {
	return collectAnchors(s.pool.Query(ctx, `SELECT `+anchorCols+` FROM blockchain.blockchain_anchor
		WHERE status <> 'confirmed' AND network = $1 ORDER BY created_at, id LIMIT $2`, string(network), limit))
}

// PendingCrossChecks trả lô secondary đã xác nhận mà chưa đối chiếu.
func (s *Store) PendingCrossChecks(ctx context.Context, limit int) ([]Anchor, error) {
	return collectAnchors(s.pool.Query(ctx, `SELECT `+anchorCols+` FROM blockchain.blockchain_anchor
		WHERE anchor_role = 'secondary' AND status = 'confirmed' AND cross_check_status = 'pending'
		ORDER BY created_at LIMIT $1`, limit))
}

// GroupPrimary trả dòng primary của một lô logic.
func (s *Store) GroupPrimary(ctx context.Context, groupID string) (Anchor, error) {
	return scanAnchor(s.read.QueryRow(ctx, `SELECT `+anchorCols+` FROM blockchain.blockchain_anchor
		WHERE anchor_group_id = $1 AND anchor_role = 'primary'`, groupID))
}

// AnchorByID trả một lô.
func (s *Store) AnchorByID(ctx context.Context, id string) (Anchor, error) {
	return scanAnchor(s.read.QueryRow(ctx, `SELECT `+anchorCols+` FROM blockchain.blockchain_anchor WHERE id = $1`, id))
}

// BatchOf dựng ledger.Batch của một lô từ anchor_record_link (lá theo thứ tự leaf_index, tức seq).
func (s *Store) BatchOf(ctx context.Context, a Anchor) (ledger.Batch, error) {
	rows, err := s.read.Query(ctx, `SELECT hash_chain_seq, record_type::text, record_id::text, record_hash
		FROM blockchain.anchor_record_link WHERE anchor_id = $1 ORDER BY leaf_index NULLS FIRST, hash_chain_seq`, a.ID)
	if err != nil {
		return ledger.Batch{}, err
	}
	defer rows.Close()
	b := ledger.Batch{AnchorID: a.ID, GroupID: a.GroupID, Mode: a.Mode, MerkleRoot: a.MerkleRoot, TxHash: a.TxHash, ChainID: a.ChainID}
	for rows.Next() {
		var l ledger.Leaf
		var seq *int64
		var rt string
		if err := rows.Scan(&seq, &rt, &l.RecordID, &l.RecordHash); err != nil {
			return ledger.Batch{}, err
		}
		if seq != nil {
			l.Seq = *seq
		}
		l.RecordType = ledger.RecordType(rt)
		b.Leaves = append(b.Leaves, l)
	}
	return b, rows.Err()
}

// maxLastErrorLen giới hạn độ dài last_error.
const maxLastErrorLen = 500

func clip(s string) string {
	if len(s) > maxLastErrorLen {
		return s[:maxLastErrorLen]
	}
	return s
}

// MarkReceipt ghi kết quả gửi: submitted hoặc confirmed. Khi confirmed, gán mã xác minh cho bản ghi
// của lô (chỉ lô primary) và phát audit.anchor_confirmed qua outbox trong cùng giao dịch. Chỉ ghi các giá trị lớp sổ cái thật sự trả về.
func (s *Store) MarkReceipt(ctx context.Context, a Anchor, r ledger.Receipt, now time.Time) error {
	return s.tx(ctx, func(t pgx.Tx) error {
		if r.Status == ledger.StatusConfirmed && a.Network == ledger.NetworkLocalHashChain {
			if err := requireBatchStamp(ctx, t, a.ID); err != nil {
				return err
			}
		}
		at := now
		if !r.At.IsZero() {
			at = r.At
		}
		var confirmedAt *time.Time
		if r.Status == ledger.StatusConfirmed {
			confirmedAt = &at
		}
		tag, err := t.Exec(ctx, `UPDATE blockchain.blockchain_anchor SET status = $2,
			tx_hash = COALESCE($3, tx_hash), block_number = COALESCE($4, block_number), chain_id = COALESCE($5, chain_id),
			submitted_at = COALESCE(submitted_at, $6), confirmed_at = $7, last_error = NULL, version = version + 1
			WHERE id = $1 AND status <> 'confirmed'`,
			a.ID, string(r.Status), r.TxHash, r.BlockNumber, r.ChainID, at, confirmedAt)
		if err != nil {
			return fmt.Errorf("ghi kết quả ghi mốc: %w", err)
		}
		if tag.RowsAffected() == 0 || r.Status != ledger.StatusConfirmed {
			return nil
		}
		// QT-VC9: lô primary vừa confirmed thì gán mã xác minh ngay trong cùng giao dịch (lô secondary,
		// archive không gán gì). Gán lỗi thì cả việc ghi xác nhận rollback, lô được gửi lại lượt sau.
		if _, err := assignCodes(ctx, t, a.ID, s.generator()); err != nil {
			return err
		}
		payload, err := json.Marshal(map[string]any{"anchor_id": a.ID, "network": string(a.Network),
			"tx_hash": r.TxHash, "block_number": r.BlockNumber, "event_count": a.EventCount})
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, systemEvent("audit.anchor_confirmed", "blockchain_anchor", a.ID, now, payload))
	})
}

// ErrBatchUnstamped báo lô local_hash_chain chưa có dấu thời gian TSA mức lô nên chưa được xác nhận.
var ErrBatchUnstamped = errors.New("lô local_hash_chain chưa có dấu thời gian TSA mức lô, chưa được xác nhận")

// requireBatchStamp chặn xác nhận lô local_hash_chain chưa có tsa_token (docs/05 mục 5.17 dòng "TSA
// không phản hồi — mắt chuỗi băm nội bộ", docs/04 mục 3.13a, task T2.C11): mắt chuỗi ghi khi TSA ngừng
// không có dấu riêng, dấu mức lô là bằng chứng thời gian duy nhất của nó, nên không có dấu lô thì không
// có xác nhận và không có mã xác minh. Khoá dòng để kiểm và ghi xác nhận trong cùng giao dịch.
func requireBatchStamp(ctx context.Context, t pgx.Tx, anchorID string) error {
	var stamped bool
	err := t.QueryRow(ctx, `SELECT tsa_token IS NOT NULL FROM blockchain.blockchain_anchor WHERE id = $1 FOR UPDATE`,
		anchorID).Scan(&stamped)
	if err != nil {
		return fmt.Errorf("đọc dấu thời gian mức lô: %w", err)
	}
	if !stamped {
		return ErrBatchUnstamped
	}
	return nil
}

// MarkFailure ghi một lần gửi lỗi: tăng retry_count, ghi last_error. Lỗi không thử lại được thì
// chuyển failed và phát audit.anchor_failed (một lần, khi chuyển trạng thái). Lô failed vẫn tiếp
// tục được thử lại theo giãn cách: tác vụ ghi mốc không bao giờ bị bỏ, chỉ hoãn (docs/09 mục 9.6).
func (s *Store) MarkFailure(ctx context.Context, a Anchor, cause error, permanent bool, now time.Time) error {
	return s.tx(ctx, func(t pgx.Tx) error {
		next := a.Status
		if permanent {
			next = ledger.StatusFailed
		}
		var retries int
		err := t.QueryRow(ctx, `UPDATE blockchain.blockchain_anchor SET status = $2, retry_count = LEAST(retry_count + 1, 32767),
			last_error = $3, version = version + 1 WHERE id = $1 AND status <> 'confirmed' RETURNING retry_count`,
			a.ID, string(next), clip(cause.Error())).Scan(&retries)
		if err == pgx.ErrNoRows {
			return nil
		}
		if err != nil {
			return fmt.Errorf("ghi lỗi ghi mốc: %w", err)
		}
		if next != ledger.StatusFailed || a.Status == ledger.StatusFailed {
			return nil
		}
		payload, err := json.Marshal(map[string]any{"anchor_id": a.ID, "network": string(a.Network),
			"last_error": clip(cause.Error()), "retry_count": retries})
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, systemEvent("audit.anchor_failed", "blockchain_anchor", a.ID, now, payload))
	})
}

// MarkCrossCheck ghi kết quả đối chiếu lô secondary với lô primary.
func (s *Store) MarkCrossCheck(ctx context.Context, anchorID string, result ledger.CrossCheck, note string, now time.Time) error {
	_, err := s.pool.Exec(ctx, `UPDATE blockchain.blockchain_anchor SET cross_check_status = $2, cross_checked_at = $3,
		cross_check_note = $4, version = version + 1 WHERE id = $1 AND anchor_role = 'secondary'`,
		anchorID, string(result), now, clip(note))
	return err
}

// LayerBacklog là số lô chưa xác nhận của một lớp và thời điểm lô cũ nhất.
type LayerBacklog struct {
	Pending      int
	OldestAt     *time.Time
	LastAnchored *time.Time
}

// Backlog trả tồn đọng theo lớp.
func (s *Store) Backlog(ctx context.Context) (map[ledger.Network]LayerBacklog, error) {
	rows, err := s.read.Query(ctx, `SELECT network::text,
		count(*) FILTER (WHERE status <> 'confirmed'), min(created_at) FILTER (WHERE status <> 'confirmed'),
		max(confirmed_at) FROM blockchain.blockchain_anchor GROUP BY network`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	out := map[ledger.Network]LayerBacklog{}
	for rows.Next() {
		var n string
		var b LayerBacklog
		if err := rows.Scan(&n, &b.Pending, &b.OldestAt, &b.LastAnchored); err != nil {
			return nil, err
		}
		out[ledger.Network(n)] = b
	}
	return out, rows.Err()
}
