// Package log dựng logger slog dạng JSON cho service Go: gắn request_id, trace_id, span_id từ
// context và che dữ liệu cá nhân trước khi ghi.
//
// Mỗi yêu cầu có một mã truy vết đi xuyên mọi service và xuất hiện trong nhật ký kỹ thuật của
// từng chặng (docs/10 mục 10.6). Nhật ký kỹ thuật tách khỏi audit_log nghiệp vụ.
package log

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"log/slog"
	"strings"

	"go.opentelemetry.io/otel/trace"

	"gddd-cantho/libs/go/requestid"
)

// Tên thuộc tính truy vết.
const (
	KeyRequestID = "request_id"
	KeyTraceID   = "trace_id"
	KeySpanID    = "span_id"
	KeyService   = "service"
	KeyEnv       = "env"
)

// Options cấu hình logger.
type Options struct {
	Service     string
	Environment string
	// Level là debug, info, warn, error. Rỗng là info.
	Level string
}

// ParseLevel đọc mức nhật ký.
func ParseLevel(s string) (slog.Level, error) {
	var lvl slog.Level
	if s == "" {
		return slog.LevelInfo, nil
	}
	if err := lvl.UnmarshalText([]byte(strings.ToUpper(s))); err != nil {
		return slog.LevelInfo, fmt.Errorf("mức nhật ký không hợp lệ %q: %w", s, err)
	}
	return lvl, nil
}

// New dựng logger JSON ghi ra w.
func New(w io.Writer, opts Options) (*slog.Logger, error) {
	lvl, err := ParseLevel(opts.Level)
	if err != nil {
		return nil, err
	}
	base := slog.NewJSONHandler(w, &slog.HandlerOptions{Level: lvl, ReplaceAttr: redactAttr})
	var h slog.Handler = &contextHandler{inner: base}
	logger := slog.New(h)
	if opts.Service != "" {
		logger = logger.With(slog.String(KeyService, opts.Service))
	}
	if opts.Environment != "" {
		logger = logger.With(slog.String(KeyEnv, opts.Environment))
	}
	return logger, nil
}

// contextHandler thêm request_id, trace_id, span_id từ context vào mỗi bản ghi.
type contextHandler struct {
	inner slog.Handler
}

func (h *contextHandler) Enabled(ctx context.Context, l slog.Level) bool {
	return h.inner.Enabled(ctx, l)
}

func (h *contextHandler) Handle(ctx context.Context, r slog.Record) error {
	if ctx != nil {
		r = r.Clone()
		if id := requestid.From(ctx); id != "" {
			r.AddAttrs(slog.String(KeyRequestID, id))
		}
		if sc := trace.SpanContextFromContext(ctx); sc.IsValid() {
			r.AddAttrs(slog.String(KeyTraceID, sc.TraceID().String()), slog.String(KeySpanID, sc.SpanID().String()))
		}
	}
	return h.inner.Handle(ctx, r)
}

func (h *contextHandler) WithAttrs(attrs []slog.Attr) slog.Handler {
	return &contextHandler{inner: h.inner.WithAttrs(attrs)}
}

func (h *contextHandler) WithGroup(name string) slog.Handler {
	return &contextHandler{inner: h.inner.WithGroup(name)}
}

// redactAttr là ReplaceAttr của handler JSON: che theo tên khoá rồi theo mẫu. slog gọi hàm
// này cho mọi thuộc tính lá (kể cả msg và thuộc tính trong nhóm).
func redactAttr(_ []string, a slog.Attr) slog.Attr {
	if a.Key == slog.TimeKey || a.Key == slog.LevelKey {
		return a
	}
	if IsSensitiveKey(a.Key) {
		return slog.String(a.Key, redacted)
	}
	v := a.Value.Resolve()
	switch v.Kind() {
	case slog.KindString:
		return slog.String(a.Key, RedactString(v.String()))
	case slog.KindAny:
		return slog.Attr{Key: a.Key, Value: redactAny(v.Any())}
	case slog.KindInt64, slog.KindUint64:
		// Số định danh hay số điện thoại truyền dạng số nguyên.
		if masked := RedactString(v.String()); masked != v.String() {
			return slog.String(a.Key, masked)
		}
		return slog.Attr{Key: a.Key, Value: v}
	default:
		return slog.Attr{Key: a.Key, Value: v}
	}
}

// redactAny che giá trị kiểu bất kỳ. Lỗi và fmt.Stringer che trên chuỗi; giá trị khác được
// tuần tự hoá JSON để quét, và chỉ thay bằng chuỗi đã che khi có gì để che.
func redactAny(x any) slog.Value {
	switch t := x.(type) {
	case nil:
		return slog.AnyValue(nil)
	case error:
		return slog.StringValue(RedactString(t.Error()))
	case fmt.Stringer:
		return slog.StringValue(RedactString(t.String()))
	case []byte:
		return slog.StringValue(RedactString(string(t)))
	}
	raw, err := json.Marshal(x)
	if err != nil {
		return slog.StringValue(RedactString(fmt.Sprintf("%+v", x)))
	}
	redactedJSON := redactJSON(raw)
	if string(redactedJSON) == string(raw) {
		return slog.AnyValue(x)
	}
	return slog.AnyValue(json.RawMessage(redactedJSON))
}

// redactJSON che theo khoá và theo mẫu trong một tài liệu JSON.
func redactJSON(raw []byte) []byte {
	var doc any
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.UseNumber() // giữ số nguyên lớn (tiền, số định danh) không bị làm tròn qua float64
	if err := dec.Decode(&doc); err != nil {
		return []byte(RedactString(string(raw)))
	}
	out, err := json.Marshal(walk(doc))
	if err != nil {
		return []byte(RedactString(string(raw)))
	}
	return out
}

func walk(v any) any {
	switch t := v.(type) {
	case map[string]any:
		m := make(map[string]any, len(t))
		for k, val := range t {
			if IsSensitiveKey(k) {
				m[k] = redacted
				continue
			}
			m[k] = walk(val)
		}
		return m
	case []any:
		s := make([]any, len(t))
		for i, val := range t {
			s[i] = walk(val)
		}
		return s
	case string:
		return RedactString(t)
	case json.Number:
		// Số định danh lưu dạng số vẫn bị che.
		if masked := RedactString(t.String()); masked != t.String() {
			return masked
		}
		return t
	default:
		return v
	}
}
