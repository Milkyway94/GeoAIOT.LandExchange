// Package config khai báo cấu hình của integration-gateway trên libs/go/config.
//
// Không có khoá nào bật hoặc tắt nhật ký gọi kết nối, hàng đợi lỗi đồng bộ hay ghi mốc
// (CLAUDE.md ràng buộc 6; libs/go/config từ chối khoá bật tắt ghi mốc). Giá trị nào tài liệu
// chưa chốt và không có mặc định thì là khoá bắt buộc, thiếu là lỗi lúc khởi động.
package config

import (
	"errors"
	"fmt"
	"math/big"
	"net"
	"net/url"
	"strings"
	"time"

	libcfg "gddd-cantho/libs/go/config"
)

// Config là toàn bộ cấu hình của service.
type Config struct {
	libcfg.Base

	// GRPCAddr là địa chỉ lắng nghe gRPC (IlisService, health).
	GRPCAddr string `env:"GDDD_GRPC_ADDR" required:"true"`
	// HTTPAddr là địa chỉ lắng nghe HTTP: /healthz, /readyz, POST /api/v1/webhooks/ilis.
	HTTPAddr string `env:"GDDD_HTTP_ADDR" required:"true"`
	// ShutdownGrace là thời gian dừng êm.
	ShutdownGrace time.Duration `env:"GDDD_SHUTDOWN_GRACE" default:"15s"`

	// PGURL là chuỗi kết nối PostgreSQL bằng tài khoản svc_integration_gateway (db/README.md
	// mục "Tài khoản cơ sở dữ liệu"). Mật khẩu lấy từ Secret, không từ tệp trong kho.
	PGURL string `env:"GDDD_PG_URL" required:"true" secret:"true"`

	// KafkaBrokers là danh sách broker Kafka, phân cách bằng dấu phẩy.
	KafkaBrokers []string `env:"GDDD_KAFKA_BROKERS" required:"true"`
	// OutboxPollInterval là chu kỳ job phát hộp thư ra sang Kafka.
	OutboxPollInterval time.Duration `env:"GDDD_OUTBOX_POLL_INTERVAL" default:"1s"`
	// OutboxBatchSize là số sự kiện tối đa mỗi lượt phát.
	OutboxBatchSize int `env:"GDDD_OUTBOX_BATCH_SIZE" default:"100"`

	// RedisURL là chuỗi kết nối Redis của kho khử trùng sự kiện tiêu thụ theo event_id
	// (libs/go/dedup, QT-E1), ví dụ redis://:mat-khau@host:6379/0.
	RedisURL string `env:"GDDD_REDIS_URL" required:"true" secret:"true"`

	// LandParcelGRPCAddr là địa chỉ gRPC của land-parcel-service (đọc bản sao và danh mục
	// hành chính theo phiên bản để so khớp).
	LandParcelGRPCAddr string `env:"GDDD_LAND_PARCEL_GRPC_ADDR" required:"true"`

	Ilis Ilis `prefix:"GDDD_ILIS_"`

	// IdentityGRPCAddr là địa chỉ gRPC của identity-service (AccessService: mã quyền và phạm vi
	// dữ liệu của cán bộ, đọc ở mỗi yêu cầu theo docs/06 mục 5.3, AC-005).
	IdentityGRPCAddr string `env:"GDDD_IDENTITY_GRPC_ADDR" required:"true"`

	// BlockchainGRPCAddr là địa chỉ gRPC của blockchain-service (AnchorService: CHỈ đọc trạng thái
	// ghi mốc cho SyncError.anchor, task T2.10c). Đường ghi mốc là sự kiện qua hộp thư ra, không
	// phụ thuộc khoá này; không có khoá nào tắt ghi mốc (CLAUDE.md ràng buộc 6).
	BlockchainGRPCAddr string `env:"GDDD_BLOCKCHAIN_GRPC_ADDR" required:"true"`
	// AnchorReadTimeout là hạn lời gọi đọc trạng thái ghi mốc; quá hạn thì anchor null.
	// CẦN CHỐT: CC-185 (trước là T2.10c-ANCHOR-READ-TIMEOUT) — tài liệu chưa có giá trị; mặc định đề xuất 2s.
	AnchorReadTimeout time.Duration `env:"GDDD_BLOCKCHAIN_ANCHOR_READ_TIMEOUT" default:"2s"`

	// OfficerRealm là realm cán bộ của Keycloak cho tuyến /api/v1/admin/** (KC-01).
	OfficerRealm OfficerRealm `prefix:"GDDD_OFFICER_REALM_"`

	// NationalIDPepper là muối cố định của băm số định danh theo ADR-011
	// (sha256(value || pepper)); phải trùng với land-parcel-service và identity-service.
	NationalIDPepper string `env:"GDDD_NATIONAL_ID_PEPPER" required:"true" secret:"true"`

	// Bốn đầu nối có dòng tiền hoặc hồ sơ (task T3.1). Ở máy phát triển và kiểm thử, BaseURL trỏ tới giả lập
	// infra/mocks (payment-gateway, treasury, tax, notary), không bao giờ trỏ tới hệ thống thật.
	// CẦN CHỐT: CC-16 (Cổng thanh toán), CC-15 (Kho bạc), CC-17 (Thuế), CC-18 (công chứng), CC-12 (trục LGSP).
	Payment  Partner `prefix:"GDDD_PAYMENT_"`
	Treasury Partner `prefix:"GDDD_TREASURY_"`
	Tax      Partner `prefix:"GDDD_TAX_"`
	Notary   Partner `prefix:"GDDD_NOTARY_"`

	// ExportMaxRecords là số bản ghi tối đa kết xuất nhật ký gọi kết nối không cần phê duyệt (docs/04 QT-IL7, AC-032:
	// 500). CẦN CHỐT: T3.1-EXPORT-THRESHOLD — nguồn chuẩn là system_setting export_approval_records của
	// reporting-service; integration-gateway chưa có đường đọc nên để cấu hình.
	ExportMaxRecords int `env:"GDDD_INTEGRATION_EXPORT_MAX_RECORDS" default:"500"`

	// TaxPoll là tác vụ tax_obligation thăm dò tax_declaration_tracking (land_parcel V013, task T3.1b).
	TaxPoll TaxPoll `prefix:"GDDD_TAX_POLL_"`

	// TreasuryHoldingAccountPerCase bật TreasuryService.OpenHoldingAccount (mỗi hồ sơ một tài khoản tạm giữ). Mặc định
	// false: transaction-service dùng một tài khoản tạm giữ chung (FinanceOptions.HoldingAccount). CẦN CHỐT: CC-15.
	TreasuryHoldingAccountPerCase bool `env:"GDDD_TREASURY_HOLDING_ACCOUNT_PER_CASE" default:"false"`
}

