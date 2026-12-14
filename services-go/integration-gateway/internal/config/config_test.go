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
	for _, k := range []string{"GDDD_PG_URL", "GDDD_ILIS_HTTP_TIMEOUT", "GDDD_ILIS_RATE_LIMIT_PER_SECOND", "GDDD_ILIS_WEBHOOK_TOKEN", "GDDD_NATIONAL_ID_PEPPER", "GDDD_REDIS_URL", "GDDD_ILIS_GRPC_DEADLINE_MARGIN", "GDDD_BLOCKCHAIN_GRPC_ADDR"} {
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
