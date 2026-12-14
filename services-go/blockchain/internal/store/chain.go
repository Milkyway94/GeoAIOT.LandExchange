package store

import (
	"bytes"
	"context"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/chain"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/merkle"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

// ErrHashConflict báo cùng (record_type, record_id) đã nối chuỗi với record_hash khác.
var ErrHashConflict = errors.New("bản ghi đã ghi mốc với mã băm khác")

// ChainEntry là một bản ghi cần nối vào transaction_hash_chain. Chỉ có mã băm và tham chiếu, không
// có nội dung hồ sơ (QT-LG6).
type ChainEntry struct {
	RecordType   ledger.RecordType
	RecordID     string
	SourceTable  string
	RecordHash   []byte
	CanonVersion int
	DecidedByRef *string
	OccurredAt   time.Time
	// TSA là dấu thời gian RFC 3161 của RecordHash, lấy trước giao dịch.
	TSA *tsa.Stamp
}

// ChainRow là mắt chuỗi đã có của một bản ghi.
type ChainRow struct {
	Seq        int64
	RecordHash []byte
	QueuedAt   time.Time
}

type querier interface {
	QueryRow(ctx context.Context, sql string, args ...any) pgx.Row
	Query(ctx context.Context, sql string, args ...any) (pgx.Rows, error)
}

func findChain(ctx context.Context, q querier, rt ledger.RecordType, id string) (*ChainRow, error) {
	var r ChainRow
	err := q.QueryRow(ctx, `SELECT seq, record_hash, created_at FROM blockchain.transaction_hash_chain
		WHERE record_type = $1 AND record_id = $2 ORDER BY seq LIMIT 1`, string(rt), id).
		Scan(&r.Seq, &r.RecordHash, &r.QueuedAt)
	if errors.Is(err, pgx.ErrNoRows) {
		return nil, nil
	}
	if err != nil {
		return nil, fmt.Errorf("đọc chuỗi băm: %w", err)
	}
	return &r, nil
}

// FindChain trả mắt chuỗi của bản ghi, nil khi chưa nối.
func (s *Store) FindChain(ctx context.Context, rt ledger.RecordType, id string) (*ChainRow, error) {
	return findChain(ctx, s.pool, rt, id)
}

func insertChain(ctx context.Context, t pgx.Tx, e ChainEntry) (ChainRow, error) {
	var token []byte
	var authority *string
	var stampAt *time.Time
	if e.TSA != nil {
		token, authority, stampAt = e.TSA.Token, &e.TSA.Authority, &e.TSA.Time
	}
	// prev_chain_hash, chain_hash: trigger trg_thc_chain_link tính, giá trị gửi lên bị ghi đè.
	// CẦN CHỐT: T2.3-PKI-SIGNER — pki_signature để rỗng: sự kiện audit.entry_recorded và
	// SubmitAnchorRecord không mang chữ ký, tài liệu chưa nêu ai ký mắt chuỗi bằng chứng thư nào.
	var r ChainRow
	err := t.QueryRow(ctx, `INSERT INTO blockchain.transaction_hash_chain
		(record_type, record_id, source_table, record_hash, prev_chain_hash, chain_hash,
		 canonicalization_version, decided_by_ref, occurred_at, tsa_token, tsa_authority, tsa_timestamp)
		VALUES ($1, $2, $3, $4, $5, $5, $6, $7, $8, $9, $10, $11)
		RETURNING seq, record_hash, created_at`,
		string(e.RecordType), e.RecordID, e.SourceTable, e.RecordHash, chain.Genesis, e.CanonVersion,
		e.DecidedByRef, e.OccurredAt, token, authority, stampAt).Scan(&r.Seq, &r.RecordHash, &r.QueuedAt)
	if err != nil {
		return ChainRow{}, fmt.Errorf("nối chuỗi băm: %w", err)
	}
	return r, nil
}

// ensureRecord nối bản ghi vào chuỗi nếu chưa có (giao dịch t đã lấy chainLockKey), rồi với
// anchor_mode immediate tạo ngay lô một bản ghi trên mọi lớp nếu bản ghi chưa thuộc lô nào.
// Trả mắt chuỗi, cờ "vừa nối" và mã lô primary của bản ghi (nếu có).
func ensureRecord(ctx context.Context, t pgx.Tx, e ChainEntry, mode ledger.Mode, layers []ledger.Layer) (ChainRow, bool, *string, error) {
	row, err := findChain(ctx, t, e.RecordType, e.RecordID)
	if err != nil {
		return ChainRow{}, false, nil, err
	}
	created := false
	if row != nil {
		if !bytes.Equal(row.RecordHash, e.RecordHash) {
			return *row, false, nil, ErrHashConflict
		}
	} else {
		r, err := insertChain(ctx, t, e)
		if err != nil {
			return ChainRow{}, false, nil, err
		}
		row, created = &r, true
	}
	primary, err := primaryAnchorOf(ctx, t, e.RecordType, e.RecordID)
	if err != nil {
		return ChainRow{}, false, nil, err
	}
	if primary == nil && mode == ledger.ModeImmediate {
		leaf := ledger.Leaf{Seq: row.Seq, RecordType: e.RecordType, RecordID: e.RecordID, RecordHash: row.RecordHash}
		// Lô một bản ghi: merkle_root = record_hash (docs/09 mục 9.6), nên dấu thời gian của mắt chuỗi
		// cũng là dấu thời gian mức lô. Không có (bản ghi đã nối từ trước) thì tác vụ đóng dấu lô bổ sung.
		id, err := createGroup(ctx, t, ledger.ModeImmediate, []ledger.Leaf{leaf}, e.OccurredAt, e.OccurredAt, layers, e.TSA)
		if err != nil {
			return ChainRow{}, false, nil, err
		}
		primary = &id
	}
	return *row, created, primary, nil
}

func primaryAnchorOf(ctx context.Context, q querier, rt ledger.RecordType, id string) (*string, error) {
	var anchorID string
	err := q.QueryRow(ctx, `SELECT p.id::text FROM blockchain.anchor_record_link arl
		JOIN blockchain.blockchain_anchor g ON g.id = arl.anchor_id
		JOIN blockchain.blockchain_anchor p ON p.anchor_group_id = g.anchor_group_id AND p.anchor_role = 'primary'
		WHERE arl.record_type = $1 AND arl.record_id = $2 ORDER BY p.created_at LIMIT 1`, string(rt), id).Scan(&anchorID)
	if errors.Is(err, pgx.ErrNoRows) {
		return nil, nil
	}
	if err != nil {
		return nil, fmt.Errorf("đọc lô primary: %w", err)
	}
	return &anchorID, nil
}

// proofJSON đổi đường dẫn Merkle thành mảng chuỗi hex (OpenAPI AnchorProofEntry.merkle_proof).
func proofJSON(p [][]byte) ([]byte, error) {
	out := make([]string, len(p))
	for i, h := range p {
		out[i] = hex.EncodeToString(h)
	}
	return json.Marshal(out)
}

// createGroup tạo một lô logic: một dòng blockchain_anchor cho mỗi lớp (cùng anchor_group_id, cùng
// merkle_root, đúng một primary) và một dòng anchor_record_link cho mỗi bản ghi trên mỗi lớp.
// Trả id của dòng primary. stamp (có thể nil) là dấu thời gian RFC 3161 đã kiểm trên đúng merkle_root
// của lô; dùng cho mọi dòng của lô (tsa_token, tsa_authority, tsa_timestamp, db/blockchain V003).
func createGroup(ctx context.Context, t pgx.Tx, mode ledger.Mode, leaves []ledger.Leaf, from, to time.Time,
	layers []ledger.Layer, stamp *tsa.Stamp) (string, error) {
	hashes := make([][]byte, len(leaves))
	for i, l := range leaves {
		hashes[i] = l.RecordHash
	}
	root, err := merkle.Root(hashes)
	if err != nil {
		return "", err
	}
	proofs := make([][]byte, len(leaves))
	for i := range leaves {
		p, err := merkle.Proof(hashes, i)
		if err != nil {
			return "", err
		}
		if proofs[i], err = proofJSON(p); err != nil {
			return "", err
		}
	}
	if stamp != nil && len(leaves) != 1 {
		return "", errors.New("dấu thời gian lúc tạo lô chỉ dùng cho lô một bản ghi")
	}
	var token []byte
	var authority *string
	var stampAt *time.Time
	if stamp != nil {
		token, authority, stampAt = stamp.Token, &stamp.Authority, &stamp.Time
	}
	var groupID *string
	var primaryID string
	for _, layer := range layers {
		cross := ledger.CrossNotApplicable
		if layer.Role == ledger.RoleSecondary {
			cross = ledger.CrossPending
		}
		var id, gid string
		err := t.QueryRow(ctx, `INSERT INTO blockchain.blockchain_anchor
			(anchor_group_id, anchor_mode, network, anchor_role, merkle_root, event_count, window_from, window_to,
			 status, cross_check_status, tsa_token, tsa_authority, tsa_timestamp)
			VALUES (COALESCE($1::uuid, gen_random_uuid()), $2, $3, $4, $5, $6, $7, $8, 'pending', $9, $10, $11, $12)
			RETURNING id::text, anchor_group_id::text`,
			groupID, string(mode), string(layer.Network), string(layer.Role), root, len(leaves), from, to,
			string(cross), token, authority, stampAt).Scan(&id, &gid)
		if err != nil {
			return "", fmt.Errorf("tạo lô ghi mốc %s: %w", layer.Network, err)
		}
		groupID = &gid
		if layer.Role == ledger.RolePrimary {
			primaryID = id
		}
		for i, l := range leaves {
			var idx *int
			if len(leaves) > 1 {
				v := i
				idx = &v
			}
			if _, err := t.Exec(ctx, `INSERT INTO blockchain.anchor_record_link
				(anchor_id, record_type, record_id, record_hash, hash_chain_seq, leaf_index, merkle_proof)
				VALUES ($1, $2, $3, $4, $5, $6, $7)`,
				id, string(l.RecordType), l.RecordID, l.RecordHash, l.Seq, idx, proofs[i]); err != nil {
				return "", fmt.Errorf("liên kết bản ghi với lô: %w", err)
			}
		}
	}
	if primaryID == "" {
		return "", errors.New("lô ghi mốc phải có đúng một lớp primary")
	}
	return primaryID, nil
}

// SubmitResult là kết quả nhận một bản ghi qua gRPC.
type SubmitResult struct {
	Row     ChainRow
	Created bool
}

// SubmitRecord nối bản ghi vào chuỗi (idempotent theo record_type, record_id) trong một giao dịch.
func (s *Store) SubmitRecord(ctx context.Context, e ChainEntry, mode ledger.Mode, layers []ledger.Layer) (SubmitResult, error) {
	var res SubmitResult
	err := s.tx(ctx, func(t pgx.Tx) error {
		if err := lockChain(ctx, t); err != nil {
			return err
		}
		row, created, _, err := ensureRecord(ctx, t, e, mode, layers)
		if err != nil {
			return err
		}
		res = SubmitResult{Row: row, Created: created}
		return nil
	})
	return res, err
}

// LinksWithPrev hiện thực ledger.ChainReader.
func (s *Store) LinksWithPrev(ctx context.Context, seqs []int64) (map[int64]chain.Link, map[int64][]byte, error) {
	rows, err := s.pool.Query(ctx, `SELECT t.seq, t.record_hash, t.prev_chain_hash, t.chain_hash,
		(SELECT p.chain_hash FROM blockchain.transaction_hash_chain p WHERE p.seq < t.seq ORDER BY p.seq DESC LIMIT 1)
		FROM blockchain.transaction_hash_chain t WHERE t.seq = ANY($1)`, seqs)
	if err != nil {
		return nil, nil, err
	}
	defer rows.Close()
	links := map[int64]chain.Link{}
	prev := map[int64][]byte{}
	for rows.Next() {
		var l chain.Link
		var p []byte
		if err := rows.Scan(&l.Seq, &l.RecordHash, &l.PrevChainHash, &l.ChainHash, &p); err != nil {
			return nil, nil, err
		}
		links[l.Seq] = l
		prev[l.Seq] = p
	}
	return links, prev, rows.Err()
}

// StoredStamp là dấu thời gian đã lưu của một mắt chuỗi.
type StoredStamp struct {
	Seq        int64
	RecordHash []byte
	Token      []byte
}

// WalkChain duyệt toàn chuỗi theo seq tăng dần, từng trang pageSize mắt. fn nhận mắt và
// chain_hash của mắt liền trước (nil với mắt đầu chuỗi).
func (s *Store) WalkChain(ctx context.Context, pageSize int, fn func(l chain.Link, prev []byte, stamp StoredStamp) error) (int, error) {
	var after int64 = -1 << 62
	var prev []byte
	n := 0
	for {
		rows, err := s.read.Query(ctx, `SELECT seq, record_hash, prev_chain_hash, chain_hash, tsa_token
			FROM blockchain.transaction_hash_chain WHERE seq > $1 ORDER BY seq LIMIT $2`, after, pageSize)
		if err != nil {
			return n, err
		}
		page := 0
		for rows.Next() {
			var l chain.Link
			var tok []byte
			if err := rows.Scan(&l.Seq, &l.RecordHash, &l.PrevChainHash, &l.ChainHash, &tok); err != nil {
				rows.Close()
				return n, err
			}
			if err := fn(l, prev, StoredStamp{Seq: l.Seq, RecordHash: l.RecordHash, Token: tok}); err != nil {
				rows.Close()
				return n, err
			}
			prev, after = l.ChainHash, l.Seq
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
