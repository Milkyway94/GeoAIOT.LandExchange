// Giả lập VNPT iLIS cho máy phát triển và kiểm thử tự động (docs/05 mục 5.2, 5.9, 5.10, 5.14).
// Dữ liệu GIẢ LẬP; chỉ đổi trong bộ nhớ khi cấp Giấy chứng nhận mới (T3.13). Không gọi hệ thống thật.
//
// Chạy: ilis-mock            — phục vụ HTTP ở ILIS_MOCK_ADDR (mặc định :8080)
//
//	ilis-mock -healthcheck — gọi /healthz trên cổng cục bộ, thoát 0 khi đạt (dùng cho healthcheck
//	                         của Docker vì image distroless không có curl)
package main

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"log/slog"
	"net/http"
	"os"
	"os/signal"
	"strconv"
	"strings"
	"syscall"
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

func loadConfig() (Config, error) {
	cfg := Config{
		Addr:             env("ILIS_MOCK_ADDR", ":8080"),
		DefaultScenario:  env("ILIS_MOCK_SCENARIO", ScenarioNormal),
		Token:            env("ILIS_MOCK_TOKEN", ""),
		WritebackEnabled: !strings.EqualFold(env("ILIS_MOCK_WRITEBACK_ENABLED", "true"), "false"),
		WebhookURL:       env("ILIS_MOCK_WEBHOOK_URL", ""),
		WebhookToken:     env("ILIS_MOCK_WEBHOOK_TOKEN", ""),
		DevSeed:          strings.EqualFold(env("ILIS_MOCK_DEV_SEED", "false"), "true"),
	}
	var err error
	if cfg.TimeoutDelay, err = envDuration("ILIS_MOCK_TIMEOUT_DELAY", 35*time.Second); err != nil {
		return cfg, err
	}
	if cfg.SlowDelay, err = envDuration("ILIS_MOCK_SLOW_DELAY", 1500*time.Millisecond); err != nil {
		return cfg, err
	}
	n, err := strconv.Atoi(env("ILIS_MOCK_FLAKY_FAIL_COUNT", "2"))
	if err != nil || n < 0 {
		return cfg, errors.New("ILIS_MOCK_FLAKY_FAIL_COUNT phải là số nguyên không âm")
	}
	cfg.FlakyFailCount = n
	if !isKnown(cfg.DefaultScenario) {
		return cfg, fmt.Errorf("ILIS_MOCK_SCENARIO không có: %s", cfg.DefaultScenario)
	}
	return cfg, nil
}

func healthcheck(addr string) int {
	port := addr[strings.LastIndex(addr, ":")+1:]
	client := http.Client{Timeout: 2 * time.Second}
	resp, err := client.Get("http://127.0.0.1:" + port + "/healthz")
	if err != nil {
		return 1
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return 1
	}
	return 0
}

func main() {
	hc := flag.Bool("healthcheck", false, "kiểm /healthz rồi thoát")
	flag.Parse()
	log := slog.New(slog.NewJSONHandler(os.Stdout, nil))

	cfg, err := loadConfig()
	if err != nil {
		log.Error("cấu hình sai", "err", err)
		os.Exit(2)
	}
	if *hc {
		os.Exit(healthcheck(cfg.Addr))
	}
	store, err := LoadStore(cfg.DevSeed)
	if err != nil {
		log.Error("nạp dữ liệu giả lập", "err", err)
		os.Exit(2)
	}
	srv := &http.Server{
		Addr:              cfg.Addr,
		Handler:           NewServer(cfg, store, log).Handler(),
		ReadHeaderTimeout: 5 * time.Second,
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	go func() {
		<-ctx.Done()
		shutdown, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_ = srv.Shutdown(shutdown)
	}()
	log.Info("giả lập iLIS đang chạy", "addr", cfg.Addr, "scenario", cfg.DefaultScenario,
		"auth", cfg.Token != "", "parcels", len(store.All()))
	if err := srv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		log.Error("dừng do lỗi", "err", err)
		os.Exit(1)
	}
}
