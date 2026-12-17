package grpcapi

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"testing"
	"time"

	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/ledgerstatus"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
	"gddd-cantho/services-go/blockchain/internal/verify"
)

type memStore struct {
	rows     map[string]store.RecordStatus
	lastMode ledger.Mode
}

func (m *memStore) FindChain(_ context.Context, rt ledger.RecordType, id string) (*store.ChainRow, error) {
	if st, ok := m.rows[string(rt)+id]; ok {
		return &store.ChainRow{Seq: st.Seq, RecordHash: st.RecordHash}, nil
	}
	return nil, nil
}

func (m *memStore) SubmitRecord(_ context.Context, e store.ChainEntry, mode ledger.Mode, _ []ledger.Layer) (store.SubmitResult, error) {
	m.lastMode = mode
	k := string(e.RecordType) + e.RecordID
	if st, ok := m.rows[k]; ok {
		if string(st.RecordHash) != string(e.RecordHash) {
			return store.SubmitResult{}, store.ErrHashConflict
		}
		return store.SubmitResult{}, nil
	}
	m.rows[k] = store.RecordStatus{Key: store.RecordKey{RecordType: e.RecordType, RecordID: e.RecordID},
		RecordHash: e.RecordHash, QueuedAt: time.Now(), Seq: int64(len(m.rows) + 1), PrimaryStatus: ledger.StatusPending}
	return store.SubmitResult{Created: true}, nil
}

func (m *memStore) RecordStatuses(_ context.Context, keys []store.RecordKey) ([]store.RecordStatus, error) {
	var out []store.RecordStatus
	for _, k := range keys {
		if st, ok := m.rows[string(k.RecordType)+k.RecordID]; ok {
			out = append(out, st)
		}
	}
	return out, nil
}

type noCodes struct{}

func (noCodes) RecordForVerificationCode(context.Context, string) (store.RecordKey, bool, error) {
	return store.RecordKey{}, false, nil
}

type okTSA struct{}

func (okTSA) Stamp(context.Context, []byte) (tsa.Stamp, error) {
	return tsa.Stamp{Token: []byte{1}, Authority: "x", Time: time.Now()}, nil
}

type downTSA struct{}

func (downTSA) Stamp(context.Context, []byte) (tsa.Stamp, error) {
	return tsa.Stamp{}, tsa.ErrUnavailable
}

func server() *Server {
	return &Server{Store: &memStore{rows: map[string]store.RecordStatus{}}, TSA: &tsa.LinkStamper{TSA: okTSA{}, Cooldown: time.Minute},
		Verify: &verify.Service{Resolver: verify.TableResolver{Codes: noCodes{}}}, Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Pepper: []byte("muoi-kiem-thu-0123")}
}

func req(hash []byte, mode bcv1.AnchorMode, rt bcv1.LedgerRecordType) *bcv1.SubmitAnchorRecordRequest {
	return &bcv1.SubmitAnchorRecordRequest{Record: &bcv1.LedgerRecordKey{RecordType: rt, RecordId: "0190a1b2-0000-7000-8000-0000000000d1"},
		SourceTable: "transaction.case_state_history", RecordHash: hash, CanonicalizationVersion: 1, AnchorMode: mode,
		OccurredAt: timestamppb.Now()}
}

var h32 = make([]byte, 32)

func TestSubmitValidation(t *testing.T) {
	s := server()
	cases := map[string]*bcv1.SubmitAnchorRecordRequest{
		"mode UNSPECIFIED":  req(h32, bcv1.AnchorMode_ANCHOR_MODE_UNSPECIFIED, bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_CASE_APPROVAL),
		"type UNSPECIFIED":  req(h32, bcv1.AnchorMode_ANCHOR_MODE_BATCH, bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_UNSPECIFIED),
		"hash khác 32 byte": req([]byte{1}, bcv1.AnchorMode_ANCHOR_MODE_BATCH, bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_CASE_APPROVAL),
	}
	for name, r := range cases {
		if _, err := s.SubmitAnchorRecord(context.Background(), r); status.Code(err) != codes.InvalidArgument {
			t.Fatalf("%s: muốn INVALID_ARGUMENT, được %v", name, err)
		}
	}
}

