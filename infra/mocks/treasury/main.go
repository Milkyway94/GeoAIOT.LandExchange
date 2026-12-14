// Giả lập Kho bạc Nhà nước (đầu nối treasury, docs/05 mục 5.5, 5.9, 5.10, 5.14) cho máy phát triển và kiểm thử
// tự động. Dữ liệu GIẢ LẬP, chỉ trong bộ nhớ. Không gọi hệ thống thật, không có dòng tiền thật.
//
// Chạy: treasury-mock             — phục vụ HTTP ở TREASURY_MOCK_ADDR (mặc định :8080)
//
//	treasury-mock -healthcheck — gọi /healthz trên cổng cục bộ, thoát 0 khi đạt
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

// presetAccountMinLen, presetAccountMaxLen: độ dài số tài khoản mở sẵn (giả lập; CẦN CHỐT: CC-15 — dạng số tài
// khoản Kho bạc thật).
const (
	presetAccountMinLen = 8
	presetAccountMaxLen = 20
)

// parsePresets đọc TREASURY_MOCK_PRESET_ACCOUNTS dạng "so_tai_khoan=nhan,so_tai_khoan=nhan" (T3.13, V3 L1): tài khoản
// dùng chung mở sẵn khớp Finance__HoldingAccount, Finance__RevenueAccount của transaction-service.
func parsePresets(v string) ([]PresetAccount, error) {
	var out []PresetAccount
	seen := map[string]bool{}
	for _, item := range strings.Split(v, ",") {
		item = strings.TrimSpace(item)
		if item == "" {
			continue
		}
		no, label, ok := strings.Cut(item, "=")
		no, label = strings.TrimSpace(no), strings.TrimSpace(label)
		if !ok || label == "" || len(no) < presetAccountMinLen || len(no) > presetAccountMaxLen || !allDigits(no) || seen[no] {
			return nil, fmt.Errorf("TREASURY_MOCK_PRESET_ACCOUNTS sai ở %q: cần so_tai_khoan=nhan, số chỉ gồm chữ số, không trùng", item)
		}
		seen[no] = true
		out = append(out, PresetAccount{AccountNo: no, Label: label})
	}
	return out, nil
}

func allDigits(s string) bool {
	for _, r := range s {
		if r < '0' || r > '9' {
			return false
		}
	}
	return true
}

func loadConfig() (Config, error) {
	cfg := Config{
		Addr:            env("TREASURY_MOCK_ADDR", ":8080"),
		DefaultScenario: env("TREASURY_MOCK_SCENARIO", ScenarioNormal),
		Token:           env("TREASURY_MOCK_TOKEN", ""),
		WebhookURL:      env("TREASURY_MOCK_WEBHOOK_URL", ""),
		WebhookSecret:   env("TREASURY_MOCK_WEBHOOK_SECRET", ""),
	}
	var err error
	if cfg.TimeoutDelay, err = envDuration("TREASURY_MOCK_TIMEOUT_DELAY", 35*time.Second); err != nil {
		return cfg, err
	}
	if cfg.SlowDelay, err = envDuration("TREASURY_MOCK_SLOW_DELAY", 1500*time.Millisecond); err != nil {
		return cfg, err
	}
	n, err := strconv.Atoi(env("TREASURY_MOCK_FLAKY_FAIL_COUNT", "2"))
	if err != nil || n < 0 {
		return cfg, errors.New("TREASURY_MOCK_FLAKY_FAIL_COUNT phải là số nguyên không âm")
	}
	cfg.FlakyFailCount = n
	if cfg.Presets, err = parsePresets(env("TREASURY_MOCK_PRESET_ACCOUNTS", "")); err != nil {
		return cfg, err
	}
	if !isKnown(cfg.DefaultScenario) {
		return cfg, fmt.Errorf("TREASURY_MOCK_SCENARIO không có: %s", cfg.DefaultScenario)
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
	srv := &http.Server{
		Addr:              cfg.Addr,
		Handler:           NewServer(cfg, NewStore(cfg.Presets...), log).Handler(),
		ReadHeaderTimeout: 5 * time.Second,
		// Không đặt WriteTimeout ngắn hơn TimeoutDelay: kịch bản timeout phải giữ được kết nối.
	}
	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGINT, syscall.SIGTERM)
	defer stop()
	go func() {
		<-ctx.Done()
		shutdown, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_ = srv.Shutdown(shutdown)
	}()
	log.Info("treasury-mock đang chạy", "addr", cfg.Addr, "scenario", cfg.DefaultScenario, "preset_accounts", len(cfg.Presets))
	if err := srv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		log.Error("server dừng vì lỗi", "err", err)
		os.Exit(1)
	}
}
