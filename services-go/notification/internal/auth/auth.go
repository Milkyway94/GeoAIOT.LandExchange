// Package auth kiểm token truy cập của Keycloak tự host cho đường dẫn của notification-service.
//
// Gateway đã kiểm chữ ký và hạn token (docs/04 mục 1.9), service vẫn tự kiểm lại vì không tin
// header do bên ngoài dựng (cùng mẫu services-go/integration-gateway/internal/auth). Công dân:
// realm công dân, VNeID là IdP môi giới duy nhất (CLAUDE.md ràng buộc 4, D-08). Cán bộ: realm cán
// bộ.
//
// Token không mang citizen.id hay officer.id (CC-106, task T2.C2): Verifier chỉ trả khoá tra cứu
// (claim vneid_subject_id của realm công dân, claim sub của realm cán bộ); gói identity đổi khoá
// đó thành mã nội bộ qua AccessService của identity-service ở mỗi yêu cầu.
package auth

import (
	"context"
	"errors"
	"fmt"
	"net/http"
	"strings"

	"github.com/MicahParks/keyfunc/v3"
	"github.com/golang-jwt/jwt/v5"
)

// maxSubjectLen giới hạn độ dài khoá tra cứu (không gửi chuỗi tuỳ ý sang identity-service).
const maxSubjectLen = 255

// Realm là cấu hình một realm Keycloak.
type Realm struct {
	Issuer string
	// Audience rỗng thì không kiểm aud.
	Audience string
	JWKSURL  string
	// SubjectClaim là claim mang khoá tra người gọi (vneid_subject_id hoặc sub).
	SubjectClaim string
}

// ErrMissingToken là thiếu token (AUTH_REQUIRED); ErrInvalidToken là token sai chữ ký, sai
// realm, sai aud, hết hạn hay thiếu khoá tra cứu (AUTH_TOKEN_INVALID).
var (
	ErrMissingToken = errors.New("thiếu token truy cập")
	ErrInvalidToken = errors.New("token truy cập không hợp lệ")
)

// Principal là người gọi đã xác thực.
type Principal struct {
	// Subject là giá trị claim tra cứu, không rỗng.
	Subject string
	// SessionID là claim sid; rỗng khi token không có.
	SessionID string
	// Name là nhãn hiển thị (claim name hoặc preferred_username); rỗng khi không có.
	Name string
}

// Verifier kiểm token của một realm.
type Verifier struct {
	realm  Realm
	kf     jwt.Keyfunc
	parser *jwt.Parser
}

// NewVerifier dựng Verifier tải khoá từ JWKS của realm (làm mới nền theo mặc định của keyfunc).
// Keycloak chưa trả lời lúc khởi động không làm lỗi: token bị từ chối tới khi có khoá.
func NewVerifier(ctx context.Context, r Realm) (*Verifier, error) {
	k, err := keyfunc.NewDefaultOverrideCtx(ctx, []string{r.JWKSURL}, keyfunc.Override{})
	if err != nil {
		return nil, fmt.Errorf("tải JWKS %s: %w", r.Issuer, err)
	}
	return NewVerifierWithKeyfunc(r, k.Keyfunc), nil
}

// NewVerifierWithKeyfunc dựng Verifier với hàm chọn khoá cho sẵn (kiểm thử).
func NewVerifierWithKeyfunc(r Realm, kf jwt.Keyfunc) *Verifier {
	opts := []jwt.ParserOption{
		jwt.WithValidMethods([]string{"RS256", "RS384", "RS512", "ES256", "ES384", "PS256"}),
		jwt.WithExpirationRequired(),
		jwt.WithIssuer(r.Issuer),
	}
	if r.Audience != "" {
		opts = append(opts, jwt.WithAudience(r.Audience))
	}
	if r.SubjectClaim == "" {
		r.SubjectClaim = "sub"
	}
	return &Verifier{realm: r, kf: kf, parser: jwt.NewParser(opts...)}
}

// FromRequest đọc Bearer token và trả người gọi.
func (v *Verifier) FromRequest(r *http.Request) (Principal, error) {
	raw, ok := strings.CutPrefix(r.Header.Get("Authorization"), "Bearer ")
	raw = strings.TrimSpace(raw)
	if !ok || raw == "" {
		return Principal{}, ErrMissingToken
	}
	claims := jwt.MapClaims{}
	if _, err := v.parser.ParseWithClaims(raw, claims, v.kf); err != nil {
		return Principal{}, fmt.Errorf("%w: %v", ErrInvalidToken, err)
	}
	sub, _ := claims[v.realm.SubjectClaim].(string)
	if strings.TrimSpace(sub) == "" || len(sub) > maxSubjectLen {
		return Principal{}, fmt.Errorf("%w: thiếu claim %s", ErrInvalidToken, v.realm.SubjectClaim)
	}
	p := Principal{Subject: sub}
	p.SessionID, _ = claims["sid"].(string)
	if n, _ := claims["name"].(string); strings.TrimSpace(n) != "" {
		p.Name = strings.TrimSpace(n)
	} else if n, _ := claims["preferred_username"].(string); strings.TrimSpace(n) != "" {
		p.Name = strings.TrimSpace(n)
	}
	return p, nil
}
