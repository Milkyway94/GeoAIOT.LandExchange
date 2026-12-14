// Package signature ký và kiểm chữ ký trên thân thông điệp giữa sàn và đối tác (Cổng thanh toán Dịch vụ công quốc
// gia, Kho bạc, Thuế, công chứng): docs/05 mục 5.4 "chữ ký trên dữ liệu (message signing)", docs/04 QT-W1, QT-F6.
//
// Cách ký là ĐỀ XUẤT phía sàn, khớp giả lập infra/mocks: HMAC-SHA256 trên chuỗi "<unix giây>.<thân thô>", khoá bí mật
// dùng chung, header X-Signature: sha256=<hex> và X-Signature-Timestamp: <unix giây>. Mốc thời gian chống phát lại.
// CẦN CHỐT: CC-16 (Cổng thanh toán), CC-15 (Kho bạc), CC-17 (Thuế), CC-18 (công chứng), CC-12 (trục LGSP hay kênh
// riêng) — thuật toán, khoá, định dạng chữ ký thật và quy trình xoay khoá. Đổi cách ký chỉ sửa gói này.
package signature

import (
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"net/http"
	"strconv"
	"strings"
	"time"
)

// Tên header theo common.yaml securitySchemes.webhookSignature (X-Signature) và mốc thời gian đề xuất.
const (
	HeaderSignature = "X-Signature"
	HeaderTimestamp = "X-Signature-Timestamp"
	prefix          = "sha256="
)

// Lỗi kiểm chữ ký. Không phân biệt chi tiết ra ngoài (trả 401 chung), chỉ để ghi nhật ký kỹ thuật.
var (
	ErrMissing   = errors.New("thiếu chữ ký hoặc mốc thời gian")
	ErrTimestamp = errors.New("mốc thời gian của chữ ký sai dạng hoặc ngoài độ lệch cho phép")
	ErrMismatch  = errors.New("chữ ký không khớp")
	ErrNoSecret  = errors.New("chưa cấu hình khoá kiểm chữ ký")
)

// Sign trả giá trị header X-Signature cho thân body tại thời điểm ts.
func Sign(secret []byte, ts time.Time, body []byte) string {
	m := hmac.New(sha256.New, secret)
	_, _ = m.Write([]byte(strconv.FormatInt(ts.Unix(), 10) + "."))
	_, _ = m.Write(body)
	return prefix + hex.EncodeToString(m.Sum(nil))
}

// SignRequest đặt hai header chữ ký lên yêu cầu ra.
func SignRequest(h http.Header, secret []byte, ts time.Time, body []byte) {
	h.Set(HeaderSignature, Sign(secret, ts, body))
	h.Set(HeaderTimestamp, strconv.FormatInt(ts.Unix(), 10))
}

// Verifier kiểm chữ ký webhook vào.
type Verifier struct {
	// Secrets là các khoá đang hiệu lực; nhiều khoá để xoay khoá không gián đoạn. Rỗng thì mọi lời gọi bị từ chối.
	Secrets [][]byte
	// Tolerance là độ lệch tối đa giữa mốc thời gian của chữ ký và đồng hồ của sàn.
	Tolerance time.Duration
	Now       func() time.Time
}

// Verify kiểm chữ ký của body theo hai header. So sánh thời gian hằng.
func (v Verifier) Verify(h http.Header, body []byte) error {
	if len(v.Secrets) == 0 {
		return ErrNoSecret
	}
	sig, raw := strings.TrimSpace(h.Get(HeaderSignature)), strings.TrimSpace(h.Get(HeaderTimestamp))
	if sig == "" || raw == "" {
		return ErrMissing
	}
	sec, err := strconv.ParseInt(raw, 10, 64)
	if err != nil {
		return ErrTimestamp
	}
	now := time.Now
	if v.Now != nil {
		now = v.Now
	}
	ts := time.Unix(sec, 0)
	if d := now().Sub(ts); d > v.Tolerance || d < -v.Tolerance {
		return ErrTimestamp
	}
	for _, s := range v.Secrets {
		if len(s) > 0 && hmac.Equal([]byte(Sign(s, ts, body)), []byte(sig)) {
			return nil
		}
	}
	return ErrMismatch
}

// Secrets tách danh sách khoá phân cách bằng dấu phẩy, bỏ phần tử rỗng.
func Secrets(raw string) [][]byte {
	var out [][]byte
	for _, s := range strings.Split(raw, ",") {
		if s = strings.TrimSpace(s); s != "" {
			out = append(out, []byte(s))
		}
	}
	return out
}
