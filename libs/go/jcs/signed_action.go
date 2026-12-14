package jcs

import (
	"crypto/sha256"
	"fmt"
	"strings"
	"unicode/utf8"
)

// SignatureProperty là tên khối chữ ký trong thân yêu cầu, bị bỏ (ở cấp đầu) trước khi băm.
const SignatureProperty = "signature"

// SignedAction là đối tượng được ký của một thao tác qua API (docs/09 mục 9.4a, đề xuất của tài liệu): đúng năm
// khoá action_code, target_type, target_id, target_version (chuỗi số thập phân lấy từ If-Match; nil khi thao
// tác không dùng khoá lạc quan) và body (thân yêu cầu bỏ khối signature). Không có thời điểm: thời điểm ký do
// TSA chứng nhận. Bản .NET tương đương: Gddd.Signing.SignedAction.
type SignedAction struct {
	ActionCode string
	TargetType string
	TargetID   string
	// TargetVersion đã chuẩn hoá bằng NormalizeTargetVersion; nil khi không dùng khoá lạc quan.
	TargetVersion *string
	// Body là văn bản JSON của thân yêu cầu (một đối tượng); rỗng hoặc "null" coi như đối tượng rỗng.
	Body []byte
}

// NewSignedActionFromIfMatch dựng SignedAction từ giá trị header If-Match nguyên văn ("" khi không có header).
func NewSignedActionFromIfMatch(actionCode, targetType, targetID, ifMatch string, body []byte) (SignedAction, error) {
	version, err := NormalizeTargetVersion(ifMatch)
	if err != nil {
		return SignedAction{}, err
	}
	return SignedAction{ActionCode: actionCode, TargetType: targetType, TargetID: targetID, TargetVersion: version, Body: body}, nil
}

// NormalizeTargetVersion chuẩn hoá If-Match thành target_version (docs/09 mục 9.4a, task T2.C5, T2.C8): bỏ khoảng
// trắng hai đầu, bỏ tiền tố W/ nếu có, bỏ cặp nháy kép nếu có; phần còn lại phải là số thập phân dạng ngắn nhất
// ("0" hoặc chữ số đầu khác 0). Rỗng → nil. Ví dụ `"3"`, `W/"3"`, `3` đều cho "3"; `"007"`, `007` bị từ chối
// (không chuẩn hoá thành "7": client đã ký "007" thì mã băm sẽ lệch).
func NormalizeTargetVersion(ifMatch string) (*string, error) {
	v := strings.TrimSpace(ifMatch)
	if v == "" {
		return nil, nil
	}
	v = strings.TrimPrefix(v, "W/")
	if len(v) >= 2 && v[0] == '"' && v[len(v)-1] == '"' {
		v = v[1 : len(v)-1]
	}
	if !isDecimal(v) {
		return nil, fmt.Errorf("%w: If-Match phải là số phiên bản thập phân, không có số 0 đứng đầu", ErrInvalid)
	}
	return &v, nil
}

// CanonicalJSON trả chuỗi byte JCS của đối tượng được ký.
func (a SignedAction) CanonicalJSON() ([]byte, error) {
	switch {
	case strings.TrimSpace(a.ActionCode) == "", strings.TrimSpace(a.TargetType) == "", strings.TrimSpace(a.TargetID) == "":
		return nil, fmt.Errorf("%w: thiếu action_code, target_type hoặc target_id", ErrInvalid)
	case a.TargetVersion != nil && !isDecimal(*a.TargetVersion):
		return nil, fmt.Errorf("%w: target_version phải là chuỗi số thập phân dạng ngắn nhất; dùng NormalizeTargetVersion", ErrInvalid)
	}
	body := &object{values: map[string]any{}}
	if trimmed := strings.TrimSpace(string(a.Body)); trimmed != "" && trimmed != "null" {
		v, err := parse(a.Body)
		if err != nil {
			return nil, err
		}
		parsed, ok := v.(*object)
		if !ok {
			return nil, fmt.Errorf("%w: thân yêu cầu phải là đối tượng JSON", ErrInvalid)
		}
		for _, k := range parsed.keys {
			if k != SignatureProperty {
				body.keys = append(body.keys, k)
				body.values[k] = parsed.values[k]
			}
		}
	}
	var version any
	if a.TargetVersion != nil {
		version = *a.TargetVersion
	}
	root := &object{
		keys: []string{"action_code", "target_type", "target_id", "target_version", "body"},
		values: map[string]any{
			"action_code":    a.ActionCode,
			"target_type":    a.TargetType,
			"target_id":      a.TargetID,
			"target_version": version,
			"body":           body,
		},
	}
	// Chuỗi nhận từ bên gọi (Go string) có thể chứa UTF-8 hỏng: kiểm như đường văn bản.
	for _, s := range []string{a.ActionCode, a.TargetType, a.TargetID} {
		if !utf8.ValidString(s) {
			return nil, fmt.Errorf("%w: UTF-8 hỏng", ErrInvalid)
		}
	}
	var b strings.Builder
	if err := write(&b, root); err != nil {
		return nil, err
	}
	return []byte(b.String()), nil
}

// Digest trả SHA-256 của chuỗi byte JCS: giá trị gửi cho CA (POST /ca/v1/signatures) và signed_digest của
// VerifySignature.
func (a SignedAction) Digest() ([sha256.Size]byte, error) {
	data, err := a.CanonicalJSON()
	if err != nil {
		return [sha256.Size]byte{}, err
	}
	return sha256.Sum256(data), nil
}

// isDecimal: chuỗi số thập phân dạng ngắn nhất, "0" hoặc chữ số đầu khác 0 (docs/09 mục 9.4a, T2.C8).
func isDecimal(s string) bool {
	if s == "" || (len(s) > 1 && s[0] == '0') {
		return false
	}
	for i := 0; i < len(s); i++ {
		if s[i] < '0' || s[i] > '9' {
			return false
		}
	}
	return true
}
