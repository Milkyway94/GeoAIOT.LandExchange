package grpcserver

import (
	"bytes"
	"context"
	"errors"
	"log/slog"
	"net"
	"strings"
	"sync"
	"testing"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/credentials/insecure"
	healthpb "google.golang.org/grpc/health/grpc_health_v1"
	"google.golang.org/grpc/metadata"
	reflectionpb "google.golang.org/grpc/reflection/grpc_reflection_v1"
	"google.golang.org/grpc/status"
	"google.golang.org/grpc/test/bufconn"

	"gddd-cantho/libs/go/apperr"
	transactionv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
	gddlog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/requestid"
)

type syncBuffer struct {
	mu  sync.Mutex
	buf bytes.Buffer
}

func (b *syncBuffer) Write(p []byte) (int, error) {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.buf.Write(p)
}

func (b *syncBuffer) String() string {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.buf.String()
}

// fakeCaseAccess trả lỗi theo case_id để kiểm đường lỗi.
type fakeCaseAccess struct {
	transactionv1.UnimplementedCaseAccessServiceServer
	seenRequestID string
}

func (f *fakeCaseAccess) GetCaseAccessContext(ctx context.Context, req *transactionv1.GetCaseAccessContextRequest) (*transactionv1.GetCaseAccessContextResponse, error) {
	f.seenRequestID = requestid.From(ctx)
	switch req.GetCaseId() {
	case "not-found":
		return nil, apperr.New(apperr.NotFound)
	case "db":
		return nil, apperr.FromDB(apperr.CaseTypeIncompatible, "open transfer blocks mortgage", nil)
	case "plain":
		return nil, errors.New("pq: relation transaction_case missing")
	case "panic":
		panic("hỏng")
	}
	return &transactionv1.GetCaseAccessContextResponse{CaseId: req.GetCaseId()}, nil
}

func start(t *testing.T, env string) (*grpc.ClientConn, *fakeCaseAccess, *syncBuffer) {
	t.Helper()
	logs := &syncBuffer{}
	logger, err := gddlog.New(logs, gddlog.Options{Service: "test"})
	if err != nil {
		t.Fatal(err)
	}
	srv, err := New(Options{Logger: logger, Environment: env})
	if err != nil {
		t.Fatal(err)
	}
	fake := &fakeCaseAccess{}
	transactionv1.RegisterCaseAccessServiceServer(srv.GRPC(), fake)

	lis := bufconn.Listen(1 << 20)
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan error, 1)
	go func() { done <- srv.Serve(ctx, lis, time.Second) }()
	conn, err := grpc.NewClient("passthrough:///bufnet",
		grpc.WithContextDialer(func(ctx context.Context, _ string) (net.Conn, error) { return lis.DialContext(ctx) }),
		grpc.WithTransportCredentials(insecure.NewCredentials()),
		grpc.WithUnaryInterceptor(RequestIDClientInterceptor()),
	)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() {
		_ = conn.Close()
		cancel()
		if err := <-done; err != nil {
			t.Errorf("Serve trả lỗi: %v", err)
		}
	})
	return conn, fake, logs
}

func call(t *testing.T, conn *grpc.ClientConn, caseID string) (*transactionv1.GetCaseAccessContextResponse, error) {
	t.Helper()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	return transactionv1.NewCaseAccessServiceClient(conn).GetCaseAccessContext(
		requestid.With(ctx, "req-abc"), &transactionv1.GetCaseAccessContextRequest{CaseId: caseID})
}

func TestErrorMapping(t *testing.T) {
	conn, _, logs := start(t, "prod")
	tests := []struct {
		caseID   string
		grpcCode codes.Code
		appCode  apperr.Code
	}{
		{"not-found", codes.NotFound, apperr.NotFound},
		{"db", codes.FailedPrecondition, apperr.CaseTypeIncompatible},
		{"plain", codes.Internal, apperr.InternalError},
		{"panic", codes.Internal, apperr.InternalError},
	}
	for _, tc := range tests {
		t.Run(tc.caseID, func(t *testing.T) {
			_, err := call(t, conn, tc.caseID)
			if status.Code(err) != tc.grpcCode {
				t.Fatalf("mã gRPC %s, muốn %s", status.Code(err), tc.grpcCode)
			}
			if got := apperr.FromStatus(err).Code; got != tc.appCode {
				t.Fatalf("mã chương 04 %s, muốn %s", got, tc.appCode)
			}
			if strings.Contains(status.Convert(err).Message(), "pq:") {
				t.Fatal("lộ chuỗi kỹ thuật ra bên gọi")
			}
		})
	}
	out := logs.String()
	if !strings.Contains(out, `"reason":"open transfer blocks mortgage"`) {
		t.Errorf("QT-ER4: nhật ký phải có reason: %s", out)
	}
	if !strings.Contains(out, "panic trong handler gRPC") {
		t.Errorf("panic phải được ghi nhật ký: %s", out)
	}
}

func TestRequestIDPropagation(t *testing.T) {
	conn, fake, logs := start(t, "prod")
	var header metadata.MD
	ctx := requestid.With(context.Background(), "req-abc")
	_, err := transactionv1.NewCaseAccessServiceClient(conn).GetCaseAccessContext(ctx,
		&transactionv1.GetCaseAccessContextRequest{CaseId: "ok"}, grpc.Header(&header))
	if err != nil {
		t.Fatal(err)
	}
	if fake.seenRequestID != "req-abc" {
		t.Errorf("server thấy request_id %q", fake.seenRequestID)
	}
	if v := header.Get(requestid.MetadataKey); len(v) != 1 || v[0] != "req-abc" {
		t.Errorf("header phản hồi: %v", v)
	}
	if !strings.Contains(logs.String(), `"request_id":"req-abc"`) {
		t.Errorf("nhật ký thiếu request_id: %s", logs.String())
	}
}

func TestHealth(t *testing.T) {
	conn, _, _ := start(t, "prod")
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	resp, err := healthpb.NewHealthClient(conn).Check(ctx, &healthpb.HealthCheckRequest{
		Service: transactionv1.CaseAccessService_ServiceDesc.ServiceName,
	})
	if err != nil || resp.GetStatus() != healthpb.HealthCheckResponse_SERVING {
		t.Fatalf("health: %v %v", resp, err)
	}
}

func reflectionAvailable(t *testing.T, conn *grpc.ClientConn) bool {
	t.Helper()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	stream, err := reflectionpb.NewServerReflectionClient(conn).ServerReflectionInfo(ctx)
	if err != nil {
		return false
	}
	if err := stream.Send(&reflectionpb.ServerReflectionRequest{
		MessageRequest: &reflectionpb.ServerReflectionRequest_ListServices{},
	}); err != nil {
		return false
	}
	_, err = stream.Recv()
	return err == nil
}

func TestReflectionOnlyInDev(t *testing.T) {
	for _, env := range []string{"staging", "prod"} {
		conn, _, _ := start(t, env)
		if reflectionAvailable(t, conn) {
			t.Errorf("reflection không được bật ở %s", env)
		}
	}
	conn, _, _ := start(t, "dev")
	if !reflectionAvailable(t, conn) {
		t.Error("reflection phải bật ở dev")
	}
}

func TestNewRequiresEnvironment(t *testing.T) {
	if _, err := New(Options{Logger: slog.Default()}); err == nil {
		t.Fatal("thiếu Environment phải lỗi")
	}
}
