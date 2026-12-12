package canon

import (
	"bytes"
	"encoding/json"
	"testing"
	"time"
)

func TestAuditHashStableAcrossDetailsKeyOrder(t *testing.T) {
	at := time.Date(2026, 12, 12, 9, 0, 0, 0, time.FixedZone("ICT", 7*3600))
	a := AuditRow{ID: "1", OccurredAt: at, Category: "case_decision", Details: json.RawMessage(`{"b":1,"a":"x"}`), AnchorMode: "batch"}
	b := a
	b.Details = json.RawMessage(`{ "a" : "x", "b" : 1 }`)
	b.OccurredAt = at.UTC()
	ha, err := AuditHash(a)
	if err != nil {
		t.Fatal(err)
	}
	hb, _ := AuditHash(b)
	if !bytes.Equal(ha, hb) {
		t.Fatal("cùng nội dung phải cùng mã băm")
	}
	b.ActionCode = "case.reject"
	hc, _ := AuditHash(b)
	if bytes.Equal(ha, hc) {
		t.Fatal("khác nội dung phải khác mã băm")
	}
}

func TestNormalizeKeepsNumbers(t *testing.T) {
	out, err := Normalize(json.RawMessage(`{"so":12345678901234567890}`))
	if err != nil || string(out) != `{"so":12345678901234567890}` {
		t.Fatalf("số lớn phải giữ nguyên: %s %v", out, err)
	}
}

func TestDecidedByRef(t *testing.T) {
	r1 := DecidedByRef([]byte("muoi-a"), "id")
	if r1 == DecidedByRef([]byte("muoi-b"), "id") || len(r1) != 64 || r1 == "id" {
		t.Fatal("mã người quyết định phải phụ thuộc muối và không lộ id")
	}
}

func TestAuditBytesVersionByLedgerColumns(t *testing.T) {
	at := time.Date(2026, 12, 12, 9, 0, 0, 0, time.UTC)
	plain := AuditRow{ID: "1", OccurredAt: at, Category: "auth", AnchorMode: "batch"}
	b1, err := AuditBytes(plain)
	if err != nil {
		t.Fatal(err)
	}
	if !bytes.Contains(b1, []byte(`"canonicalization_version":1`)) || bytes.Contains(b1, []byte("ledger_record")) {
		t.Fatalf("bản ghi không có bản ghi ghi mốc giữ phiên bản 1: %s", b1)
	}
	rt, id := "case_approval", "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"
	withLedger := plain
	withLedger.LedgerRecordType, withLedger.LedgerRecordID = &rt, &id
	b2, _ := AuditBytes(withLedger)
	if !bytes.Contains(b2, []byte(`"canonicalization_version":2`)) ||
		!bytes.Contains(b2, []byte(`"ledger_record_id":"`+id+`"`)) || !bytes.Contains(b2, []byte(`"ledger_record_type":"case_approval"`)) {
		t.Fatalf("bản ghi có cột ledger_record dùng phiên bản 2: %s", b2)
	}
	h1, _ := AuditHash(plain)
	h2, _ := AuditHash(withLedger)
	if bytes.Equal(h1, h2) {
		t.Fatal("cột ledger_record phải nằm trong mã băm")
	}
}
