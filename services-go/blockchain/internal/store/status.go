package store

import (
	"context"
	"fmt"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// RecordKey là khoá (record_type, record_id).
type RecordKey struct {
	RecordType ledger.RecordType
	RecordID   string
}

// AnchorView là một lô chứa bản ghi, kèm vị trí lá.
type AnchorView struct {
	Anchor
	LeafIndex   *int
	BlockNumber *int64
	SubmittedAt *time.Time
}

// RecordStatus là trạng thái mốc của một bản ghi trên mọi lớp đã ghi nó.
type RecordStatus struct {
	Key        RecordKey
	RecordHash []byte
	QueuedAt   time.Time
	Seq        int64
	Anchors    []AnchorView
	// PrimaryStatus là trạng thái của dòng primary trong lô của bản ghi; pending khi bản ghi chưa
	// thuộc lô nào. Không bao giờ rỗng.
	PrimaryStatus ledger.Status
	// AnchoredAt chỉ có khi PrimaryStatus = confirmed.
	AnchoredAt *time.Time
	// VerificationCode là mã xác minh đã gán (blockchain.verification_code); chỉ có khi
	// PrimaryStatus = confirmed và mã đã gán. Không bao giờ là giá trị tạm hay giá trị giả.
	VerificationCode *string
}

// RecordStatuses trả trạng thái mốc của các khoá đã từng gửi; khoá chưa gửi không có trong kết quả.
func (s *Store) RecordStatuses(ctx context.Context, keys []RecordKey) ([]RecordStatus, error) {
	out := make([]RecordStatus, 0, len(keys))
	for _, k := range keys {
		row, err := findChain(ctx, s.read, k.RecordType, k.RecordID)
		if err != nil {
			return nil, err
		}
		if row == nil {
			continue
		}
		st := RecordStatus{Key: k, RecordHash: row.RecordHash, QueuedAt: row.QueuedAt, Seq: row.Seq,
			PrimaryStatus: ledger.StatusPending}
		rows, err := s.read.Query(ctx, `SELECT `+prefixed("ba")+`, arl.leaf_index, ba.block_number, ba.submitted_at
			FROM blockchain.anchor_record_link arl JOIN blockchain.blockchain_anchor ba ON ba.id = arl.anchor_id
			WHERE arl.record_type = $1 AND arl.record_id = $2 ORDER BY ba.created_at, ba.network`,
			string(k.RecordType), k.RecordID)
		if err != nil {
			return nil, fmt.Errorf("đọc lô của bản ghi: %w", err)
		}
		for rows.Next() {
			var v AnchorView
			var mode, network, role, status, cross string
			if err := rows.Scan(&v.ID, &v.GroupID, &mode, &network, &role, &status, &v.MerkleRoot, &v.EventCount,
				&v.TxHash, &v.ChainID, &v.RetryCount, &v.UpdatedAt, &v.CreatedAt, &cross, &v.ConfirmedAt,
				&v.LeafIndex, &v.BlockNumber, &v.SubmittedAt); err != nil {
				rows.Close()
				return nil, err
			}
			v.Mode, v.Network, v.Role, v.Status, v.CrossCheck = ledger.Mode(mode), ledger.Network(network),
				ledger.Role(role), ledger.Status(status), ledger.CrossCheck(cross)
			st.Anchors = append(st.Anchors, v)
			if v.Role == ledger.RolePrimary {
				st.PrimaryStatus = v.Status
				st.AnchoredAt = nil
				if v.Status == ledger.StatusConfirmed {
					st.AnchoredAt = v.ConfirmedAt
				}
			}
		}
		rows.Close()
		if err := rows.Err(); err != nil {
			return nil, err
		}
		if st.PrimaryStatus == ledger.StatusConfirmed {
			if st.VerificationCode, err = verificationCodeOf(ctx, s.read, k); err != nil {
				return nil, err
			}
		}
		out = append(out, st)
	}
	return out, nil
}

func prefixed(alias string) string {
	return alias + `.id::text, ` + alias + `.anchor_group_id::text, ` + alias + `.anchor_mode::text, ` +
		alias + `.network::text, ` + alias + `.anchor_role::text, ` + alias + `.status::text, ` + alias +
		`.merkle_root, ` + alias + `.event_count, ` + alias + `.tx_hash, ` + alias + `.chain_id, ` + alias +
		`.retry_count, ` + alias + `.updated_at, ` + alias + `.created_at, ` + alias + `.cross_check_status::text, ` +
		alias + `.confirmed_at`
}
