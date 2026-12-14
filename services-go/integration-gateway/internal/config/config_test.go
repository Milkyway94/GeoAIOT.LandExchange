package config

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestExampleFileLoadsAndValidates(t *testing.T) {
	c, err := Load(filepath.Join("..", "..", "config.example.env"))
	if err != nil {
		t.Fatal(err)
	}
	if c.Ilis.FullSyncCron != "0 2 * * *" || c.Ilis.DeltaSyncCron != "0 */2 * * *" || c.Ilis.AreaDiffThresholdPercent != "0.5" {
		t.Fatalf("mặc định lịch hoặc ngưỡng sai: %+v", c.Ilis)
	}
	if c.BlockchainGRPCAddr == "" || c.AnchorReadTimeout.String() != "2s" {
		t.Fatalf("blockchain-service: %q %v", c.BlockchainGRPCAddr, c.AnchorReadTimeout)
	}
	if c.Payment.BaseURL == "" || c.Notary.WebhookSecrets == "" || c.Tax.HTTPTimeout <= 0 || c.ExportMaxRecords != 500 {
		t.Fatalf("đầu nối đối tác T3.1: %+v", c.Payment)
	}
	if d, _ := ParseDurations(c.Ilis.TransportBackoff); len(d) != 5 {
		t.Fatal("năm lần thử lại theo docs/05 mục 5.9")
	}
}

func TestMissingRequiredKeys(t *testing.T) {
	dir := t.TempDir()
	p := filepath.Join(dir, "x.env")
	if err := os.WriteFile(p, []byte("GDDD_SERVICE_NAME=integration-gateway\nGDDD_ENV=dev\n"), 0o600); err != nil {
		t.Fatal(err)
	}
	_, err := Load(p)
	if err == nil {
		t.Fatal("thiếu khoá bắt buộc phải lỗi")
	}
	for _, k := range []string{"GDDD_PG_URL", "GDDD_ILIS_HTTP_TIMEOUT", "GDDD_ILIS_RATE_LIMIT_PER_SECOND", "GDDD_ILIS_WEBHOOK_TOKEN", "GDDD_NATIONAL_ID_PEPPER", "GDDD_REDIS_URL", "GDDD_ILIS_GRPC_DEADLINE_MARGIN", "GDDD_BLOCKCHAIN_GRPC_ADDR", "GDDD_PAYMENT_BASE_URL", "GDDD_TREASURY_HTTP_TIMEOUT", "GDDD_TAX_RATE_LIMIT_BURST", "GDDD_NOTARY_CIRCUIT_OPEN_DURATION"} {
		if !strings.Contains(err.Error(), k) {
			t.Fatalf("lỗi phải nêu %s: %v", k, err)
		}
	}
}

func TestPercentBasisPoints(t *testing.T) {
	if v, err := ParsePercentBasisPoints("0.5"); err != nil || v != 50 {
		t.Fatal(v, err)
	}
	if _, err := ParsePercentBasisPoints("0.125"); err == nil {
		t.Fatal("ba chữ số thập phân phải lỗi")
	}
	if _, err := ParsePercentBasisPoints("-1"); err == nil {
		t.Fatal("số âm phải lỗi")
	}
}

func TestPartnerValidate(t *testing.T) {
	p := Partner{BaseURL: "http://x", HTTPTimeout: 1, RateLimitPerSecond: 1, RateLimitBurst: 1, CircuitFailureThreshold: 1,
		CircuitOpenDuration: 1, WebhookTolerance: 1, WebhookAllowedCIDRs: []string{"10.0.0.0/8"}}
	if errs := p.validate("GDDD_PAYMENT_", true, true); len(errs) != 2 {
		t.Fatalf("thiếu khoá ký yêu cầu và webhook phải là hai lỗi: %v", errs)
	}
	if errs := p.validate("GDDD_TAX_", false, false); len(errs) != 0 {
		t.Fatal(errs)
	}
	p.WebhookAllowedCIDRs = []string{"khong-phai-cidr"}
	if errs := p.validate("GDDD_TAX_", false, false); len(errs) != 1 {
		t.Fatal("CIDR sai")
	}
}
