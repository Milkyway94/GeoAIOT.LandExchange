// Package config khai báo cấu hình của notification-service trên libs/go/config.
//
// Giá trị tài liệu chưa chốt và không có mặc định là khoá bắt buộc, thiếu thì service không khởi
// động. Không có khoá nào tắt việc che dữ liệu cá nhân trong nhật ký hay bỏ kiểm mẫu đã duyệt.
package config

import (
	"errors"
	"fmt"
	"net/url"
	"strings"
	"time"

	libcfg "gddd-cantho/libs/go/config"
	"gddd-cantho/services-go/notification/internal/template"
)

// Config là toàn bộ cấu hình.
type Config struct {
	libcfg.Base

	// HTTPAddr: /healthz, /readyz, hộp thư trong ứng dụng.
	HTTPAddr      string        `env:"GDDD_HTTP_ADDR" required:"true"`
	ShutdownGrace time.Duration `env:"GDDD_SHUTDOWN_GRACE" default:"15s"`

	// PGURL dùng tài khoản svc_notification (db/notification V002).
	PGURL string `env:"GDDD_PG_URL" required:"true" secret:"true"`
	// RabbitURL là amqp://... của RabbitMQ 4.1 (contracts/events/rabbitmq.yaml).
	RabbitURL string `env:"GDDD_RABBITMQ_URL" required:"true" secret:"true"`
	// RabbitPrefetch là số tác vụ chưa xác nhận tối đa mỗi hàng đợi.
	RabbitPrefetch int `env:"GDDD_RABBITMQ_PREFETCH" default:"1"`
	// TaskRetryBackoff là giãn cách trước lần giao lại thứ 1..5. CẦN CHỐT: EV-04 (retry_backoff:
	// null trong hợp đồng). Rỗng = thử lại ngay như libs/go/retry.
	TaskRetryBackoff []string `env:"GDDD_TASK_RETRY_BACKOFF"`
	// RedisURL là kho khử trùng message_id và event_id (QT-E1, 24 giờ).
	RedisURL string `env:"GDDD_REDIS_URL" required:"true" secret:"true"`
	// KafkaBrokers: tiêu thụ sự kiện hồ sơ (gddd.domain.case).
	KafkaBrokers []string `env:"GDDD_KAFKA_BROKERS" required:"true"`
	// TransactionGRPCAddr là CaseAccessService của transaction-service.
	TransactionGRPCAddr string `env:"GDDD_TRANSACTION_GRPC_ADDR" required:"true"`
	// IdentityGRPCAddr là AccessService của identity-service: tra cán bộ theo sub, công dân theo
	// vneid_subject_id, kênh và địa chỉ nhận thông báo của công dân (CC-106, CC-154).
	IdentityGRPCAddr string `env:"GDDD_IDENTITY_GRPC_ADDR" required:"true"`

	// PartitionInterval là chu kỳ gọi notification.ensure_notification_partitions (ngoài lần gọi
	// lúc khởi động). Đề xuất của task T2.4b: hằng ngày (docs/10 mục 10.6).
	PartitionInterval time.Duration `env:"GDDD_PARTITION_INTERVAL" default:"24h"`
	// PartitionMonthsAhead là số tháng tạo trước (mặc định của hàm trong db/notification V003).
	PartitionMonthsAhead int `env:"GDDD_PARTITION_MONTHS_AHEAD" default:"3"`
	// OutboxInterval, OutboxBatch: job phát notification.outbox_event lên Kafka.
	OutboxInterval time.Duration `env:"GDDD_OUTBOX_INTERVAL" default:"2s"`
	OutboxBatch    int           `env:"GDDD_OUTBOX_BATCH" default:"100"`

	// Giá trị riêng của bản triển khai, điền vào biến platform_name, platform_short_name, registry_office_name,
	// support_hotline của mẫu thông báo (docs/10 mục 10.8.4 NB-04, M-22). Không bắt buộc: thiếu thì mẫu hiện giá trị
	// trung tính ("Sàn giao dịch đất đai"...), không bịa tên địa phương hay số tổng đài.
	LocalityName       string `env:"GDDD_LOCALITY_NAME"`
	LocalityShortName  string `env:"GDDD_LOCALITY_SHORT_NAME"`
	RegistryOfficeName string `env:"GDDD_REGISTRY_OFFICE_NAME"`
	SupportHotline     string `env:"GDDD_SUPPORT_HOTLINE"`

	Zalo  Zalo  `prefix:"GDDD_ZALO_"`
	SMS   SMS   `prefix:"GDDD_SMS_"`
	Email Email `prefix:"GDDD_EMAIL_"`

	CitizenRealm Realm `prefix:"GDDD_AUTH_CITIZEN_"`
	OfficerRealm Realm `prefix:"GDDD_AUTH_OFFICER_"`
}

// Mặc định claim tra người gọi và aud của realm cán bộ (cùng integration-gateway).
const (
	DefaultCitizenSubjectClaim = "vneid_subject_id"
	DefaultOfficerSubjectClaim = "sub"
	DefaultOfficerAudience     = "gddd-admin-api"
)

// CitizenSubjectClaim trả claim tra công dân.
func (c Config) CitizenSubjectClaim() string {
	if s := strings.TrimSpace(c.CitizenRealm.SubjectClaim); s != "" {
		return s
	}
	return DefaultCitizenSubjectClaim
}

// OfficerSubjectClaim trả claim tra cán bộ.
func (c Config) OfficerSubjectClaim() string {
	if s := strings.TrimSpace(c.OfficerRealm.SubjectClaim); s != "" {
		return s
	}
	return DefaultOfficerSubjectClaim
}

