// Package connector là client HTTP/JSON dùng chung cho các đầu nối ra hệ thống ngoài có dòng tiền hoặc hồ sơ
// (payment_gateway, treasury, tax, notary — docs/05 mục 5.4 đến 5.7), theo đúng khung của đầu nối iLIS: thời hạn mỗi
// lời gọi, giới hạn tần suất phía sàn, thử lại theo nhóm lỗi docs/05 mục 5.9 (transport, rate_limit thử lại; auth,
// contract không), bộ ngắt mạch, kiểm lược đồ phản hồi, ký thân yêu cầu khi đối tác đòi, và ghi
// integration_call_log cho MỌI lần gọi (kể cả lần thử lại) với đường dẫn đã che, không có nội dung thông điệp.
//
// Thử lại yêu cầu POST chỉ an toàn vì mọi thao tác ghi của các đầu nối này mang mã tham chiếu của sàn
// (order_code, client_ref, request_ref, declaration_ref, dossier_ref) và đối tác trả lại bản ghi cũ khi gặp lại mã
// (idempotent). Adapter không được gửi thao tác ghi thiếu mã tham chiếu.
package connector

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"math/rand/v2"
	"net"
	"net/http"
	"net/url"
	"slices"
	"sort"
	"strconv"
	"strings"
	"time"

	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/attribute"
	"go.opentelemetry.io/otel/trace"
	"golang.org/x/time/rate"

	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
	"gddd-cantho/services-go/integration-gateway/internal/signature"
)

// maxBody giới hạn phản hồi đọc vào bộ nhớ.
const maxBody = 4 << 20

// maskedPlaceholder thay giá trị bị che trong đường dẫn ghi nhật ký.
const maskedPlaceholder = "•"

// Options cấu hình Client.
type Options struct {
	// Endpoint là integration_endpoint.code.
	Endpoint    string
	BaseURL     string
	BearerToken string
	// RequestSecret khác rỗng thì ký thân mọi yêu cầu có thân (gói signature).
	RequestSecret []byte
	Timeout       time.Duration
	RatePerSec    int
	RateBurst     int
	Policy        ilis.Policy
	Breaker       *ilis.Breaker
	Observer      ilis.CallObserver
	// SchemaHeader là header phiên bản lược đồ của đối tác; giá trị khác "1" là lệch hợp đồng. Rỗng thì không kiểm.
	SchemaHeader string
	Transport    http.RoundTripper
	Sleep        func(ctx context.Context, d time.Duration) error
	Now          func() time.Time
}

// Client gọi một đối tác.
type Client struct {
	opts    Options
	base    *url.URL
	http    *http.Client
	limiter *rate.Limiter
	tracer  trace.Tracer
}

// New dựng Client; thiếu Breaker hoặc Observer là lỗi vì nhật ký gọi kết nối là bắt buộc.
func New(opts Options) (*Client, error) {
	u, err := url.Parse(strings.TrimRight(opts.BaseURL, "/"))
	if err != nil || u.Host == "" || (u.Scheme != "http" && u.Scheme != "https") {
		return nil, fmt.Errorf("%s: BaseURL không hợp lệ: %q", opts.Endpoint, opts.BaseURL)
	}
	if opts.Endpoint == "" || opts.Timeout <= 0 || opts.RatePerSec <= 0 || opts.RateBurst <= 0 {
		return nil, fmt.Errorf("%s: thiếu mã đầu nối, Timeout hoặc giới hạn tần suất", opts.Endpoint)
	}
	if opts.Breaker == nil || opts.Observer == nil {
		return nil, fmt.Errorf("%s: thiếu Breaker hoặc Observer (nhật ký gọi kết nối là bắt buộc)", opts.Endpoint)
	}
	tr := opts.Transport
	if tr == nil {
		tr = http.DefaultTransport
	}
	if opts.Sleep == nil {
		opts.Sleep = sleepCtx
	}
	if opts.Now == nil {
		opts.Now = time.Now
	}
	return &Client{opts: opts, base: u, http: &http.Client{Timeout: opts.Timeout, Transport: tr},
		limiter: rate.NewLimiter(rate.Limit(opts.RatePerSec), opts.RateBurst),
		tracer:  otel.Tracer("gddd-cantho/services-go/integration-gateway/connector")}, nil
}

// Endpoint trả mã đầu nối.
func (c *Client) Endpoint() string { return c.opts.Endpoint }

