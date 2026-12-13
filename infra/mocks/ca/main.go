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
	srv := &http.Server{
		Addr:              addr,
		Handler:           NewServer(ca, os.Getenv("CA_MOCK_TOKEN"), env("CA_MOCK_SCENARIO", ScenarioNormal), func() time.Time { return time.Now().UTC() }).Handler(),
		ReadHeaderTimeout: 5 * time.Second,
		ReadTimeout:       15 * time.Second,
		WriteTimeout:      15 * time.Second,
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
