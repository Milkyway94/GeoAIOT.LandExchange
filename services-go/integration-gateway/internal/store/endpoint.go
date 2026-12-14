package store

import (
	"context"
	"fmt"
	"regexp"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
)

// RecordCall ghi một dòng integration_call_log. masking_applied luôn true (chk_icl_masked):
// đường dẫn đã che ở ilis.MaskPath trước khi tới đây. payload_capture luôn 'none' và ba cột
// payload rỗng (chk_icl_payload): service chưa có vùng lưu nội dung của cửa sổ gỡ lỗi
// (integration_verbose_window), nên không bao giờ ghi nội dung thông điệp.
func (s *Store) RecordCall(ctx context.Context, endpoint string, r ilis.CallRecord) error {
	var status *int
	if r.HTTPStatus != 0 {
		v := r.HTTPStatus
		status = &v
	}
	var count *int
	if r.RecordCount >= 0 {
		v := r.RecordCount
		count = &v
	}
	if !resultcode.Valid(r.ResultCode) {
		return fmt.Errorf("result_code %q ngoài danh mục QT-IL10", r.ResultCode)
	}
	return s.tx(ctx, func(t pgx.Tx) error {
		_, err := t.Exec(ctx, `INSERT INTO land_parcel.integration_call_log
			(id, occurred_at, endpoint_code, operation, direction, http_method, request_path_masked,
			 http_status, result_code, error_class, latency_ms, retry_count, record_count, trace_id,
			 request_id, correlated_sync_job_id, masking_applied, payload_capture, case_code)
			VALUES ($1, $2, $3, $4, 'outbound', $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, true, 'none', $16)`,
			events.NewID(), r.OccurredAt, endpoint, r.Operation, r.Method, r.PathMasked, status,
			r.ResultCode, nullable(r.ErrorClass), r.Latency.Milliseconds(), r.RetryCount, count,
			r.TraceID, nullable(r.RequestID), nullable(r.SyncJobID), callCaseCode(r.CaseCode))
		if err != nil {
			return fmt.Errorf("ghi nhật ký gọi kết nối: %w", err)
		}
		return nil
	})
}

// caseCodePattern là dạng mã hồ sơ của chk_icl_case_code (land_parcel V013).
var caseCodePattern = regexp.MustCompile(`^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$`)

// ValidCaseCode cho biết chuỗi đúng dạng mã hồ sơ của chk_icl_case_code.
func ValidCaseCode(s string) bool { return caseCodePattern.MatchString(s) }

// callCaseCode trả case_code để ghi nhật ký gọi: sai dạng thì null, để không vì mã hồ sơ của bên gọi mà mất dòng
// nhật ký bắt buộc (chk_icl_case_code từ chối cả câu INSERT).
func callCaseCode(s string) *string {
	if !ValidCaseCode(s) {
		return nil
	}
	return &s
}

// EndpointInfo là phần integration_endpoint service cần lúc chạy.
type EndpointInfo struct {
	Code             string
	Status           string
	LatencyWarningMs int
	CircuitState     string
	// IsActive là integration_endpoint.is_active; false thì gRPC đầu nối trả INTEGRATION_NOT_CONNECTED (LOI.md mục 7).
	IsActive bool
	// LastSuccessAt là integration_endpoint.last_success_at; nil khi chưa có phiên thành công.
	LastSuccessAt *time.Time
}

// Endpoint đọc một đầu nối.
func (s *Store) Endpoint(ctx context.Context, code string) (EndpointInfo, error) {
	var e EndpointInfo
	err := s.pool.QueryRow(ctx, `SELECT code, status::text, latency_warning_ms, circuit_state, last_success_at, is_active
		FROM land_parcel.integration_endpoint WHERE code = $1`, code).
		Scan(&e.Code, &e.Status, &e.LatencyWarningMs, &e.CircuitState, &e.LastSuccessAt, &e.IsActive)
	if err != nil {
		return e, fmt.Errorf("đọc integration_endpoint %s: %w", code, err)
	}
	return e, nil
}

// HealthUpdate là trạng thái mới của đầu nối.
type HealthUpdate struct {
	Code         string
	Status       string // enum integration_status
	AvgLatencyMs *int
	CircuitState string
	// EmitDegraded: phát integration.degraded trong cùng giao dịch (vừa chuyển sang degraded,
	// down, hoặc bộ ngắt mạch vừa mở).
	EmitDegraded bool
	At           time.Time
}

// UpdateHealth ghi trạng thái đầu nối và phát integration.degraded khi cần.
func (s *Store) UpdateHealth(ctx context.Context, h HealthUpdate) error {
	return s.tx(ctx, func(t pgx.Tx) error {
		if _, err := t.Exec(ctx, `UPDATE land_parcel.integration_endpoint SET status = $2,
			avg_latency_ms = COALESCE($3, avg_latency_ms), circuit_state = $4, version = version + 1
			WHERE code = $1`, h.Code, h.Status, h.AvgLatencyMs, h.CircuitState); err != nil {
			return fmt.Errorf("cập nhật trạng thái đầu nối: %w", err)
		}
		if !h.EmitDegraded {
			return nil
		}
		ev, err := events.NewIntegrationDegraded(ctx, h.Code, h.AvgLatencyMs, h.CircuitState, h.At)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, ev)
	})
}
