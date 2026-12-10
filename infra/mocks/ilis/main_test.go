package main

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"
)

func TestLoadConfigDefaults(t *testing.T) {
	for _, k := range []string{"ILIS_MOCK_ADDR", "ILIS_MOCK_SCENARIO", "ILIS_MOCK_TOKEN",
		"ILIS_MOCK_TIMEOUT_DELAY", "ILIS_MOCK_SLOW_DELAY", "ILIS_MOCK_FLAKY_FAIL_COUNT", "ILIS_MOCK_WRITEBACK_ENABLED"} {
		t.Setenv(k, "")
	}
	cfg, err := loadConfig()
	if err != nil {
		t.Fatal(err)
	}
	if cfg.Addr != ":8080" || cfg.DefaultScenario != ScenarioNormal || cfg.TimeoutDelay != 35*time.Second ||
		cfg.SlowDelay != 1500*time.Millisecond || cfg.FlakyFailCount != 2 || !cfg.WritebackEnabled {
		t.Fatalf("mặc định sai: %+v", cfg)
	}
}

func TestLoadConfigRejectsBadValues(t *testing.T) {
	cases := map[string]string{
		"ILIS_MOCK_SCENARIO":         "khong_co",
		"ILIS_MOCK_TIMEOUT_DELAY":    "ba-giay",
		"ILIS_MOCK_SLOW_DELAY":       "x",
		"ILIS_MOCK_FLAKY_FAIL_COUNT": "-1",
	}
	for k, v := range cases {
		t.Run(k, func(t *testing.T) {
			t.Setenv(k, v)
			if _, err := loadConfig(); err == nil {
				t.Fatalf("%s=%s phải lỗi", k, v)
			}
		})
	}
}

func TestLoadConfigOverrides(t *testing.T) {
	t.Setenv("ILIS_MOCK_SCENARIO", ScenarioDriftArea)
	t.Setenv("ILIS_MOCK_WRITEBACK_ENABLED", "false")
	t.Setenv("ILIS_MOCK_SLOW_DELAY", "2s")
	cfg, err := loadConfig()
	if err != nil {
		t.Fatal(err)
	}
	if cfg.DefaultScenario != ScenarioDriftArea || cfg.WritebackEnabled || cfg.SlowDelay != 2*time.Second {
		t.Fatalf("ghi đè sai: %+v", cfg)
	}
}

func TestHealthcheckCommand(t *testing.T) {
	ok := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {}))
	defer ok.Close()
	if code := healthcheck(":" + ok.URL[strings.LastIndex(ok.URL, ":")+1:]); code != 0 {
		t.Fatalf("server sống phải trả 0, được %d", code)
	}
	bad := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		w.WriteHeader(http.StatusServiceUnavailable)
	}))
	defer bad.Close()
	if code := healthcheck(":" + bad.URL[strings.LastIndex(bad.URL, ":")+1:]); code != 1 {
		t.Fatalf("server lỗi phải trả 1, được %d", code)
	}
	if code := healthcheck(":1"); code != 1 {
		t.Fatal("cổng đóng phải trả 1")
	}
}
