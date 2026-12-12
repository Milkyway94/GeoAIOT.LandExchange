package channel

import (
	"bytes"
	"context"
	"crypto/tls"
	"errors"
	"fmt"
	"mime"
	"mime/quotedprintable"
	"net"
	"net/smtp"
	"net/textproto"
	"strings"
	"time"

	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/retry"
)

// EmailConfig là cấu hình kênh thư điện tử.
type EmailConfig struct {
	// Addr là host:port máy chủ SMTP; máy phát triển dùng mailpit. CẦN CHỐT: T2.4-EMAIL-RELAY.
	Addr     string
	From     string
	Username string
	Password string
	// RequireTLS buộc STARTTLS; tắt chỉ ở máy phát triển (mailpit không có TLS).
	RequireTLS bool
	Timeout    time.Duration
	// HeloName là tên gửi trong lệnh HELO/EHLO.
	HeloName string
}

// Email gửi thư điện tử qua SMTP.
type Email struct {
	cfg EmailConfig
}

// NewEmail dựng kênh thư điện tử.
func NewEmail(cfg EmailConfig) *Email {
	if cfg.HeloName == "" {
		cfg.HeloName = "notification-service"
	}
	return &Email{cfg: cfg}
}

// Send gửi một thư. Message-ID gắn notification.id để bên nhận và nhật ký máy chủ thư đối chiếu.
func (e *Email) Send(ctx context.Context, m Message) (string, error) {
	if !ValidAddress("email", m.Address) {
		return "", retry.Permanent(ErrInvalidAddress)
	}
	if e.cfg.Timeout > 0 {
		var cancel context.CancelFunc
		ctx, cancel = context.WithTimeout(ctx, e.cfg.Timeout)
		defer cancel()
	}
	var d net.Dialer
	conn, err := d.DialContext(ctx, "tcp", e.cfg.Addr)
	if err != nil {
		return "", fmt.Errorf("kết nối SMTP: %w", err)
	}
	if dl, ok := ctx.Deadline(); ok {
		_ = conn.SetDeadline(dl)
	}
	host, _, _ := net.SplitHostPort(e.cfg.Addr)
	c, err := smtp.NewClient(conn, host)
	if err != nil {
		_ = conn.Close()
		return "", fmt.Errorf("mở phiên SMTP: %w", err)
	}
	defer func() { _ = c.Close() }()
	msgID := "<" + m.NotificationID + "@notification.gddd>"
	if err := e.transact(c, host, m, msgID); err != nil {
		return "", classifySMTP(err)
	}
	_ = c.Quit()
	return msgID, nil
}

func (e *Email) transact(c *smtp.Client, host string, m Message, msgID string) error {
	if err := c.Hello(e.cfg.HeloName); err != nil {
		return err
	}
	if ok, _ := c.Extension("STARTTLS"); ok {
		if err := c.StartTLS(&tls.Config{ServerName: host, MinVersion: tls.VersionTLS12}); err != nil {
			return err
		}
	} else if e.cfg.RequireTLS {
		return retry.Permanent(errors.New("máy chủ SMTP không hỗ trợ STARTTLS"))
	}
	if e.cfg.Username != "" {
		if err := c.Auth(smtp.PlainAuth("", e.cfg.Username, e.cfg.Password, host)); err != nil {
			return err
		}
	}
	if err := c.Mail(e.cfg.From); err != nil {
		return err
	}
	if err := c.Rcpt(m.Address); err != nil {
		return err
	}
	w, err := c.Data()
	if err != nil {
		return err
	}
	if _, err := w.Write(buildMessage(e.cfg.From, m, msgID)); err != nil {
		_ = w.Close()
		return err
	}
	return w.Close()
}

func buildMessage(from string, m Message, msgID string) []byte {
	var b bytes.Buffer
	h := func(k, v string) { b.WriteString(k + ": " + v + "\r\n") }
	h("From", from)
	h("To", m.Address)
	h("Subject", mime.QEncoding.Encode("utf-8", m.Title))
	h("Message-ID", msgID)
	h("Date", time.Now().Format(time.RFC1123Z))
	h("MIME-Version", "1.0")
	h("Content-Type", `text/plain; charset="utf-8"`)
	h("Content-Transfer-Encoding", "quoted-printable")
	h("X-Gddd-Template", m.TemplateKey)
	b.WriteString("\r\n")
	qp := quotedprintable.NewWriter(&b)
	_, _ = qp.Write([]byte(strings.ReplaceAll(m.Body, "\n", "\r\n")))
	_ = qp.Close()
	return b.Bytes()
}

// classifySMTP: mã 5xx là lỗi vĩnh viễn (địa chỉ bị từ chối...), 4xx và lỗi mạng là tạm thời.
func classifySMTP(err error) error {
	if retry.IsPermanent(err) {
		return err
	}
	var te *textproto.Error
	if errors.As(err, &te) {
		wrapped := fmt.Errorf("SMTP %d: %s", te.Code, golog.RedactString(te.Msg))
		if te.Code >= 500 {
			return retry.Permanent(wrapped)
		}
		return wrapped
	}
	return fmt.Errorf("SMTP: %s", golog.RedactString(err.Error()))
}
