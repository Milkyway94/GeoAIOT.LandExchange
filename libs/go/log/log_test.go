package log

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"log/slog"
	"strings"
	"testing"

	"go.opentelemetry.io/otel/trace"

	"gddd-cantho/libs/go/requestid"
)

func TestRedactString(t *testing.T) {
	tests := []struct {
		name, in, want string
	}{
		{"cccd", "công dân 092012345417 nộp hồ sơ", "công dân 0920•••••417 nộp hồ sơ"},
		{"cccd đầu chuỗi", "092012345417", "0920•••••417"},
		{"di động 0x", "gọi 0912345678 lúc 9h", "gọi 091••••678 lúc 9h"},
		{"di động +84", "sđt +84912345678.", "sđt +84••••••678."},
		{"di động 84", "84387654321", "843•••••321"},
		{"email", "gửi tới nguyen.van.a@example.vn xong", "gửi tới n•••@example.vn xong"},
		{"hai cccd kề nhau", "092012345417,079123456789", "0920•••••417,0791•••••789"},
		{"13 chữ số không phải cccd", "1234567890123", "1234567890123"},
		{"mã hồ sơ giữ nguyên", "HS-2026-000123", "HS-2026-000123"},
		{"số cố định không phải di động", "02923812345", "02923812345"},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			if got := RedactString(tc.in); got != tc.want {
				t.Fatalf("RedactString(%q) = %q, muốn %q", tc.in, got, tc.want)
			}
		})
	}
}

func newTestLogger(t *testing.T) (*slog.Logger, *bytes.Buffer) {
	t.Helper()
	var buf bytes.Buffer
	l, err := New(&buf, Options{Service: "notification-service", Environment: "dev", Level: "debug"})
	if err != nil {
		t.Fatal(err)
	}
	return l, &buf
}

func decode(t *testing.T, buf *bytes.Buffer) map[string]any {
	t.Helper()
	var m map[string]any
	if err := json.Unmarshal(buf.Bytes(), &m); err != nil {
		t.Fatalf("nhật ký không phải JSON: %v\n%s", err, buf.String())
	}
	return m
}

func TestLoggerRedactsEverywhere(t *testing.T) {
	l, buf := newTestLogger(t)
	type citizen struct {
		Name  string `json:"name"`
		Note  string `json:"note"`
		Phone string `json:"phone"`
		ID    int64  `json:"id_number"`
	}
	l.Info("xác minh 092012345417 thất bại",
		slog.String("national_id", "092012345417"),
		slog.String("note", "liên hệ a.b@gov.vn hoặc 0987654321"),
		slog.Group("party", slog.String("email", "x@y.vn"), slog.String("detail", "CCCD 079123456789")),
		slog.Any("err", errors.New("tra 092012345417 lỗi")),
		slog.Any("citizen", citizen{Name: "A", Note: "0912345678", Phone: "0912345678", ID: 92012345417}),
		slog.Int64("raw_id", 79123456789),
		slog.Int64("amount", 1500000),
	)
	out := buf.String()
	for _, leak := range []string{"092012345417", "079123456789", "0987654321", "0912345678", "a.b@gov.vn", "x@y.vn"} {
		if strings.Contains(out, leak) {
			t.Errorf("lộ %q trong nhật ký: %s", leak, out)
		}
	}
	m := decode(t, buf)
	if m["national_id"] != redacted {
		t.Errorf("khoá nhạy cảm phải bị thay toàn bộ, được %v", m["national_id"])
	}
	if m["amount"].(float64) != 1500000 {
		t.Errorf("số tiền không được đổi: %v", m["amount"])
	}
	if m["service"] != "notification-service" || m["env"] != "dev" {
		t.Errorf("thiếu service/env: %v", m)
	}
}

// Số định danh 12 chữ số truyền dạng số nguyên (trong map hay thuộc tính Int64) vẫn bị che.
func TestLoggerRedactsNumericNationalID(t *testing.T) {
	l, buf := newTestLogger(t)
	l.Info("x", slog.Any("c", map[string]any{"id_number": int64(92012345417 * 10)}), slog.Int64("n", 920123454170))
	if strings.Contains(buf.String(), "920123454170") {
		t.Fatalf("lộ số định danh dạng số: %s", buf.String())
	}
}

func TestLoggerAddsTraceAndRequestID(t *testing.T) {
	l, buf := newTestLogger(t)
	tid, _ := trace.TraceIDFromHex("4bf92f3577b34da6a3ce929d0e0e4736")
	sid, _ := trace.SpanIDFromHex("00f067aa0ba902b7")
	ctx := trace.ContextWithSpanContext(context.Background(), trace.NewSpanContext(trace.SpanContextConfig{
		TraceID: tid, SpanID: sid, TraceFlags: trace.FlagsSampled,
	}))
	ctx = requestid.With(ctx, "01JF8K2M4QX7V9ZB3N6T5R8W1A")
	l.InfoContext(ctx, "đã nhận")
	m := decode(t, buf)
	if m[KeyRequestID] != "01JF8K2M4QX7V9ZB3N6T5R8W1A" {
		t.Errorf("request_id: %v", m[KeyRequestID])
	}
	if m[KeyTraceID] != "4bf92f3577b34da6a3ce929d0e0e4736" || m[KeySpanID] != "00f067aa0ba902b7" {
		t.Errorf("trace_id/span_id: %v %v", m[KeyTraceID], m[KeySpanID])
	}
}

func TestLoggerWithoutContextValues(t *testing.T) {
	l, buf := newTestLogger(t)
	l.With(slog.String("k", "v")).WithGroup("g").InfoContext(context.Background(), "m", slog.String("a", "b"))
	m := decode(t, buf)
	if _, ok := m[KeyRequestID]; ok {
		t.Error("không có request_id thì không ghi khoá")
	}
	if g, ok := m["g"].(map[string]any); !ok || g["a"] != "b" {
		t.Errorf("nhóm sai: %v", m)
	}
}

func TestParseLevel(t *testing.T) {
	if _, err := ParseLevel("verbose"); err == nil {
		t.Fatal("mức lạ phải lỗi")
	}
	if lvl, _ := ParseLevel("warn"); lvl != slog.LevelWarn {
		t.Fatalf("được %v", lvl)
	}
	if _, err := New(&bytes.Buffer{}, Options{Level: "nope"}); err == nil {
		t.Fatal("New phải trả lỗi khi mức lạ")
	}
}

func TestMaskNationalIDUsesSharedPattern(t *testing.T) {
	if got := MaskNationalID("092012345417"); got != "0920•••••417" {
		t.Fatalf("MaskNationalID = %q", got)
	}
	if got := MaskNationalID("1234567"); got != "•••••••" {
		t.Fatalf("MaskNationalID 7 chữ số = %q", got)
	}
}
