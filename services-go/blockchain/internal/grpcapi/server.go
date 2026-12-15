// Package grpcapi hiện thực AnchorService (contracts/proto/gddd/blockchain/v1/anchor_service.proto).
//
// Không có trường, giá trị hay nhánh nào bỏ qua ghi mốc: *_UNSPECIFIED là INVALID_ARGUMENT. Phản hồi
// trả ngay sau khi bản ghi vào chuỗi bền, không chờ lớp sổ cái xác nhận. verification_code là mã thật
// trong blockchain.verification_code, chỉ đặt khi lớp primary đã xác nhận và mã đã gán (T2.C10, QT-VC9;
// CẦN CHỐT: CC-103 còn mở); anchored_at chỉ có khi lớp primary đã xác nhận. Không trả mã giả.
package grpcapi

import (
	"context"
	"errors"
	"log/slog"
	"regexp"
	"strings"

	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
	"gddd-cantho/services-go/blockchain/internal/verify"
)

// Store là phần store mà server dùng.
type Store interface {
	FindChain(ctx context.Context, rt ledger.RecordType, id string) (*store.ChainRow, error)
	SubmitRecord(ctx context.Context, e store.ChainEntry, mode ledger.Mode, layers []ledger.Layer) (store.SubmitResult, error)
	RecordStatuses(ctx context.Context, keys []store.RecordKey) ([]store.RecordStatus, error)
}

// LinkStamper lấy dấu thời gian riêng cho mắt chuỗi; nil khi TSA ngừng (tsa.LinkStamper).
type LinkStamper interface {
	TryStamp(ctx context.Context, digest []byte) (*tsa.Stamp, error)
}

// maxBatchKeys là giới hạn của BatchGetRecordAnchorStatus.
const maxBatchKeys = 100

var (
	uuidRe        = regexp.MustCompile(`^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$`)
	sourceTableRe = regexp.MustCompile(`^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)?$`)
)

// Server hiện thực bcv1.AnchorServiceServer.
type Server struct {
	bcv1.UnimplementedAnchorServiceServer
	Store  Store
	TSA    LinkStamper
	Verify *verify.Service
	// LedgerStatus là nguồn của GetLedgerStatus, cùng nguồn với REST GET /admin/ledger/status.
	LedgerStatus LedgerStatusReader
	Layers       []ledger.Layer
	Immediate    map[ledger.RecordType]bool
	Pepper       []byte
	Logger       *slog.Logger
}

func invalid(msg string) error { return status.Error(codes.InvalidArgument, msg) }

// enumName đổi giá trị proto ("ANCHOR_STATUS_PENDING") sang giá trị Postgres ("pending").
func enumName(protoName, prefix string) string {
	return strings.ToLower(strings.TrimPrefix(protoName, prefix))
}

// enumValue đổi giá trị Postgres sang số của enum proto; 0 (UNSPECIFIED) khi không có.
func enumValue(values map[string]int32, prefix, db string) int32 {
	return values[prefix+strings.ToUpper(db)]
}

func parseKey(k *bcv1.LedgerRecordKey) (store.RecordKey, error) {
	if k == nil {
		return store.RecordKey{}, invalid("thiếu record")
	}
	if k.GetRecordType() == bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_UNSPECIFIED {
		return store.RecordKey{}, invalid("record_type không được UNSPECIFIED")
	}
	rt, err := ledger.ParseRecordType(enumName(k.GetRecordType().String(), "LEDGER_RECORD_TYPE_"))
	if err != nil {
		return store.RecordKey{}, invalid(err.Error())
	}
	if !uuidRe.MatchString(k.GetRecordId()) {
		return store.RecordKey{}, invalid("record_id phải là UUID chữ thường")
	}
	return store.RecordKey{RecordType: rt, RecordID: k.GetRecordId()}, nil
}