func TestSubmitIdempotentAndNoFakeCode(t *testing.T) {
	s := server()
	r := req(h32, bcv1.AnchorMode_ANCHOR_MODE_BATCH, bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_CASE_STEP_CHANGE)
	resp, err := s.SubmitAnchorRecord(context.Background(), r)
	if err != nil {
		t.Fatal(err)
	}
	st := resp.GetStatus()
	if st.GetPrimaryStatus() != bcv1.AnchorStatus_ANCHOR_STATUS_PENDING || st.VerificationCode != nil || st.AnchoredAt != nil {
		t.Fatalf("đang chờ: không có mã xác minh, không có thời điểm ghi mốc: %+v", st)
	}
	if _, err := s.SubmitAnchorRecord(context.Background(), r); err != nil {
		t.Fatal("gửi lại cùng mã băm phải thành công")
	}
	other := make([]byte, 32)
	other[0] = 1
	r.RecordHash = other
	if _, err := s.SubmitAnchorRecord(context.Background(), r); status.Code(err) != codes.AlreadyExists {
		t.Fatalf("khác mã băm phải ALREADY_EXISTS, được %v", err)
	}
	if _, err := s.GetRecordAnchorStatus(context.Background(), &bcv1.GetRecordAnchorStatusRequest{Record: &bcv1.LedgerRecordKey{
		RecordType: bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_CASE_APPROVAL, RecordId: "0190a1b2-0000-7000-8000-0000000000d9"}}); status.Code(err) != codes.NotFound {
		t.Fatal("chưa gửi thì NOT_FOUND")
	}
}

func TestVerifyCodeGRPC(t *testing.T) {
	s := server()
	if _, err := s.VerifyVerificationCode(context.Background(), &bcv1.VerifyVerificationCodeRequest{VerificationCode: "x"}); status.Code(err) != codes.InvalidArgument {
		t.Fatal("sai định dạng phải INVALID_ARGUMENT")
	}
	resp, err := s.VerifyVerificationCode(context.Background(), &bcv1.VerifyVerificationCodeRequest{VerificationCode: "AbCdEfGhIjKlMnOpQrStUv12"})
	if err != nil || resp.GetIsValid() || resp.AnchoredAt != nil || resp.GetIntegrityStatus() != 0 || resp.GetEventCategory() != 0 {
		t.Fatalf("mã không tra được: is_valid false, ba trường trống: %+v %v", resp, err)
	}
}

func TestBatchLimit(t *testing.T) {
	s := server()
	keys := make([]*bcv1.LedgerRecordKey, 101)
	if _, err := s.BatchGetRecordAnchorStatus(context.Background(), &bcv1.BatchGetRecordAnchorStatusRequest{Records: keys}); status.Code(err) != codes.InvalidArgument {
		t.Fatal("quá 100 khoá phải INVALID_ARGUMENT")
	}
}

// verification_code chỉ có khi lớp primary đã confirmed và mã đã gán; không bao giờ có khi chờ.
func TestToProtoVerificationCode(t *testing.T) {
	code := "AbCdEfGhIjKlMnOpQrStUg"
	at := time.Now()
	key := store.RecordKey{RecordType: ledger.RecordCaseApproval, RecordID: "0190a1b2-0000-7000-8000-0000000000d1"}
	got := toProto(store.RecordStatus{Key: key, PrimaryStatus: ledger.StatusConfirmed, AnchoredAt: &at, VerificationCode: &code})
	if got.GetVerificationCode() != code || got.AnchoredAt == nil {
		t.Fatalf("đã xác nhận và có mã: phải trả đúng mã, %+v", got)
	}
	got = toProto(store.RecordStatus{Key: key, PrimaryStatus: ledger.StatusConfirmed, AnchoredAt: &at})
	if got.VerificationCode != nil {
		t.Fatal("đã xác nhận nhưng chưa gán mã: không có mã")
	}
	got = toProto(store.RecordStatus{Key: key, PrimaryStatus: ledger.StatusSubmitted, VerificationCode: &code})
	if got.VerificationCode != nil || got.AnchoredAt != nil {
		t.Fatal("primary chưa xác nhận: không bao giờ trả mã")
	}
}

// TSA ngừng: bản ghi vẫn được nhận ngay (mắt chuỗi không kèm dấu riêng), trạng thái pending, không mã
// xác minh (task T2.3f, G8).
func TestSubmitAcceptedWhenTSADown(t *testing.T) {
	s := server()
	mem := s.Store.(*memStore)
	s.TSA = &tsa.LinkStamper{TSA: downTSA{}, Cooldown: time.Minute}
	r := req(h32, bcv1.AnchorMode_ANCHOR_MODE_IMMEDIATE, bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_CASE_APPROVAL)
	resp, err := s.SubmitAnchorRecord(context.Background(), r)
	if err != nil {
		t.Fatalf("TSA ngừng không được chặn việc nhận bản ghi: %v", err)
	}
	st := resp.GetStatus()
	if st.GetPrimaryStatus() != bcv1.AnchorStatus_ANCHOR_STATUS_PENDING || st.VerificationCode != nil || st.AnchoredAt != nil {
		t.Fatalf("pending, không mã: %+v", st)
	}
	if len(mem.rows) != 1 {
		t.Fatal("bản ghi phải được nối chuỗi")
	}
}

