package main

// Thông báo biến động tài khoản tạm giữ gửi sàn (POST /api/v1/webhooks/treasury của integration-gateway), task T3.1.
// CẦN CHỐT: CC-15 — Kho bạc có thông báo biến động hay chỉ sao kê theo lịch. Thông báo chỉ là tín hiệu: sàn vẫn đối
// soát theo sao kê (docs/05 mục 5.4, 5.5).
//
// Chữ ký (đề xuất phía sàn, CẦN CHỐT: CC-15, CC-12): HMAC-SHA256 trên "<unix giây>.<thân thô>", header
// X-Signature: sha256=<hex>, X-Signature-Timestamp: <unix giây>; cùng cách với giả lập Cổng thanh toán.

import (
	"bytes"
	"context"
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"io"
	"net/http"
	"strconv"
	"time"
)

const (
	HeaderSignature          = "X-Signature"
	HeaderSignatureTimestamp = "X-Signature-Timestamp"

	// Kịch bản của đường gửi thông báo (/mock/deposits): chữ ký sai, gửi trùng hai lần.
	ScenarioWebhookBadSignature = "webhook_bad_signature"
	ScenarioWebhookDuplicate    = "webhook_duplicate"
)

func signBody(secret string, ts time.Time, body []byte) string {
	m := hmac.New(sha256.New, []byte(secret))
	_, _ = m.Write([]byte(strconv.FormatInt(ts.Unix(), 10) + "."))
	_, _ = m.Write(body)
	return "sha256=" + hex.EncodeToString(m.Sum(nil))
}

// Delivery là kết quả một lần gửi.
type Delivery struct {
	StatusCode int    `json:"status_code"`
	Error      string `json:"error,omitempty"`
}

// SignedWebhook là thông báo đã ký và kết quả gửi.
type SignedWebhook struct {
	Body       json.RawMessage   `json:"body"`
	Headers    map[string]string `json:"headers"`
	Deliveries []Delivery        `json:"deliveries"`
}

// notifyDeposit dựng thông báo ghi có cho bút toán e, ký và gửi tới WebhookURL (nếu có).
func (s *Server) notifyDeposit(ctx context.Context, scenario string, e Entry) (SignedWebhook, error) {
	body, err := json.Marshal(map[string]any{
		"notification_ref": "TB-" + e.TreasuryRef, "account_no": e.AccountNo, "treasury_ref": e.TreasuryRef,
		"direction": e.Direction, "amount_vnd": e.AmountVND, "memo": e.Memo, "value_date": e.ValueDate,
		"occurred_at": e.OccurredAt.Format(time.RFC3339),
	})
	if err != nil {
		return SignedWebhook{}, err
	}
	ts := s.now()
	secret := s.cfg.WebhookSecret
	if scenario == ScenarioWebhookBadSignature {
		secret = "khoa-sai-gia-lap"
	}
	out := SignedWebhook{Body: body, Deliveries: []Delivery{}, Headers: map[string]string{
		HeaderSignature: signBody(secret, ts, body), HeaderSignatureTimestamp: strconv.FormatInt(ts.Unix(), 10),
		"Content-Type": "application/json"}}
	if s.cfg.WebhookURL == "" {
		return out, nil
	}
	times := 1
	if scenario == ScenarioWebhookDuplicate {
		times = 2
	}
	client := &http.Client{Timeout: 5 * time.Second}
	for i := 0; i < times; i++ {
		out.Deliveries = append(out.Deliveries, deliver(ctx, client, s.cfg.WebhookURL, out))
	}
	return out, nil
}

func deliver(ctx context.Context, client *http.Client, url string, wh SignedWebhook) Delivery {
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, url, bytes.NewReader(wh.Body))
	if err != nil {
		return Delivery{Error: "dựng yêu cầu lỗi"}
	}
	for k, v := range wh.Headers {
		req.Header.Set(k, v)
	}
	resp, err := client.Do(req)
	if err != nil {
		return Delivery{Error: "gửi thông báo lỗi vận chuyển"}
	}
	defer func() { _ = resp.Body.Close() }()
	_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, maxBodyBytes))
	return Delivery{StatusCode: resp.StatusCode}
}
