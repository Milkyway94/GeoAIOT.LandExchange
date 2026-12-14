// Package config khai báo cấu hình của blockchain-service trên libs/go/config.
//
// Ràng buộc 6 của CLAUDE.md: không có khoá nào bật, tắt hay bỏ qua ghi mốc. Hai khoá
// GDDD_LEDGER_PRIMARY_NETWORK và GDDD_LEDGER_SECONDARY_NETWORK chỉ CHỌN lớp (ứng với
// ledger_primary_network, ledger_secondary_network của docs/03 mục 10.6); libs/go/config từ chối
// mọi khoá có nghĩa bật tắt ghi mốc. GDDD_ANCHOR_IMMEDIATE_TYPES chỉ được thêm loại, không được
// bớt ba quyết định pháp lý. Giá trị tài liệu chưa chốt và không có mặc định thì là khoá bắt buộc.
package config

import (
	"errors"
	"fmt"
	"net/url"
	"strings"
	"time"

	libcfg "gddd-cantho/libs/go/config"
	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// Config là toàn bộ cấu hình của service.
type Config struct {
	libcfg.Base

	// GRPCAddr là địa chỉ lắng nghe gRPC (AnchorService, health).
	GRPCAddr string `env:"GDDD_GRPC_ADDR" required:"true"`
	// HTTPAddr là địa chỉ lắng nghe HTTP: /healthz, /readyz,
	// GET /api/v1/verification-codes/{verification_code}.
	HTTPAddr string `env:"GDDD_HTTP_ADDR" required:"true"`
	// ShutdownGrace là thời gian dừng êm.
	ShutdownGrace time.Duration `env:"GDDD_SHUTDOWN_GRACE" default:"15s"`

	// PGURL là chuỗi kết nối bằng tài khoản svc_blockchain.
	PGURL string `env:"GDDD_PG_URL" required:"true" secret:"true"`
	// PGReadURL là chuỗi kết nối read replica cho tra cứu mã xác minh (QT-VC7); rỗng thì dùng PGURL.
	PGReadURL string `env:"GDDD_PG_READ_URL" secret:"true"`

	// KafkaBrokers là danh sách broker.
	KafkaBrokers []string `env:"GDDD_KAFKA_BROKERS" required:"true"`
	// OutboxPollInterval, OutboxBatchSize: job phát hộp thư ra.
	OutboxPollInterval time.Duration `env:"GDDD_OUTBOX_POLL_INTERVAL" default:"1s"`
	OutboxBatchSize    int           `env:"GDDD_OUTBOX_BATCH_SIZE" default:"100"`

	// LedgerPrimaryNetwork là lớp primary của pha hiện tại; mặc định local_hash_chain (docs/03
	// mục 10.6).
	LedgerPrimaryNetwork string `env:"GDDD_LEDGER_PRIMARY_NETWORK" default:"local_hash_chain"`
	// LedgerSecondaryNetwork là lớp ghi kép; "none" là không ghi kép (docs/03 mục 10.6).
	LedgerSecondaryNetwork string `env:"GDDD_LEDGER_SECONDARY_NETWORK" default:"none"`

	// AnchorBatchIntervalSeconds là chu kỳ gom lô Merkle.
	// CẦN CHỐT: D-06 — 600 giây là đề xuất chờ xác nhận (bản Technical Design ghi mỗi 100 khối).
	// Khoảng 60..3600 theo dòng nạp sẵn của anchor_batch_interval_seconds (docs/03 mục 10.6, QT-S1).
	AnchorBatchIntervalSeconds int `env:"GDDD_ANCHOR_BATCH_INTERVAL_SECONDS" default:"600"`
	// AnchorBatchMaxRecords là số bản ghi tối đa mỗi lô (đề xuất kỹ thuật của T2.3 để giới hạn kích
	// thước một giao dịch; hàng chờ còn lại vào lô kế tiếp ngay trong cùng chu kỳ).
	AnchorBatchMaxRecords int `env:"GDDD_ANCHOR_BATCH_MAX_RECORDS" default:"1000"`
	// AnchorImmediateTypes là loại bản ghi luôn ghi mốc tức thời (khoá anchor_immediate,
	// docs/03 mục 10.6); phải chứa đủ case_approval, case_rejection, legal_data_change, restriction_add.
	AnchorImmediateTypes []string `env:"GDDD_ANCHOR_IMMEDIATE_TYPES" default:"case_approval,case_rejection,legal_data_change,restriction_add"`
	// AnchorPollInterval là chu kỳ gửi các lô chưa xác nhận.
	AnchorPollInterval time.Duration `env:"GDDD_ANCHOR_POLL_INTERVAL" default:"1s"`
	// AnchorRetryBackoff là giãn cách thử lại gửi lô theo nhóm transport của docs/05 mục 5.9 (đề
	// xuất). Không giới hạn số lần: sau phần tử cuối thì giữ giãn cách cuối (docs/09 mục 9.6).
	AnchorRetryBackoff []string `env:"GDDD_ANCHOR_RETRY_BACKOFF" default:"30s,2m,8m,30m,2h"`
	// AnchorRetryJitterPercent là nhiễu ngẫu nhiên 0..n phần trăm (docs/05 mục 5.9: 0-20%).
	AnchorRetryJitterPercent int `env:"GDDD_ANCHOR_RETRY_JITTER_PERCENT" default:"20"`

	// ChainVerifyInterval là chu kỳ tác vụ kiểm toàn vẹn toàn chuỗi (docs/09 mục 9.5).
	// CẦN CHỐT: T2.3-CHAIN-VERIFY-INTERVAL — tài liệu chỉ ghi "định kỳ", không có số.
	ChainVerifyInterval time.Duration `env:"GDDD_CHAIN_VERIFY_INTERVAL" required:"true"`

	// TSAURL là địa chỉ POST RFC 3161 (môi trường phát triển: infra/mocks/tsa, /tsa).
	// CẦN CHỐT: nhà cung cấp TSA thật (docs/05 mục 5.17).
	TSAURL string `env:"GDDD_TSA_URL" required:"true"`
	// TSATrustRootsFile là tệp PEM chứng thư gốc tin cậy của TSA.
	TSATrustRootsFile string `env:"GDDD_TSA_TRUST_ROOTS_FILE" required:"true"`
	// TSATimeout là thời hạn một lần gọi TSA.
	TSATimeout time.Duration `env:"GDDD_TSA_TIMEOUT" default:"10s"`
	// TSALinkCooldown là thời gian không gọi TSA cho dấu riêng của mắt chuỗi sau một lần TSA lỗi, để
	// mỗi sự kiện không chờ hết TSATimeout khi TSA treo. Mắt chuỗi vẫn ghi ngay; thời điểm của nó được
	// chứng nhận bằng dấu mức lô (docs/05 mục 5.17, task T2.C11). Đề xuất kỹ thuật của task T2.3f,
	// không phải số của tài liệu; phải dương.
	TSALinkCooldown time.Duration `env:"GDDD_TSA_LINK_COOLDOWN" default:"30s"`
	// IngestRetryBackoff là giãn cách thử lại khi ghi sự kiện kiểm toán gặp lỗi tạm thời (TSA hoặc
	// CSDL không khả dụng). Không giới hạn số lần: sự kiện nằm chờ trong Kafka, không vào dead
	// letter vì lỗi hạ tầng. CẦN CHỐT: EV-04.
	IngestRetryBackoff []string `env:"GDDD_INGEST_RETRY_BACKOFF" default:"1s,5s,30s,2m"`

	// DecidedByPepper là muối hệ thống băm officer.id thành decided_by_ref (docs/09 mục 9.6).
	DecidedByPepper string `env:"GDDD_DECIDED_BY_PEPPER" required:"true" secret:"true"`
	// VerifyIPPepper là muối băm địa chỉ IP trong nhật ký kỹ thuật tra cứu mã (QT-VC6).
	VerifyIPPepper string `env:"GDDD_VERIFY_IP_PEPPER" required:"true" secret:"true"`
	// IPHashKey là muối HMAC của client_ip_hash trong security.alert_raised v2, cùng biến và cùng giá
	// trị với identity-service để băm của một IP khớp giữa các service.
	// CẦN CHỐT: T2.2c-IP-HASH-KEY — muối chung mọi service hay mỗi service một muối; nguồn bí mật (CC-123).
	IPHashKey string `env:"GDDD_IP_HASH_KEY" required:"true" secret:"true"`
	// VerifyResponseFloor là thời gian phản hồi tối thiểu của tra cứu mã, để hai nhánh hợp lệ và
	// không hợp lệ cùng thời gian (QT-VC1). CẦN CHỐT: T2.3-VC1-FLOOR — tài liệu không có số.
	VerifyResponseFloor time.Duration `env:"GDDD_VERIFY_RESPONSE_FLOOR" required:"true"`
	// VerifyScanDelayStep, VerifyScanDelayMax: độ trễ tăng dần sau 10 lần tra không thành công liên
	// tiếp (QT-VC5). CẦN CHỐT: T2.3-VC5-DELAY — tài liệu chỉ ghi "tăng dần".
	VerifyScanDelayStep time.Duration `env:"GDDD_VERIFY_SCAN_DELAY_STEP" required:"true"`
	VerifyScanDelayMax  time.Duration `env:"GDDD_VERIFY_SCAN_DELAY_MAX" required:"true"`
	// IdentityGRPCAddr là địa chỉ gRPC của identity-service (AccessService.GetOfficerAccessContextByExternalId:
	// mã quyền, phạm vi dữ liệu, trạng thái phiên của cán bộ, đọc ở mỗi yêu cầu theo docs/06 mục 5.3).
	IdentityGRPCAddr string `env:"GDDD_IDENTITY_GRPC_ADDR" required:"true"`
	// OfficerRealm là realm cán bộ của Keycloak cho tuyến /api/v1/admin/** (KC-01).
	OfficerRealm OfficerRealm `prefix:"GDDD_OFFICER_REALM_"`

	// TrustedProxyCIDRs là dải địa chỉ của API Gateway được tin X-Forwarded-For.
	TrustedProxyCIDRs []string `env:"GDDD_TRUSTED_PROXY_CIDRS"`
}

// OfficerRealm là cấu hình kiểm token realm cán bộ (docs/06 mục 5.3 KC-01): khoá công khai lấy từ
// JWKS, kiểm iss, aud, thời hạn. Token mang sub = officer.external_id (AC-063).
type OfficerRealm struct {
	// Issuer là giá trị iss, ví dụ http://keycloak:8080/realms/officers.
	Issuer string `env:"ISSUER" required:"true"`
	// Audience là aud bắt buộc (mapper audience-gddd-admin-api của client officer-portal).
	Audience string `env:"AUDIENCE" default:"gddd-admin-api"`
	// JWKSURL là địa chỉ JWKS của realm.
	JWKSURL string `env:"JWKS_URL" required:"true"`
}

// minPepperLen là độ dài tối thiểu của muối.
const minPepperLen = 16

// Load nạp cấu hình từ tệp và biến môi trường.
func Load(files ...string) (Config, error) {
	var c Config
	err := libcfg.Load(&c, libcfg.Options{Files: files})
	return c, err
}

// Validate kiểm giá trị.
func (c Config) Validate() error {
	var errs []error
	if err := c.Base.Validate(); err != nil {
		errs = append(errs, err)
	}
	if _, err := c.Layers(); err != nil {
		errs = append(errs, err)
	}
	if c.AnchorBatchIntervalSeconds < 60 || c.AnchorBatchIntervalSeconds > 3600 {
		errs = append(errs, fmt.Errorf("GDDD_ANCHOR_BATCH_INTERVAL_SECONDS = %d, phải trong 60..3600", c.AnchorBatchIntervalSeconds))
	}
	if c.AnchorBatchMaxRecords < 1 {
		errs = append(errs, errors.New("GDDD_ANCHOR_BATCH_MAX_RECORDS phải >= 1"))
	}
	if _, err := c.ImmediateTypes(); err != nil {
		errs = append(errs, err)
	}
	for key, list := range map[string][]string{"GDDD_ANCHOR_RETRY_BACKOFF": c.AnchorRetryBackoff, "GDDD_INGEST_RETRY_BACKOFF": c.IngestRetryBackoff} {
		if _, err := ParseDurations(list); err != nil {
			errs = append(errs, fmt.Errorf("%s: %w", key, err))
		}
	}
	if c.AnchorRetryJitterPercent < 0 || c.AnchorRetryJitterPercent > 100 {
		errs = append(errs, errors.New("GDDD_ANCHOR_RETRY_JITTER_PERCENT phải trong 0..100"))
	}
	for key, d := range map[string]time.Duration{"GDDD_CHAIN_VERIFY_INTERVAL": c.ChainVerifyInterval,
		"GDDD_ANCHOR_POLL_INTERVAL": c.AnchorPollInterval, "GDDD_TSA_TIMEOUT": c.TSATimeout,
		"GDDD_TSA_LINK_COOLDOWN":     c.TSALinkCooldown,
		"GDDD_VERIFY_RESPONSE_FLOOR": c.VerifyResponseFloor, "GDDD_VERIFY_SCAN_DELAY_STEP": c.VerifyScanDelayStep,
		"GDDD_VERIFY_SCAN_DELAY_MAX": c.VerifyScanDelayMax, "GDDD_OUTBOX_POLL_INTERVAL": c.OutboxPollInterval} {
		if d <= 0 {
			errs = append(errs, fmt.Errorf("%s phải dương", key))
		}
	}
	if len(c.DecidedByPepper) < minPepperLen || len(c.VerifyIPPepper) < minPepperLen || len(c.IPHashKey) < minPepperLen {
		errs = append(errs, fmt.Errorf("GDDD_DECIDED_BY_PEPPER, GDDD_VERIFY_IP_PEPPER, GDDD_IP_HASH_KEY phải dài ít nhất %d ký tự", minPepperLen))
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
	if c.OutboxBatchSize < 1 {
		errs = append(errs, errors.New("GDDD_OUTBOX_BATCH_SIZE phải >= 1"))
	}
	return errors.Join(errs...)
}

// Layers tính các lớp ghi cho mỗi lô từ hai khoá chọn lớp.
func (c Config) Layers() ([]ledger.Layer, error) {
	primary, err := ledger.ParseNetwork(c.LedgerPrimaryNetwork)
	if err != nil {
		return nil, fmt.Errorf("GDDD_LEDGER_PRIMARY_NETWORK: %w", err)
	}
	var secondary *ledger.Network
	if c.LedgerSecondaryNetwork != "none" {
		n, err := ledger.ParseNetwork(c.LedgerSecondaryNetwork)
		if err != nil {
			return nil, fmt.Errorf("GDDD_LEDGER_SECONDARY_NETWORK (ba lớp hoặc none): %w", err)
		}
		secondary = &n
	}
	return ledger.Layers(primary, secondary)
}

// ImmediateTypes trả tập loại ghi mốc tức thời; lỗi khi thiếu một trong các loại bắt buộc (ledger.MandatoryImmediate).
func (c Config) ImmediateTypes() (map[ledger.RecordType]bool, error) {
	out := map[ledger.RecordType]bool{}
	for _, s := range c.AnchorImmediateTypes {
		t, err := ledger.ParseRecordType(s)
		if err != nil {
			return nil, fmt.Errorf("GDDD_ANCHOR_IMMEDIATE_TYPES: %w", err)
		}
		out[t] = true
	}
	for _, t := range ledger.MandatoryImmediate {
		if !out[t] {
			return nil, fmt.Errorf("GDDD_ANCHOR_IMMEDIATE_TYPES phải chứa %s: chỉ được thêm loại, không được bớt (CLAUDE.md ràng buộc 6)", t)
		}
	}
	return out, nil
}

// ParseDurations đọc danh sách khoảng thời gian dương.
func ParseDurations(list []string) ([]time.Duration, error) {
	if len(list) == 0 {
		return nil, errors.New("danh sách rỗng")
	}
	out := make([]time.Duration, 0, len(list))
	for _, s := range list {
		d, err := time.ParseDuration(s)
		if err != nil || d <= 0 {
			return nil, fmt.Errorf("giá trị %q không phải khoảng thời gian dương", s)
		}
		out = append(out, d)
	}
	return out, nil
}

// BatchInterval trả chu kỳ gom lô.
func (c Config) BatchInterval() time.Duration {
	return time.Duration(c.AnchorBatchIntervalSeconds) * time.Second
}

// HasSecondary cho biết đang ghi kép.
func (c Config) HasSecondary() bool { return c.LedgerSecondaryNetwork != "none" }
