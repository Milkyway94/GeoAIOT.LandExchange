package grpcapi

import (
	"context"
	"crypto/sha256"
	"errors"
	"log/slog"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/google/uuid"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	"gddd-cantho/libs/go/apperr"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// ReconcileQueue ghi yêu cầu đối chiếu vào sync_error_queue (store.Store).
type ReconcileQueue interface {
	QueueReconcileRequest(ctx context.Context, in store.ReconcileInput) (store.ReconcileResult, error)
}

// EndpointReader đọc trạng thái đầu nối (store.Store).
type EndpointReader interface {
	Endpoint(ctx context.Context, code string) (store.EndpointInfo, error)
}

// CircuitReader là bộ ngắt mạch trong tiến trình (ilis.Breaker).
type CircuitReader interface {
	State() (ilis.CircuitState, time.Time)
}

// maxNoteRunes là độ dài tối đa của ghi chú (ilis_service.proto, OpenAPI note maxLength 1000).
const maxNoteRunes = 1000

// QueueReconcileRequest xếp yêu cầu đối chiếu Giấy chứng nhận của công dân thành một mục
// e_cert_not_found (docs/04 QT-P5). Không gọi iLIS, không ghi về iLIS. Chỉ trả request_id và
// trạng thái khi mục đã được ghi (giao dịch đã commit).
func (s *Server) QueueReconcileRequest(ctx context.Context, req *igv1.QueueReconcileRequestRequest) (*igv1.QueueReconcileRequestResponse, error) {
	in, err := reconcileInput(req)
	if err != nil {
		return nil, err
	}
	in.At = s.now()
	res, err := s.Reconcile.QueueReconcileRequest(ctx, in)
	if errors.Is(err, store.ErrReconcileKeyReused) {
		return nil, apperr.New(apperr.IdempotencyKeyReused, apperr.WithCause(err))
	}
	if err != nil {
		s.Logger.ErrorContext(ctx, "không ghi được yêu cầu đối chiếu", slog.String("request_id", in.RequestID), slog.Any("err", err))
		return nil, storeUnavailable()
	}
	st, ok := syncErrorStatus(res.Status)
	if !ok {
		s.Logger.ErrorContext(ctx, "trạng thái lỗi đồng bộ ngoài miền giá trị", slog.String("status", res.Status))
		return nil, apperr.New(apperr.InternalError)
	}
	return &igv1.QueueReconcileRequestResponse{SyncErrorId: res.SyncErrorID, RequestId: in.RequestID,
		Status: st, Created: res.Created}, nil
}

// reconcileInput kiểm dạng và chuẩn hoá thông điệp (INVALID_ARGUMENT, VALIDATION_FAILED).
func reconcileInput(req *igv1.QueueReconcileRequestRequest) (store.ReconcileInput, error) {
	var in store.ReconcileInput
	rid, err := uuid.Parse(strings.TrimSpace(req.GetRequestId()))
	if err != nil {
		return in, invalid("request_id", "phải là UUID")
	}
	cid, err := uuid.Parse(strings.TrimSpace(req.GetCitizenId()))
	if err != nil {
		return in, invalid("citizen_id", "phải là UUID")
	}
	if len(req.GetPayloadSha256()) != sha256.Size {
		return in, invalid("payload_sha256", "phải đúng 32 byte")
	}
	cert := strings.TrimSpace(req.GetCertificateNo())
	if cert == "" {
		return in, invalid("certificate_no", "không được rỗng")
	}
	note := strings.TrimSpace(req.GetNote())
	if !utf8.ValidString(note) || utf8.RuneCountInString(note) > maxNoteRunes {
		return in, invalid("note", "tối đa 1000 ký tự")
	}
	if req.AdminUnitCode != nil && strings.TrimSpace(req.GetAdminUnitCode()) == "" {
		return in, invalid("admin_unit_code", "không được rỗng khi có mặt")
	}
	return store.ReconcileInput{
		Endpoint: ilis.EndpointCode, RequestID: rid.String(), CitizenID: cid.String(),
		PayloadSHA256: append([]byte(nil), req.GetPayloadSha256()...), CertificateNo: cert,
		MapSheetNo: strings.TrimSpace(req.GetMapSheetNo()), ParcelNo: strings.TrimSpace(req.GetParcelNo()),
		AdminUnitCode: strings.TrimSpace(req.GetAdminUnitCode()), Note: note,
	}, nil
}

// GetIlisAvailability trả trạng thái đầu nối iLIS (docs/04 QT-P6): available khi
// integration_endpoint ilis đang kết nối (connectedStatus), circuit_state khác open và bộ ngắt
// mạch trong tiến trình này cũng không mở. Không gọi iLIS.
func (s *Server) GetIlisAvailability(ctx context.Context, _ *igv1.GetIlisAvailabilityRequest) (*igv1.GetIlisAvailabilityResponse, error) {
	ep, err := s.Endpoints.Endpoint(ctx, ilis.EndpointCode)
	if err != nil {
		s.Logger.ErrorContext(ctx, "không đọc được trạng thái đầu nối", slog.Any("err", err))
		return nil, storeUnavailable()
	}
	open := ep.CircuitState == string(ilis.CircuitOpen)
	if s.Breaker != nil {
		if st, _ := s.Breaker.State(); st == ilis.CircuitOpen {
			open = true
		}
	}
	resp := &igv1.GetIlisAvailabilityResponse{Available: connectedStatus(ep.Status) && !open}
	if ep.LastSuccessAt != nil {
		resp.LastSuccessAt = timestamppb.New(*ep.LastSuccessAt)
	}
	return resp, nil
}

// connectedStatus cho biết trạng thái đầu nối có được coi là "connected" theo QT-P6 không.
// CẦN CHỐT: T2.10d-ILIS-AVAILABLE-STATUS — ilis_service.proto và docs/04 QT-P6 viết status =
// 'connected', nhưng enum integration_status (land_parcel V001) chỉ có healthy, degraded, down,
// not_connected. Tạm coi healthy và degraded (gọi được, có thể chậm; docs/05 mục 5.1) là đang
// kết nối; down và not_connected là không. Bộ ngắt mạch mở đã xét riêng.
func connectedStatus(s string) bool {
	return s == "healthy" || s == "degraded"
}

// storeUnavailable là UNAVAILABLE không kèm ErrorInfo: lỗi CSDL của chính service, bên gọi ánh xạ
// sang INTERNAL_ERROR (contracts/proto/LOI.md mục 4), không phải INTEGRATION_UNAVAILABLE.
func storeUnavailable() error {
	return status.Error(codes.Unavailable, "integration-gateway tạm thời không ghi đọc được dữ liệu")
}

func (s *Server) now() time.Time {
	if s.Now != nil {
		return s.Now()
	}
	return time.Now()
}

func syncErrorStatus(v string) (lpv1.SyncErrorStatus, bool) {
	switch v {
	case "open":
		return lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_OPEN, true
	case "investigating":
		return lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_INVESTIGATING, true
	case "resolved":
		return lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_RESOLVED, true
	case "ignored":
		return lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_IGNORED, true
	}
	return lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_UNSPECIFIED, false
}