// SubmitAnchorRecord nhận một bản ghi cần ghi mốc. Idempotent theo (record_type, record_id).
func (s *Server) SubmitAnchorRecord(ctx context.Context, req *bcv1.SubmitAnchorRecordRequest) (*bcv1.SubmitAnchorRecordResponse, error) {
	entry, mode, err := s.entry(req)
	if err != nil {
		return nil, err
	}
	existing, err := s.Store.FindChain(ctx, entry.RecordType, entry.RecordID)
	if err != nil {
		return nil, status.Error(codes.Unavailable, "chưa nhận được bản ghi")
	}
	if existing == nil {
		// TSA ngừng thì vẫn nối chuỗi ngay, không kèm dấu riêng; thời điểm được chứng nhận bằng dấu mức
		// lô (docs/05 mục 5.17, task T2.C11, CC-193).
		stamp, cause := s.TSA.TryStamp(ctx, entry.RecordHash)
		if ctx.Err() != nil {
			return nil, status.FromContextError(ctx.Err()).Err()
		}
		if cause != nil {
			s.Logger.WarnContext(ctx, "TSA chưa cấp dấu cho mắt chuỗi: ghi ngay, chờ dấu mức lô", slog.String("error", cause.Error()))
		}
		entry.TSA = stamp
	}
	if _, err := s.Store.SubmitRecord(ctx, entry, mode, s.Layers); err != nil {
		if errors.Is(err, store.ErrHashConflict) {
			return nil, status.Error(codes.AlreadyExists, "bản ghi đã gửi với record_hash khác")
		}
		s.Logger.ErrorContext(ctx, "nhận bản ghi ghi mốc lỗi", slog.String("error", err.Error()))
		return nil, status.Error(codes.Unavailable, "chưa nhận được bản ghi")
	}
	key := store.RecordKey{RecordType: entry.RecordType, RecordID: entry.RecordID}
	sts, err := s.Store.RecordStatuses(ctx, []store.RecordKey{key})
	if err != nil || len(sts) == 0 {
		return nil, status.Error(codes.Unavailable, "đã nhận bản ghi nhưng chưa đọc được trạng thái")
	}
	return &bcv1.SubmitAnchorRecordResponse{Status: toProto(sts[0])}, nil
}

func (s *Server) entry(req *bcv1.SubmitAnchorRecordRequest) (store.ChainEntry, ledger.Mode, error) {
	key, err := parseKey(req.GetRecord())
	if err != nil {
		return store.ChainEntry{}, "", err
	}
	if len(req.GetRecordHash()) != 32 {
		return store.ChainEntry{}, "", invalid("record_hash phải đúng 32 byte")
	}
	if !sourceTableRe.MatchString(req.GetSourceTable()) {
		return store.ChainEntry{}, "", invalid("source_table phải dạng <schema>.<bảng>")
	}
	if req.GetCanonicalizationVersion() < 1 || req.GetCanonicalizationVersion() > 32767 {
		return store.ChainEntry{}, "", invalid("canonicalization_version phải >= 1")
	}
	if req.GetAnchorMode() == bcv1.AnchorMode_ANCHOR_MODE_UNSPECIFIED {
		return store.ChainEntry{}, "", invalid("anchor_mode không được UNSPECIFIED; không có giá trị bỏ qua ghi mốc")
	}
	mode, err := ledger.ParseMode(enumName(req.GetAnchorMode().String(), "ANCHOR_MODE_"))
	if err != nil {
		return store.ChainEntry{}, "", invalid(err.Error())
	}
	if s.Immediate[key.RecordType] {
		mode = ledger.ModeImmediate
	}
	if req.GetOccurredAt() == nil || req.GetOccurredAt().CheckValid() != nil {
		return store.ChainEntry{}, "", invalid("thiếu occurred_at")
	}
	e := store.ChainEntry{RecordType: key.RecordType, RecordID: key.RecordID, SourceTable: req.GetSourceTable(),
		RecordHash: req.GetRecordHash(), CanonVersion: int(req.GetCanonicalizationVersion()),
		OccurredAt: req.GetOccurredAt().AsTime()}
	if req.DecidedByOfficerId != nil {
		if !uuidRe.MatchString(req.GetDecidedByOfficerId()) {
			return store.ChainEntry{}, "", invalid("decided_by_officer_id phải là UUID")
		}
		ref := canon.DecidedByRef(s.Pepper, req.GetDecidedByOfficerId())
		e.DecidedByRef = &ref
	}
	return e, mode, nil
}

// GetRecordAnchorStatus tra trạng thái mốc của một bản ghi.
func (s *Server) GetRecordAnchorStatus(ctx context.Context, req *bcv1.GetRecordAnchorStatusRequest) (*bcv1.GetRecordAnchorStatusResponse, error) {
	key, err := parseKey(req.GetRecord())
	if err != nil {
		return nil, err
	}
	sts, err := s.Store.RecordStatuses(ctx, []store.RecordKey{key})
	if err != nil {
		return nil, status.Error(codes.Unavailable, "chưa đọc được trạng thái")
	}
	if len(sts) == 0 {
		return nil, status.Error(codes.NotFound, "bản ghi chưa từng được gửi ghi mốc")
	}
	return &bcv1.GetRecordAnchorStatusResponse{Status: toProto(sts[0])}, nil
}

