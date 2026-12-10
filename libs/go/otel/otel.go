// Package otel khởi tạo OpenTelemetry (trace và metric, xuất OTLP/gRPC) và cung cấp phần cắm
// cho gRPC và HTTP.
//
// docs/10 mục 10.6: truy vết phân tán bắt buộc từ đầu; mã truy vết đi qua lời gọi gRPC và tiêu
// đề thông điệp Kafka, RabbitMQ. Lựa chọn Jaeger hay OpenTelemetry còn [CẦN CHỐT] ở docs/02
// mục 8.2; đề xuất của tài liệu là OpenTelemetry. Gói này chỉ xuất OTLP nên bên nhận là
// Collector, Jaeger hay Tempo đều được, không ràng buộc câu trả lời.
package otel

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"net/http"
	"runtime/debug"
	"time"

	"go.opentelemetry.io/contrib/instrumentation/google.golang.org/grpc/otelgrpc"
	"go.opentelemetry.io/contrib/instrumentation/net/http/otelhttp"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/exporters/otlp/otlpmetric/otlpmetricgrpc"
	"go.opentelemetry.io/otel/exporters/otlp/otlptrace/otlptracegrpc"
	"go.opentelemetry.io/otel/propagation"
	sdkmetric "go.opentelemetry.io/otel/sdk/metric"
	"go.opentelemetry.io/otel/sdk/resource"
	sdktrace "go.opentelemetry.io/otel/sdk/trace"
	semconv "go.opentelemetry.io/otel/semconv/v1.43.0"
	"google.golang.org/grpc"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
)

// Options cấu hình Setup.
type Options struct {
	ServiceName    string
	ServiceVersion string
	Environment    string
	// Endpoint OTLP/gRPC (host:port). Rỗng thì không xuất, chỉ dựng propagator và provider
	// cục bộ để trace_id vẫn sinh và lan truyền.
	Endpoint string
	Insecure bool
	// MetricInterval là chu kỳ đẩy metric; 0 dùng mặc định của SDK.
	MetricInterval time.Duration
}

// Shutdown xả và đóng exporter.
type Shutdown func(context.Context) error

// Setup đặt TracerProvider, MeterProvider và propagator toàn cục (W3C traceparent + baggage).
func Setup(ctx context.Context, opts Options) (Shutdown, error) {
	if opts.ServiceName == "" {
		return nil, errors.New("otel: thiếu ServiceName")
	}
	res, err := resource.Merge(resource.Default(), resource.NewWithAttributes(semconv.SchemaURL,
		semconv.ServiceName(opts.ServiceName),
		semconv.ServiceVersion(opts.ServiceVersion),
		semconv.DeploymentEnvironmentNameKey.String(opts.Environment),
	))
	if err != nil {
		return nil, fmt.Errorf("otel resource: %w", err)
	}

	tpOpts := []sdktrace.TracerProviderOption{sdktrace.WithResource(res)}
	mpOpts := []sdkmetric.Option{sdkmetric.WithResource(res)}
	if opts.Endpoint != "" {
		traceExp, err := otlptracegrpc.New(ctx, traceClientOptions(opts)...)
		if err != nil {
			return nil, fmt.Errorf("otel trace exporter: %w", err)
		}
		tpOpts = append(tpOpts, sdktrace.WithBatcher(traceExp))
		metricExp, err := otlpmetricgrpc.New(ctx, metricClientOptions(opts)...)
		if err != nil {
			_ = traceExp.Shutdown(ctx)
			return nil, fmt.Errorf("otel metric exporter: %w", err)
		}
		var readerOpts []sdkmetric.PeriodicReaderOption
		if opts.MetricInterval > 0 {
			readerOpts = append(readerOpts, sdkmetric.WithInterval(opts.MetricInterval))
		}
		mpOpts = append(mpOpts, sdkmetric.WithReader(sdkmetric.NewPeriodicReader(metricExp, readerOpts...)))
	}
	tp := sdktrace.NewTracerProvider(tpOpts...)
	mp := sdkmetric.NewMeterProvider(mpOpts...)
	otel.SetTracerProvider(tp)
	otel.SetMeterProvider(mp)
	otel.SetTextMapPropagator(Propagator())

	return func(ctx context.Context) error {
		return errors.Join(tp.Shutdown(ctx), mp.Shutdown(ctx))
	}, nil
}

func traceClientOptions(o Options) []otlptracegrpc.Option {
	out := []otlptracegrpc.Option{otlptracegrpc.WithEndpoint(o.Endpoint)}
	if o.Insecure {
		out = append(out, otlptracegrpc.WithInsecure())
	}
	return out
}

func metricClientOptions(o Options) []otlpmetricgrpc.Option {
	out := []otlpmetricgrpc.Option{otlpmetricgrpc.WithEndpoint(o.Endpoint)}
	if o.Insecure {
		out = append(out, otlpmetricgrpc.WithInsecure())
	}
	return out
}

// Propagator là propagator dùng chung: W3C Trace Context và Baggage.
func Propagator() propagation.TextMapPropagator {
	return propagation.NewCompositeTextMapPropagator(propagation.TraceContext{}, propagation.Baggage{})
}

// GRPCServerOption gắn trace và metric vào server gRPC. otelgrpc dùng stats handler thay cho
// interceptor (interceptor của otelgrpc đã ngừng hỗ trợ).
func GRPCServerOption() grpc.ServerOption {
	return grpc.StatsHandler(otelgrpc.NewServerHandler())
}

// GRPCClientOption gắn trace và metric vào client gRPC, lan truyền traceparent sang server.
func GRPCClientOption() grpc.DialOption {
	return grpc.WithStatsHandler(otelgrpc.NewClientHandler())
}

// HTTPMiddleware bọc handler HTTP: tạo span theo traceparent nhận được, gắn X-Request-Id (dùng
// lại giá trị client gửi nếu hợp lệ, không thì sinh mới; trả lại trong phản hồi) và khôi phục
// panic thành INTERNAL_ERROR theo định dạng lỗi docs/04 mục 1.4.
func HTTPMiddleware(logger *slog.Logger, operation string, next http.Handler) http.Handler {
	if logger == nil {
		logger = slog.Default()
	}
	inner := http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		id := requestid.Ensure(r.Header.Get(requestid.HTTPHeader))
		w.Header().Set(requestid.HTTPHeader, id)
		ctx := requestid.With(r.Context(), id)
		defer func() {
			if rec := recover(); rec != nil {
				logger.ErrorContext(ctx, "panic trong handler HTTP", slog.Any("panic", rec), slog.String("stack", string(debug.Stack())))
				apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(fmt.Errorf("panic: %v", rec))), id)
			}
		}()
		next.ServeHTTP(w, r.WithContext(ctx))
	})
	return otelhttp.NewHandler(inner, operation)
}