// TaxPoll cấu hình tác vụ tax_obligation. CẦN CHỐT: CC-17 — tài liệu chưa có khoảng thăm dò, số lần tối đa (land_parcel
// V013 ghi là cấu hình của integration-gateway). Mặc định dưới đây là đề xuất tạm của task T3.1b để compose chạy được;
// MaxPolls = 0 là không tự bỏ theo dõi (không đặt số lần tối đa khi chưa chốt).
type TaxPoll struct {
	// Interval là khoảng giữa hai lần thăm dò một tờ khai.
	Interval time.Duration `env:"INTERVAL" default:"1m"`
	// MaxPolls là số lần thăm dò tối đa trước khi đánh dấu abandoned; 0 là không giới hạn.
	MaxPolls int `env:"MAX_ATTEMPTS" default:"0"`
	// BatchSize là số tờ khai mỗi lượt; Tick là chu kỳ tìm tờ khai đến hạn.
	BatchSize int           `env:"BATCH_SIZE" default:"50"`
	Tick      time.Duration `env:"TICK" default:"15s"`
}

// Partner là cấu hình một đầu nối đối tác (Cổng thanh toán, Kho bạc, Thuế, công chứng). Các số chưa có trong tài
// liệu là khoá bắt buộc; giãn cách thử lại theo đề xuất docs/05 mục 5.9 (CẦN CHỐT: CC-79).
type Partner struct {
	BaseURL string `env:"BASE_URL" required:"true"`
	// CẦN CHỐT: CC-12 — mTLS (treasury, tax) hay khoá API kèm chữ ký (payment_gateway, notary) theo
	// integration_endpoint.auth_method; giả lập dùng Bearer. Rỗng thì không gửi Authorization.
	BearerToken string `env:"BEARER_TOKEN" secret:"true"`
	// RequestSecret là khoá ký thân yêu cầu gửi đối tác (gói signature). Bắt buộc với payment_gateway, notary
	// (auth_method api_key_signed).
	RequestSecret string `env:"REQUEST_SECRET" secret:"true"`
	// WebhookSecrets là các khoá kiểm chữ ký webhook vào, phân cách bằng dấu phẩy (nhiều khoá khi xoay khoá).
	// Bắt buộc với payment_gateway, treasury, notary để webhook không bao giờ mở.
	WebhookSecrets string `env:"WEBHOOK_SECRET" secret:"true"`
	// CẦN CHỐT: CC-16 — độ lệch thời gian tối đa của chữ ký webhook (chống phát lại); đề xuất 5 phút.
	WebhookTolerance time.Duration `env:"WEBHOOK_TOLERANCE" default:"5m"`
	// CẦN CHỐT: CC-16 — dải IP nguồn được gửi webhook; rỗng thì không lọc theo IP (vẫn kiểm chữ ký).
	WebhookAllowedCIDRs []string `env:"WEBHOOK_ALLOWED_CIDRS"`
	// Thời hạn mỗi lời gọi, giới hạn tần suất, bộ ngắt mạch: tài liệu chưa có số nên bắt buộc khai.
	HTTPTimeout             time.Duration `env:"HTTP_TIMEOUT" required:"true"`
	RateLimitPerSecond      int           `env:"RATE_LIMIT_PER_SECOND" required:"true"`
	RateLimitBurst          int           `env:"RATE_LIMIT_BURST" required:"true"`
	TransportBackoff        []string      `env:"TRANSPORT_BACKOFF" default:"30s,2m,8m,30m,2h"`
	RateLimitBackoff        []string      `env:"RATE_LIMIT_BACKOFF" default:"5m,15m,30m,1h,2h"`
	JitterPercent           int           `env:"JITTER_PERCENT" default:"20"`
	CircuitFailureThreshold int           `env:"CIRCUIT_FAILURE_THRESHOLD" required:"true"`
	CircuitOpenDuration     time.Duration `env:"CIRCUIT_OPEN_DURATION" required:"true"`
}

