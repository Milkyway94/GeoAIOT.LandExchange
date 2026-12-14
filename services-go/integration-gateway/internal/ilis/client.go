package ilis

import (
	"context"
	"errors"
	"fmt"
	"io"
	"math/rand/v2"
	"net"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"time"

	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/attribute"
	"go.opentelemetry.io/otel/trace"
	"golang.org/x/time/rate"

	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
)

// EndpointCode là integration_endpoint.code của đầu nối này.
const EndpointCode = "ilis"

// acceptedSchemaVersions là giá trị header X-Ilis-Schema-Version adapter hiểu được. Header vắng
// thì chấp nhận. CẦN CHỐT: CC-08 — iLIS thật có đánh phiên bản lược đồ không.
var acceptedSchemaVersions = map[string]bool{"1": true}

// maxBody giới hạn kích thước phản hồi đọc vào bộ nhớ.
const maxBody = 16 << 20

// CallRecord là siêu dữ liệu một lần gọi HTTP ra iLIS, ứng với một dòng integration_call_log.
// Không có trường nào chứa nội dung thông điệp.
type CallRecord struct {
	OccurredAt time.Time
	Operation  string
	Method     string
	PathMasked string
	HTTPStatus int // 0 khi lỗi ở tầng vận chuyển hoặc không gọi
	ResultCode string
	ErrorClass string // rỗng khi thành công
	Latency    time.Duration
	RetryCount int
	// RecordCount là số bản ghi trả về; -1 khi không áp dụng.
	RecordCount int
	TraceID     string
	RequestID   string
	SyncJobID   string
	// CaseCode là mã hồ sơ của lời gọi (integration_call_log.case_code, land_parcel V013); rỗng khi lời
	// gọi không gắn hồ sơ. Không phải dữ liệu cá nhân.
	CaseCode string
}

// CallObserver nhận mọi lời gọi: ghi integration_call_log và đo độ trễ của đầu nối. Lỗi ghi
// nhật ký không làm hỏng lời gọi nhưng phải được báo ra nhật ký kỹ thuật bởi bên hiện thực.
type CallObserver interface {
	ObserveCall(ctx context.Context, rec CallRecord)
}

// Policy là chính sách thử lại theo docs/05 mục 5.9 (đề xuất, CẦN CHỐT: CC-79).
type Policy struct {
	// TransportBackoff: giãn cách trước lần thử lại thứ i của nhóm transport; số phần tử là số
	// lần thử lại.
	TransportBackoff []time.Duration
	// RateLimitBackoff: giãn cách nhóm rate_limit khi không có Retry-After.
	RateLimitBackoff []time.Duration
	// JitterPercent: nhiễu ngẫu nhiên 0–JitterPercent% cộng thêm.
	JitterPercent int
}

// Options cấu hình Client.
type Options struct {
	BaseURL     string
	BearerToken string
	Timeout     time.Duration
	RatePerSec  int
	RateBurst   int
	Policy      Policy
	Breaker     *Breaker
	Observer    CallObserver
	// Transport thay http.DefaultTransport (kiểm thử chèn header kịch bản của giả lập).
	Transport http.RoundTripper
	// Sleep thay cách chờ giữa các lần thử (kiểm thử). Trả lỗi khi ctx huỷ.
	Sleep func(ctx context.Context, d time.Duration) error
	Now   func() time.Time
}

// Client gọi iLIS qua HTTP: thời hạn mỗi lời gọi, giới hạn tần suất phía sàn, thử lại theo
// nhóm lỗi, bộ ngắt mạch, ghi nhật ký gọi kết nối đã che.
type Client struct {
	base     *url.URL
	token    string
	http     *http.Client
	limiter  *rate.Limiter
	policy   Policy
	breaker  *Breaker
	observer CallObserver
	sleep    func(ctx context.Context, d time.Duration) error
	now      func() time.Time
	tracer   trace.Tracer
}