// Request mô tả một thao tác.
type Request struct {
	Operation string
	Method    string
	// Template là đường dẫn theo mẫu ghi nhật ký (đoạn biến thay bằng tên trường), Path là đường dẫn thật đã thoát.
	Template string
	Path     string
	Query    url.Values
	// KeptQuery là tham số truy vấn giữ nguyên giá trị khi ghi nhật ký; tham số khác bị che.
	KeptQuery map[string]bool
	// Body khác nil thì gửi JSON (và ký nếu có RequestSecret).
	Body any
	// Accept là mã HTTP ngoài 2xx mang kết quả nghiệp vụ (409 trùng mã khác nội dung, 422 từ chối...): trả về cho
	// adapter, không thử lại, không tính là đối tác hỏng.
	Accept []int
}

// Response là phản hồi đã kiểm.
type Response struct {
	Status int
	Body   []byte
}

// Validator kiểm lược đồ phản hồi, trả số bản ghi (-1 khi không áp dụng).
type Validator func(status int, body []byte) (int, error)

type attemptResult struct {
	body       []byte
	status     int
	class      ilis.Class
	retryAfter time.Duration
	timeout    bool
	cause      error
}

// Do chạy một thao tác.
func (c *Client) Do(ctx context.Context, req Request, validate Validator) (Response, error) {
	ctx, span := c.tracer.Start(ctx, c.opts.Endpoint+"."+req.Operation, trace.WithSpanKind(trace.SpanKindClient),
		trace.WithAttributes(attribute.String("gddd.endpoint", c.opts.Endpoint)))
	defer span.End()
	if requestid.From(ctx) == "" {
		ctx = requestid.With(ctx, requestid.New())
	}
	masked := MaskPath(req.Template, req.Query, req.KeptQuery)
	var payload []byte
	if req.Body != nil {
		b, err := json.Marshal(req.Body)
		if err != nil {
			return Response{}, fmt.Errorf("%s %s: tuần tự hoá thân: %w", c.opts.Endpoint, req.Operation, err)
		}
		payload = b
	}
	if !c.opts.Breaker.Allow() {
		c.record(ctx, req, masked, attemptResult{class: ilis.ClassTransport}, 0, 0, resultcode.CircuitOpen, -1)
		return Response{}, &Error{Endpoint: c.opts.Endpoint, Class: ilis.ClassTransport, Operation: req.Operation, CircuitOpen: true}
	}
	for attempt := 0; ; attempt++ {
		if err := c.limiter.Wait(ctx); err != nil {
			c.opts.Breaker.Release()
			return Response{}, c.ctxError(ctx, req, attempt, err)
		}
		start := c.opts.Now()
		res := c.attempt(ctx, req, payload)
		count := -1
		if res.class == "" {
			n, err := validate(res.status, res.body)
			if err != nil {
				res.class, res.cause = ilis.ClassContract, err
			} else {
				count = n
			}
		}
		c.record(ctx, req, masked, res, c.opts.Now().Sub(start), attempt, resultCode(res), count)
		if res.class == "" || res.class == ilis.ClassNotFound {
			c.opts.Breaker.Success()
			if res.class == ilis.ClassNotFound {
				return Response{}, &Error{Endpoint: c.opts.Endpoint, Class: ilis.ClassNotFound, Operation: req.Operation,
					HTTPStatus: res.status, Attempts: attempt + 1}
			}
			return Response{Status: res.status, Body: res.body}, nil
		}
		final := &Error{Endpoint: c.opts.Endpoint, Class: res.class, Operation: req.Operation, HTTPStatus: res.status,
			RetryAfter: res.retryAfter, Attempts: attempt + 1, cause: res.cause}
		if ctx.Err() != nil {
			c.opts.Breaker.Release()
			return Response{}, c.ctxError(ctx, req, attempt, ctx.Err())
		}
		wait, retry := c.backoff(res, attempt)
		if !retry {
			c.finish(final)
			return Response{}, final
		}
		if dl, ok := ctx.Deadline(); ok && c.opts.Now().Add(wait).After(dl) {
			c.finish(final)
			return Response{}, final
		}
		if err := c.opts.Sleep(ctx, wait); err != nil {
			c.opts.Breaker.Release()
			return Response{}, c.ctxError(ctx, req, attempt, err)
		}
	}
}

func (c *Client) finish(e *Error) {
	if e.Class == ilis.ClassTransport {
		c.opts.Breaker.Failure()
		return
	}
	c.opts.Breaker.Release()
}

func (c *Client) ctxError(ctx context.Context, req Request, attempt int, err error) error {
	return &Error{Endpoint: c.opts.Endpoint, Class: ilis.ClassTransport, Operation: req.Operation, Attempts: attempt + 1,
		Deadline: errors.Is(ctx.Err(), context.DeadlineExceeded) || errors.Is(err, context.DeadlineExceeded), cause: err}
}