// validate kiểm một đầu nối đối tác; prefix là tiền tố khoá để báo lỗi.
func (p Partner) validate(prefix string, needRequestSecret, needWebhook bool) []error {
	var errs []error
	if u, err := url.Parse(p.BaseURL); err != nil || (u.Scheme != "http" && u.Scheme != "https") || u.Host == "" {
		errs = append(errs, fmt.Errorf("%sBASE_URL không hợp lệ: %q", prefix, p.BaseURL))
	}
	if p.HTTPTimeout <= 0 || p.RateLimitPerSecond <= 0 || p.RateLimitBurst <= 0 || p.CircuitFailureThreshold <= 0 || p.CircuitOpenDuration <= 0 {
		errs = append(errs, fmt.Errorf("%sHTTP_TIMEOUT, RATE_LIMIT_*, CIRCUIT_* phải > 0", prefix))
	}
	if p.JitterPercent < 0 || p.JitterPercent > 100 {
		errs = append(errs, fmt.Errorf("%sJITTER_PERCENT trong khoảng 0–100", prefix))
	}
	for name, list := range map[string][]string{"TRANSPORT_BACKOFF": p.TransportBackoff, "RATE_LIMIT_BACKOFF": p.RateLimitBackoff} {
		if _, err := ParseDurations(list); err != nil {
			errs = append(errs, fmt.Errorf("%s%s: %w", prefix, name, err))
		}
	}
	if needRequestSecret && len(p.RequestSecret) < 16 {
		errs = append(errs, fmt.Errorf("%sREQUEST_SECRET bắt buộc, tối thiểu 16 ký tự", prefix))
	}
	if needWebhook {
		if len(strings.TrimSpace(p.WebhookSecrets)) < 16 {
			errs = append(errs, fmt.Errorf("%sWEBHOOK_SECRET bắt buộc, tối thiểu 16 ký tự", prefix))
		}
		if p.WebhookTolerance <= 0 {
			errs = append(errs, fmt.Errorf("%sWEBHOOK_TOLERANCE phải > 0", prefix))
		}
	}
	if _, err := ParseCIDRs(p.WebhookAllowedCIDRs); err != nil {
		errs = append(errs, fmt.Errorf("%sWEBHOOK_ALLOWED_CIDRS: %w", prefix, err))
	}
	return errs
}

