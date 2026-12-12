package channel

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"strings"
	"time"

	"gddd-cantho/libs/go/retry"
)

const maxResponseBytes = 64 << 10

func postJSON(ctx context.Context, client *http.Client, url string, headers map[string]string, body any) (int, []byte, error) {
	raw, err := json.Marshal(body)
	if err != nil {
		return 0, nil, retry.Permanent(err)
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, url, bytes.NewReader(raw))
	if err != nil {
		return 0, nil, retry.Permanent(err)
	}
	req.Header.Set("Content-Type", "application/json")
	for k, v := range headers {
		req.Header.Set(k, v)
	}
	resp, err := client.Do(req)
	if err != nil {
		// Lỗi mạng, hết thời hạn: tạm thời. Không đưa thân yêu cầu (có số điện thoại) vào lỗi.
		return 0, nil, fmt.Errorf("gọi %s: %w", req.URL.Host, err)
	}
	defer func() { _ = resp.Body.Close() }()
	b, err := io.ReadAll(io.LimitReader(resp.Body, maxResponseBytes))
	if err != nil {
		return resp.StatusCode, nil, fmt.Errorf("đọc phản hồi %s: %w", req.URL.Host, err)
	}
	return resp.StatusCode, b, nil
}

// ZaloConfig là cấu hình kênh Zalo ZNS.
type ZaloConfig struct {
	// BaseURL ở máy phát triển trỏ tới infra/mocks/zalo. CẦN CHỐT: T2.4-ZALO-API.
	BaseURL     string
	AccessToken string
	Timeout     time.Duration
}

// Zalo gửi qua Zalo Notification Service. Địa chỉ là số điện thoại đã đăng ký Zalo.
type Zalo struct {
	cfg    ZaloConfig
	client *http.Client
}

// NewZalo dựng kênh Zalo.
func NewZalo(cfg ZaloConfig) *Zalo {
	return &Zalo{cfg: cfg, client: &http.Client{Timeout: cfg.Timeout}}
}

// Send gửi một tin ZNS.
//
// CẦN CHỐT: T2.4-ZALO-API — ZNS thật yêu cầu mẫu đăng ký trước với Zalo và tham số theo mẫu.
// Tạm dùng template_id = "<template_code>@v<N>" và hai tham số title, body đã dựng từ mẫu đã duyệt.
func (z *Zalo) Send(ctx context.Context, m Message) (string, error) {
	if !ValidAddress("zalo", m.Address) {
		return "", retry.Permanent(ErrInvalidAddress)
	}
	body := map[string]any{
		"phone":         toE164NoPlus(m.Address),
		"template_id":   m.TemplateKey,
		"template_data": map[string]string{"title": m.Title, "body": m.Body},
		"tracking_id":   m.NotificationID,
	}
	code, raw, err := postJSON(ctx, z.client, strings.TrimRight(z.cfg.BaseURL, "/")+"/message/template",
		map[string]string{"access_token": z.cfg.AccessToken}, body)
	if err != nil {
		return "", err
	}
	var resp struct {
		Error   int    `json:"error"`
		Message string `json:"message"`
		Data    struct {
			MsgID string `json:"msg_id"`
		} `json:"data"`
	}
	_ = json.Unmarshal(raw, &resp)
	if code != http.StatusOK {
		return "", classifyHTTP("Zalo ZNS", code, resp.Message)
	}
	if resp.Error != 0 || resp.Data.MsgID == "" {
		return "", retry.Permanent(fmt.Errorf("Zalo ZNS từ chối (error %d): %s", resp.Error, resp.Message))
	}
	return resp.Data.MsgID, nil
}

// SMSConfig là cấu hình kênh SMS brandname.
type SMSConfig struct {
	// BaseURL ở máy phát triển trỏ tới infra/mocks/sms. CẦN CHỐT: T2.4-SMS-PROVIDER.
	BaseURL   string
	Token     string
	Brandname string
	Timeout   time.Duration
}

// SMS gửi tin nhắn brandname.
type SMS struct {
	cfg    SMSConfig
	client *http.Client
}

// NewSMS dựng kênh SMS.
func NewSMS(cfg SMSConfig) *SMS {
	return &SMS{cfg: cfg, client: &http.Client{Timeout: cfg.Timeout}}
}

// Send gửi một tin SMS.
func (s *SMS) Send(ctx context.Context, m Message) (string, error) {
	if !ValidAddress("sms", m.Address) {
		return "", retry.Permanent(ErrInvalidAddress)
	}
	headers := map[string]string{}
	if s.cfg.Token != "" {
		headers["Authorization"] = "Bearer " + s.cfg.Token
	}
	body := map[string]string{"to": m.Address, "brandname": s.cfg.Brandname, "text": m.Body, "client_ref": m.NotificationID}
	code, raw, err := postJSON(ctx, s.client, strings.TrimRight(s.cfg.BaseURL, "/")+"/sms/v1/messages", headers, body)
	if err != nil {
		return "", err
	}
	var resp struct {
		MessageID string `json:"message_id"`
		Error     struct {
			Code    string `json:"code"`
			Message string `json:"message"`
		} `json:"error"`
	}
	_ = json.Unmarshal(raw, &resp)
	if code < 200 || code > 299 {
		return "", classifyHTTP("SMS brandname", code, resp.Error.Code+" "+resp.Error.Message)
	}
	if resp.MessageID == "" {
		return "", errors.New("SMS brandname không trả message_id")
	}
	return resp.MessageID, nil
}
