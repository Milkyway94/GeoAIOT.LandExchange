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
	if len(types) != 5 || !types[ledger.RecordRestrictionAdd] || !types[ledger.RecordPrivacyRequestDecision] {
		t.Fatal("năm loại tức thời mặc định, gồm restriction_add và privacy_request_decision (transaction V011)")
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

// besuEnv là đủ khoá đầu nối Besu (task T5.3).
func besuEnv(env map[string]string) map[string]string {
	env["GDDD_BESU_RPC_URL"] = "http://127.0.0.1:28545"
	env["GDDD_BESU_CHAIN_ID"] = "92612"
	env["GDDD_BESU_CONTRACT_ADDRESS"] = "0x1111111111111111111111111111111111111111"
	env["GDDD_BESU_SIGNER_KEY_FILE"] = "/run/secrets/besu-signer-key"
	env["GDDD_BESU_CONFIRMATIONS"] = "1"
	env["GDDD_BESU_RPC_RETRY_BACKOFF"] = "1s,2s,4s"
	return env
}

// Besu là lớp ghi thì đủ khoá kết nối là bắt buộc; số xác nhận và lịch thử lại có mặc định đề xuất của
// tài liệu (T5.4, CẦN CHỐT: CC-214) nhưng vẫn kiểm giá trị.
func TestBesuKeysRequiredWhenBesuWrites(t *testing.T) {
	for _, k := range []string{"GDDD_BESU_RPC_URL", "GDDD_BESU_CHAIN_ID", "GDDD_BESU_CONTRACT_ADDRESS", "GDDD_BESU_SIGNER_KEY_FILE"} {
		env := besuEnv(base())
		env["GDDD_LEDGER_SECONDARY_NETWORK"] = "besu"
		delete(env, k)
		if _, err := load(env); err == nil || !strings.Contains(err.Error(), k) {
			t.Fatalf("thiếu %s phải bị từ chối: %v", k, err)
		}
	}
	for k, v := range map[string]string{"GDDD_BESU_CONFIRMATIONS": "0", "GDDD_BESU_RPC_RETRY_BACKOFF": "abc",
		"GDDD_BESU_OPS_RPC_URL": "khong-phai-url", "GDDD_BESU_BLOCK_PERIOD": "0s", "GDDD_BESU_RECONCILE_INTERVAL": "0s"} {
		env := besuEnv(base())
		env["GDDD_LEDGER_SECONDARY_NETWORK"] = "besu"
		env[k] = v
		if _, err := load(env); err == nil || !strings.Contains(err.Error(), k) {
			t.Fatalf("%s=%s phải bị từ chối: %v", k, v, err)
		}
	}
	env := besuEnv(base())
	env["GDDD_BESU_CONTRACT_ADDRESS"] = "khong-phai-dia-chi"
	if _, err := load(env); err == nil {
		t.Fatal("địa chỉ hợp đồng sai phải bị từ chối kể cả khi Besu chưa ghi")
	}
	if _, err := load(base()); err != nil {
		t.Fatalf("Besu không ghi thì không cần khoá Besu: %v", err)
	}
}

// Mặc định đề xuất của docs/05 mục 5.19 (task T5.4): besu_finality_depth 1, besu_retry 3 lần 1s/2s/4s
// (CẦN CHỐT: CC-214); chu kỳ khối 5 giây của mạng thử (CC-216); RPC vận hành tuỳ chọn.
func TestBesuDefaults(t *testing.T) {
	env := besuEnv(base())
	delete(env, "GDDD_BESU_CONFIRMATIONS")
	delete(env, "GDDD_BESU_RPC_RETRY_BACKOFF")
	env["GDDD_LEDGER_SECONDARY_NETWORK"] = "besu"
	c, err := load(env)
	if err != nil {
		t.Fatal(err)
	}
	if c.Besu.Confirmations != 1 || !reflect.DeepEqual(c.Besu.RPCRetryBackoff, []string{"1s", "2s", "4s"}) {
		t.Fatalf("mặc định besu_finality_depth, besu_retry sai: %d %v", c.Besu.Confirmations, c.Besu.RPCRetryBackoff)
	}
	if c.Besu.BlockPeriod.String() != "5s" || c.Besu.OpsRPCURL != "" || c.Besu.ContractDeployBlock != 0 || c.TransactionGRPCAddr != "" {
		t.Fatalf("mặc định khác: %+v", c.Besu)
	}
}

// Cutover Pha 2b chỉ là đổi hai khoá chọn lớp: Besu primary, lớp 1 tự thành archive và vẫn ghi.
func TestCutoverIsConfigOnly(t *testing.T) {
	env := besuEnv(base())
	env["GDDD_LEDGER_PRIMARY_NETWORK"] = "besu"
	env["GDDD_LEDGER_SECONDARY_NETWORK"] = "none"
	c, err := load(env)
	if err != nil {
		t.Fatal(err)
	}
	l, _ := c.Layers()
	if len(l) != 2 || l[0] != (ledger.Layer{Network: ledger.NetworkBesu, Role: ledger.RolePrimary}) ||
		l[1] != (ledger.Layer{Network: ledger.NetworkLocalHashChain, Role: ledger.RoleArchive}) {
		t.Fatalf("được %v", l)
	}
}

func TestLayersPhase2a(t *testing.T) {
	env := besuEnv(base())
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

// T4.11 (transaction V011): privacy_request_decision thuộc tập bắt buộc tức thời; bớt nó là bị từ chối.
func TestRejectsDroppingPrivacyRequestDecision(t *testing.T) {
	env := base()
	env["GDDD_ANCHOR_IMMEDIATE_TYPES"] = "case_approval,case_rejection,legal_data_change,restriction_add"
	if _, err := load(env); err == nil {
		t.Fatal("bớt privacy_request_decision phải bị từ chối")
	}
	env["GDDD_ANCHOR_IMMEDIATE_TYPES"] = "case_approval,case_rejection,legal_data_change,restriction_add,privacy_request_decision,retention_legal_hold"
	if _, err := load(env); err != nil {
		t.Fatalf("thêm loại vẫn được: %v", err)
	}
}
