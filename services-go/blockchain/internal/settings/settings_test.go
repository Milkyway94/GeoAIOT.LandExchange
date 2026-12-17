package settings

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"net"
	"testing"

	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/grpc/test/bufconn"

	txv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
)

func discard() *slog.Logger { return slog.New(slog.NewTextHandler(io.Discard, nil)) }

type fakeSource struct {
	values map[string]string
	err    error
}

func (f fakeSource) GetSettings(context.Context, []string) (map[string]string, error) {
	return f.values, f.err
}

func TestCheckLedgerKeys(t *testing.T) {
	ctx := context.Background()
	cases := []struct {
		name     string
		src      Source
		mismatch bool
	}{
		{"chưa cấu hình SettingService: không chặn", nil, false},
		{"SettingService lỗi: khởi động theo biến môi trường", fakeSource{err: errors.New("unavailable")}, false},
		{"khoá vắng: không chặn", fakeSource{values: map[string]string{}}, false},
		{"khớp", fakeSource{values: map[string]string{KeyPrimary: "local_hash_chain", KeySecondary: "besu"}}, false},
		{"primary lệch: từ chối khởi động", fakeSource{values: map[string]string{KeyPrimary: "besu", KeySecondary: "besu"}}, true},
		{"secondary lệch: từ chối khởi động", fakeSource{values: map[string]string{KeyPrimary: "local_hash_chain", KeySecondary: "none"}}, true},
	}
	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			err := CheckLedgerKeys(ctx, c.src, "local_hash_chain", "besu", discard())
			if got := errors.Is(err, ErrMismatch); got != c.mismatch {
				t.Fatalf("mismatch = %v, lỗi %v", got, err)
			}
		})
	}
}

// settingServer giả lập SettingService của transaction-service.
type settingServer struct {
	txv1.UnimplementedSettingServiceServer
	resp *txv1.GetSettingsResponse
	keys []string
}

func (s *settingServer) GetSettings(_ context.Context, r *txv1.GetSettingsRequest) (*txv1.GetSettingsResponse, error) {
	s.keys = r.GetKeys()
	return s.resp, nil
}

// GRPCSource giải value_json (chuỗi JSON) của system_setting qua gRPC thật (bufconn).
func TestGRPCSourceDecodesJSONStrings(t *testing.T) {
	lis := bufconn.Listen(1 << 20)
	srv := grpc.NewServer()
	fake := &settingServer{resp: &txv1.GetSettingsResponse{Settings: []*txv1.Setting{
		{Key: KeyPrimary, ValueJson: `"besu"`, ValueType: "enum", Version: 2},
		{Key: KeySecondary, ValueJson: `"none"`, ValueType: "enum", Version: 1},
	}}}
	txv1.RegisterSettingServiceServer(srv, fake)
	go func() { _ = srv.Serve(lis) }()
	t.Cleanup(srv.Stop)
	conn, err := grpc.NewClient("passthrough:///bufnet", grpc.WithTransportCredentials(insecure.NewCredentials()),
		grpc.WithContextDialer(func(context.Context, string) (net.Conn, error) { return lis.Dial() }))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = conn.Close() })
	src := GRPCSource{Client: txv1.NewSettingServiceClient(conn)}
	got, err := src.GetSettings(context.Background(), []string{KeyPrimary, KeySecondary})
	if err != nil || got[KeyPrimary] != "besu" || got[KeySecondary] != "none" {
		t.Fatalf("được %v %v", got, err)
	}
	if len(fake.keys) != 2 {
		t.Fatalf("phải hỏi đúng hai khoá, được %v", fake.keys)
	}
	if err := CheckLedgerKeys(context.Background(), src, "besu", "none", discard()); err != nil {
		t.Fatal(err)
	}
	fake.resp.Settings[0].ValueJson = "besu" // không phải chuỗi JSON
	if _, err := src.GetSettings(context.Background(), []string{KeyPrimary}); err == nil {
		t.Fatal("value_json không phải chuỗi JSON phải lỗi")
	}
}