// BatchGetRecordAnchorStatus tra tối đa 100 bản ghi.
func (s *Server) BatchGetRecordAnchorStatus(ctx context.Context, req *bcv1.BatchGetRecordAnchorStatusRequest) (*bcv1.BatchGetRecordAnchorStatusResponse, error) {
	if len(req.GetRecords()) > maxBatchKeys {
		return nil, invalid("tối đa 100 khoá mỗi lời gọi")
	}
	keys := make([]store.RecordKey, 0, len(req.GetRecords()))
	for _, k := range req.GetRecords() {
		key, err := parseKey(k)
		if err != nil {
			return nil, err
		}
		keys = append(keys, key)
	}
	sts, err := s.Store.RecordStatuses(ctx, keys)
	if err != nil {
		return nil, status.Error(codes.Unavailable, "chưa đọc được trạng thái")
	}
	out := &bcv1.BatchGetRecordAnchorStatusResponse{}
	for _, st := range sts {
		out.Statuses = append(out.Statuses, toProto(st))
	}
	return out, nil
}

// VerifyVerificationCode tra một mã xác minh: đúng bốn trường.
func (s *Server) VerifyVerificationCode(ctx context.Context, req *bcv1.VerifyVerificationCodeRequest) (*bcv1.VerifyVerificationCodeResponse, error) {
	if !verify.ValidFormat(req.GetVerificationCode()) {
		return nil, invalid("verification_code sai định dạng")
	}
	res, err := s.Verify.Lookup(ctx, req.GetVerificationCode())
	if err != nil {
		res = verify.Invalid
	}
	out := &bcv1.VerifyVerificationCodeResponse{IsValid: res.IsValid}
	if !res.IsValid {
		return out, nil
	}
	if res.AnchoredAt != nil {
		out.AnchoredAt = timestamppb.New(*res.AnchoredAt)
	}
	if res.EventCategory != nil {
		out.EventCategory = bcv1.AuditActionCategory(enumValue(bcv1.AuditActionCategory_value, "AUDIT_ACTION_CATEGORY_", *res.EventCategory))
	}
	if res.IntegrityStatus != nil {
		out.IntegrityStatus = bcv1.AnchorStatus(enumValue(bcv1.AnchorStatus_value, "ANCHOR_STATUS_", *res.IntegrityStatus))
	}
	return out, nil
}

func toProto(st store.RecordStatus) *bcv1.RecordAnchorStatus {
	seq := st.Seq
	out := &bcv1.RecordAnchorStatus{
		Record: &bcv1.LedgerRecordKey{
			RecordType: bcv1.LedgerRecordType(enumValue(bcv1.LedgerRecordType_value, "LEDGER_RECORD_TYPE_", string(st.Key.RecordType))),
			RecordId:   st.Key.RecordID,
		},
		RecordHash:    st.RecordHash,
		QueuedAt:      timestamppb.New(st.QueuedAt),
		PrimaryStatus: bcv1.AnchorStatus(enumValue(bcv1.AnchorStatus_value, "ANCHOR_STATUS_", string(st.PrimaryStatus))),
		HashChainSeq:  &seq,
	}
	if st.PrimaryStatus == ledger.StatusConfirmed && st.AnchoredAt != nil {
		out.AnchoredAt = timestamppb.New(*st.AnchoredAt)
	}
	if st.PrimaryStatus == ledger.StatusConfirmed && st.VerificationCode != nil {
		code := *st.VerificationCode
		out.VerificationCode = &code
	}
	for _, a := range st.Anchors {
		la := &bcv1.LedgerAnchor{
			AnchorId: a.ID, AnchorGroupId: a.GroupID,
			AnchorMode:       bcv1.AnchorMode(enumValue(bcv1.AnchorMode_value, "ANCHOR_MODE_", string(a.Mode))),
			Network:          bcv1.AnchorNetwork(enumValue(bcv1.AnchorNetwork_value, "ANCHOR_NETWORK_", string(a.Network))),
			AnchorRole:       bcv1.AnchorRole(enumValue(bcv1.AnchorRole_value, "ANCHOR_ROLE_", string(a.Role))),
			Status:           bcv1.AnchorStatus(enumValue(bcv1.AnchorStatus_value, "ANCHOR_STATUS_", string(a.Status))),
			CrossCheckStatus: bcv1.AnchorCrossCheckStatus(enumValue(bcv1.AnchorCrossCheckStatus_value, "ANCHOR_CROSS_CHECK_STATUS_", string(a.CrossCheck))),
			MerkleRoot:       a.MerkleRoot, EventCount: int32(a.EventCount), //nolint:gosec // event_count là integer Postgres
			ChainId: a.ChainID, TxHash: a.TxHash, BlockNumber: a.BlockNumber, RetryCount: int32(a.RetryCount), //nolint:gosec // smallint
		}
		if a.LeafIndex != nil {
			v := int32(*a.LeafIndex) //nolint:gosec // integer Postgres
			la.LeafIndex = &v
		}
		if a.SubmittedAt != nil {
			la.SubmittedAt = timestamppb.New(*a.SubmittedAt)
		}
		if a.ConfirmedAt != nil {
			la.ConfirmedAt = timestamppb.New(*a.ConfirmedAt)
		}
		out.Anchors = append(out.Anchors, la)
	}
	return out
}
