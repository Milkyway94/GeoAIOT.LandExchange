package ingest

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"strings"
	"testing"
	"time"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

type fakeStore struct {
	rows    []canon.AuditRow
	entries []*store.ChainEntry
	failN   int
	dataErr error
}

func (f *fakeStore) RecordAudit(_ context.Context, row canon.AuditRow, e *store.ChainEntry, _ []ledger.Layer) (store.AuditOutcome, error) {
	if f.failN > 0 {
		f.failN--
		return store.AuditOutcome{}, errors.New("CSDL tạm ngừng")
	}
	if f.dataErr != nil {
		return store.AuditOutcome{}, f.dataErr
	}
	f.rows = append(f.rows, row)
	f.entries = append(f.entries, e)
	return store.AuditOutcome{}, nil
}

func (f *fakeStore) FindChain(context.Context, ledger.RecordType, string) (*store.ChainRow, error) {
	return nil, nil
}

type fakeTSA struct{ failN, calls int }

func (f *fakeTSA) Stamp(_ context.Context, d []byte) (tsa.Stamp, error) {
	f.calls++
	if f.failN > 0 {
		f.failN--
		return tsa.Stamp{}, tsa.ErrUnavailable
	}
	return tsa.Stamp{Token: []byte{1}, Authority: "TSA", Time: time.Now()}, nil
}

const officer = "0190a1b2-0000-7000-8000-000000000001"

func envelope(t *testing.T, payload map[string]any) kafka.Envelope {
	t.Helper()
	p, _ := json.Marshal(payload)
	id := officer
	rid := "req-1"
	return kafka.Envelope{EventID: "0190a1b2-0000-7000-8000-0000000000e1", EventName: EventName, EventVersion: 1,
		OccurredAt: time.Date(2026, 12, 12, 10, 0, 0, 0, time.UTC), AggregateType: "audit_log",
		AggregateID: "0190a1b2-0000-7000-8000-0000000000a1",
		Actor:       kafka.Actor{Kind: kafka.ActorOfficer, ID: &id, Label: "Cán bộ A"}, RequestID: &rid, Payload: p}
}

func payload(ledgerRecord any, mode string) map[string]any {
	return map[string]any{"category": "case_decision", "action_code": "case.approve", "action_label": "Duyệt hồ sơ",
		"actor_role_code": "verification_officer", "target_type": "transaction_case",
		"target_id": "0190a1b2-0000-7000-8000-0000000000c1", "target_label": "CT-1", "result": "success",
		"admin_unit_code": nil, "client_ip": "10.0.0.1", "user_agent": nil, "session_id": nil,
		"details": map[string]any{"ghi_chu": "x"}, "is_sensitive": false, "anchor_mode": mode, "ledger_record": ledgerRecord}
}

var record = map[string]any{"record_type": "case_step_change", "record_id": "0190a1b2-0000-7000-8000-0000000000d1",
	"source_table": "case_state_history", "record_hash": strings.Repeat("ab", 32)}