// ParseCIDRs đọc danh sách dải IP.
func ParseCIDRs(items []string) ([]*net.IPNet, error) {
	var out []*net.IPNet
	for _, s := range items {
		if s = strings.TrimSpace(s); s == "" {
			continue
		}
		_, n, err := net.ParseCIDR(s)
		if err != nil {
			return nil, fmt.Errorf("dải IP không hợp lệ %q", s)
		}
		out = append(out, n)
	}
	return out, nil
}

// OfficerRealm là cấu hình kiểm token realm cán bộ (docs/06 mục 5.3 KC-01): khoá công khai lấy
// từ JWKS, kiểm iss, aud, thời hạn.
type OfficerRealm struct {
	// Issuer là giá trị iss, ví dụ http://keycloak:8080/realms/officers.
	Issuer string `env:"ISSUER" required:"true"`
	// Audience là aud bắt buộc (mapper audience-gddd-admin-api của client officer-portal).
	Audience string `env:"AUDIENCE" default:"gddd-admin-api"`
	// JWKSURL là địa chỉ JWKS của realm.
	JWKSURL string `env:"JWKS_URL" required:"true"`
	// Không có khoá chọn claim mang officer.id: cán bộ tra bằng sub (officer.external_id, AC-063)
	// qua AccessService.GetOfficerAccessContextByExternalId (CC-106, task T2.C2).
}

// Ilis là cấu hình đầu nối VNPT iLIS. Ở máy phát triển và kiểm thử, BaseURL trỏ tới giả lập
// infra/mocks/ilis (cổng 15490 của infra/compose), không bao giờ trỏ tới iLIS thật.
type Ilis struct {
	// CẦN CHỐT: CC-08 — iLIS thật chưa có tài liệu API; đường dẫn adapter dùng là đề xuất phía
	// sàn của giả lập infra/mocks/ilis.
	BaseURL string `env:"BASE_URL" required:"true"`
	// CẦN CHỐT: CC-08, CC-12 — xác thực thật có thể là mTLS (integration_endpoint.auth_method =
	// 'mtls'), OAuth 2.0 hay API key; giả lập dùng Bearer. Rỗng thì không gửi Authorization.
	BearerToken string `env:"BEARER_TOKEN" secret:"true"`
	// CẦN CHỐT: CC-08 — thời hạn một lời gọi; tài liệu chưa có giá trị nên bắt buộc khai.
	HTTPTimeout time.Duration `env:"HTTP_TIMEOUT" required:"true"`
	// CẦN CHỐT: CC-08 — giới hạn tần suất gọi iLIS chưa có; bắt buộc khai (lời gọi mỗi giây).
	RateLimitPerSecond int `env:"RATE_LIMIT_PER_SECOND" required:"true"`
	RateLimitBurst     int `env:"RATE_LIMIT_BURST" required:"true"`
	// CẦN CHỐT: CC-79 — giãn cách thử lại nhóm transport, đề xuất docs/05 mục 5.9.
	TransportBackoff []string `env:"TRANSPORT_BACKOFF" default:"30s,2m,8m,30m,2h"`
	// CẦN CHỐT: CC-79 — giãn cách thử lại nhóm rate_limit khi đối tác không trả Retry-After.
	RateLimitBackoff []string `env:"RATE_LIMIT_BACKOFF" default:"5m,15m,30m,1h,2h"`
	// CẦN CHỐT: CC-79 — nhiễu ngẫu nhiên tối đa, phần trăm (docs/05: 0–20%).
	JitterPercent int `env:"JITTER_PERCENT" default:"20"`
	// CẦN CHỐT: CC-79 — bộ ngắt mạch: số lần lỗi vận chuyển liên tiếp (đã hết thử lại) thì mở,
	// và thời gian mở trước khi thử nửa mở. Tài liệu chưa có số nên bắt buộc khai.
	CircuitFailureThreshold int           `env:"CIRCUIT_FAILURE_THRESHOLD" required:"true"`
	CircuitOpenDuration     time.Duration `env:"CIRCUIT_OPEN_DURATION" required:"true"`
	// Lịch đồng bộ theo docs/05 mục 5.2: toàn bộ 02:00 hằng ngày, thay đổi mỗi 2 giờ. Giờ
	// Asia/Ho_Chi_Minh.
	FullSyncCron  string `env:"FULL_SYNC_CRON" default:"0 2 * * *"`
	DeltaSyncCron string `env:"DELTA_SYNC_CRON" default:"0 */2 * * *"`
	// PageSize là số bản ghi mỗi trang khi đồng bộ theo lô.
	PageSize int `env:"PAGE_SIZE" default:"100"`
	// CẦN CHỐT: CC-64 — ngưỡng lệch diện tích gắn cờ e_area_diff, phần trăm; docs/05 mục 5.10
	// đặt 0,5%.
	AreaDiffThresholdPercent string `env:"AREA_DIFF_THRESHOLD_PERCENT" default:"0.5"`
	// CẦN CHỐT: CC-08 — iLIS có webhook không (ADR-002 mục 3). Mã chia sẻ để xác minh lời gọi
	// POST /api/v1/webhooks/ilis trong lúc chưa có mTLS; bắt buộc để webhook không bao giờ mở.
	WebhookToken string `env:"WEBHOOK_TOKEN" required:"true" secret:"true"`
	// CẦN CHỐT: T1.7b-GRPC-DEADLINE-MARGIN — khoảng dự phòng trừ khỏi thời hạn còn lại của lời
	// gọi gRPC IlisService khi đặt thời hạn gọi iLIS (contracts/proto/LOI.md mục 6). Tài liệu chưa
	// có giá trị nên bắt buộc khai.
	GRPCDeadlineMargin time.Duration `env:"GRPC_DEADLINE_MARGIN" required:"true"`
	// WorkerPollInterval là chu kỳ nhận phiên đồng bộ đang chờ (queued).
	WorkerPollInterval time.Duration `env:"WORKER_POLL_INTERVAL" default:"2s"`
	// StaleJobAfter: phiên running quá thời lượng này coi là bị gián đoạn (service dừng giữa
	// chừng) và chuyển failed. Tài liệu chưa nêu thời lượng tối đa của một phiên đồng bộ.
	// CẦN CHỐT: T1.7-STALE-JOB — thời lượng tối đa của phiên đồng bộ toàn phần; không đặt mặc định.
	StaleJobAfter time.Duration `env:"STALE_JOB_AFTER" required:"true"`
}

