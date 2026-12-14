// Package settings so hai khoá chọn lớp sổ cái trong system_setting (quyết định hành chính, lãnh đạo phê
// duyệt, QT-S2a, QT-S2b) với biến môi trường của blockchain-service (áp dụng kỹ thuật) khi khởi động
// (docs/runbooks/cutover-besu.md mục 1, đề xuất T5.4). Lệch thì từ chối khởi động; không đọc được
// SettingService thì khởi động theo biến môi trường và ghi nhật ký mức cảnh báo.
//
// CẦN CHỐT: EV-07 — service giữ /admin/settings và phát audit.ledger_primary_changed chưa hiện thực (task
// T4.5). Đọc khoá qua gddd.transaction.v1.SettingService.GetSettings (transaction-service sở hữu
// system_setting, đã có từ task T2.C5); chưa cấu hình địa chỉ thì không kiểm, không chặn khởi động.
package settings

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"

	txv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
)

// Hai khoá system_setting chọn lớp sổ cái (docs/03 mục 10.6, QT-S2a, QT-S2b).
const (
	KeyPrimary   = "ledger_primary_network"
	KeySecondary = "ledger_secondary_network"
)

// ErrMismatch báo khoá system_setting khác biến môi trường.
var ErrMismatch = errors.New("lớp sổ cái trong system_setting khác cấu hình của blockchain-service")

// Source đọc giá trị hiện hành của khoá; khoá không có thì vắng trong map. Giá trị là chuỗi đã giải JSON.
type Source interface {
	GetSettings(ctx context.Context, keys []string) (map[string]string, error)
}

// GRPCSource đọc qua SettingService của transaction-service.
type GRPCSource struct {
	Client txv1.SettingServiceClient
}

// GetSettings gọi SettingService.GetSettings; value_json phải là chuỗi JSON (value_type enum).
func (g GRPCSource) GetSettings(ctx context.Context, keys []string) (map[string]string, error) {
	resp, err := g.Client.GetSettings(ctx, &txv1.GetSettingsRequest{Keys: keys})
	if err != nil {
		return nil, err
	}
	out := make(map[string]string, len(resp.GetSettings()))
	for _, s := range resp.GetSettings() {
		var v string
		if err := json.Unmarshal([]byte(s.GetValueJson()), &v); err != nil {
			return nil, fmt.Errorf("khoá %s: value_json %q không phải chuỗi JSON", s.GetKey(), s.GetValueJson())
		}
		out[s.GetKey()] = v
	}
	return out, nil
}

// CheckLedgerKeys so ledger_primary_network, ledger_secondary_network với primary, secondary của biến môi
// trường. src nil (chưa cấu hình), lỗi gọi, khoá vắng: cảnh báo, trả nil. Lệch: ErrMismatch.
func CheckLedgerKeys(ctx context.Context, src Source, primary, secondary string, logger *slog.Logger) error {
	if src == nil {
		logger.WarnContext(ctx, "chưa cấu hình GDDD_TRANSACTION_GRPC_ADDR: không so lớp sổ cái với system_setting (CẦN CHỐT: EV-07)")
		return nil
	}
	got, err := src.GetSettings(ctx, []string{KeyPrimary, KeySecondary})
	if err != nil {
		logger.WarnContext(ctx, "không đọc được SettingService, khởi động theo biến môi trường", slog.String("error", err.Error()))
		return nil
	}
	want := map[string]string{KeyPrimary: primary, KeySecondary: secondary}
	var errs []error
	for _, k := range []string{KeyPrimary, KeySecondary} {
		v, ok := got[k]
		if !ok {
			logger.WarnContext(ctx, "system_setting không có khoá chọn lớp sổ cái, khởi động theo biến môi trường", slog.String("key", k))
			continue
		}
		if v != want[k] {
			errs = append(errs, fmt.Errorf("%w: %s = %q, biến môi trường là %q (đổi biến môi trường sau khi lãnh đạo phê duyệt, "+
				"docs/runbooks/cutover-besu.md mục 1)", ErrMismatch, k, v, want[k]))
		}
	}
	return errors.Join(errs...)
}