func handler(st *fakeStore, ts *fakeTSA) *Handler {
	return &Handler{Store: st, TSA: &tsa.LinkStamper{TSA: ts, Cooldown: time.Nanosecond}, Immediate: map[ledger.RecordType]bool{ledger.RecordCaseApproval: true},
		Pepper: []byte("muoi-kiem-thu-0123"), Backoff: func(int) time.Duration { return time.Millisecond },
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
}

func TestHandleWritesAuditAndChain(t *testing.T) {
	st, ts := &fakeStore{}, &fakeTSA{}
	if err := handler(st, ts).Handle(context.Background(), envelope(t, payload(record, "batch"))); err != nil {
		t.Fatal(err)
	}
	if len(st.rows) != 1 || st.entries[0] == nil || st.entries[0].TSA == nil {
		t.Fatal("phải ghi audit_log kèm mắt chuỗi có dấu thời gian")
	}
	r := st.rows[0]
	if r.ID != "0190a1b2-0000-7000-8000-0000000000a1" || *r.SourceEventID != "0190a1b2-0000-7000-8000-0000000000e1" ||
		*r.ActorOfficerID != officer || r.AnchorMode != "batch" {
		t.Fatalf("dòng audit sai: %+v", r)
	}
	if st.entries[0].DecidedByRef == nil || *st.entries[0].DecidedByRef == officer {
		t.Fatal("decided_by_ref phải là băm, không phải id rõ")
	}
	if strings.Contains(string(r.Details), `"ledger_record"`) {
		t.Fatal("từ T2.3b ledger_record nằm ở cột riêng, không gắn vào details")
	}
	if r.LedgerRecordType == nil || *r.LedgerRecordType != "case_step_change" ||
		r.LedgerRecordID == nil || *r.LedgerRecordID != "0190a1b2-0000-7000-8000-0000000000d1" {
		t.Fatalf("cột ledger_record_type, ledger_record_id sai: %v %v", r.LedgerRecordType, r.LedgerRecordID)
	}
	if r.SourceService != "unknown" {
		t.Fatalf("sự kiện không mang source_service thì ghi unknown, được %q", r.SourceService)
	}
}

func TestSourceServiceRead(t *testing.T) {
	st := &fakeStore{}
	p := payload(record, "batch")
	p["source_service"] = "transaction-service"
	if err := handler(st, &fakeTSA{}).Handle(context.Background(), envelope(t, p)); err != nil {
		t.Fatal(err)
	}
	if st.rows[0].SourceService != "transaction-service" {
		t.Fatalf("source_service phải lấy từ sự kiện: %q", st.rows[0].SourceService)
	}
}

func TestNonLedgerEventHasNoLedgerColumns(t *testing.T) {
	st := &fakeStore{}
	p := payload(nil, "batch")
	p["category"] = "auth"
	if err := handler(st, &fakeTSA{}).Handle(context.Background(), envelope(t, p)); err != nil {
		t.Fatal(err)
	}
	if st.rows[0].LedgerRecordType != nil || st.rows[0].LedgerRecordID != nil {
		t.Fatal("không có ledger_record thì hai cột rỗng")
	}
}

func TestImmediateTypesUpgradeMode(t *testing.T) {
	st := &fakeStore{}
	rec := map[string]any{}
	for k, v := range record {
		rec[k] = v
	}
	rec["record_type"] = "case_approval"
	if err := handler(st, &fakeTSA{}).Handle(context.Background(), envelope(t, payload(rec, "batch"))); err != nil {
		t.Fatal(err)
	}
	if st.rows[0].AnchorMode != "immediate" {
		t.Fatal("case_approval luôn ghi mốc tức thời")
	}
}

func TestTransientErrorsRetryWithoutDeadLetter(t *testing.T) {
	st, ts := &fakeStore{failN: 2}, &fakeTSA{}
	if err := handler(st, ts).Handle(context.Background(), envelope(t, payload(record, "batch"))); err != nil {
		t.Fatalf("lỗi CSDL phải thử lại đến khi được: %v", err)
	}
	// Dấu đã lấy ở lần đầu được giữ cho các lần thử lại, không xin lại.
	if len(st.rows) != 1 || ts.calls != 1 || st.entries[0].TSA == nil {
		t.Fatalf("rows %d, tsa calls %d", len(st.rows), ts.calls)
	}
}

// G8 (task T2.3f, docs/05 mục 5.17): TSA ngừng thì audit_log và mắt chuỗi ghi ngay ở lần đầu, mắt chuỗi
// không kèm token; không thử lại, không giữ sự kiện chờ TSA.
func TestTSADownWritesImmediatelyWithoutToken(t *testing.T) {
	for _, mode := range []string{"batch", "immediate"} {
		t.Run(mode, func(t *testing.T) {
			st, ts := &fakeStore{}, &fakeTSA{failN: 100}
			h := handler(st, ts)
			h.Backoff = func(int) time.Duration { t.Fatal("không được thử lại vì TSA"); return 0 }
			if err := h.Handle(context.Background(), envelope(t, payload(record, mode))); err != nil {
				t.Fatal(err)
			}
			if len(st.rows) != 1 || st.entries[0] == nil || st.entries[0].TSA != nil || ts.calls != 1 {
				t.Fatalf("phải ghi ngay một lần, mắt chuỗi không token: rows %d, calls %d", len(st.rows), ts.calls)
			}
		})
	}
}

func TestTSAInvalidResponseNotUsed(t *testing.T) {
	st := &fakeStore{}
	h := handler(st, nil)
	h.TSA = &tsa.LinkStamper{TSA: badTSA{}, Cooldown: time.Minute}
	if err := h.Handle(context.Background(), envelope(t, payload(record, "batch"))); err != nil {
		t.Fatal(err)
	}
	if len(st.entries) != 1 || st.entries[0].TSA != nil {
		t.Fatal("token không qua kiểm không được lưu, mắt chuỗi vẫn ghi")
	}
}

type badTSA struct{}

func (badTSA) Stamp(context.Context, []byte) (tsa.Stamp, error) {
	return tsa.Stamp{}, tsa.ErrInvalidResponse
}

func TestContractViolationsArePermanent(t *testing.T) {
	cases := map[string]map[string]any{
		"case_decision thiếu ledger_record": payload(nil, "batch"),
		"anchor_mode lạ":                    payload(record, "skip"),
	}
	bad := payload(record, "batch")
	delete(bad, "client_ip")
	cases["thiếu trường bắt buộc"] = bad
	unknownSvc := payload(record, "batch")
	unknownSvc["source_service"] = "audit-service"
	cases["source_service ngoài catalog"] = unknownSvc
	nullSvc := payload(record, "batch")
	nullSvc["source_service"] = nil
	cases["source_service null"] = nullSvc
	badHash := map[string]any{}
	for k, v := range record {
		badHash[k] = v
	}
	badHash["record_hash"] = "zz"
	cases["record_hash sai"] = payload(badHash, "batch")
	for name, p := range cases {
		t.Run(name, func(t *testing.T) {
			st := &fakeStore{}
			err := handler(st, &fakeTSA{}).Handle(context.Background(), envelope(t, p))
			if !retry.IsPermanent(err) || len(st.rows) != 0 {
				t.Fatalf("muốn lỗi không thử lại, được %v", err)
			}
		})
	}
}

func TestIgnoresOtherEvents(t *testing.T) {
	st := &fakeStore{}
	env := envelope(t, payload(record, "batch"))
	env.EventName = "audit.anchor_confirmed"
	if err := handler(st, &fakeTSA{}).Handle(context.Background(), env); err != nil || len(st.rows) != 0 {
		t.Fatal("sự kiện khác trên topic audit phải bỏ qua")
	}
}

func TestNonLedgerEventNeedsNoTSA(t *testing.T) {
	st, ts := &fakeStore{}, &fakeTSA{}
	p := payload(nil, "batch")
	p["category"] = "auth"
	p["action_code"] = "auth.login"
	if err := handler(st, ts).Handle(context.Background(), envelope(t, p)); err != nil {
		t.Fatal(err)
	}
	if ts.calls != 0 || st.entries[0] != nil {
		t.Fatal("hành động không thuộc danh sách ghi mốc thì không nối chuỗi")
	}
}
