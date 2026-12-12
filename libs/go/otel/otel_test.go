package otel

import (
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"testing"

	"go.opentelemetry.io/otel/trace"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
)

func TestSetupWithoutEndpoint(t *testing.T) {
	shutdown, err := Setup(context.Background(), Options{ServiceName: "blockchain-service", Environment: "dev"})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = shutdown(context.Background()) })
	if _, err := Setup(context.Background(), Options{}); err == nil {
		t.Fatal("thiếu ServiceName phải lỗi")
	}
}

func TestHTTPMiddlewarePropagatesTraceAndRequestID(t *testing.T) {
	shutdown, err := Setup(context.Background(), Options{ServiceName: "t"})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = shutdown(context.Background()) })

	var gotReqID string
	var gotTrace trace.SpanContext
	h := HTTPMiddleware(nil, "test", http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		gotReqID = requestid.From(r.Context())
		gotTrace = trace.SpanContextFromContext(r.Context())
		w.WriteHeader(http.StatusNoContent)
	}))

	req := httptest.NewRequest(http.MethodGet, "/x", nil)
	req.Header.Set("traceparent", "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01")
	req.Header.Set(requestid.HTTPHeader, "01JF8K2M4QX7V9ZB3N6T5R8W1A")
	rec := httptest.NewRecorder()
	h.ServeHTTP(rec, req)

	if gotReqID != "01JF8K2M4QX7V9ZB3N6T5R8W1A" || rec.Header().Get(requestid.HTTPHeader) != gotReqID {
		t.Errorf("request id: ctx %q, header %q", gotReqID, rec.Header().Get(requestid.HTTPHeader))
	}
	if gotTrace.TraceID().String() != "4bf92f3577b34da6a3ce929d0e0e4736" {
		t.Errorf("trace_id không lan truyền: %s", gotTrace.TraceID())
	}

	// Không có X-Request-Id thì server sinh.
	rec = httptest.NewRecorder()
	h.ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/x", nil))
	if !requestid.Valid(rec.Header().Get(requestid.HTTPHeader)) {
		t.Error("server phải sinh X-Request-Id")
	}
}

func TestHTTPMiddlewareRecoversPanic(t *testing.T) {
	h := HTTPMiddleware(nil, "test", http.HandlerFunc(func(http.ResponseWriter, *http.Request) {
		panic("hỏng")
	}))
	rec := httptest.NewRecorder()
	h.ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/x", nil))
	if rec.Code != http.StatusInternalServerError {
		t.Fatalf("HTTP %d", rec.Code)
	}
	var body apperr.Body
	if err := json.Unmarshal(rec.Body.Bytes(), &body); err != nil || body.Error.Code != apperr.InternalError || body.Error.RequestID == "" {
		t.Fatalf("thân lỗi sai: %v %s", err, rec.Body.String())
	}
}
