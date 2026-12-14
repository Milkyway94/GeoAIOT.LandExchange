// Giả lập VNeID cho máy phát triển và kiểm thử tự động (docs/05 mục 5.3, 5.9, 5.14; docs/04 mục 2.1).
// Dữ liệu GIẢ LẬP. Không gọi VNeID thật.
//
// Chạy: vneid-mock              — phục vụ HTTP ở VNEID_MOCK_ADDR (mặc định :8080)
//
//	vneid-mock -healthcheck — gọi /healthz trên cổng cục bộ, thoát 0 khi đạt (image distroless
//	                          không có curl)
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
		Addr:            env("VNEID_MOCK_ADDR", ":8080"),
		Issuer:          strings.TrimRight(env("VNEID_MOCK_ISSUER", "http://localhost:15491"), "/"),
		ClientID:        env("VNEID_MOCK_CLIENT_ID", ""),
		ClientSecret:    env("VNEID_MOCK_CLIENT_SECRET", ""),
		DefaultScenario: env("VNEID_MOCK_SCENARIO", ScenarioNormal),
	}
	for _, p := range strings.Split(env("VNEID_MOCK_REDIRECT_PREFIXES", ""), ",") {
		if p = strings.TrimSpace(p); p != "" {
			cfg.RedirectPrefixes = append(cfg.RedirectPrefixes, p)
		}
	}
	var err error
	if cfg.TimeoutDelay, err = envDuration("VNEID_MOCK_TIMEOUT_DELAY", 35*time.Second); err != nil {
		return cfg, err
	}
	if cfg.SlowDelay, err = envDuration("VNEID_MOCK_SLOW_DELAY", 1500*time.Millisecond); err != nil {
		return cfg, err
	}
	if !isKnown(cfg.DefaultScenario) {
		return cfg, fmt.Errorf("VNEID_MOCK_SCENARIO không có: %s", cfg.DefaultScenario)
	}
	return cfg, nil
}

// validate chỉ chạy khi phục vụ thật (healthcheck không cần client).
func (c Config) validate() error {
	if c.ClientID == "" || c.ClientSecret == "" {
		return errors.New("thiếu VNEID_MOCK_CLIENT_ID hoặc VNEID_MOCK_CLIENT_SECRET")
	}
	if len(c.RedirectPrefixes) == 0 {
		return errors.New("thiếu VNEID_MOCK_REDIRECT_PREFIXES")
	}
	return nil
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
	if err := cfg.validate(); err != nil {
		log.Error("cấu hình sai", "err", err)
		os.Exit(2)
	}
	store, err := LoadStore()
	if err != nil {
		log.Error("nạp dữ liệu giả lập", "err", err)
		os.Exit(2)
	}
	server, err := NewServer(cfg, store, log)
	if err != nil {
		log.Error("sinh khoá ký", "err", err)
		os.Exit(2)
	}
	srv := &http.Server{
		Addr:              cfg.Addr,
		Handler:           server.Handler(),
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
	log.Info("giả lập VNeID đang chạy", "addr", cfg.Addr, "issuer", cfg.Issuer,
		"scenario", cfg.DefaultScenario, "citizens", len(store.All()))
	if err := srv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		log.Error("dừng do lỗi", "err", err)
		os.Exit(1)
	}
}
