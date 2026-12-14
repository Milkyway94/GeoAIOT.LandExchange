// Lệnh notification-service: gửi thông báo theo mẫu có phiên bản qua Zalo, SMS, thư điện tử và
// trong ứng dụng (docs/02 mục 4; task T2.4). Nhận tác vụ trên RabbitMQ gddd.tasks, nghe sự kiện
// hồ sơ trên Kafka.
//
// Chạy: notification-service [-config tệp.env ...]
//
//	notification-service -healthcheck   gọi /healthz trên GDDD_HTTP_ADDR (healthcheck Docker)
//	notification-service -seed-templates -seed-drafted-by <officer.id> [-config ...]
//	    nạp mẫu khởi tạo thành bản nháp v1 (không phát hành), rồi thoát
package main

import (
	"context"
	"flag"
	"fmt"
	"log/slog"
	"net/http"
	"os"
	"os/signal"
	"strings"
	"syscall"
	"time"

	"github.com/google/uuid"

	libcfg "gddd-cantho/libs/go/config"
	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/otel"
	"gddd-cantho/services-go/notification/internal/app"
	"gddd-cantho/services-go/notification/internal/config"
)

// version gắn lúc build (-ldflags "-X main.version=...").
var version = "dev"

type fileList []string

func (f *fileList) String() string     { return strings.Join(*f, ",") }
func (f *fileList) Set(v string) error { *f = append(*f, v); return nil }

func main() {
	var files fileList
	flag.Var(&files, "config", "tệp cấu hình KEY=VALUE (lặp được)")
	hc := flag.Bool("healthcheck", false, "gọi /healthz rồi thoát")
	seed := flag.Bool("seed-templates", false, "nạp mẫu thông báo khởi tạo thành bản nháp rồi thoát")
	draftedBy := flag.String("seed-drafted-by", "", "officer.id ghi vào drafted_by_officer_id của bản nháp khởi tạo")
	flag.Parse()
	if *hc {
		os.Exit(healthcheck())
	}
	if *seed {
		if err := seedTemplates(files, *draftedBy); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
		return
	}
	if err := run(files); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func healthcheck() int {
	addr := os.Getenv("GDDD_HTTP_ADDR")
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

func seedTemplates(files []string, draftedBy string) error {
	if uuid.Validate(draftedBy) != nil {
		return fmt.Errorf("-seed-drafted-by phải là officer.id dạng UUID")
	}
	cfg, err := config.Load(files...)
	if err != nil {
		return err
	}
	logger, err := golog.New(os.Stdout, golog.Options{Service: cfg.ServiceName, Environment: cfg.Environment, Level: cfg.LogLevel})
	if err != nil {
		return err
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	return app.SeedTemplates(ctx, cfg, strings.ToLower(draftedBy), logger)
}

func run(files []string) error {
	cfg, err := config.Load(files...)
	if err != nil {
		return err
	}
	logger, err := golog.New(os.Stdout, golog.Options{Service: cfg.ServiceName, Environment: cfg.Environment, Level: cfg.LogLevel})
	if err != nil {
		return err
	}
	desc, _ := libcfg.Describe(&cfg)
	logger.Info("khởi động notification-service", slog.String("version", version), slog.Any("config", desc))

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	shutdownOtel, err := otel.Setup(ctx, otel.Options{ServiceName: cfg.ServiceName, ServiceVersion: version,
		Environment: cfg.Environment, Endpoint: cfg.OTLPEndpoint, Insecure: cfg.OTLPInsecure})
	if err != nil {
		return err
	}
	defer func() { _ = shutdownOtel(context.Background()) }()

	a, err := app.New(ctx, cfg, logger)
	if err != nil {
		return err
	}
	defer a.Close()
	return a.Run(ctx)
}
