// Giả lập máy chủ cấp dấu thời gian theo RFC 3161 (docs/05 mục 5.17) cho máy phát triển và kiểm
// thử tự động của blockchain-service. Khoá và chứng thư đều là GIẢ LẬP. Không gọi TSA thật.
//
// Chạy: tsa-mock               — phục vụ HTTP ở TSA_MOCK_ADDR (mặc định :8080)
//
//	tsa-mock -healthcheck    — gọi /healthz trên cổng cục bộ, thoát 0 khi đạt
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
		Addr:            env("TSA_MOCK_ADDR", ":8080"),
		DefaultScenario: env("TSA_MOCK_SCENARIO", ScenarioNormal),
		CACertFile:      env("TSA_MOCK_CA_CERT_FILE", ""),
		CAKeyFile:       env("TSA_MOCK_CA_KEY_FILE", ""),
		TSACertFile:     env("TSA_MOCK_TSA_CERT_FILE", ""),
		TSAKeyFile:      env("TSA_MOCK_TSA_KEY_FILE", ""),
	}
	d, err := time.ParseDuration(env("TSA_MOCK_SLOW_DELAY", "1500ms"))
	if err != nil {
		return cfg, fmt.Errorf("TSA_MOCK_SLOW_DELAY không hợp lệ: %w", err)
	}
	cfg.SlowDelay = d
	n, err := strconv.Atoi(env("TSA_MOCK_FLAKY_FAIL_COUNT", "2"))
	if err != nil || n < 0 {
		return cfg, errors.New("TSA_MOCK_FLAKY_FAIL_COUNT phải là số nguyên không âm")
	}
	cfg.FlakyFailCount = n
	if !isKnown(cfg.DefaultScenario) {
		return cfg, fmt.Errorf("TSA_MOCK_SCENARIO không có: %s", cfg.DefaultScenario)
	}
	if (cfg.CACertFile == "") != (cfg.CAKeyFile == "") {
		return cfg, errors.New("TSA_MOCK_CA_CERT_FILE và TSA_MOCK_CA_KEY_FILE phải đặt cùng nhau")
	}
	if (cfg.TSACertFile == "") != (cfg.TSAKeyFile == "") {
		return cfg, errors.New("TSA_MOCK_TSA_CERT_FILE và TSA_MOCK_TSA_KEY_FILE phải đặt cùng nhau")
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
	auth, err := NewAuthorityWithLeaf(cfg.CACertFile, cfg.CAKeyFile, cfg.TSACertFile, cfg.TSAKeyFile, time.Now())
	if err != nil {
		log.Error("dựng khoá giả lập", "err", err)
		os.Exit(2)
	}
	srv := &http.Server{Addr: cfg.Addr, Handler: NewServer(cfg, auth, log).Handler(), ReadHeaderTimeout: 5 * time.Second}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	go func() {
		<-ctx.Done()
		sctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_ = srv.Shutdown(sctx)
	}()
	log.Info("TSA giả lập sẵn sàng", "addr", cfg.Addr, "scenario", cfg.DefaultScenario)
	if err := srv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		log.Error("HTTP", "err", err)
		os.Exit(1)
	}
}
