package config

import (
	"strings"
	"testing"
	"time"

	libcfg "gddd-cantho/libs/go/config"
)

func base() map[string]string {
	return map[string]string{
		"GDDD_SERVICE_NAME": "notification-service", "GDDD_ENV": "dev", "GDDD_HTTP_ADDR": ":8080",
		"GDDD_PG_URL": "postgres://x", "GDDD_RABBITMQ_URL": "amqp://x", "GDDD_REDIS_URL": "redis://x",
		"GDDD_KAFKA_BROKERS": "k:9092", "GDDD_TRANSACTION_GRPC_ADDR": "t:9093", "GDDD_IDENTITY_GRPC_ADDR": "i:9091",
		"GDDD_ZALO_BASE_URL": "http://z", "GDDD_ZALO_ACCESS_TOKEN": "t", "GDDD_ZALO_TIMEOUT": "5s",
		"GDDD_SMS_BASE_URL": "http://s", "GDDD_SMS_BRANDNAME": "B", "GDDD_SMS_TIMEOUT": "5s",
		"GDDD_EMAIL_SMTP_ADDR": "m:1025", "GDDD_EMAIL_FROM": "a@b.vn", "GDDD_EMAIL_TIMEOUT": "5s", "GDDD_EMAIL_REQUIRE_TLS": "false",
		"GDDD_AUTH_CITIZEN_ISSUER": "i", "GDDD_AUTH_CITIZEN_JWKS_URL": "http://k/c",
		"GDDD_AUTH_OFFICER_ISSUER": "i", "GDDD_AUTH_OFFICER_JWKS_URL": "http://k/o",
	}
}

func load(m map[string]string) (Config, error) {
	var c Config
	err := libcfg.Load(&c, libcfg.Options{LookupEnv: func(k string) (string, bool) { v, ok := m[k]; return v, ok }})
	return c, err
}

func TestLoadAndBackoff(t *testing.T) {
	m := base()
	m["GDDD_TASK_RETRY_BACKOFF"] = "1s,2s"
	c, err := load(m)
	if err != nil {
		t.Fatal(err)
	}
	if c.CitizenSubjectClaim() != "vneid_subject_id" || c.OfficerSubjectClaim() != "sub" || c.OfficerAudience() != "gddd-admin-api" ||
		c.PartitionInterval != 24*time.Hour || c.PartitionMonthsAhead != 3 {
		t.Fatalf("mặc định sai: %+v", c)
	}
	b, _ := c.Backoff()
	if b(1) != time.Second || b(2) != 2*time.Second || b(5) != 2*time.Second || b(0) != 0 || c.RabbitPrefetch != 1 {
		t.Fatalf("giãn cách sai")
	}
	m["GDDD_TASK_RETRY_BACKOFF"] = ""
	c, _ = load(m)
	if b, _ := c.Backoff(); b != nil {
		t.Fatal("rỗng phải nil (CẦN CHỐT: EV-04)")
	}
}

func TestValidateRejects(t *testing.T) {
	cases := map[string][2]string{
		"giãn cách sai":       {"GDDD_TASK_RETRY_BACKOFF", "x"},
		"prefetch 0":          {"GDDD_RABBITMQ_PREFETCH", "0"},
		"URL sai":             {"GDDD_ZALO_BASE_URL", "zalo"},
		"http ngoài dev":      {"GDDD_ENV", "prod"},
		"thiếu khoá bắt buộc": {"GDDD_SMS_BRANDNAME", ""},
		"thiếu identity":      {"GDDD_IDENTITY_GRPC_ADDR", ""},
		"chu kỳ phân vùng":    {"GDDD_PARTITION_INTERVAL", "1s"},
		"tên địa phương có cú pháp mẫu": {"GDDD_LOCALITY_NAME", "{{x}}"},
		"tháng tạo trước":               {"GDDD_PARTITION_MONTHS_AHEAD", "0"},
	}
	for name, kv := range cases {
		m := base()
		m[kv[0]] = kv[1]
		if _, err := load(m); err == nil {
			t.Errorf("%s: phải lỗi", name)
		}
	}
	m := base()
	m["GDDD_ENV"] = "prod"
	for _, k := range []string{"GDDD_ZALO_BASE_URL", "GDDD_SMS_BASE_URL", "GDDD_AUTH_CITIZEN_JWKS_URL", "GDDD_AUTH_OFFICER_JWKS_URL"} {
		m[k] = "https://x"
	}
	if _, err := load(m); err == nil || !strings.Contains(err.Error(), "REQUIRE_TLS") {
		t.Fatalf("prod không TLS thư phải lỗi: %v", err)
	}
	m["GDDD_EMAIL_REQUIRE_TLS"] = "true"
	if _, err := load(m); err != nil {
		t.Fatalf("prod đủ https phải đạt: %v", err)
	}
}

func TestDeploymentFromConfig(t *testing.T) {
	m := base()
	c, err := load(m)
	if err != nil {
		t.Fatal(err)
	}
	if got := c.Deployment().Values()["platform_name"]; got != "Sàn giao dịch đất đai" {
		t.Fatalf("thiếu cấu hình phải trung tính, được %q", got)
	}
	m["GDDD_LOCALITY_NAME"] = "tỉnh Thử Nghiệm"
	m["GDDD_REGISTRY_OFFICE_NAME"] = "Văn phòng Đăng ký đất đai tỉnh Thử Nghiệm"
	if c, err = load(m); err != nil || c.Validate() != nil {
		t.Fatal(err, c.Validate())
	}
	v := c.Deployment().Values()
	if v["platform_name"] != "Sàn giao dịch đất đai tỉnh Thử Nghiệm" || v["registry_office_name"] != m["GDDD_REGISTRY_OFFICE_NAME"] {
		t.Fatalf("giá trị = %v", v)
	}
}
