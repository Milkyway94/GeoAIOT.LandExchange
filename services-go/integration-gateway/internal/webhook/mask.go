package webhook

import (
	"bytes"
	"encoding/json"
	"fmt"
	"strings"

	golog "gddd-cantho/libs/go/log"
)

// refField là trường tham chiếu duy nhất trong thân thông báo (QT-W2).
// CẦN CHỐT: CC-08 — iLIS chưa có tài liệu webhook; tên trường "webhook_ref" là đề xuất phía sàn.
const refField = "webhook_ref"

// redactedValue thay toàn bộ giá trị của khoá nhạy cảm.
const redactedValue = "[đã che]"

// webhookRef đọc tham chiếu duy nhất từ thân thông báo.
func webhookRef(body []byte) (string, bool) {
	var m map[string]json.RawMessage
	if err := json.Unmarshal(body, &m); err != nil {
		return "", false
	}
	var ref string
	if err := json.Unmarshal(m[refField], &ref); err != nil {
		return "", false
	}
	ref = strings.TrimSpace(ref)
	return ref, ref != ""
}

// MaskPayload che dữ liệu cá nhân trong thân thông báo TRƯỚC khi ghi biên nhận (V005
// payload_masked, masking_applied = true; docs/09 mục 9.11): khoá nhạy cảm của libs/go/log bị
// thay toàn bộ giá trị; mọi chuỗi và số qua bộ che CCCD, số điện thoại, email.
func MaskPayload(body []byte) (json.RawMessage, error) {
	dec := json.NewDecoder(bytes.NewReader(body))
	dec.UseNumber()
	var v any
	if err := dec.Decode(&v); err != nil {
		return nil, fmt.Errorf("đọc thân thông báo: %w", err)
	}
	out, err := json.Marshal(maskValue(v))
	if err != nil {
		return nil, fmt.Errorf("tuần tự hoá thân đã che: %w", err)
	}
	return out, nil
}

func maskValue(v any) any {
	switch t := v.(type) {
	case map[string]any:
		out := make(map[string]any, len(t))
		for k, val := range t {
			if golog.IsSensitiveKey(k) {
				out[k] = redactedValue
				continue
			}
			out[k] = maskValue(val)
		}
		return out
	case []any:
		out := make([]any, len(t))
		for i, val := range t {
			out[i] = maskValue(val)
		}
		return out
	case string:
		return golog.RedactString(t)
	case json.Number:
		if s := golog.RedactString(t.String()); s != t.String() {
			return s
		}
		return t
	default:
		return v
	}
}
