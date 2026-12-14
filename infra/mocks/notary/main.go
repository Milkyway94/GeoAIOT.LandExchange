// Giả lập tổ chức công chứng (đầu nối notary, docs/05 mục 5.7, 5.9, 5.12, 5.14) cho máy phát
// triển và kiểm thử tự động. Dữ liệu GIẢ LẬP, chỉ trong bộ nhớ. Không gọi hệ thống thật.
//
// Chạy: notary-mock             — phục vụ HTTP ở NOTARY_MOCK_ADDR (mặc định :8080)
//
//	notary-mock -healthcheck — gọi /healthz trên cổng cục bộ, thoát 0 khi đạt
package main

import (
	"context"
	"errors"
	"flag"
	"log/slog"
	"net/http"
	"os"
	"os/signal"
	"syscall"
	"time"
)

const envPrefix = "NOTARY_MOCK_"

func main() {
	hc := flag.Bool("healthcheck", false, "kiểm /healthz rồi thoát")
	flag.Parse()
	log := slog.New(slog.NewJSONHandler(os.Stdout, nil))
	bc, err := loadBase(envPrefix)
	if err != nil {
		log.Error("cấu hình sai", "err", err)
		os.Exit(2)
	}
	if *hc {
		os.Exit(healthcheck(bc.Addr))
	}
	s := NewServer(Config{BaseConfig: bc}, NewStore(), log)
	if !s.isKnown(bc.DefaultScenario) {
		log.Error("cấu hình sai", "err", envPrefix+"SCENARIO không có: "+bc.DefaultScenario)
		os.Exit(2)
	}
	srv := &http.Server{Addr: bc.Addr, Handler: s.Handler(), ReadHeaderTimeout: 5 * time.Second}
	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGINT, syscall.SIGTERM)
	defer stop()
	go func() {
		<-ctx.Done()
		shutdown, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_ = srv.Shutdown(shutdown)
	}()
	log.Info("notary-mock đang chạy", "addr", bc.Addr, "scenario", bc.DefaultScenario)
	if err := srv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		log.Error("server dừng vì lỗi", "err", err)
		os.Exit(1)
	}
}
