// Package auth kiểm token truy cập realm cán bộ của Keycloak tự host cho tuyến /api/v1/admin/**
// (docs/06 mục 5.3 KC-01): chữ ký theo JWKS của realm, iss, aud, thời hạn. Gateway đã kiểm
// trước, service vẫn kiểm lại vì không tin header do bên ngoài dựng.
//
// Token không mang mã quyền hay phạm vi dữ liệu (docs/06 mục 5.3): hai thứ đó đọc từ
// identity-service ở mỗi yêu cầu (gói access).
//
// CẦN CHỐT: CC-106 (T1.6-TOKEN-ID-CLAIM) — token realm cán bộ mang sub = officer.external_id
// (AC-063), còn AccessService nhận officer.id và chưa có RPC tra theo external_id. Claim mang
// officer.id đặt trong cấu hình (GDDD_OFFICER_REALM_ID_CLAIM), không có mặc định.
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

// Realm là cấu hình realm cán bộ.
type Realm struct {
	Issuer   string
	Audience string
	JWKSURL  string
	IDClaim  string
}

// ErrMissingToken là thiếu token (AUTH_REQUIRED); ErrInvalidToken là token sai chữ ký, sai
// realm, sai aud, hết hạn hay thiếu mã nội bộ (AUTH_TOKEN_INVALID).
var (
	ErrMissingToken = errors.New("thiếu token truy cập")
	ErrInvalidToken = errors.New("token truy cập không hợp lệ")
)

// Principal là người gọi đã xác thực.
type Principal struct {
	// OfficerID là identity.officer.id (UUID chữ thường).
	OfficerID string
	// Subject là sub của token (officer.external_id).
	Subject string
	// SessionID là sid của Keycloak (audit_log.session_id); rỗng khi token không có.
	SessionID string
	// Name là nhãn hiển thị lấy từ claim name hoặc preferred_username; rỗng khi không có.
	Name string
}

// Verifier kiểm token của realm cán bộ.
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
		return nil, fmt.Errorf("tải JWKS realm cán bộ: %w", err)
	}
	return NewVerifierWithKeyfunc(r, k.Keyfunc), nil
}

// NewVerifierWithKeyfunc dựng Verifier với hàm chọn khoá cho sẵn (kiểm thử).
func NewVerifierWithKeyfunc(r Realm, kf jwt.Keyfunc) *Verifier {
	opts := []jwt.ParserOption{
		jwt.WithValidMethods([]string{"RS256", "RS384", "RS512", "ES256", "ES384", "PS256"}),
		jwt.WithExpirationRequired(),
		jwt.WithIssuer(r.Issuer),
		jwt.WithAudience(r.Audience),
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
	id, _ := claims[v.realm.IDClaim].(string)
	if uuid.Validate(id) != nil {
		return Principal{}, fmt.Errorf("%w: thiếu claim %s dạng UUID", ErrInvalidToken, v.realm.IDClaim)
	}
	p := Principal{OfficerID: strings.ToLower(id)}
	p.Subject, _ = claims["sub"].(string)
	p.SessionID, _ = claims["sid"].(string)
	if n, _ := claims["name"].(string); strings.TrimSpace(n) != "" {
		p.Name = strings.TrimSpace(n)
	} else if n, _ := claims["preferred_username"].(string); strings.TrimSpace(n) != "" {
		p.Name = strings.TrimSpace(n)
	}
	return p, nil
}