// Mọi giá trị LedgerRecordType của proto (trừ UNSPECIFIED) ánh xạ 1-1 với ledger.RecordTypes, gồm
// LEDGER_RECORD_TYPE_PRIVACY_REQUEST_DECISION (blockchain V006, task T4.C0).
func TestLedgerRecordTypeMapsBothWays(t *testing.T) {
	n := 0
	for name, v := range bcv1.LedgerRecordType_value {
		if v == 0 {
			continue
		}
		n++
		rt, err := ledger.ParseRecordType(enumName(name, "LEDGER_RECORD_TYPE_"))
		if err != nil {
			t.Fatalf("%s: %v", name, err)
		}
		if got := enumValue(bcv1.LedgerRecordType_value, "LEDGER_RECORD_TYPE_", string(rt)); got != v {
			t.Fatalf("%s: chiều ngược được %d", name, got)
		}
	}
	if n != len(ledger.RecordTypes) {
		t.Fatalf("proto có %d giá trị, ledger_record_type có %d", n, len(ledger.RecordTypes))
	}
	if bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_PRIVACY_REQUEST_DECISION != 10 || bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_RETENTION_LEGAL_HOLD != 11 ||
		bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SETTING_CHANGE != 12 || bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_COMPLAINT_RESPONSE != 13 {
		t.Fatal("số thứ tự trong proto: privacy_request_decision 10, retention_legal_hold 11, setting_change 12, complaint_response 13")
	}
}

// setting_change và complaint_response (blockchain V008) nhận theo lô: không thuộc tập tức thời mặc định.
func TestSubmitSettingAndComplaintBatched(t *testing.T) {
	for _, rt := range []bcv1.LedgerRecordType{bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SETTING_CHANGE,
		bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_COMPLAINT_RESPONSE} {
		s := server()
		s.Immediate = map[ledger.RecordType]bool{}
		for _, m := range ledger.MandatoryImmediate {
			s.Immediate[m] = true
		}
		resp, err := s.SubmitAnchorRecord(context.Background(), req(h32, bcv1.AnchorMode_ANCHOR_MODE_BATCH, rt))
		if err != nil {
			t.Fatalf("%s: %v", rt, err)
		}
		if resp.GetStatus().GetRecord().GetRecordType() != rt || resp.GetStatus().VerificationCode != nil {
			t.Fatalf("%s: trạng thái sai %+v", rt, resp.GetStatus())
		}
		if got := s.Store.(*memStore).lastMode; got != ledger.ModeBatch {
			t.Fatalf("%s phải ghi theo lô, được %q", rt, got)
		}
	}
}

// Quyết định về yêu cầu của chủ thể dữ liệu nằm trong tập tức thời mặc định thì gRPC nâng lên immediate.
func TestSubmitPrivacyDecisionUpgradedToImmediate(t *testing.T) {
	s := server()
	s.Immediate = map[ledger.RecordType]bool{ledger.RecordPrivacyRequestDecision: true}
	r := req(h32, bcv1.AnchorMode_ANCHOR_MODE_BATCH, bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_PRIVACY_REQUEST_DECISION)
	resp, err := s.SubmitAnchorRecord(context.Background(), r)
	if err != nil {
		t.Fatal(err)
	}
	if resp.GetStatus().GetRecord().GetRecordType() != bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_PRIVACY_REQUEST_DECISION {
		t.Fatalf("loại bản ghi trả về sai: %+v", resp.GetStatus())
	}
	if resp.GetStatus().VerificationCode != nil {
		t.Fatal("chưa ghi mốc thì không có mã xác minh")
	}
	if got := s.Store.(*memStore).lastMode; got != ledger.ModeImmediate {
		t.Fatalf("privacy_request_decision trong tập tức thời phải ghi immediate, được %q", got)
	}
}

type failingStatus struct{}

func (failingStatus) Snapshot(context.Context) (ledgerstatus.Snapshot, error) {
	return ledgerstatus.Snapshot{}, errors.New("CSDL ngừng")
}

// Không đọc được trạng thái lớp: UNAVAILABLE để transaction-service từ chối cutover (QT-S2a).
func TestGetLedgerStatusUnavailable(t *testing.T) {
	s := server()
	s.LedgerStatus = failingStatus{}
	if _, err := s.GetLedgerStatus(context.Background(), &bcv1.GetLedgerStatusRequest{}); status.Code(err) != codes.Unavailable {
		t.Fatalf("lỗi đọc phải UNAVAILABLE, được %v", err)
	}
}
