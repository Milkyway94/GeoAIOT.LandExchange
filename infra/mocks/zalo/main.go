// Giả lập Zalo Notification Service (ZNS) cho máy phát triển và kiểm thử tự động của
// notification-service (task T2.4; docs/13 mục 13.4 luật 6). Không gọi Zalo thật.
//
// Chạy: zalo-mock               — phục vụ HTTP ở ZALO_MOCK_ADDR (mặc định :8080)
//
//	zalo-mock -healthcheck  — gọi /healthz trên cổng cục bộ (healthcheck Docker, image distroless)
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

func loadConfig() (Config, error) {
	cfg := Config{
		Addr:        env("ZALO_MOCK_ADDR", ":8080"),
		AccessToken: env("ZALO_MOCK_ACCESS_TOKEN", ""),
		Scenario:    env("ZALO_MOCK_SCENARIO", ScenarioNormal),
	}
	n, err := strconv.Atoi(env("ZALO_MOCK_FAIL_COUNT", "2"))
	if err != nil || n < 0 {
		return cfg, errors.New("ZALO_MOCK_FAIL_COUNT phải là số nguyên không âm")
	}
	cfg.FailCount = n
	if !isKnown(cfg.Scenario) {
		return cfg, fmt.Errorf("ZALO_MOCK_SCENARIO không có: %s", cfg.Scenario)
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
	defer func() { _ = resp.Body.Close() }()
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
	srv := &http.Server{Addr: cfg.Addr, Handler: NewServer(cfg, log).Handler(), ReadHeaderTimeout: 5 * time.Second}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	go func() {
		<-ctx.Done()
		sctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_ = srv.Shutdown(sctx)
	}()
	log.Info("giả lập Zalo ZNS sẵn sàng", "addr", cfg.Addr, "scenario", cfg.Scenario)
	if err := srv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		log.Error("HTTP", "err", err)
		os.Exit(1)
	}
}
