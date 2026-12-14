package main

import (
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"testing"
)

func TestParsePresets(t *testing.T) {
	ok, err := parsePresets(" 999800000001=holding , 999800000002=revenue ,")
	if err != nil || len(ok) != 2 || ok[0] != (PresetAccount{"999800000001", "holding"}) || ok[1].Label != "revenue" {
		t.Fatalf("đọc sai: %v %v", ok, err)
	}
	if none, err := parsePresets(""); err != nil || len(none) != 0 {
		t.Fatalf("rỗng phải không có tài khoản: %v %v", none, err)
	}
	for _, bad := range []string{"999800000001", "999800000001=", "abc12345678=x", "1234=x",
		"999800000001=a,999800000001=b", "123456789012345678901=x"} {
		if _, err := parsePresets(bad); err == nil {
			t.Errorf("%q phải lỗi", bad)
		}
	}
}

func newPresetTest(t *testing.T) *httptest.Server {
	t.Helper()
	store := NewStore(PresetAccount{"999900000001", "holding"}, PresetAccount{"999800000002", "revenue"})
	ts := httptest.NewServer(NewServer(Config{DefaultScenario: ScenarioNormal}, store,
		slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	t.Cleanup(ts.Close)
	return ts
}

func TestPresetAccountsOpenAndShared(t *testing.T) {
	ts := newPresetTest(t)
	code, out, _ := call(t, ts, "GET", "/treasury/v1/holding-accounts/999800000002", "", nil)
	if code != http.StatusOK || data(out)["status"] != AccountOpen || data(out)["shared"] != true {
		t.Fatalf("tài khoản thu mở sẵn: %d %v", code, out)
	}
	// Số sinh cho hồ sơ bỏ qua số đã mở sẵn (999900000001).
	if no := openAccount(t, ts); no != "999900000002" {
		t.Fatalf("số tài khoản sinh trùng tài khoản mở sẵn: %s", no)
	}
	// Tiền về tài khoản tạm giữ chung rồi giải ngân hết: tài khoản chung không đóng.
	code, out, _ = call(t, ts, "POST", "/mock/deposits", `{"account_no":"999900000001","amount_vnd":1000,"memo":"CT-GL-901-004 (gia lap)"}`, nil)
	if code != http.StatusCreated {
		t.Fatalf("nộp vào tài khoản chung: %d %v", code, out)
	}
	code, out, _ = call(t, ts, "POST", "/treasury/v1/disbursement-requests",
		`{"request_ref":"r-1","account_no":"999900000001","kind":"refund","amount_vnd":1000,"beneficiary_ref":"b","legal_basis":"gia lap"}`, nil)
	if code != http.StatusCreated {
		t.Fatalf("hoàn trả: %d %v", code, out)
	}
	_, out, _ = call(t, ts, "GET", "/treasury/v1/holding-accounts/999900000001", "", nil)
	if data(out)["status"] != AccountOpen || data(out)["balance_vnd"] != float64(0) {
		t.Fatalf("tài khoản chung phải còn mở, số dư 0: %v", out)
	}
	// Xoá trạng thái thì tài khoản mở sẵn được mở lại.
	code, _, _ = call(t, ts, "DELETE", "/mock/state", "", nil)
	if code != http.StatusNoContent {
		t.Fatalf("xoá trạng thái: %d", code)
	}
	code, _, _ = call(t, ts, "GET", "/treasury/v1/holding-accounts/999900000001", "", nil)
	if code != http.StatusOK {
		t.Fatalf("sau xoá trạng thái phải còn tài khoản mở sẵn: %d", code)
	}
}
