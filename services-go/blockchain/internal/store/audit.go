package store

import (
	"context"
	"errors"
	"fmt"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// AuditOutcome là kết quả ghi một sự kiện kiểm toán.
type AuditOutcome struct {
	// Duplicate: sự kiện đã ghi trước đó (khử trùng theo source_event_id, QT-E1).
	Duplicate bool
	// HashConflict: bản ghi ghi mốc đã có trong chuỗi với record_hash khác; audit_log vẫn ghi,
	// chuỗi không nối thêm (sự cố toàn vẹn, không tự hoà giải).
	HashConflict bool
	// Seq là mắt chuỗi của bản ghi ghi mốc (nếu có).
	Seq *int64
}

// AuditSeen cho biết sự kiện đã ghi vào audit_log chưa.
func (s *Store) AuditSeen(ctx context.Context, eventID string) (bool, error) {
	var one int
	err := s.pool.QueryRow(ctx, `SELECT 1 FROM blockchain.audit_log WHERE source_event_id = $1 LIMIT 1`, eventID).Scan(&one)
	if errors.Is(err, pgx.ErrNoRows) {
		return false, nil
	}
	if err != nil {
		return false, fmt.Errorf("khử trùng sự kiện kiểm toán: %w", err)
	}
	return true, nil
}

// RecordAudit ghi một dòng audit_log và, khi có bản ghi ghi mốc, nối transaction_hash_chain trong
// CÙNG một giao dịch (docs/09 mục 9.5 "Đường ghi duy nhất"). Với anchor_mode immediate, lô một bản
// ghi được tạo trước ở trạng thái pending nên audit_log.anchor_id đặt được ngay lúc INSERT.
func (s *Store) RecordAudit(ctx context.Context, row canon.AuditRow, entry *ChainEntry, layers []ledger.Layer) (AuditOutcome, error) {
	var out AuditOutcome
	mode, err := ledger.ParseMode(row.AnchorMode)
	if err != nil {
		return out, err
	}
	hash, err := canon.AuditHash(row)
	if err != nil {
		return out, err
	}
	err = s.tx(ctx, func(t pgx.Tx) error {
		out = AuditOutcome{}
		var anchorID *string
		if entry != nil {
			if err := lockChain(ctx, t); err != nil {
				return err
			}
		}
		if row.SourceEventID != nil {
			var one int
			err := t.QueryRow(ctx, `SELECT 1 FROM blockchain.audit_log WHERE source_event_id = $1 LIMIT 1`, *row.SourceEventID).Scan(&one)
			if err == nil {
				out.Duplicate = true
				return nil
			}
			if !errors.Is(err, pgx.ErrNoRows) {
				return fmt.Errorf("khử trùng sự kiện kiểm toán: %w", err)
			}
		}
		if entry != nil {
			chainRow, _, primary, err := ensureRecord(ctx, t, *entry, mode, layers)
			switch {
			case errors.Is(err, ErrHashConflict):
				out.HashConflict = true
			case err != nil:
				return err
			default:
				out.Seq = &chainRow.Seq
				if mode == ledger.ModeImmediate {
					anchorID = primary
				}
			}
		}
		var proof []byte
		if anchorID != nil {
			proof = []byte("[]") // lô một bản ghi: đường dẫn rỗng (QT-AP3)
		}
		n, err := insertAuditRow(ctx, t, row, hash, anchorID, proof)
		if err != nil {
			return err
		}
		if n == 0 {
			out.Duplicate = true
		}
		return nil
	})
	return out, err
}

// CategoryForRecord trả category của bản ghi kiểm toán mang bản ghi ghi mốc, nil khi không có.
// Đọc cột ledger_record_type, ledger_record_id (từ T2.3b); dòng ghi trước T2.3b mang bản ghi ghi mốc
// trong khoá details.ledger_record nên vẫn đọc theo khoá đó (tương thích đọc).
func (s *Store) CategoryForRecord(ctx context.Context, rt ledger.RecordType, id string) (*string, error) {
	var c string
	err := s.read.QueryRow(ctx, `SELECT category FROM (
		  (SELECT category::text, occurred_at FROM blockchain.audit_log
		   WHERE ledger_record_type = $1::text::blockchain.ledger_record_type AND ledger_record_id = $2::text::uuid
		   ORDER BY occurred_at LIMIT 1)
		  UNION ALL
		  (SELECT category::text, occurred_at FROM blockchain.audit_log
		   WHERE ledger_record_id IS NULL
		     AND details @> jsonb_build_object('ledger_record', jsonb_build_object('record_type', $1::text, 'record_id', $2::text))
		   ORDER BY occurred_at LIMIT 1)
		) c ORDER BY occurred_at LIMIT 1`, string(rt), id).Scan(&c)
	if errors.Is(err, pgx.ErrNoRows) {
		return nil, nil
	}
	if err != nil {
		return nil, err
	}
	return &c, nil
}

// insertAuditRow ghi một dòng audit_log (bỏ qua khi trùng source_event_id), trả số dòng đã ghi.
func insertAuditRow(ctx context.Context, t pgx.Tx, row canon.AuditRow, hash []byte, anchorID *string, proof []byte) (int64, error) {
	tag, err := t.Exec(ctx, `INSERT INTO blockchain.audit_log
		(id, occurred_at, category, action_code, action_label, actor_kind, actor_officer_id, actor_citizen_id,
		 actor_label, actor_role_code, target_type, target_id, target_label, result, admin_unit_code, client_ip,
		 user_agent, session_id, request_id, source_service, source_event_id, details, is_sensitive,
		 anchor_mode, anchor_id, merkle_proof, record_hash, ledger_record_type, ledger_record_id)
		VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16::inet,$17,$18,$19,$20,$21,$22,$23,$24,$25,$26,$27,
		        $28::blockchain.ledger_record_type,$29::uuid)
		ON CONFLICT (source_event_id, occurred_at) DO NOTHING`,
		row.ID, row.OccurredAt, row.Category, row.ActionCode, row.ActionLabel, row.ActorKind, row.ActorOfficerID,
		row.ActorCitizenID, row.ActorLabel, row.ActorRoleCode, row.TargetType, row.TargetID, row.TargetLabel,
		row.Result, row.AdminUnitCode, row.ClientIP, row.UserAgent, row.SessionID, row.RequestID,
		row.SourceService, row.SourceEventID, []byte(row.Details), row.IsSensitive, row.AnchorMode, anchorID,
		proof, hash, row.LedgerRecordType, row.LedgerRecordID)
	if err != nil {
		return 0, fmt.Errorf("ghi audit_log: %w", err)
	}
	return tag.RowsAffected(), nil
}
