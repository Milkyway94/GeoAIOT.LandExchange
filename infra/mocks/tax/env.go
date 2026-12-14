package main

import (
	"errors"
	"fmt"
	"os"
	"strconv"
	"time"
)

func env(key, def string) string {
	if v, ok := os.LookupEnv(key); ok && v != "" {
		return v
	}
	return def
}

func envDuration(key string, def time.Duration) (time.Duration, error) {
	v := env(key, "")
	if v == "" {
		return def, nil
	}
	d, err := time.ParseDuration(v)
	if err != nil {
		return 0, fmt.Errorf("%s không hợp lệ: %w", key, err)
	}
	return d, nil
}

// loadBase đọc phần cấu hình chung theo tiền tố, ví dụ PAYMENT_MOCK_.
func loadBase(prefix string) (BaseConfig, error) {
	cfg := BaseConfig{
		Addr:            env(prefix+"ADDR", ":8080"),
		DefaultScenario: env(prefix+"SCENARIO", ScenarioNormal),
		Token:           env(prefix+"TOKEN", ""),
		RequestSecret:   env(prefix+"REQUEST_SECRET", ""),
		WebhookSecret:   env(prefix+"WEBHOOK_SECRET", ""),
		WebhookURL:      env(prefix+"WEBHOOK_URL", ""),
	}
	var err error
	if cfg.TimeoutDelay, err = envDuration(prefix+"TIMEOUT_DELAY", 35*time.Second); err != nil {
		return cfg, err
	}
	if cfg.SlowDelay, err = envDuration(prefix+"SLOW_DELAY", 1500*time.Millisecond); err != nil {
		return cfg, err
	}
	n, err := strconv.Atoi(env(prefix+"FLAKY_FAIL_COUNT", "2"))
	if err != nil || n < 0 {
		return cfg, errors.New(prefix + "FLAKY_FAIL_COUNT phải là số nguyên không âm")
	}
	cfg.FlakyFailCount = n
	return cfg, nil
}
