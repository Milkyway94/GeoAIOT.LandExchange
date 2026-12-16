//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/twmb/franz-go/pkg/kgo"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/apperr/pgerr"
	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/adminapi"
	"gddd-cantho/services-go/blockchain/internal/auth"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// alertEvent dựng security.alert_raised v2.
func alertEvent(label, code string, at time.Time) kafka.Envelope {
	officer := uuidFor("officer-" + label)
	p, _ := json.Marshal(map[string]any{"alert_code": code, "actor_label": "canbo.gialap",
		"client_ip_hash": strings.Repeat("ab", 32), "details": map[string]any{"ghi_chu": "dữ liệu giả lập"}})
	return kafka.Envelope{EventID: uuidFor("alert-event-" + label), EventName: ingest.AlertEventName, EventVersion: 2,
		OccurredAt: at, AggregateType: "audit_log", AggregateID: uuidFor("alert-agg-" + label),
		Actor: kafka.Actor{Kind: kafka.ActorOfficer, ID: &officer, Label: "Cán bộ giả lập"}, Payload: p}
}

// Đầu cuối qua Kafka: security.alert_raised (phát hai lần) trên gddd.domain.security, cùng nhóm tiêu thụ
// với audit.entry_recorded → đúng một dòng audit_log security.alert.<alert_code>; security.session_revoked
// cùng topic bị bỏ qua.
//
// Chỉ đọc bản ghi phát từ lúc phép thử bắt đầu, bằng nhóm tiêu thụ riêng: topic gddd.domain.audit còn sự kiện của
// TestKafkaIngestToAnchorConfirmed. Trước T4.29, tên nhóm lấy 8 ký tự đầu của UUIDv7 (đổi sau mỗi 65,5 giây) và
// đọc từ đầu topic: hai phép thử cách nhau quá 65,5 giây (máy tải nặng) thì nhóm mới đọc lại sự kiện case.approve
// của phép thử kia và ghi dòng thứ hai (G-09); dưới 65,5 giây thì trùng nhóm, đọc tiếp offset đã commit.
func TestKafkaAlertToAuditLog(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Minute)
	defer cancel()
	pc, err := kgo.NewClient(append(kafka.ProducerOptions(brokers), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	defer pc.Close()
	producer, err := kafka.NewProducer(pc)
	if err != nil {
		t.Fatal(err)
	}
	since := time.Now()
	ev := alertEvent("kafka", "ip_out_of_range", time.Date(2026, 12, 12, 9, 30, 0, 0, time.UTC))
	other := ev
	other.EventID, other.EventName, other.EventVersion = uuidFor("revoked-kafka"), "security.session_revoked", 1
	for _, x := range []kafka.Envelope{ev, ev, other} {
		if err := producer.Publish(ctx, "ip_out_of_range", x); err != nil {
			t.Fatal(err)
		}
	}
	service := "blockchain-service-itest-" + kafka.NewEventID()
	cc, err := kgo.NewClient(append(kafka.ConsumerOptions(brokers, service, ingest.Topic, ingest.AlertTopic),
		kgo.ConsumeResetOffset(kgo.NewOffset().AfterMilli(since.UnixMilli())), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	defer cc.Close()
	alerts := &ingest.AlertHandler{Store: e.st, Backoff: func(int) time.Duration { return 20 * time.Millisecond }, Logger: discard()}
	route := ingest.Route(map[string]kafka.Handler{ingest.EventName: e.handler.Handle, ingest.AlertEventName: alerts.Handle})
	// Ba bản ghi cùng khoá phân vùng nên xử lý theo thứ tự phát: xử lý xong other thì hai bản của ev đã xong.
	otherDone := make(chan struct{})
	var once sync.Once
	consumer, err := kafka.NewConsumer(cc, kafka.ConsumerConfig{Service: service,
		Handler: func(ctx context.Context, env kafka.Envelope) error {
			if err := route(ctx, env); err != nil {
				return err
			}
			if env.EventID == other.EventID {
				once.Do(func() { close(otherDone) })
			}
			return nil
		},
		Dedup: ingest.Dedup{Store: e.st}, Logger: discard()})
	if err != nil {
		t.Fatal(err)
	}
	rctx, stop := context.WithCancel(ctx)
	done := make(chan error, 1)
	go func() { done <- consumer.Run(rctx) }()
	select {
	case <-otherDone:
	case err := <-done:
		t.Fatalf("consumer dừng trước khi xử lý hết: %v", err)
	case <-ctx.Done():
		t.Fatal("quá hạn chờ xử lý ba bản ghi")
	}
	stop()
	if err := <-done; err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log`); n != 1 {
		t.Fatalf("cảnh báo phát lặp chỉ một dòng, sự kiện khác bỏ qua; được %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE id = $1 AND source_event_id = $1
		AND action_code = 'security.alert.ip_out_of_range' AND client_ip IS NULL AND source_service = 'identity-service'
		AND details->>'severity' = 'warning'`, ev.EventID); n != 1 {
		t.Fatal("dòng cảnh báo phải mang action_code, source_event_id, mức, không có IP dạng rõ")
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain`); n != 0 {
		t.Fatal("cảnh báo không nối chuỗi băm")
	}
}

func readRow(id, action string) canon.AuditRow {
	officer := uuidFor("officer-doc")
	return canon.AuditRow{ID: id, OccurredAt: time.Date(2026, 12, 12, 10, 0, 0, 0, time.UTC), Category: "data_access",
		ActionCode: action, ActionLabel: "Ghi nhận", ActorKind: "officer", ActorOfficerID: &officer, ActorLabel: "Cán bộ giả lập",
		Result: "success", SourceService: "blockchain-service", Details: json.RawMessage(`{"outcome":"handled"}`), AnchorMode: "batch"}
}

// Truy vấn cảnh báo, ghi nhận đã xem (bất biến, một lần), lọc network, anchor_status trên CSDL thật.
func TestSecurityAlertStore(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	alerts := &ingest.AlertHandler{Store: e.st, Backoff: func(int) time.Duration { return 0 }, Logger: discard()}
	base := time.Date(2026, 12, 12, 9, 0, 0, 0, time.UTC)
	for i, c := range []string{"ip_out_of_range", "second_factor_reset", "verification_code_scanning"} {
		if err := alerts.Handle(ctx, alertEvent(c, c, base.Add(time.Duration(i)*time.Minute))); err != nil {
			t.Fatal(err)
		}
	}
	// Dòng nhật ký thường (kể cả dòng ghi lần đọc cảnh báo) không phải cảnh báo.
	if err := e.handler.Handle(ctx, event("thuong", "auth", "", "batch")); err != nil {
		t.Fatal(err)
	}
	if _, err := e.st.RecordAudit(ctx, readRow(uuidFor("doc-1"), "audit.security_alert.read"), nil, nil); err != nil {
		t.Fatal(err)
	}
	all := store.AuditScope{All: true}
	list, _, err := e.st.ListSecurityAlerts(ctx, all, store.AlertFilter{Limit: 50})
	if err != nil || len(list) != 3 || list[0].ActionCode != "security.alert.verification_code_scanning" {
		t.Fatalf("ba cảnh báo, mới trước: %d %v", len(list), err)
	}
	info := "info"
	if l, _, _ := e.st.ListSecurityAlerts(ctx, all, store.AlertFilter{Limit: 50, Severity: &info}); len(l) != 1 {
		t.Fatalf("lọc mức info: %d", len(l))
	}
	if l, _, _ := e.st.ListSecurityAlerts(ctx, store.AuditScope{AdminUnits: []string{"31117"}}, store.AlertFilter{Limit: 50}); len(l) != 0 {
		t.Fatal("cảnh báo không mang địa bàn: cán bộ theo phạm vi không thấy")
	}
	target := uuidFor("alert-event-ip_out_of_range")
	ack := store.AlertAck{AuditLogID: target, ReviewedBy: uuidFor("officer-doc"), Outcome: "handled", Note: "Đã khoá phiên (giả lập)"}
	got, err := e.st.AcknowledgeAlert(ctx, all, ack, readRow(uuidFor("ack-1"), "audit.security_alert.acknowledge"))
	if err != nil || got.Review == nil || got.Review.Outcome != "handled" {
		t.Fatalf("ghi nhận: %+v %v", got.Review, err)
	}
	_, err = e.st.AcknowledgeAlert(ctx, all, ack, readRow(uuidFor("ack-2"), "audit.security_alert.acknowledge"))
	if ae, ok := pgerr.Translate(err); !ok || ae.Code != apperr.ConflictDuplicate {
		t.Fatalf("ghi lần hai phải 23505 → CONFLICT_DUPLICATE: %v", err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE action_code = 'audit.security_alert.acknowledge'`); n != 1 {
		t.Fatalf("lần ghi hỏng không để lại dòng nhật ký (cùng giao dịch): %d", n)
	}
	ack.AuditLogID = uuidFor("audit-thuong")
	if _, err := e.st.AcknowledgeAlert(ctx, all, ack, readRow(uuidFor("ack-3"), "audit.security_alert.acknowledge")); !errors.Is(err, store.ErrNotFound) {
		t.Fatalf("dòng không phải cảnh báo: ErrNotFound, được %v", err)
	}
	no := false
	if l, _, _ := e.st.ListSecurityAlerts(ctx, all, store.AlertFilter{Limit: 50, Reviewed: &no}); len(l) != 2 {
		t.Fatalf("chưa ghi nhận còn 2: %d", len(l))
	}
	if _, err := adminPool.Exec(ctx, `UPDATE blockchain.security_alert_review SET note = 'sua'`); err == nil {
		t.Fatal("security_alert_review bất biến")
	}
	if _, err := adminPool.Exec(ctx, `SET ROLE svc_blockchain; DELETE FROM blockchain.security_alert_review; RESET ROLE`); err == nil {
		t.Fatal("svc_blockchain không được xoá ghi nhận")
	}
	_, _ = adminPool.Exec(ctx, `RESET ROLE`)
}

func TestAuditFilterNetworkAnchorStatus(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	for _, ev := range []kafka.Envelope{event("nw-lo", "case_decision", "case_step_change", "batch"),
		event("nw-ngay", "case_decision", "case_approval", "immediate"), event("nw-khong", "auth", "", "batch")} {
		if err := e.handler.Handle(ctx, ev); err != nil {
			t.Fatal(err)
		}
	}
	ids := func(f store.AuditFilter) []string {
		f.Limit = 50
		rows, _, err := e.st.ListAudit(ctx, store.AuditScope{All: true}, f)
		if err != nil {
			t.Fatal(err)
		}
		var out []string
		for _, r := range rows {
			out = append(out, r.ID)
		}
		return out
	}
	pending, anchored := store.AnchorStatusPending, store.AnchorStatusAnchored
	local, besu := ledger.NetworkLocalHashChain, ledger.NetworkBesu
	if got := ids(store.AuditFilter{AnchorStatus: &pending}); len(got) != 1 || got[0] != uuidFor("audit-nw-lo") {
		t.Fatalf("pending: chỉ bản ghi lô gom chưa vào lô: %v", got)
	}
	if got := ids(store.AuditFilter{AnchorStatus: &anchored}); len(got) != 1 || got[0] != uuidFor("audit-nw-ngay") {
		t.Fatalf("anchored: bản ghi tức thời đã có lô: %v", got)
	}
	if got := ids(store.AuditFilter{Network: &local}); len(got) != 1 {
		t.Fatalf("network local: %v", got)
	}
	if got := ids(store.AuditFilter{Network: &besu}); len(got) != 0 {
		t.Fatalf("network besu: không có lô: %v", got)
	}
	if _, err := e.worker.BuildOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if got := ids(store.AuditFilter{AnchorStatus: &pending}); len(got) != 0 {
		t.Fatalf("sau gom lô không còn pending: %v", got)
	}
}

// Tuyến quản trị trên CSDL thật: proof chờ ghi mốc trả 200 pending, không áp dụng trả
// LEDGER_RECORD_NOT_APPLICABLE, mỗi lần đọc ghi một dòng data_access.
type itVerifier struct{}

func (itVerifier) FromRequest(*http.Request) (auth.Principal, error) {
	return auth.Principal{Subject: "kc", SessionID: "sid-gia-lap"}, nil
}

type itAccess struct{ ctx access.Context }

func (a itAccess) OfficerAccessBySubject(context.Context, string, string) (access.Context, error) {
	return a.ctx, nil
}
func (itAccess) OfficerNames(context.Context, []string) (map[string]access.OfficerName, error) {
	return nil, errors.New("identity-service tạm ngừng")
}

func TestAdminProofPendingAndReadLog(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	for _, ev := range []kafka.Envelope{event("pf-lo", "case_decision", "case_step_change", "batch"), event("pf-khong", "auth", "", "batch")} {
		if err := e.handler.Handle(ctx, ev); err != nil {
			t.Fatal(err)
		}
	}
	officer := uuidFor("officer-admin")
	h := &adminapi.Handler{Verifier: itVerifier{}, Access: itAccess{ctx: access.Context{OfficerID: officer, Active: true,
		RoleCodes: []string{"system_admin"}, PermissionCodes: []string{"audit.read", "security.alert.read"}, HasUnscopedRole: true}},
		Store: e.st, Registry: e.registry, Layers: e.layers, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	mux := http.NewServeMux()
	h.Register(mux)
	get := func(path string) (int, map[string]any) {
		rec := httptest.NewRecorder()
		mux.ServeHTTP(rec, httptest.NewRequest(http.MethodGet, path, nil))
		var m map[string]any
		_ = json.Unmarshal(rec.Body.Bytes(), &m)
		return rec.Code, m
	}
	code, m := get("/api/v1/admin/audit-logs/" + uuidFor("audit-pf-lo") + "/proof")
	d, _ := m["data"].(map[string]any)
	if code != 200 || d["anchor_status"] != "pending" || len(d["anchors"].([]any)) != 0 || d["hash_chain_seq"] == nil {
		t.Fatalf("chờ ghi mốc: %d %v", code, m)
	}
	code, m = get("/api/v1/admin/audit-logs/" + uuidFor("audit-pf-khong") + "/proof")
	if code != 404 || m["error"].(map[string]any)["code"] != "LEDGER_RECORD_NOT_APPLICABLE" {
		t.Fatalf("không áp dụng: %d %v", code, m)
	}
	if code, _ = get("/api/v1/admin/audit-logs/security-alerts"); code != 200 {
		t.Fatalf("security-alerts: %d", code)
	}
	if code, m = get("/api/v1/admin/audit-logs?anchor_status=pending"); code != 200 || len(m["data"].([]any)) != 1 {
		t.Fatalf("lọc pending qua HTTP: %d %v", code, m)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE category = 'data_access' AND actor_officer_id = $1
		AND actor_label = 'Quản trị hệ thống' AND actor_role_code = 'system_admin' AND session_id = 'sid-gia-lap' AND source_event_id IS NULL`, officer); n != 3 {
		t.Fatalf("ba lần đọc thành công (proof, security-alerts, audit-logs) ghi ba dòng, được %d", n)
	}
	if _, err := e.worker.BuildOnce(ctx); err != nil {
		t.Fatal(err)
	}
	code, m = get("/api/v1/admin/audit-logs/" + uuidFor("audit-pf-lo") + "/proof")
	d, _ = m["data"].(map[string]any)
	if code != 200 || d["anchor_status"] != "anchored" || len(d["anchors"].([]any)) != 1 {
		t.Fatalf("sau gom lô: %d %v", code, m)
	}
}