func (c *Client) backoff(res attemptResult, attempt int) (time.Duration, bool) {
	var list []time.Duration
	switch res.class {
	case ilis.ClassTransport:
		list = c.opts.Policy.TransportBackoff
	case ilis.ClassRateLimit:
		list = c.opts.Policy.RateLimitBackoff
	default:
		return 0, false // auth, contract: không thử lại (docs/05 mục 5.9)
	}
	if attempt >= len(list) {
		return 0, false
	}
	d := list[attempt]
	if res.class == ilis.ClassRateLimit && res.retryAfter > 0 {
		d = res.retryAfter
	}
	if p := c.opts.Policy.JitterPercent; p > 0 && d > 0 {
		d += time.Duration(rand.Int64N(int64(d)*int64(p)/100 + 1)) //nolint:gosec // G404: nhiễu giãn cách, không cần mật mã
	}
	return d, true
}

func (c *Client) attempt(ctx context.Context, req Request, payload []byte) attemptResult {
	u := *c.base
	u.RawPath = c.base.EscapedPath() + req.Path
	p, err := url.PathUnescape(u.RawPath)
	if err != nil {
		return attemptResult{class: ilis.ClassContract, cause: err}
	}
	u.Path = p
	if req.Query != nil {
		u.RawQuery = req.Query.Encode()
	}
	var body io.Reader
	if payload != nil {
		body = bytes.NewReader(payload)
	}
	hreq, err := http.NewRequestWithContext(ctx, req.Method, u.String(), body)
	if err != nil {
		return attemptResult{class: ilis.ClassContract, cause: err}
	}
	hreq.Header.Set("Accept", "application/json")
	hreq.Header.Set(requestid.HTTPHeader, requestid.From(ctx))
	if payload != nil {
		hreq.Header.Set("Content-Type", "application/json")
		if len(c.opts.RequestSecret) > 0 {
			signature.SignRequest(hreq.Header, c.opts.RequestSecret, c.opts.Now(), payload)
		}
	}
	if c.opts.BearerToken != "" {
		hreq.Header.Set("Authorization", "Bearer "+c.opts.BearerToken)
	}
	otel.GetTextMapPropagator().Inject(ctx, headerCarrier(hreq.Header))
	resp, err := c.http.Do(hreq)
	if err != nil {
		return attemptResult{class: ilis.ClassTransport, timeout: isTimeout(err), cause: errors.New("lỗi vận chuyển")}
	}
	defer func() { _ = resp.Body.Close() }()
	b, err := io.ReadAll(io.LimitReader(resp.Body, maxBody))
	if err != nil {
		return attemptResult{status: resp.StatusCode, class: ilis.ClassTransport, timeout: isTimeout(err), cause: errors.New("đọc phản hồi lỗi")}
	}
	res := attemptResult{status: resp.StatusCode, body: b}
	if !slices.Contains(req.Accept, resp.StatusCode) {
		res.class = classifyStatus(resp.StatusCode)
	}
	if res.class != "" {
		if res.class == ilis.ClassRateLimit {
			res.retryAfter = parseRetryAfter(resp.Header.Get("Retry-After"), c.opts.Now())
		}
		res.body = nil
		return res
	}
	if h := c.opts.SchemaHeader; h != "" {
		if v := resp.Header.Get(h); v != "" && v != "1" {
			return attemptResult{status: resp.StatusCode, class: ilis.ClassContract, cause: fmt.Errorf("phiên bản lược đồ lạ %q", v)}
		}
	}
	return res
}

// classifyStatus phân loại mã HTTP theo docs/05 mục 5.9.
func classifyStatus(status int) ilis.Class {
	switch {
	case status >= 200 && status < 300:
		return ""
	case status == 401 || status == 403:
		return ilis.ClassAuth
	case status == 429:
		return ilis.ClassRateLimit
	case status == 404:
		return ilis.ClassNotFound
	case status >= 500 || status == 408:
		return ilis.ClassTransport
	default:
		return ilis.ClassContract
	}
}

func isTimeout(err error) bool {
	var ne net.Error
	return errors.As(err, &ne) && ne.Timeout() || errors.Is(err, context.DeadlineExceeded)
}

func parseRetryAfter(v string, now time.Time) time.Duration {
	if v == "" {
		return 0
	}
	if n, err := strconv.Atoi(strings.TrimSpace(v)); err == nil && n >= 0 {
		return time.Duration(n) * time.Second
	}
	if t, err := http.ParseTime(v); err == nil && t.After(now) {
		return t.Sub(now)
	}
	return 0
}