// OfficerAudience trả aud bắt buộc của token cán bộ.
func (c Config) OfficerAudience() string {
	if s := strings.TrimSpace(c.OfficerRealm.Audience); s != "" {
		return s
	}
	return DefaultOfficerAudience
}

// Deployment trả giá trị riêng của bản triển khai cho mẫu thông báo.
func (c Config) Deployment() template.Deployment {
	return template.Deployment{LocalityName: c.LocalityName, LocalityShortName: c.LocalityShortName,
		RegistryOfficeName: c.RegistryOfficeName, SupportHotline: c.SupportHotline}
}

// Zalo là kênh ZNS. Máy phát triển trỏ tới infra/mocks/zalo. CẦN CHỐT: T2.4-ZALO-API.
type Zalo struct {
	BaseURL     string        `env:"BASE_URL" required:"true"`
	AccessToken string        `env:"ACCESS_TOKEN" required:"true" secret:"true"`
	Timeout     time.Duration `env:"TIMEOUT" required:"true"`
}

// SMS là kênh SMS brandname. Máy phát triển trỏ tới infra/mocks/sms. CẦN CHỐT: T2.4-SMS-PROVIDER.
type SMS struct {
	BaseURL   string        `env:"BASE_URL" required:"true"`
	Token     string        `env:"TOKEN" secret:"true"`
	Brandname string        `env:"BRANDNAME" required:"true"`
	Timeout   time.Duration `env:"TIMEOUT" required:"true"`
}

// Email là kênh thư điện tử qua SMTP. Máy phát triển dùng mailpit. CẦN CHỐT: T2.4-EMAIL-RELAY.
type Email struct {
	SMTPAddr   string        `env:"SMTP_ADDR" required:"true"`
	From       string        `env:"FROM" required:"true"`
	Username   string        `env:"USERNAME"`
	Password   string        `env:"PASSWORD" secret:"true"`
	RequireTLS bool          `env:"REQUIRE_TLS" default:"true"`
	Timeout    time.Duration `env:"TIMEOUT" required:"true"`
}

// Realm là một realm Keycloak. SubjectClaim là claim mang khoá tra người gọi ở identity-service:
// realm công dân "vneid_subject_id" (ResolveCitizenBySubject), realm cán bộ "sub"
// (GetOfficerAccessContextByExternalId). Token không mang citizen.id, officer.id (CC-106).
type Realm struct {
	Issuer       string `env:"ISSUER" required:"true"`
	Audience     string `env:"AUDIENCE"`
	JWKSURL      string `env:"JWKS_URL" required:"true"`
	SubjectClaim string `env:"SUBJECT_CLAIM"`
}

// Load nạp cấu hình từ tệp KEY=VALUE rồi biến môi trường.
func Load(files ...string) (Config, error) {
	var c Config
	if err := libcfg.Load(&c, libcfg.Options{Files: files}); err != nil {
		return Config{}, err
	}
	return c, nil
}

// Validate kiểm thêm sau khi nạp.
func (c Config) Validate() error {
	var p []string
	if err := c.Base.Validate(); err != nil {
		p = append(p, err.Error())
	}
	if _, err := c.Backoff(); err != nil {
		p = append(p, err.Error())
	}
	if c.RabbitPrefetch < 1 {
		p = append(p, "GDDD_RABBITMQ_PREFETCH phải ≥ 1")
	}
	if c.PartitionInterval < time.Minute || c.PartitionMonthsAhead < 1 || c.PartitionMonthsAhead > 24 {
		p = append(p, "GDDD_PARTITION_INTERVAL phải ≥ 1m, GDDD_PARTITION_MONTHS_AHEAD trong 1–24")
	}
	if c.OutboxInterval <= 0 || c.OutboxBatch < 1 {
		p = append(p, "GDDD_OUTBOX_INTERVAL phải > 0, GDDD_OUTBOX_BATCH phải ≥ 1")
	}
	for k, v := range map[string]string{"GDDD_ZALO_BASE_URL": c.Zalo.BaseURL, "GDDD_SMS_BASE_URL": c.SMS.BaseURL,
		"GDDD_AUTH_CITIZEN_JWKS_URL": c.CitizenRealm.JWKSURL, "GDDD_AUTH_OFFICER_JWKS_URL": c.OfficerRealm.JWKSURL} {
		u, err := url.Parse(v)
		if err != nil || (u.Scheme != "http" && u.Scheme != "https") || u.Host == "" {
			p = append(p, k+" phải là URL http(s)")
			continue
		}
		if !c.IsDev() && u.Scheme != "https" {
			p = append(p, k+" phải dùng https ngoài môi trường dev")
		}
	}
	if err := c.Deployment().Validate(); err != nil {
		p = append(p, err.Error())
	}
	if !c.IsDev() && !c.Email.RequireTLS {
		p = append(p, "GDDD_EMAIL_REQUIRE_TLS chỉ được false ở môi trường dev")
	}
	if len(p) > 0 {
		return errors.New(strings.Join(p, "; "))
	}
	return nil
}

// Backoff đổi TaskRetryBackoff thành hàm giãn cách; nil khi rỗng.
func (c Config) Backoff() (func(attempt int) time.Duration, error) {
	if len(c.TaskRetryBackoff) == 0 {
		return nil, nil
	}
	ds := make([]time.Duration, 0, len(c.TaskRetryBackoff))
	for _, s := range c.TaskRetryBackoff {
		d, err := time.ParseDuration(s)
		if err != nil || d < 0 {
			return nil, fmt.Errorf("GDDD_TASK_RETRY_BACKOFF: %q không phải khoảng thời gian", s)
		}
		ds = append(ds, d)
	}
	return func(attempt int) time.Duration {
		if attempt < 1 {
			return 0
		}
		if attempt > len(ds) {
			return ds[len(ds)-1]
		}
		return ds[attempt-1]
	}, nil
}
