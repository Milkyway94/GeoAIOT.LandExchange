package grpcserver

import (
	"context"
	"fmt"
	"log/slog"
	"runtime/debug"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/metadata"
	"google.golang.org/grpc/status"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
)

// requestIDFromIncoming đọc x-request-id trong metadata, dùng lại nếu hợp lệ, không thì sinh.
func requestIDFromIncoming(ctx context.Context) context.Context {
	var incoming string
	if md, ok := metadata.FromIncomingContext(ctx); ok {
		if v := md.Get(requestid.MetadataKey); len(v) > 0 {
			incoming = v[0]
		}
	}
	id := requestid.Ensure(incoming)
	_ = grpc.SetHeader(ctx, metadata.Pairs(requestid.MetadataKey, id))
	return requestid.With(ctx, id)
}

// toStatusErr chuyển lỗi handler thành lỗi gRPC theo bảng mã chương 04 (apperr).
func toStatusErr(err error) error {
	if err == nil {
		return nil
	}
	return apperr.ToStatus(err).Err()
}

func recovered(ctx context.Context, logger *slog.Logger, method string, rec any) error {
	logger.ErrorContext(ctx, "panic trong handler gRPC",
		slog.String("grpc.method", method), slog.Any("panic", rec), slog.String("stack", string(debug.Stack())))
	return apperr.New(apperr.InternalError, apperr.WithCause(fmt.Errorf("panic: %v", rec)))
}

func logCall(ctx context.Context, logger *slog.Logger, method string, start time.Time, err error) {
	code := status.Code(err)
	attrs := []slog.Attr{
		slog.String("grpc.method", method),
		slog.String("grpc.code", code.String()),
		slog.Duration("duration", time.Since(start)),
	}
	if err != nil {
		if e, ok := apperr.As(err); ok {
			attrs = append(attrs, slog.String("error_code", string(e.Code)))
			// QT-ER4: lỗi ràng buộc cơ sở dữ liệu ghi nhật ký kỹ thuật kèm reason.
			if e.Reason != "" {
				attrs = append(attrs, slog.String("reason", e.Reason))
			}
		}
		attrs = append(attrs, slog.String("error", err.Error()))
	}
	level := slog.LevelInfo
	switch code {
	case codes.OK, codes.NotFound, codes.InvalidArgument, codes.AlreadyExists, codes.FailedPrecondition,
		codes.PermissionDenied, codes.Unauthenticated, codes.Aborted, codes.ResourceExhausted, codes.Canceled:
	default:
		level = slog.LevelError
	}
	logger.LogAttrs(ctx, level, "gọi gRPC", attrs...)
}

// unaryInterceptor: gắn request_id, khôi phục panic, ánh xạ lỗi, ghi nhật ký mỗi lời gọi.
func unaryInterceptor(logger *slog.Logger) grpc.UnaryServerInterceptor {
	return func(ctx context.Context, req any, info *grpc.UnaryServerInfo, handler grpc.UnaryHandler) (resp any, err error) {
		ctx = requestIDFromIncoming(ctx)
		start := time.Now()
		var handlerErr error
		func() {
			defer func() {
				if rec := recover(); rec != nil {
					handlerErr = recovered(ctx, logger, info.FullMethod, rec)
				}
			}()
			resp, handlerErr = handler(ctx, req)
		}()
		err = toStatusErr(handlerErr)
		logCall(ctx, logger, info.FullMethod, start, logErr(handlerErr, err))
		return resp, err
	}
}

// logErr giữ lỗi gốc (mang mã chương 04 và reason) để ghi nhật ký, nhưng mã gRPC lấy từ lỗi
// đã ánh xạ.
func logErr(orig, mapped error) error {
	if orig == nil {
		return nil
	}
	if _, ok := apperr.As(orig); ok {
		return orig
	}
	return mapped
}

type wrappedStream struct {
	grpc.ServerStream
	ctx context.Context
}

func (w *wrappedStream) Context() context.Context { return w.ctx }

func streamInterceptor(logger *slog.Logger) grpc.StreamServerInterceptor {
	return func(srv any, ss grpc.ServerStream, info *grpc.StreamServerInfo, handler grpc.StreamHandler) (err error) {
		ctx := requestIDFromIncoming(ss.Context())
		start := time.Now()
		var handlerErr error
		func() {
			defer func() {
				if rec := recover(); rec != nil {
					handlerErr = recovered(ctx, logger, info.FullMethod, rec)
				}
			}()
			handlerErr = handler(srv, &wrappedStream{ServerStream: ss, ctx: ctx})
		}()
		err = toStatusErr(handlerErr)
		logCall(ctx, logger, info.FullMethod, start, logErr(handlerErr, err))
		return err
	}
}

// RequestIDClientInterceptor chuyển request_id trong context sang metadata của lời gọi ra.
func RequestIDClientInterceptor() grpc.UnaryClientInterceptor {
	return func(ctx context.Context, method string, req, reply any, cc *grpc.ClientConn, invoker grpc.UnaryInvoker, opts ...grpc.CallOption) error {
		if id := requestid.From(ctx); id != "" {
			ctx = metadata.AppendToOutgoingContext(ctx, requestid.MetadataKey, id)
		}
		return invoker(ctx, method, req, reply, cc, opts...)
	}
}