// resultCode chọn mã theo danh mục QT-IL10 (gói resultcode).
func resultCode(r attemptResult) string {
	switch {
	case r.class == "" && r.status >= 200 && r.status < 300:
		return resultcode.OK
	case r.class == "":
		return resultcode.HTTP(r.status) // kết quả nghiệp vụ trong Accept
	case r.class == ilis.ClassNotFound:
		return resultcode.NotFound
	case r.class == ilis.ClassContract && r.status >= 200 && r.status < 300:
		return resultcode.SchemaError
	case r.status != 0:
		return resultcode.HTTP(r.status)
	case r.timeout:
		return resultcode.Timeout
	default:
		return resultcode.NetworkError
	}
}

// callErrorClass ánh xạ nhóm lỗi sang integration_call_log.error_class (chk_icl_error_class).
func callErrorClass(c ilis.Class, timeout bool) string {
	switch c {
	case ilis.ClassTransport:
		if timeout {
			return "timeout"
		}
		return "unavailable"
	case ilis.ClassRateLimit:
		return "rate_limit"
	case ilis.ClassAuth:
		return "auth"
	case ilis.ClassContract:
		return "bad_request"
	case ilis.ClassNotFound, "":
		return ""
	}
	return "other"
}

func (c *Client) record(ctx context.Context, req Request, masked string, res attemptResult, latency time.Duration, attempt int, code string, count int) {
	traceID := ""
	if sc := trace.SpanContextFromContext(ctx); sc.IsValid() {
		traceID = sc.TraceID().String()
	}
	reqID := requestid.From(ctx)
	if traceID == "" {
		traceID = reqID
	}
	errClass := callErrorClass(res.class, res.timeout)
	if code == resultcode.CircuitOpen {
		errClass = "unavailable"
	}
	c.opts.Observer.ObserveCall(ctx, ilis.CallRecord{OccurredAt: c.opts.Now(), Operation: req.Operation, Method: req.Method,
		PathMasked: masked, HTTPStatus: res.status, ResultCode: code, ErrorClass: errClass, Latency: latency,
		RetryCount: attempt, RecordCount: count, TraceID: traceID, RequestID: reqID, CaseCode: CaseCodeFrom(ctx)})
}

type caseCodeKey struct{}

// WithCaseCode gắn mã hồ sơ của lời gọi vào ngữ cảnh để mọi dòng integration_call_log của lời gọi đó (kể cả lần
// thử lại) mang case_code (land_parcel V013, docs/04 QT-IL8). Mã hồ sơ không phải dữ liệu cá nhân.
func WithCaseCode(ctx context.Context, caseCode string) context.Context {
	return context.WithValue(ctx, caseCodeKey{}, strings.TrimSpace(caseCode))
}

// CaseCodeFrom đọc mã hồ sơ đã gắn; rỗng khi không có.
func CaseCodeFrom(ctx context.Context) string {
	v, _ := ctx.Value(caseCodeKey{}).(string)
	return v
}

// MaskPath dựng request_path_masked: đường dẫn theo mẫu, tham số truy vấn ngoài kept bị che, rồi qua bộ che CCCD,
// số điện thoại, email của libs/go/log. Che trước khi ghi (docs/09 mục 9.11).
func MaskPath(template string, query url.Values, kept map[string]bool) string {
	out := template
	if len(query) > 0 {
		keys := make([]string, 0, len(query))
		for k := range query {
			keys = append(keys, k)
		}
		sort.Strings(keys)
		parts := make([]string, 0, len(keys))
		for _, k := range keys {
			v := maskedPlaceholder
			if kept[k] {
				v = query.Get(k)
			}
			parts = append(parts, url.QueryEscape(k)+"="+v)
		}
		out += "?" + strings.Join(parts, "&")
	}
	return golog.RedactString(out)
}

func sleepCtx(ctx context.Context, d time.Duration) error {
	if d <= 0 {
		return ctx.Err()
	}
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-ctx.Done():
		return ctx.Err()
	case <-t.C:
		return nil
	}
}

type headerCarrier http.Header

func (h headerCarrier) Get(k string) string { return http.Header(h).Get(k) }
func (h headerCarrier) Set(k, v string)     { http.Header(h).Set(k, v) }
func (h headerCarrier) Keys() []string {
	out := make([]string, 0, len(h))
	for k := range h {
		out = append(out, k)
	}
	return out
}
