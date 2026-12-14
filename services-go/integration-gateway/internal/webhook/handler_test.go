package webhook

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

type fakeSync struct {
	calls []string
	got   []store.WebhookReceipt
	refs  map[string]bool
}

func (f *fakeSync) ReceiveWebhook(_ context.Context, in store.WebhookReceipt) (store.WebhookResult, error) {
	f.got = append(f.got, in)
	if f.refs[in.WebhookRef] {
		return store.WebhookResult{ReceiptID: "r", Duplicate: true}, nil
	}
	f.refs[in.WebhookRef] = true
	f.calls = append(f.calls, in.JobType+"/"+in.Trigger)
	return store.WebhookResult{ReceiptID: "r", SyncJobID: "0193b8a4-7c1e-7d2a-9f3b-000000000001"}, nil
}

type fakeAudit struct{ evs []events.Outbox }

func (f *fakeAudit) InsertOutbox(_ context.Context, evs ...events.Outbox) error {
	f.evs = append(f.evs, evs...)
	return nil
}

func newHandler() (*Handler, *fakeSync, *fakeAudit) {
	s, a := &fakeSync{refs: map[string]bool{}}, &fakeAudit{}
	return &Handler{Token: "bi-mat", Receipts: s, Audit: a, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}, s, a
}

func do(h http.Handler, method, path, auth, body string) *httptest.ResponseRecorder {
	req := httptest.NewRequest(method, path, strings.NewReader(body))
	if auth != "" {
		req.Header.Set("Authorization", auth)
	}
	rec := httptest.NewRecorder()
	h.ServeHTTP(rec, req)
	return rec
}

func TestWebhookRejectsBadTokenAndAudits(t *testing.T) {
	h, s, a := newHandler()
	rec := do(h.Routes(), http.MethodPost, "/api/v1/webhooks/ilis", "Bearer sai", `{}`)
	if rec.Code != http.StatusUnauthorized || len(s.calls) != 0 {
		t.Fatalf("%d %v", rec.Code, s.calls)
	}
	if len(a.evs) != 2 || a.evs[0].EventName != events.AuditEntryRecorded || !strings.Contains(string(a.evs[0].Payload), "webhook.signature_invalid") {
		t.Fatalf("%+v", a.evs)
	}
	// docs/09 mục 9.5 (T3.C2): cảnh báo webhook_signature_invalid đi kèm, trỏ về bản ghi kiểm toán.
	if a.evs[1].EventName != events.SecurityAlertRaised || a.evs[1].AggregateID != a.evs[0].AggregateID ||
		!strings.Contains(string(a.evs[1].Payload), `"alert_code":"webhook_signature_invalid"`) {
		t.Fatalf("cảnh báo: %+v", a.evs[1])
	}
}

func TestWebhookQueuesEventJob(t *testing.T) {
	h, s, _ := newHandler()
	body := `{"webhook_ref":"WH-1","ilis_parcel_id":"ILIS-GL-000001"}`
	rec := do(h.Routes(), http.MethodPost, "/api/v1/webhooks/ilis", "Bearer bi-mat", body)
	if rec.Code != http.StatusCreated || len(s.calls) != 1 || s.calls[0] != "ilis_delta/event" {
		t.Fatalf("%d %v", rec.Code, s.calls)
	}
	var out map[string]map[string]string
	_ = json.Unmarshal(rec.Body.Bytes(), &out)
	if out["data"]["status"] != "queued" || out["data"]["webhook_ref"] != "WH-1" {
		t.Fatal(rec.Body.String())
	}
	// Trùng webhook_ref: không tạo phiên mới.
	rec = do(h.Routes(), http.MethodPost, "/api/v1/webhooks/ilis", "Bearer bi-mat", body)
	_ = json.Unmarshal(rec.Body.Bytes(), &out)
	if rec.Code != http.StatusOK || out["data"]["status"] != "duplicate" || len(s.calls) != 1 {
		t.Fatalf("%d %s %v", rec.Code, rec.Body.String(), s.calls)
	}
	for _, bad := range []string{`[1]`, `{"ilis_parcel_id":"X"}`, `{"webhook_ref":"  "}`, `{"webhook_ref":5}`} {
		if rec := do(h.Routes(), http.MethodPost, "/api/v1/webhooks/ilis", "Bearer bi-mat", bad); rec.Code != http.StatusBadRequest {
			t.Fatal(bad, rec.Code)
		}
	}
}

func TestWebhookStoresMaskedPayloadOnly(t *testing.T) {
	h, s, _ := newHandler()
	body := `{"webhook_ref":"WH-2","full_name":"Nguyễn Văn A","note":"liên hệ 0912345678 hoặc a.b@mail.vn",` +
		`"owners":[{"national_id":"999000000001"},{"ref":"số 999000000002"}],"n":999000000003}`
	if rec := do(h.Routes(), http.MethodPost, "/api/v1/webhooks/ilis", "Bearer bi-mat", body); rec.Code != http.StatusCreated {
		t.Fatal(rec.Code, rec.Body.String())
	}
	got := string(s.got[0].PayloadMasked)
	for _, plain := range []string{"Nguyễn", "0912345678", "a.b@mail.vn", "999000000001", "999000000002", "999000000003"} {
		if strings.Contains(got, plain) {
			t.Fatalf("biên nhận lộ %q: %s", plain, got)
		}
	}
	if !strings.Contains(got, `"webhook_ref":"WH-2"`) || s.got[0].WebhookRef != "WH-2" {
		t.Fatal(got)
	}
}

func TestHealthAndReady(t *testing.T) {
	h, _, _ := newHandler()
	if rec := do(h.Routes(), http.MethodGet, "/healthz", "", ""); rec.Code != 200 {
		t.Fatal(rec.Code)
	}
	h.Ready = func(context.Context) error { return errors.New("db") }
	if rec := do(h.Routes(), http.MethodGet, "/readyz", "", ""); rec.Code != 503 {
		t.Fatal(rec.Code)
	}
}
