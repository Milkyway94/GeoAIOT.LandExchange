package dispatch

import (
	"bytes"
	"errors"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

// Bản sao nhúng phải trùng từng byte với hợp đồng (contracts/ thuộc contract-owner).
func TestEmbeddedSchemaMatchesContract(t *testing.T) {
	root := filepath.Join("..", "..", "..", "..", "contracts", "events")
	for _, f := range []string{SchemaFile, TypesSchemaFile} {
		want, err := os.ReadFile(filepath.Join(root, strings.TrimPrefix(f, "contract/")))
		if err != nil {
			t.Fatal(err)
		}
		got, err := contractFS.ReadFile(f)
		if err != nil {
			t.Fatal(err)
		}
		if !bytes.Equal(got, want) {
			t.Errorf("%s khác contracts/events: chép lại từ hợp đồng", f)
		}
	}
}

func TestParseTaskAgainstSchema(t *testing.T) {
	good := `{"schema_version":1,"dedup_key":"case_state_changed:abc:e1","template_code":"case_state_changed",
		"channel":"sms","recipient":{"kind":"citizen","id":"0193b8a4-7c1e-7d2a-9f3b-0000000000c1"},
		"address":"0912345678","variables":{"case_code":"HS-1"}}`
	if _, err := ParseTask([]byte(good), "sms"); err != nil {
		t.Fatalf("thông điệp đúng schema: %v", err)
	}
	bad := map[string]string{
		"không phải JSON":           `{`,
		"thiếu variables":           strings.Replace(good, `,"variables":{"case_code":"HS-1"}`, ``, 1),
		"case_id null":              strings.Replace(good, `"variables"`, `"case_id":null,"variables"`, 1),
		"case_id chữ hoa":           strings.Replace(good, `"variables"`, `"case_id":"0193B8A4-7C1E-7D2A-9F3B-0000000000C1","variables"`, 1),
		"recipient có trường lạ":    strings.Replace(good, `"kind":"citizen"`, `"kind":"citizen","x":1`, 1),
		"recipient kind admin":      strings.Replace(good, `"kind":"citizen"`, `"kind":"admin"`, 1),
		"kênh ngoài enum":           strings.Replace(good, `"channel":"sms"`, `"channel":"fax"`, 1),
		"sms thiếu address":         strings.Replace(good, `"address":"0912345678",`, ``, 1),
		"in_app có address":         strings.Replace(good, `"channel":"sms"`, `"channel":"in_app"`, 1),
		"biến không là chuỗi":       strings.Replace(good, `"HS-1"`, `1`, 1),
		"biến quá 500 ký tự":        strings.Replace(good, `"HS-1"`, `"`+strings.Repeat("a", 501)+`"`, 1),
		"template_code sai dạng":    strings.Replace(good, `"template_code":"case_state_changed"`, `"template_code":"Case"`, 1),
		"template_version âm":       strings.Replace(good, `"variables"`, `"template_version":-1,"variables"`, 1),
		"deep_link tuyệt đối":       strings.Replace(good, `"variables"`, `"deep_link":"//x.vn","variables"`, 1),
		"schema_version 2":          strings.Replace(good, `"schema_version":1`, `"schema_version":2`, 1),
		"dedup_key có khoảng trắng": strings.Replace(good, `case_state_changed:abc:e1`, `case_state_changed:a b`, 1),
	}
	for name, body := range bad {
		t.Run(name, func(t *testing.T) {
			_, err := ParseTask([]byte(body), "sms")
			if !errors.Is(err, ErrInvalidTask) {
				t.Fatalf("phải ErrInvalidTask: %v", err)
			}
			if strings.Contains(err.Error(), "0912345678") {
				t.Fatalf("lỗi không được chứa địa chỉ: %v", err)
			}
		})
	}
	if _, err := ParseTask([]byte(good), "zalo"); !errors.Is(err, ErrInvalidTask) {
		t.Fatalf("kênh khác khoá định tuyến: %v", err)
	}
}
