package config

import (
	"errors"
	"reflect"
	"strings"
	"testing"

	libcfg "gddd-cantho/libs/go/config"
	"gddd-cantho/services-go/blockchain/internal/ledger"
)

func base() map[string]string {
	return map[string]string{
		"GDDD_SERVICE_NAME": "blockchain-service", "GDDD_ENV": "dev", "GDDD_GRPC_ADDR": ":9090",
		"GDDD_HTTP_ADDR": ":8080", "GDDD_PG_URL": "postgres://x", "GDDD_KAFKA_BROKERS": "k:9092",
		"GDDD_CHAIN_VERIFY_INTERVAL": "1h", "GDDD_TSA_URL": "http://tsa/tsa", "GDDD_TSA_TRUST_ROOTS_FILE": "/ca.pem",
		"GDDD_DECIDED_BY_PEPPER": "muoi-kiem-thu-0123456789", "GDDD_VERIFY_IP_PEPPER": "muoi-ip-kiem-thu-0123456", "GDDD_IP_HASH_KEY": "muoi-ip-chung-kiem-thu-0123",
		"GDDD_IDENTITY_GRPC_ADDR": "identity:9090", "GDDD_OFFICER_REALM_ISSUER": "http://kc/realms/officers",
		"GDDD_OFFICER_REALM_JWKS_URL": "http://kc/realms/officers/protocol/openid-connect/certs",
		"GDDD_VERIFY_RESPONSE_FLOOR":  "50ms", "GDDD_VERIFY_SCAN_DELAY_STEP": "100ms", "GDDD_VERIFY_SCAN_DELAY_MAX": "2s",
	}
}

func load(env map[string]string) (Config, error) {
	var c Config
	err := libcfg.Load(&c, libcfg.Options{LookupEnv: func(k string) (string, bool) { v, ok := env[k]; return v, ok }})
	return c, err
}

func TestDefaults(t *testing.T) {
	c, err := load(base())
	if err != nil {
		t.Fatal(err)
	}
	if c.AnchorBatchIntervalSeconds != 600 || c.LedgerPrimaryNetwork != "local_hash_chain" || c.HasSecondary() {
		t.Fatalf("mặc định sai: %+v", c)
	}
	types, _ := c.ImmediateTypes()
	if len(types) != 4 || !types[ledger.RecordRestrictionAdd] {
		t.Fatal("bốn loại tức thời mặc định, gồm restriction_add")
	}
}

func TestRejects(t *testing.T) {
	cases := map[string]string{
		"GDDD_ANCHOR_IMMEDIATE_TYPES":        "case_approval,case_rejection", // bớt legal_data_change
		"GDDD_ANCHOR_BATCH_INTERVAL_SECONDS": "0",
		"GDDD_LEDGER_PRIMARY_NETWORK":        "ethereum",
		"GDDD_LEDGER_SECONDARY_NETWORK":      "local_hash_chain", // trùng primary
		"GDDD_ANCHOR_RETRY_BACKOFF":          "abc",
	}
	for k, v := range cases {
		env := base()
		env[k] = v
		if _, err := load(env); err == nil {
			t.Fatalf("%s=%s phải bị từ chối", k, v)
		}
	}
	env := base()
	delete(env, "GDDD_CHAIN_VERIFY_INTERVAL")
	if _, err := load(env); err == nil || !strings.Contains(err.Error(), "GDDD_CHAIN_VERIFY_INTERVAL") {
		t.Fatal("khoá chưa chốt phải bắt buộc")
	}
}

// Không có khoá nào bật tắt ghi mốc: mọi khoá bool của Config (ngoài phần chung) bị cấm, và
// libs/go/config từ chối struct khai báo khoá kiểu đó.
func TestNoAnchoringToggle(t *testing.T) {
	ty := reflect.TypeOf(Config{})
	for i := 0; i < ty.NumField(); i++ {
		f := ty.Field(i)
		if f.Anonymous {
			continue
		}
		if f.Type.Kind() == reflect.Bool {
			t.Fatalf("khoá bool %s: không được có khoá bật tắt", f.Name)
		}
	}
	type withToggle struct {
		Config
		Off bool `env:"GDDD_ANCHOR_DISABLE"`
	}
	var c withToggle
	err := libcfg.Load(&c, libcfg.Options{LookupEnv: func(string) (string, bool) { return "", false }})
	if !errors.Is(err, libcfg.ErrAnchoringToggle) {
		t.Fatalf("libs/go/config phải từ chối khoá tắt ghi mốc, được %v", err)
	}
}

func TestExampleFileLoads(t *testing.T) {
	var c Config
	err := libcfg.Load(&c, libcfg.Options{Files: []string{"../../config.example.env"},
		LookupEnv: func(string) (string, bool) { return "", false }})
	if err != nil {
		t.Fatalf("config.example.env phải hợp lệ: %v", err)
	}
	if err := c.Validate(); err != nil {
		t.Fatal(err)
	}
}

func TestLayersPhase2a(t *testing.T) {
	env := base()
	env["GDDD_LEDGER_SECONDARY_NETWORK"] = "besu"
	c, err := load(env)
	if err != nil {
		t.Fatal(err)
	}
	l, _ := c.Layers()
	if len(l) != 2 || l[1].Network != "besu" || l[1].Role != "secondary" {
		t.Fatalf("được %v", l)
	}
}

// G1 (V2): restriction_add thuộc tập bắt buộc ghi mốc tức thời; bớt nó là bị từ chối.
func TestRejectsDroppingRestrictionAdd(t *testing.T) {
	env := base()
	env["GDDD_ANCHOR_IMMEDIATE_TYPES"] = "case_approval,case_rejection,legal_data_change"
	if _, err := load(env); err == nil {
		t.Fatal("bớt restriction_add phải bị từ chối")
	}
}
