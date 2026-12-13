// Giả lập tổ chức chứng thực chữ ký số (CA) cho máy phát triển và kiểm thử tự động (docs/05 mục 5.16,
// docs/13 mục 13.4 luật 6). Toàn bộ khoá và chứng thư là DỮ LIỆU GIẢ LẬP, sinh lần đầu khởi động; có
// CA_MOCK_STATE_FILE thì lưu ra tệp đó và dùng lại ở các lần khởi động sau.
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
	"syscall"
	"time"
)

func main() {
	healthcheck := flag.Bool("healthcheck", false, "gọi /healthz rồi thoát (dùng cho HEALTHCHECK của image)")
	flag.Parse()
	addr := env("CA_MOCK_ADDR", ":8080")
	if *healthcheck {
		os.Exit(runHealthcheck(addr))
	}

	logger := slog.New(slog.NewJSONHandler(os.Stdout, nil))
	publicURL := env("CA_MOCK_PUBLIC_URL", "http://ca-mock:8080")
	stateFile := os.Getenv("CA_MOCK_STATE_FILE")
	ca, regenerated, err := LoadOrCreateAuthority(stateFile, publicURL, time.Now().UTC())
	if err != nil {
		logger.Error("không dựng được cây chứng thư", "error", err)
		os.Exit(1)
	}
	if regenerated != "" {
		logger.Warn("sinh cây chứng thư mới: chạy lại trust-init cho service", "state_file", stateFile, "reason", regenerated)
	} else {
		logger.Info("dùng lại cây chứng thư đã lưu", "state_file", stateFile)
	}
	signOpts, err := signOptionsFromEnv()
	if err != nil {
		logger.Error("cấu hình yêu cầu ký sai", "error", err)
		os.Exit(1)
	}
	server := NewServer(ca, os.Getenv("CA_MOCK_TOKEN"), env("CA_MOCK_SCENARIO", ScenarioNormal), func() time.Time { return time.Now().UTC() })
	server.SetSignOptions(signOpts)
	srv := &http.Server{
		Addr:              addr,
		Handler:           server.Handler(),
		ReadHeaderTimeout: 5 * time.Second,
		ReadTimeout:       15 * time.Second,
		// Dài hơn độ trễ của kịch bản sign_timeout để bên gọi tự hết hạn chờ, không phải giả lập cắt kết nối.
		WriteTimeout: signOpts.TimeoutDelay + 15*time.Second,
	}

	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGINT, syscall.SIGTERM)
	defer stop()
	go func() {
		<-ctx.Done()
		shutdown, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_ = srv.Shutdown(shutdown)
	}()
	logger.Info("ca-mock đang chạy", "addr", addr, "public_url", publicURL)
	if err := srv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		logger.Error("server dừng vì lỗi", "error", err)
		os.Exit(1)
	}
}

// signOptionsFromEnv đọc CA_MOCK_SIGN_CONFIRM_DELAY, CA_MOCK_TIMEOUT_DELAY (dạng thời lượng Go, ví dụ "1s", "500ms").
func signOptionsFromEnv() (SignOptions, error) {
	o := DefaultSignOptions
	for _, item := range []struct {
		key string
		dst *time.Duration
	}{{"CA_MOCK_SIGN_CONFIRM_DELAY", &o.ConfirmDelay}, {"CA_MOCK_TIMEOUT_DELAY", &o.TimeoutDelay}} {
		raw := os.Getenv(item.key)
		if raw == "" {
			continue
		}
		d, err := time.ParseDuration(raw)
		if err != nil || d < 0 {
			return o, fmt.Errorf("%s=%q không phải thời lượng hợp lệ", item.key, raw)
		}
		*item.dst = d
	}
	return o, nil
}

func env(key, fallback string) string {
	if v := os.Getenv(key); v != "" {
		return v
	}
	return fallback
}

func runHealthcheck(addr string) int {
	port := addr
	if len(port) > 0 && port[0] == ':' {
		port = "127.0.0.1" + port
	}
	client := &http.Client{Timeout: 3 * time.Second}
	resp, err := client.Get(fmt.Sprintf("http://%s/healthz", port))
	if err != nil {
		return 1
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return 1
	}
	return 0
}