// Validate kiểm giá trị sau khi nạp.
func (c Config) Validate() error {
	var errs []error
	if err := c.Base.Validate(); err != nil {
		errs = append(errs, err)
	}
	u, err := url.Parse(c.Ilis.BaseURL)
	if err != nil || (u.Scheme != "http" && u.Scheme != "https") || u.Host == "" {
		errs = append(errs, fmt.Errorf("GDDD_ILIS_BASE_URL không hợp lệ: %q", c.Ilis.BaseURL))
	}
	if c.Ilis.HTTPTimeout <= 0 {
		errs = append(errs, errors.New("GDDD_ILIS_HTTP_TIMEOUT phải > 0"))
	}
	if c.Ilis.RateLimitPerSecond <= 0 || c.Ilis.RateLimitBurst <= 0 {
		errs = append(errs, errors.New("GDDD_ILIS_RATE_LIMIT_PER_SECOND và GDDD_ILIS_RATE_LIMIT_BURST phải > 0"))
	}
	if c.Ilis.CircuitFailureThreshold <= 0 || c.Ilis.CircuitOpenDuration <= 0 {
		errs = append(errs, errors.New("GDDD_ILIS_CIRCUIT_FAILURE_THRESHOLD và GDDD_ILIS_CIRCUIT_OPEN_DURATION phải > 0"))
	}
	if c.Ilis.JitterPercent < 0 || c.Ilis.JitterPercent > 100 {
		errs = append(errs, errors.New("GDDD_ILIS_JITTER_PERCENT trong khoảng 0–100"))
	}
	if c.Ilis.GRPCDeadlineMargin < 0 {
		errs = append(errs, errors.New("GDDD_ILIS_GRPC_DEADLINE_MARGIN không được âm"))
	}
	if u, err := url.Parse(c.RedisURL); err != nil || (u.Scheme != "redis" && u.Scheme != "rediss") {
		errs = append(errs, errors.New("GDDD_REDIS_URL phải có dạng redis:// hoặc rediss://"))
	}
	if c.Ilis.PageSize <= 0 {
		errs = append(errs, errors.New("GDDD_ILIS_PAGE_SIZE phải > 0"))
	}
	if c.OutboxBatchSize <= 0 || c.OutboxPollInterval <= 0 || c.Ilis.WorkerPollInterval <= 0 || c.Ilis.StaleJobAfter <= 0 {
		errs = append(errs, errors.New("chu kỳ và cỡ lô của outbox, worker, GDDD_ILIS_STALE_JOB_AFTER phải > 0"))
	}
	for name, list := range map[string][]string{
		"GDDD_ILIS_TRANSPORT_BACKOFF":  c.Ilis.TransportBackoff,
		"GDDD_ILIS_RATE_LIMIT_BACKOFF": c.Ilis.RateLimitBackoff,
	} {
		if _, err := ParseDurations(list); err != nil {
			errs = append(errs, fmt.Errorf("%s: %w", name, err))
		}
	}
	if _, err := ParsePercentBasisPoints(c.Ilis.AreaDiffThresholdPercent); err != nil {
		errs = append(errs, fmt.Errorf("GDDD_ILIS_AREA_DIFF_THRESHOLD_PERCENT: %w", err))
	}
	for name, raw := range map[string]string{"GDDD_OFFICER_REALM_ISSUER": c.OfficerRealm.Issuer,
		"GDDD_OFFICER_REALM_JWKS_URL": c.OfficerRealm.JWKSURL} {
		if u, err := url.Parse(raw); err != nil || (u.Scheme != "http" && u.Scheme != "https") || u.Host == "" {
			errs = append(errs, fmt.Errorf("%s không hợp lệ: %q", name, raw))
		}
	}
	if strings.TrimSpace(c.OfficerRealm.Audience) == "" {
		errs = append(errs, errors.New("GDDD_OFFICER_REALM_AUDIENCE không được rỗng"))
	}
	if c.AnchorReadTimeout <= 0 {
		errs = append(errs, errors.New("GDDD_BLOCKCHAIN_ANCHOR_READ_TIMEOUT phải > 0"))
	}
	errs = append(errs, c.Payment.validate("GDDD_PAYMENT_", true, true)...)
	errs = append(errs, c.Treasury.validate("GDDD_TREASURY_", false, true)...)
	errs = append(errs, c.Tax.validate("GDDD_TAX_", false, false)...)
	errs = append(errs, c.Notary.validate("GDDD_NOTARY_", true, true)...)
	if c.TaxPoll.Interval <= 0 || c.TaxPoll.BatchSize <= 0 || c.TaxPoll.Tick <= 0 || c.TaxPoll.MaxPolls < 0 {
		errs = append(errs, errors.New("GDDD_TAX_POLL_INTERVAL, _BATCH_SIZE, _TICK phải > 0; GDDD_TAX_POLL_MAX_ATTEMPTS không âm"))
	}
	if c.ExportMaxRecords <= 0 {
		errs = append(errs, errors.New("GDDD_INTEGRATION_EXPORT_MAX_RECORDS phải > 0"))
	}
	if len(c.NationalIDPepper) < 16 {
		errs = append(errs, errors.New("GDDD_NATIONAL_ID_PEPPER quá ngắn (tối thiểu 16 ký tự)"))
	}
	return errors.Join(errs...)
}

