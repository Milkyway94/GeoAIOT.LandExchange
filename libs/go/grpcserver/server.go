// Package grpcserver dựng khung server gRPC dùng chung cho service Go: health check chuẩn
// grpc.health.v1, reflection chỉ ở môi trường dev, interceptor gắn request_id, ghi nhật ký,
// khôi phục panic, ánh xạ mã lỗi docs/04 mục 1.5 sang gRPC status (gói apperr), và
// OpenTelemetry qua stats handler.
package grpcserver

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"net"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/health"
	healthpb "google.golang.org/grpc/health/grpc_health_v1"
	"google.golang.org/grpc/reflection"

	"gddd-cantho/libs/go/otel"
)

// EnvDev là môi trường duy nhất bật reflection (docs/02 mục 6.1).
const EnvDev = "dev"

// Options cấu hình server.
type Options struct {
	Logger *slog.Logger
	// Environment là dev, staging hoặc prod. Reflection chỉ bật khi là dev.
	Environment string
	// ExtraServerOptions thêm tuỳ chọn (TLS, giới hạn kích thước...).
	ExtraServerOptions []grpc.ServerOption
}

// Server bọc grpc.Server kèm health server.
type Server struct {
	grpc   *grpc.Server
	health *health.Server
	logger *slog.Logger
}

// New dựng server. Đăng ký service nghiệp vụ qua GRPC() rồi gọi Serve.
func New(opts Options) (*Server, error) {
	if opts.Environment == "" {
		return nil, errors.New("grpcserver: thiếu Environment")
	}
	logger := opts.Logger
	if logger == nil {
		logger = slog.Default()
	}
	serverOpts := append([]grpc.ServerOption{
		otel.GRPCServerOption(),
		grpc.ChainUnaryInterceptor(unaryInterceptor(logger)),
		grpc.ChainStreamInterceptor(streamInterceptor(logger)),
	}, opts.ExtraServerOptions...)
	gs := grpc.NewServer(serverOpts...)

	hs := health.NewServer()
	healthpb.RegisterHealthServer(gs, hs)
	if opts.Environment == EnvDev {
		reflection.Register(gs)
	}
	return &Server{grpc: gs, health: hs, logger: logger}, nil
}

// GRPC trả grpc.Server để đăng ký service sinh từ contracts/proto.
func (s *Server) GRPC() *grpc.Server { return s.grpc }

// SetServing đặt trạng thái health của một service ("" là toàn server).
func (s *Server) SetServing(service string, serving bool) {
	st := healthpb.HealthCheckResponse_NOT_SERVING
	if serving {
		st = healthpb.HealthCheckResponse_SERVING
	}
	s.health.SetServingStatus(service, st)
}

// Serve phục vụ trên lis đến khi ctx huỷ, rồi dừng êm trong thời hạn grace; quá hạn thì dừng
// cứng. Health chuyển NOT_SERVING trước khi dừng để bộ cân bằng tải ngừng gửi yêu cầu.
func (s *Server) Serve(ctx context.Context, lis net.Listener, grace time.Duration) error {
	for name := range s.grpc.GetServiceInfo() {
		s.SetServing(name, true)
	}
	s.SetServing("", true)

	errCh := make(chan error, 1)
	go func() { errCh <- s.grpc.Serve(lis) }()

	select {
	case err := <-errCh:
		if err != nil {
			return fmt.Errorf("grpc serve: %w", err)
		}
		return nil
	case <-ctx.Done():
	}
	s.health.Shutdown()
	done := make(chan struct{})
	go func() { s.grpc.GracefulStop(); close(done) }()
	select {
	case <-done:
	case <-time.After(grace):
		s.logger.Warn("dừng êm quá hạn, dừng cứng server gRPC", slog.Duration("grace", grace))
		s.grpc.Stop()
	}
	return <-errCh
}
