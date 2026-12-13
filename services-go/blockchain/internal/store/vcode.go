package store

import (
	"context"
	"crypto/rand"
	"encoding/base64"
	"errors"
	"fmt"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// Mã xác minh của công dân (task T2.3e, hợp đồng T2.C10: db/blockchain V005, docs/03 mục 10.2c,
// docs/04 QT-VC3, QT-VC9, QT-VC10, docs/09 mục 9.6). Đề xuất mặc định của tài liệu.
// CẦN CHỐT: CC-103 — nguồn của mã xác minh vẫn mở; định dạng và thời điểm gán theo đề xuất T2.C10.
//
// Mã là khoá tra cứu ngẫu nhiên, không phải bằng chứng kỹ thuật: 16 byte từ crypto/rand, base64url
// không đệm, đúng 22 ký tự. Mỗi bản ghi (record_type, record_id) nhiều nhất một mã, gán một lần và
// CHỈ KHI bản ghi đã thuộc một lô primary confirmed (trigger trg_vc_guard cũng chặn ở CSDL). Không
// có cờ, cấu hình hay nhánh nào gán mã sớm hơn hay gán mã tạm (CLAUDE.md ràng buộc 6).

// verificationCodeBytes là số byte ngẫu nhiên của một mã (128 bit, QT-VC3).
const verificationCodeBytes = 16

// maxCodeAttempts là số vòng sinh lại khi mã trùng uq_vc_code (QT-VC9: trùng thì sinh lại). Với
// 128 bit ngẫu nhiên, hết số vòng này chỉ xảy ra khi bộ sinh số hỏng.
const maxCodeAttempts = 5

// ErrCodeExhausted báo không gán được mã sau maxCodeAttempts vòng: bộ sinh số có vấn đề.
var ErrCodeExhausted = errors.New("không sinh được mã xác minh không trùng: kiểm bộ sinh số ngẫu nhiên")

// NewVerificationCode sinh một mã xác minh: 16 byte crypto/rand, base64url không đệm (22 ký tự).
func NewVerificationCode() (string, error) {
	b := make([]byte, verificationCodeBytes)
	if _, err := rand.Read(b); err != nil {
		return "", fmt.Errorf("sinh mã xác minh: %w", err)
	}
	return base64.RawURLEncoding.EncodeToString(b), nil
}

// SetCodeGenerator thay bộ sinh mã. Chỉ dùng trong kiểm thử (mô phỏng mã trùng); mặc định là
// NewVerificationCode. Bộ sinh thay thế vẫn phải ra mã đúng chk_vc_code_format, CSDL kiểm lại.
func (s *Store) SetCodeGenerator(gen func() (string, error)) { s.codeGen = gen }

func (s *Store) generator() func() (string, error) {
	if s.codeGen != nil {
		return s.codeGen
	}
	return NewVerificationCode
}

// recordsWithoutCode trả các bản ghi của lô chưa có mã, chỉ khi lô là primary đã confirmed.
func recordsWithoutCode(ctx context.Context, t pgx.Tx, anchorID string) ([]RecordKey, error) {
	rows, err := t.Query(ctx, `SELECT arl.record_type::text, arl.record_id::text
		FROM blockchain.anchor_record_link arl
		JOIN blockchain.blockchain_anchor a ON a.id = arl.anchor_id
		WHERE arl.anchor_id = $1 AND a.anchor_role = 'primary' AND a.status = 'confirmed'
		  AND NOT EXISTS (SELECT 1 FROM blockchain.verification_code vc
		                  WHERE vc.record_type = arl.record_type AND vc.record_id = arl.record_id)
		ORDER BY arl.hash_chain_seq NULLS LAST, arl.record_id`, anchorID)
	if err != nil {
		return nil, fmt.Errorf("đọc bản ghi chưa có mã xác minh: %w", err)
	}
	defer rows.Close()
	var out []RecordKey
	for rows.Next() {
		var k RecordKey
		var rt string
		if err := rows.Scan(&rt, &k.RecordID); err != nil {
			return nil, err
		}
		k.RecordType = ledger.RecordType(rt)
		out = append(out, k)
	}
	return out, rows.Err()
}

// assignCodes gán mã cho mọi bản ghi chưa có mã của một lô primary confirmed, trong giao dịch t.
// Idempotent và an toàn đồng thời: ON CONFLICT DO NOTHING bỏ qua bản ghi mà giao dịch khác đã gán
// (uq_vc_record) và mã trùng (uq_vc_code); vòng sau đọc lại và sinh mã mới cho phần còn thiếu.
// Lô chưa confirmed hay không phải primary thì không gán gì. Trả số mã đã gán.
func assignCodes(ctx context.Context, t pgx.Tx, anchorID string, gen func() (string, error)) (int, error) {
	total := 0
	for attempt := 0; attempt < maxCodeAttempts; attempt++ {
		keys, err := recordsWithoutCode(ctx, t, anchorID)
		if err != nil {
			return total, err
		}
		if len(keys) == 0 {
			return total, nil
		}
		codes := make([]string, len(keys))
		types := make([]string, len(keys))
		ids := make([]string, len(keys))
		for i, k := range keys {
			if codes[i], err = gen(); err != nil {
				return total, err
			}
			types[i], ids[i] = string(k.RecordType), k.RecordID
		}
		tag, err := t.Exec(ctx, `INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
			SELECT u.code, u.record_type::blockchain.ledger_record_type, u.record_id::uuid, $4::uuid
			FROM unnest($1::text[], $2::text[], $3::text[]) AS u(code, record_type, record_id)
			ON CONFLICT DO NOTHING`, codes, types, ids, anchorID)
		if err != nil {
			return total, fmt.Errorf("gán mã xác minh: %w", err)
		}
		total += int(tag.RowsAffected())
	}
	rest, err := recordsWithoutCode(ctx, t, anchorID)
	if err != nil {
		return total, err
	}
	if len(rest) > 0 {
		return total, ErrCodeExhausted
	}
	return total, nil
}

// AssignVerificationCodes gán mã cho bản ghi chưa có mã của một lô primary đã confirmed (tác vụ bù,
// QT-VC9). Chạy lại được; nhiều bản sao service chạy cùng lúc không tạo hai mã cho một bản ghi.
func (s *Store) AssignVerificationCodes(ctx context.Context, anchorID string) (int, error) {
	n := 0
	err := s.tx(ctx, func(t pgx.Tx) error {
		var err error
		n, err = assignCodes(ctx, t, anchorID, s.generator())
		return err
	})
	return n, err
}

// AnchorsMissingCodes trả các lô primary đã confirmed còn bản ghi chưa có mã, lô xác nhận trước lên
// trước. Thường rỗng: mã được gán ngay trong giao dịch xác nhận lô (MarkReceipt).
func (s *Store) AnchorsMissingCodes(ctx context.Context, limit int) ([]string, error) {
	rows, err := s.pool.Query(ctx, `SELECT a.id::text FROM blockchain.blockchain_anchor a
		WHERE a.anchor_role = 'primary' AND a.status = 'confirmed'
		  AND EXISTS (SELECT 1 FROM blockchain.anchor_record_link arl
		              WHERE arl.anchor_id = a.id
		                AND NOT EXISTS (SELECT 1 FROM blockchain.verification_code vc
		                                WHERE vc.record_type = arl.record_type AND vc.record_id = arl.record_id))
		ORDER BY a.confirmed_at, a.id LIMIT $1`, limit)
	if err != nil {
		return nil, fmt.Errorf("đọc lô thiếu mã xác minh: %w", err)
	}
	defer rows.Close()
	var out []string
	for rows.Next() {
		var id string
		if err := rows.Scan(&id); err != nil {
			return nil, err
		}
		out = append(out, id)
	}
	return out, rows.Err()
}

// RecordForVerificationCode giải một mã về bản ghi đã ghi mốc: khớp đúng toàn bộ mã, không tiền tố
// (QT-VC2). Không có thì found = false.
func (s *Store) RecordForVerificationCode(ctx context.Context, code string) (RecordKey, bool, error) {
	var k RecordKey
	var rt string
	err := s.read.QueryRow(ctx, `SELECT record_type::text, record_id::text FROM blockchain.verification_code
		WHERE code = $1`, code).Scan(&rt, &k.RecordID)
	if errors.Is(err, pgx.ErrNoRows) {
		return RecordKey{}, false, nil
	}
	if err != nil {
		return RecordKey{}, false, fmt.Errorf("tra mã xác minh: %w", err)
	}
	k.RecordType = ledger.RecordType(rt)
	return k, true, nil
}

// verificationCodeOf đọc mã đã gán của một bản ghi; nil khi chưa có.
func verificationCodeOf(ctx context.Context, q querier, k RecordKey) (*string, error) {
	var code string
	err := q.QueryRow(ctx, `SELECT code FROM blockchain.verification_code WHERE record_type = $1 AND record_id = $2`,
		string(k.RecordType), k.RecordID).Scan(&code)
	if errors.Is(err, pgx.ErrNoRows) {
		return nil, nil
	}
	if err != nil {
		return nil, fmt.Errorf("đọc mã xác minh: %w", err)
	}
	return &code, nil
}