// ParseDurations đọc danh sách khoảng thời gian, ví dụ "30s,2m".
func ParseDurations(items []string) ([]time.Duration, error) {
	out := make([]time.Duration, 0, len(items))
	for _, s := range items {
		d, err := time.ParseDuration(strings.TrimSpace(s))
		if err != nil || d < 0 {
			return nil, fmt.Errorf("khoảng thời gian không hợp lệ %q", s)
		}
		out = append(out, d)
	}
	return out, nil
}

// ParsePercentBasisPoints đọc phần trăm dạng thập phân ("0.5") thành phần vạn (50), không qua
// số thực.
func ParsePercentBasisPoints(s string) (int64, error) {
	r, ok := new(big.Rat).SetString(strings.TrimSpace(s))
	if !ok || r.Sign() < 0 {
		return 0, fmt.Errorf("không phải số phần trăm không âm: %q", s)
	}
	r.Mul(r, big.NewRat(100, 1))
	if !r.IsInt() {
		return 0, fmt.Errorf("tối đa hai chữ số thập phân: %q", s)
	}
	return r.Num().Int64(), nil
}

// Load nạp cấu hình từ các tệp KEY=VALUE và biến môi trường.
func Load(files ...string) (Config, error) {
	var c Config
	if err := libcfg.Load(&c, libcfg.Options{Files: files}); err != nil {
		return Config{}, err
	}
	return c, nil
}
