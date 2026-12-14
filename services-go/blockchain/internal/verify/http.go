package verify

import (
	"context"
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"log/slog"
	"net"
	"net/http"
	"strconv"
	"strings"
	"time"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// AlertSink ghi sự kiện cảnh báo vào hộp thư ra.
type AlertSink interface {
	InsertOutbox(ctx context.Context, evs ...store.Outbox) error
}

// Handler phục vụ GET /api/v1/verification-codes/{verification_code}.
type Handler struct {
	Service *Service
	Scanner *Scanner
	Alerts  AlertSink
	// Floor là thời gian phản hồi tối thiểu (QT-VC1).
	Floor    time.Duration
	IPPepper []byte
	// IPHashKey là muối HMAC của client_ip_hash trong security.alert_raised v2, chung nguồn với
	// identity-service (GDDD_IP_HASH_KEY) để hai service băm cùng một IP ra cùng giá trị.
	// CẦN CHỐT: T2.2c-IP-HASH-KEY — muối chung mọi service hay mỗi service một muối, nguồn bí mật (CC-123).
	IPHashKey      []byte
	TrustedProxies []*net.IPNet
	Logger         *slog.Logger
	Now            func() time.Time
	Sleep          func(ctx context.Context, d time.Duration)
}

// Path là mẫu đường dẫn.
const Path = "GET /api/v1/verification-codes/{verification_code}"

func (h *Handler) now() time.Time {
	if h.Now != nil {
		return h.Now()
	}
	return time.Now()
}

func (h *Handler) sleep(ctx context.Context, d time.Duration) {
	if d <= 0 {
		return
	}
	if h.Sleep != nil {
		h.Sleep(ctx, d)
		return
	}
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-ctx.Done():
	case <-t.C:
	}
}

// ClientIP lấy địa chỉ IP người gọi; chỉ tin X-Forwarded-For khi kết nối đến từ proxy tin cậy.
func ClientIP(r *http.Request, trusted []*net.IPNet) net.IP {
	host, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		host = r.RemoteAddr
	}
	ip := net.ParseIP(host)
	isTrusted := func(ip net.IP) bool {
		for _, n := range trusted {
			if ip != nil && n.Contains(ip) {
				return true
			}
		}
		return false
	}
	if !isTrusted(ip) {
		return ip
	}
	parts := strings.Split(r.Header.Get("X-Forwarded-For"), ",")
	for i := len(parts) - 1; i >= 0; i-- {
		p := net.ParseIP(strings.TrimSpace(parts[i]))
		if p == nil {
			continue
		}
		if !isTrusted(p) {
			return p
		}
		ip = p
	}
	return ip
}

func (h *Handler) hashIP(ip net.IP) string {
	m := hmac.New(sha256.New, h.IPPepper)
	m.Write([]byte(ip.String()))
	return hex.EncodeToString(m.Sum(nil))
}

// ServeHTTP xử lý một lượt tra.
func (h *Handler) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	start := h.now()
	ctx := r.Context()
	rid := requestid.From(ctx)
	code := r.PathValue("verification_code")
	w.Header().Set("Cache-Control", "no-store")
	if len(r.URL.RawQuery) > 0 || !ValidFormat(code) {
		// QT-VC2: định dạng mã là thông tin công khai; không có tham số truy vấn nào.
		apperr.WriteHTTP(w, apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{
			Field: "verification_code", Issue: "sai định dạng"})), rid)
		return
	}
	ip := ClientIP(r, h.TrustedProxies)
	ipHash := h.hashIP(ip)
	dec := h.Scanner.Check(ipHash, start)
	if dec.Blocked {
		h.sleep(ctx, h.Floor-h.now().Sub(start))
		w.Header().Set("Retry-After", strconv.Itoa(int(dec.RetryAfter.Seconds())+1))
		apperr.WriteHTTP(w, apperr.New(apperr.RateLimited), rid)
		return
	}
	res, err := h.Service.Lookup(ctx, code)
	if err != nil {
		// Lỗi hạ tầng không được thành một nhánh phân biệt được: trả cùng kết quả không hợp lệ.
		h.Logger.ErrorContext(ctx, "tra cứu mã xác minh lỗi", slog.String("error", err.Error()))
		res = Invalid
	}
	justBlocked, failures := h.Scanner.Record(ipHash, res.IsValid, start)
	// QT-VC6: nhật ký kỹ thuật chỉ có thời điểm, băm IP, kết quả; không IP dạng rõ, không audit_log.
	h.Logger.InfoContext(ctx, "tra cứu mã xác minh", slog.String("ip_hash", ipHash), slog.Bool("is_valid", res.IsValid))
	if justBlocked {
		h.raiseAlert(ctx, ip, ipHash, failures)
	}
	h.sleep(ctx, h.Floor+dec.Delay-h.now().Sub(start))
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(http.StatusOK)
	_ = json.NewEncoder(w).Encode(map[string]Result{"data": res})
}

// alertEventVersion là phiên bản security.alert_raised đang phát (contracts/events, catalog_version 2).
const alertEventVersion = 2

// ClientIPHash là client_ip_hash của security.alert_raised v2: HMAC-SHA256(muối, IP dạng chuẩn) hex
// chữ thường; IPv4 ánh xạ trong IPv6 viết lại dạng IPv4 (cùng cách băm với identity-service).
func ClientIPHash(key []byte, ip net.IP) *string {
	if ip == nil {
		return nil
	}
	if v4 := ip.To4(); v4 != nil {
		ip = v4
	}
	m := hmac.New(sha256.New, key)
	m.Write([]byte(ip.String()))
	h := hex.EncodeToString(m.Sum(nil))
	return &h
}

// raiseAlert phát security.alert_raised v2 với alert_code verification_code_scanning (QT-VC5). IP
// chỉ đi dưới dạng băm (client_ip_hash), không bao giờ dạng rõ (QT-VC6, QT-E3). details.ip_hash là
// băm của nhật ký kỹ thuật tra cứu (muối GDDD_VERIFY_IP_PEPPER) để đối chiếu với nhật ký đó.
// CẦN CHỐT: EV-03 — che actor_label.
func (h *Handler) raiseAlert(ctx context.Context, ip net.IP, ipHash string, failures int) {
	payload, err := json.Marshal(map[string]any{
		"alert_code": "verification_code_scanning", "actor_label": "Khách chưa đăng nhập",
		"client_ip_hash": ClientIPHash(h.IPHashKey, ip),
		"details":        map[string]any{"ip_hash": ipHash, "failures_last_hour": failures, "blocked_for_seconds": int(blockDuration.Seconds())},
	})
	if err == nil {
		ev := store.NewSystemEvent("security.alert_raised", "audit_log", kafka.NewEventID(), h.now(), payload)
		ev.EventVersion = alertEventVersion
		err = h.Alerts.InsertOutbox(ctx, ev)
	}
	if err != nil {
		h.Logger.ErrorContext(ctx, "không ghi được cảnh báo dò quét mã xác minh", slog.String("error", err.Error()))
	}
}
