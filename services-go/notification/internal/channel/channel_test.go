package channel

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"gddd-cantho/libs/go/retry"
)

func msg(addr string) Message {
	return Message{NotificationID: "0193b8a4-7c1e-7d2a-9f3b-000000000001", TemplateKey: "case_state_changed@v1",
		Address: addr, Title: "Tiêu đề", Body: "Nội dung"}
}

func TestValidAndMaskAddress(t *testing.T) {
	ok := map[string][2]string{
		"zalo": {"0912345678", "091234"}, "sms": {"+84912345678", "abc"}, "email": {"a.b@gov.vn", "a@b"},
	}
	for ch, v := range ok {
		if !ValidAddress(ch, v[0]) || ValidAddress(ch, v[1]) {
			t.Errorf("%s: kiểm địa chỉ sai", ch)
		}
	}
	if !ValidAddress("in_app", "") || ValidAddress("in_app", "x") || ValidAddress("fax", "") {
		t.Error("in_app không có địa chỉ, kênh lạ luôn sai")
	}
	for _, a := range []string{"0912345678", "nguyen.van.a@example.vn"} {
		if m := MaskAddress(a); strings.Contains(m, "12345") || strings.Contains(m, "nguyen") {
			t.Errorf("chưa che %q: %q", a, m)
		}
	}
	if MaskAddress("") != "" || MaskAddress("khong-dang-nhan") != "[đã che]" {
		t.Error("địa chỉ không nhận dạng được phải che toàn bộ")
	}
	if toE164NoPlus("0912345678") != "84912345678" || toE164NoPlus("+84912345678") != "84912345678" {
		t.Error("đổi dạng số sai")
	}
}

func TestZaloSend(t *testing.T) {
	var got map[string]any
	status, errCode := http.StatusOK, 0
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("access_token") != "tk" || r.URL.Path != "/message/template" {
			w.WriteHeader(http.StatusUnauthorized)
			return
		}
		_ = json.NewDecoder(r.Body).Decode(&got)
		w.WriteHeader(status)
		_ = json.NewEncoder(w).Encode(map[string]any{"error": errCode, "message": "m", "data": map[string]any{"msg_id": "z1"}})
	}))
	defer ts.Close()
	z := NewZalo(ZaloConfig{BaseURL: ts.URL + "/", AccessToken: "tk", Timeout: time.Second})
	ref, err := z.Send(context.Background(), msg("0912345678"))
	if err != nil || ref != "z1" || got["phone"] != "84912345678" || got["tracking_id"] != msg("").NotificationID {
		t.Fatalf("gửi ZNS: %v %v %v", ref, err, got)
	}
	cases := []struct {
		status, errCode int
		permanent       bool
	}{{503, 0, false}, {429, 0, false}, {400, 0, true}, {200, -118, true}}
	for _, c := range cases {
		status, errCode = c.status, c.errCode
		_, err := z.Send(context.Background(), msg("0912345678"))
		if err == nil || retry.IsPermanent(err) != c.permanent {
			t.Errorf("HTTP %d error %d: permanent=%v (%v)", c.status, c.errCode, retry.IsPermanent(err), err)
		}
	}
	if _, err := z.Send(context.Background(), msg("abc")); !retry.IsPermanent(err) || !errors.Is(err, ErrInvalidAddress) {
		t.Errorf("địa chỉ sai phải permanent: %v", err)
	}
}

func TestSMSSend(t *testing.T) {
	status := http.StatusAccepted
	var got map[string]string
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("Authorization") != "Bearer tk" {
			w.WriteHeader(http.StatusUnauthorized)
			return
		}
		_ = json.NewDecoder(r.Body).Decode(&got)
		w.WriteHeader(status)
		if status == http.StatusAccepted {
			_ = json.NewEncoder(w).Encode(map[string]string{"message_id": "s1"})
			return
		}
		_ = json.NewEncoder(w).Encode(map[string]any{"error": map[string]string{"code": "x", "message": "gửi 0912345678 lỗi"}})
	}))
	defer ts.Close()
	s := NewSMS(SMSConfig{BaseURL: ts.URL, Token: "tk", Brandname: "B", Timeout: time.Second})
	ref, err := s.Send(context.Background(), msg("0912345678"))
	if err != nil || ref != "s1" || got["text"] != "Nội dung" || got["client_ref"] != msg("").NotificationID || got["brandname"] != "B" {
		t.Fatalf("gửi SMS: %v %v %v", ref, err, got)
	}
	status = http.StatusServiceUnavailable
	if _, err := s.Send(context.Background(), msg("0912345678")); err == nil || retry.IsPermanent(err) {
		t.Fatalf("503 phải tạm thời: %v", err)
	}
	status = http.StatusUnprocessableEntity
	_, err = s.Send(context.Background(), msg("0912345678"))
	if !retry.IsPermanent(err) || strings.Contains(err.Error(), "0912345678") {
		t.Fatalf("422 phải permanent và không lộ số: %v", err)
	}
	if _, err := NewSMS(SMSConfig{BaseURL: "http://127.0.0.1:1", Timeout: 200 * time.Millisecond}).Send(context.Background(), msg("0912345678")); err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi mạng phải tạm thời: %v", err)
	}
}

func TestBuildMessage(t *testing.T) {
	raw := string(buildMessage("noreply@sangiaodichdatdai.cantho.gov.vn", msg("a@b.vn"), "<id@x>"))
	for _, want := range []string{"Subject: =?utf-8?q?", "Message-ID: <id@x>", "X-Gddd-Template: case_state_changed@v1", "\r\n\r\n"} {
		if !strings.Contains(raw, want) {
			t.Errorf("thiếu %q trong thư:\n%s", want, raw)
		}
	}
}

func TestEmailInvalidAddressAndUnreachable(t *testing.T) {
	e := NewEmail(EmailConfig{Addr: "127.0.0.1:1", From: "a@b.vn", Timeout: 300 * time.Millisecond})
	if _, err := e.Send(context.Background(), msg("khong-phai-thu")); !retry.IsPermanent(err) {
		t.Fatalf("địa chỉ sai phải permanent: %v", err)
	}
	if _, err := e.Send(context.Background(), msg("a@b.vn")); err == nil || retry.IsPermanent(err) {
		t.Fatalf("không kết nối được phải tạm thời: %v", err)
	}
}
