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
)

type fakeSync struct{ calls []string }

func (f *fakeSync) Enqueue(_ context.Context, jobType, trigger string) (string, error) {
	f.calls = append(f.calls, jobType+"/"+trigger)
	return "0193b8a4-7c1e-7d2a-9f3b-000000000001", nil
}

type fakeAudit struct{ evs []events.Outbox }

func (f *fakeAudit) InsertOutbox(_ context.Context, evs ...events.Outbox) error {
	f.evs = append(f.evs, evs...)
	return nil
}

func newHandler() (*Handler, *fakeSync, *fakeAudit) {
	s, a := &fakeSync{}, &fakeAudit{}
	return &Handler{Token: "bi-mat", Sync: s, Audit: a, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}, s, a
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
	if len(a.evs) != 1 || a.evs[0].EventName != events.AuditEntryRecorded || !strings.Contains(string(a.evs[0].Payload), "webhook.signature_invalid") {
		t.Fatalf("%+v", a.evs)
	}
}

func TestWebhookQueuesEventJob(t *testing.T) {
	h, s, _ := newHandler()
	rec := do(h.Routes(), http.MethodPost, "/api/v1/webhooks/ilis", "Bearer bi-mat", `{"ilis_parcel_id":"ILIS-GL-000001"}`)
	if rec.Code != http.StatusCreated || len(s.calls) != 1 || s.calls[0] != "ilis_delta/event" {
		t.Fatalf("%d %v", rec.Code, s.calls)
	}
	var out map[string]map[string]string
	_ = json.Unmarshal(rec.Body.Bytes(), &out)
	if out["data"]["status"] != "queued" {
		t.Fatal(rec.Body.String())
	}
	if rec := do(h.Routes(), http.MethodPost, "/api/v1/webhooks/ilis", "Bearer bi-mat", `[1]`); rec.Code != http.StatusBadRequest {
		t.Fatal(rec.Code)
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