// NewClient dựng client.
func NewClient(opts Options) (*Client, error) {
	u, err := url.Parse(strings.TrimRight(opts.BaseURL, "/"))
	if err != nil || u.Host == "" {
		return nil, fmt.Errorf("ilis: BaseURL không hợp lệ: %q", opts.BaseURL)
	}
	if opts.Timeout <= 0 || opts.RatePerSec <= 0 || opts.RateBurst <= 0 {
		return nil, errors.New("ilis: thiếu Timeout hoặc giới hạn tần suất")
	}
	if opts.Breaker == nil || opts.Observer == nil {
		return nil, errors.New("ilis: thiếu Breaker hoặc Observer (nhật ký gọi kết nối là bắt buộc)")
	}
	tr := opts.Transport
	if tr == nil {
		tr = http.DefaultTransport
	}
	c := &Client{
		base:     u,
		token:    opts.BearerToken,
		http:     &http.Client{Timeout: opts.Timeout, Transport: tr},
		limiter:  rate.NewLimiter(rate.Limit(opts.RatePerSec), opts.RateBurst),
		policy:   opts.Policy,
		breaker:  opts.Breaker,
		observer: opts.Observer,
		sleep:    opts.Sleep,
		now:      opts.Now,
		tracer:   otel.Tracer("gddd-cantho/services-go/integration-gateway/ilis"),
	}
	if c.sleep == nil {
		c.sleep = sleepCtx
	}
	if c.now == nil {
		c.now = time.Now
	}
	return c, nil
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

type syncJobKey struct{}

// WithSyncJob gắn mã phiên đồng bộ vào context để nhật ký gọi kết nối ghi
// correlated_sync_job_id.
func WithSyncJob(ctx context.Context, id string) context.Context {
	return context.WithValue(ctx, syncJobKey{}, id)
}

func syncJobFrom(ctx context.Context) string {
	id, _ := ctx.Value(syncJobKey{}).(string)
	return id
}

// request mô tả một thao tác.
type request struct {
	operation string
	template  string // đường dẫn theo mẫu, ghi nhật ký
	path      string // đường dẫn thật
	query     url.Values
}

// ListParcels đọc một trang danh mục thửa (ilis_full).
func (c *Client) ListParcels(ctx context.Context, pageSize int, pageToken string) (Page, error) {
	q := url.Values{"page_size": {strconv.Itoa(pageSize)}}
	if pageToken != "" {
		q.Set("page_token", pageToken)
	}
	body, err := c.do(ctx, request{operation: "list_parcels", template: "/ilis/v1/parcels", path: "/ilis/v1/parcels", query: q},
		func(b []byte) (int, error) { p, err := decodePage(b, false); return len(p.Items), err })
	if err != nil {
		return Page{}, err
	}
	return decodePage(body, false)
}

// ListChanges đọc một trang bản ghi có biến động sau since (ilis_delta).
func (c *Client) ListChanges(ctx context.Context, since time.Time, pageSize int, pageToken string) (Page, error) {
	q := url.Values{"since": {since.Format(time.RFC3339)}, "page_size": {strconv.Itoa(pageSize)}}
	if pageToken != "" {
		q.Set("page_token", pageToken)
	}
	body, err := c.do(ctx, request{operation: "list_parcel_changes", template: "/ilis/v1/parcels/changes", path: "/ilis/v1/parcels/changes", query: q},
		func(b []byte) (int, error) { p, err := decodePage(b, true); return len(p.Items), err })
	if err != nil {
		return Page{}, err
	}
	return decodePage(body, true)
}

// GetParcel đọc một thửa theo ilis_parcel_id.
func (c *Client) GetParcel(ctx context.Context, ilisParcelID string) (Parcel, error) {
	body, err := c.do(ctx, request{
		operation: "get_parcel", template: "/ilis/v1/parcels/{ilis_parcel_id}",
		path: "/ilis/v1/parcels/" + url.PathEscape(ilisParcelID),
	}, countOne(decodeParcel))
	if err != nil {
		return Parcel{}, err
	}
	return decodeParcel(body)
}

// GetParcelByLocation đọc một thửa theo số tờ, số thửa, mã phường xã.
func (c *Client) GetParcelByLocation(ctx context.Context, adminUnitCode, mapSheetNo, parcelNo string) (Parcel, error) {
	q := url.Values{"admin_unit_code": {adminUnitCode}, "map_sheet_no": {mapSheetNo}, "parcel_no": {parcelNo}}
	body, err := c.do(ctx, request{
		operation: "get_parcel_by_location", template: "/ilis/v1/parcels/by-location",
		path: "/ilis/v1/parcels/by-location", query: q,
	}, countOne(decodeParcel))
	if err != nil {
		return Parcel{}, err
	}
	return decodeParcel(body)
}

// GetCertificate tra Giấy chứng nhận theo số. Số Giấy chứng nhận bị che trong nhật ký.
func (c *Client) GetCertificate(ctx context.Context, certificateNo string) (CertificateRecord, error) {
	body, err := c.do(ctx, request{
		operation: "get_certificate", template: "/ilis/v1/certificates/{certificate_no}",
		path: "/ilis/v1/certificates/" + url.PathEscape(certificateNo),
	}, countOne(decodeCertificateRecord))
	if err != nil {
		return CertificateRecord{}, err
	}
	return decodeCertificateRecord(body)
}

func countOne[T any](dec func([]byte) (T, error)) func([]byte) (int, error) {
	return func(b []byte) (int, error) {
		_, err := dec(b)
		return 1, err
	}
}

// attemptResult là kết quả một lần gọi HTTP.
type attemptResult struct {
	body       []byte
	status     int
	class      Class // rỗng: thành công
	retryAfter time.Duration
	timeout    bool
	cause      error
}

// do chạy một thao tác: bộ ngắt mạch, giới hạn tần suất, thử lại theo nhóm lỗi. validate kiểm
// lược đồ của phản hồi 2xx và trả số bản ghi.
func (c *Client) do(ctx context.Context, req request, validate func([]byte) (int, error)) ([]byte, error) {
	ctx, span := c.tracer.Start(ctx, "ilis."+req.operation, trace.WithSpanKind(trace.SpanKindClient),
		trace.WithAttributes(attribute.String("gddd.endpoint", EndpointCode)))
	defer span.End()

	reqID := requestid.From(ctx)
	if reqID == "" {
		reqID = requestid.New()
		ctx = requestid.With(ctx, reqID)
	}
	masked := MaskPath(req.template, req.query)

	if !c.breaker.Allow() {
		c.record(ctx, req, masked, attemptResult{class: ClassTransport}, 0, 0, resultcode.CircuitOpen, -1)
		return nil, &Error{Class: ClassTransport, Operation: req.operation, CircuitOpen: true}
	}

	for attempt := 0; ; attempt++ {
		if err := c.limiter.Wait(ctx); err != nil {
			c.breaker.Release()
			return nil, c.ctxError(ctx, req, attempt, err)
		}
		start := c.now()
		res := c.attempt(ctx, req, reqID)
		count := -1
		if res.class == "" {
			n, err := validate(res.body)
			if err != nil {
				res.class, res.cause = ClassContract, err
			} else {
				count = n
			}
		}
		latency := c.now().Sub(start)
		c.record(ctx, req, masked, res, latency, attempt, resultCode(res), count)

		if res.class == "" || res.class == ClassNotFound {
			c.breaker.Success()
			if res.class == ClassNotFound {
				return nil, &Error{Class: ClassNotFound, Operation: req.operation, HTTPStatus: res.status, Attempts: attempt + 1}
			}
			return res.body, nil
		}
		final := &Error{Class: res.class, Operation: req.operation, HTTPStatus: res.status,
			RetryAfter: res.retryAfter, Attempts: attempt + 1, cause: res.cause}
		if ctx.Err() != nil {
			c.breaker.Release()
			return nil, c.ctxError(ctx, req, attempt, ctx.Err())
		}
		wait, retry := c.backoff(res, attempt)
		if !retry {
			c.finish(final)
			return nil, final
		}
		if dl, ok := ctx.Deadline(); ok && c.now().Add(wait).After(dl) {
			// Không đủ thời hạn của bên gọi để chờ lần thử sau: dừng ngay, không giữ kết nối vô ích.
			c.finish(final)
			return nil, final
		}
		if err := c.sleep(ctx, wait); err != nil {
			c.breaker.Release()
			return nil, c.ctxError(ctx, req, attempt, err)
		}
	}
}

// finish cập nhật bộ ngắt mạch sau thao tác lỗi đã hết thử lại.
func (c *Client) finish(e *Error) {
	if e.Class == ClassTransport {
		c.breaker.Failure()
		return
	}
	// auth, contract, rate_limit: đối tác vẫn trả lời, không phải mất kết nối.
	c.breaker.Release()
}

func (c *Client) ctxError(ctx context.Context, req request, attempt int, err error) error {
	return &Error{Class: ClassTransport, Operation: req.operation, Attempts: attempt + 1,
		Deadline: errors.Is(ctx.Err(), context.DeadlineExceeded) || errors.Is(err, context.DeadlineExceeded), cause: err}
}

// backoff trả thời gian chờ trước lần thử lại tiếp theo và có được thử lại không.
func (c *Client) backoff(res attemptResult, attempt int) (time.Duration, bool) {
	var list []time.Duration
	switch res.class {
	case ClassTransport:
		list = c.policy.TransportBackoff
	case ClassRateLimit:
		list = c.policy.RateLimitBackoff
	default:
		return 0, false // auth, contract: không thử lại (docs/05 mục 5.9)
	}
	if attempt >= len(list) {
		return 0, false
	}
	d := list[attempt]
	if res.class == ClassRateLimit && res.retryAfter > 0 {
		d = res.retryAfter
	}
	if c.policy.JitterPercent > 0 && d > 0 {
		// Nhiễu chỉ để giãn các lời gọi thử lại, không cần nguồn ngẫu nhiên an toàn mật mã.
		d += time.Duration(rand.Int64N(int64(d)*int64(c.policy.JitterPercent)/100 + 1)) //nolint:gosec // G404: nhiễu giãn cách
	}
	return d, true
}

func (c *Client) attempt(ctx context.Context, req request, reqID string) attemptResult {
	// req.path đã thoát ký tự (url.PathEscape); giữ nguyên dạng thoát, không thoát lần hai.
	u := *c.base
	u.RawPath = c.base.EscapedPath() + req.path
	p, err := url.PathUnescape(u.RawPath)
	if err != nil {
		return attemptResult{class: ClassContract, cause: err}
	}
	u.Path = p
	if req.query != nil {
		u.RawQuery = req.query.Encode()
	}
	hreq, err := http.NewRequestWithContext(ctx, http.MethodGet, u.String(), nil)
	if err != nil {
		return attemptResult{class: ClassContract, cause: err}
	}
	hreq.Header.Set("Accept", "application/json")
	hreq.Header.Set(requestid.HTTPHeader, reqID)
	if c.token != "" {
		hreq.Header.Set("Authorization", "Bearer "+c.token)
	}
	otel.GetTextMapPropagator().Inject(ctx, headerCarrier(hreq.Header))
	resp, err := c.http.Do(hreq)
	if err != nil {
		return attemptResult{class: ClassTransport, timeout: isTimeout(err), cause: errors.New("lỗi vận chuyển")}
	}
	defer func() { _ = resp.Body.Close() }()
	body, err := io.ReadAll(io.LimitReader(resp.Body, maxBody))
	if err != nil {
		return attemptResult{status: resp.StatusCode, class: ClassTransport, timeout: isTimeout(err), cause: errors.New("đọc phản hồi lỗi")}
	}
	class, ok := classifyStatus(resp.StatusCode)
	res := attemptResult{status: resp.StatusCode, body: body, class: class}
	if !ok {
		if class == ClassRateLimit {
			res.retryAfter = parseRetryAfter(resp.Header.Get("Retry-After"), c.now())
		}
		res.body = nil
		return res
	}
	if v := resp.Header.Get("X-Ilis-Schema-Version"); v != "" && !acceptedSchemaVersions[v] {
		return attemptResult{status: resp.StatusCode, class: ClassContract, cause: schemaErr("phiên bản lược đồ lạ %q", v)}
	}
	return res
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
	case r.class == "":
		return resultcode.OK
	case r.class == ClassNotFound:
		return resultcode.NotFound
	case r.class == ClassContract && r.status >= 200 && r.status < 300:
		return resultcode.SchemaError
	case r.status != 0:
		return resultcode.HTTP(r.status)
	case r.timeout:
		return resultcode.Timeout
	default:
		return resultcode.NetworkError
	}
}

func (c *Client) record(ctx context.Context, req request, masked string, res attemptResult, latency time.Duration, attempt int, code string, count int) {
	traceID := ""
	if sc := trace.SpanContextFromContext(ctx); sc.IsValid() {
		traceID = sc.TraceID().String()
	}
	reqID := requestid.From(ctx)
	if traceID == "" {
		traceID = reqID // chưa có trace (provider noop): dùng mã truy vết yêu cầu
	}
	errClass := ""
	if res.class != "" && code != resultcode.CircuitOpen {
		errClass = callErrorClass(res.class, res.timeout)
	} else if code == resultcode.CircuitOpen {
		errClass = "unavailable"
	}
	c.observer.ObserveCall(ctx, CallRecord{
		OccurredAt:  c.now(),
		Operation:   req.operation,
		Method:      http.MethodGet,
		PathMasked:  masked,
		HTTPStatus:  res.status,
		ResultCode:  code,
		ErrorClass:  errClass,
		Latency:     latency,
		RetryCount:  attempt,
		RecordCount: count,
		TraceID:     traceID,
		RequestID:   reqID,
		SyncJobID:   syncJobFrom(ctx),
	})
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
