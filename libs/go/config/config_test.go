package config

import (
	"errors"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

type kafkaCfg struct {
	Brokers []string `env:"BROKERS" required:"true"`
	Group   string   `env:"GROUP"`
}

type svcCfg struct {
	Base
	PGURL      string        `env:"GDDD_PG_URL" required:"true" secret:"true"`
	Timeout    time.Duration `env:"GDDD_TIMEOUT" default:"5s"`
	MaxRetries int           `env:"GDDD_MAX_RETRIES" default:"5"`
	Kafka      kafkaCfg      `prefix:"GDDD_KAFKA_"`
}

func (c svcCfg) Validate() error { return c.Base.Validate() }

func envMap(m map[string]string) func(string) (string, bool) {
	return func(k string) (string, bool) { v, ok := m[k]; return v, ok }
}

func writeFile(t *testing.T, content string) string {
	t.Helper()
	p := filepath.Join(t.TempDir(), "svc.env")
	if err := os.WriteFile(p, []byte(content), 0o600); err != nil {
		t.Fatal(err)
	}
	return p
}

func TestLoadFileThenEnvOverrides(t *testing.T) {
	file := writeFile(t, `# tệp mẫu
GDDD_SERVICE_NAME=notification-service
export GDDD_ENV="dev"
GDDD_PG_URL='postgres://file'
GDDD_KAFKA_BROKERS=k1:9092, k2:9092
GDDD_TIMEOUT=10s
`)
	var c svcCfg
	err := Load(&c, Options{Files: []string{file}, LookupEnv: envMap(map[string]string{
		"GDDD_PG_URL": "postgres://env",
	})})
	if err != nil {
		t.Fatal(err)
	}
	if c.ServiceName != "notification-service" || c.Environment != "dev" || !c.IsDev() {
		t.Errorf("base sai: %+v", c.Base)
	}
	if c.PGURL != "postgres://env" {
		t.Errorf("biến môi trường phải thắng tệp, được %q", c.PGURL)
	}
	if len(c.Kafka.Brokers) != 2 || c.Kafka.Brokers[1] != "k2:9092" {
		t.Errorf("brokers: %v", c.Kafka.Brokers)
	}
	if c.Timeout != 10*time.Second || c.MaxRetries != 5 || c.LogLevel != "info" {
		t.Errorf("mặc định hoặc tệp sai: %+v", c)
	}
	desc, err := Describe(&c)
	if err != nil {
		t.Fatal(err)
	}
	if desc["GDDD_PG_URL"] != "***" || desc["GDDD_SERVICE_NAME"] != "notification-service" {
		t.Errorf("Describe phải che khoá secret: %v", desc)
	}
}

func TestLoadReportsAllMissingRequired(t *testing.T) {
	var c svcCfg
	err := Load(&c, Options{LookupEnv: envMap(map[string]string{"GDDD_PG_URL": "  "})})
	if err == nil {
		t.Fatal("thiếu khoá bắt buộc phải lỗi")
	}
	for _, k := range []string{"GDDD_SERVICE_NAME", "GDDD_ENV", "GDDD_PG_URL", "GDDD_KAFKA_BROKERS"} {
		if !strings.Contains(err.Error(), k) {
			t.Errorf("lỗi phải nêu %s: %v", k, err)
		}
	}
}

func TestLoadInvalidValues(t *testing.T) {
	var c svcCfg
	err := Load(&c, Options{LookupEnv: envMap(map[string]string{
		"GDDD_SERVICE_NAME": "x", "GDDD_ENV": "dev", "GDDD_PG_URL": "p", "GDDD_KAFKA_BROKERS": "k",
		"GDDD_TIMEOUT": "năm giây", "GDDD_MAX_RETRIES": "five",
	})})
	if err == nil || !strings.Contains(err.Error(), "GDDD_TIMEOUT") || !strings.Contains(err.Error(), "GDDD_MAX_RETRIES") {
		t.Fatalf("phải báo cả hai khoá sai: %v", err)
	}
}

func TestLoadRejectsUnknownEnvironment(t *testing.T) {
	var c svcCfg
	err := Load(&c, Options{LookupEnv: envMap(map[string]string{
		"GDDD_SERVICE_NAME": "x", "GDDD_ENV": "production", "GDDD_PG_URL": "p", "GDDD_KAFKA_BROKERS": "k",
	})})
	if err == nil || !strings.Contains(err.Error(), "GDDD_ENV") {
		t.Fatalf("môi trường lạ phải lỗi: %v", err)
	}
}

func TestLoadRejectsAnchoringToggle(t *testing.T) {
	tests := []struct {
		name string
		cfg  any
	}{
		{"enabled", &struct {
			X bool `env:"GDDD_ANCHOR_ENABLED"`
		}{}},
		{"skip", &struct {
			X string `env:"GDDD_LEDGER_SKIP"`
		}{}},
		{"disable tiền tố", &struct {
			X string `env:"GDDD_DISABLE_ANCHORING"`
		}{}},
		{"bool bất kỳ về ledger", &struct {
			X bool `env:"GDDD_LEDGER_WRITE"`
		}{}},
		{"qua prefix lồng", &struct {
			Sub struct {
				X bool `env:"ENABLED"`
			} `prefix:"GDDD_BESU_"`
		}{}},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			err := Load(tc.cfg, Options{LookupEnv: envMap(nil)})
			if !errors.Is(err, ErrAnchoringToggle) {
				t.Fatalf("phải từ chối khoá bật/tắt ghi mốc, được %v", err)
			}
		})
	}
	// Khoá cấu hình ghi mốc hợp lệ (địa chỉ RPC, chu kỳ gom) vẫn dùng được.
	ok := &struct {
		RPC      string        `env:"GDDD_BESU_RPC_URL"`
		Interval time.Duration `env:"GDDD_ANCHOR_BATCH_INTERVAL" default:"600s"`
	}{}
	if err := Load(ok, Options{LookupEnv: envMap(nil)}); err != nil {
		t.Fatalf("khoá ghi mốc không bật/tắt phải được nhận: %v", err)
	}
}

func TestLoadBadInputs(t *testing.T) {
	var c svcCfg
	if err := Load(c, Options{}); err == nil {
		t.Error("không phải con trỏ phải lỗi")
	}
	if err := Load(&c, Options{Files: []string{"/không/có/tệp.env"}}); err == nil {
		t.Error("tệp không tồn tại phải lỗi")
	}
	if err := Load(&c, Options{Files: []string{writeFile(t, "KHONG_CO_DAU_BANG\n")}}); err == nil {
		t.Error("dòng thiếu '=' phải lỗi")
	}
}
