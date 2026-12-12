// Package auth kiểm token truy cập của Keycloak tự host cho đường dẫn trong ứng dụng.
//
// Gateway đã kiểm chữ ký và hạn token (docs/04 mục 1.9), nhưng service vẫn tự kiểm lại vì
// service không được tin vào header do bên ngoài dựng (cùng cách land-parcel-service, T1.6).
// Công dân: realm công dân, VNeID là IdP môi giới duy nhất (CLAUDE.md ràng buộc 4, D-08). Cán
// bộ: realm cán bộ.
//
// CẦN CHỐT: T1.6-TOKEN-ID-CLAIM — chưa có claim chuẩn mang mã nội bộ (citizen.id, officer.id);
// mặc định "citizen_id" và "officer_id" như land-parcel-service, đổi được trong cấu hình.
package auth

import (
	"context"
	"errors"
	"fmt"
	"net/http"
	"strings"

	"github.com/MicahParks/keyfunc/v3"
	"github.com/golang-jwt/jwt/v5"
	"github.com/google/uuid"
)

// Realm là cấu hình một realm Keycloak.
type Realm struct {
	// Kind là "citizen" hoặc "officer": loại người nhận ứng với token của realm này.
	Kind     string
	Issuer   string
	Audience string
	JWKSURL  string
	IDClaim  string
}

// ErrMissingToken là thiếu token; ErrInvalidToken là token sai, hết hạn hay thiếu mã nội bộ.
var (
	ErrMissingToken = errors.New("thiếu token truy cập")
	ErrInvalidToken = errors.New("token truy cập không hợp lệ")
)

// Verifier kiểm token của một realm.
type Verifier struct {
	realm  Realm
	kf     jwt.Keyfunc
	parser *jwt.Parser
}

// NewVerifier dựng Verifier tải khoá từ JWKS của realm (làm mới nền theo mặc định của keyfunc).
func NewVerifier(ctx context.Context, r Realm) (*Verifier, error) {
	// Không lỗi khi Keycloak chưa trả lời lúc khởi động: tải lại nền, token bị từ chối tới khi có khoá.
	k, err := keyfunc.NewDefaultOverrideCtx(ctx, []string{r.JWKSURL}, keyfunc.Override{})
	if err != nil {
		return nil, fmt.Errorf("tải JWKS realm %s: %w", r.Kind, err)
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
	return &Verifier{realm: r, kf: kf, parser: jwt.NewParser(opts...)}
}

// Kind trả loại người nhận của realm.
func (v *Verifier) Kind() string { return v.realm.Kind }

// FromRequest đọc Bearer token và trả mã nội bộ của người gọi (UUID).
func (v *Verifier) FromRequest(r *http.Request) (string, error) {
	h := r.Header.Get("Authorization")
	raw, ok := strings.CutPrefix(h, "Bearer ")
	if !ok || strings.TrimSpace(raw) == "" {
		return "", ErrMissingToken
	}
	claims := jwt.MapClaims{}
	if _, err := v.parser.ParseWithClaims(strings.TrimSpace(raw), claims, v.kf); err != nil {
		return "", fmt.Errorf("%w: %v", ErrInvalidToken, err)
	}
	id, _ := claims[v.realm.IDClaim].(string)
	if uuid.Validate(id) != nil {
		return "", fmt.Errorf("%w: thiếu claim %s dạng UUID", ErrInvalidToken, v.realm.IDClaim)
	}
	return strings.ToLower(id), nil
}
