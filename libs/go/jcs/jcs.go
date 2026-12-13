// Package jcs hiện thực dạng chuẩn JSON theo RFC 8785 (JSON Canonicalization Scheme) cho dữ liệu ký số khi thao
// tác qua API (docs/09 mục 9.4a, đề xuất của tài liệu; task T2.15): khoá đối tượng sắp theo đơn vị mã UTF-16,
// không khoảng trắng, số theo Number.prototype.toString của ECMAScript, chuỗi theo JSON.stringify, kết quả
// UTF-8. Số đọc thành IEEE 754 double (RFC 8785 mục 3.2.2.3, I-JSON).
//
// Bản .NET tương đương là Gddd.Signing.JsonCanonicalizer; hai bản kiểm trên cùng tệp vector
// libs/testdata/jcs/vectors.json nên cho cùng chuỗi byte. Đầu vào ngoài I-JSON (khoá trùng, nửa cặp thay thế lẻ,
// số vượt miền double, UTF-8 hỏng, JSON sai cú pháp, lồng quá MaxDepth) bị từ chối với lỗi bọc ErrInvalid.
//
// Gói tự phân tích cú pháp thay vì dùng encoding/json vì encoding/json thay nửa cặp thay thế lẻ bằng U+FFFD và
// gộp khoá trùng một cách im lặng; cả hai phải là lỗi để khớp bản .NET.
package jcs

import (
	"errors"
	"fmt"
	"math"
	"slices"
	"strconv"
	"strings"
	"unicode/utf16"
)

// Version là nhãn phiên bản cách tuần tự hoá (docs/09 mục 9.4a, cột "Lưu").
const Version = "jcs-v1"

// MaxDepth là độ sâu lồng tối đa của mảng, đối tượng; bằng mặc định của System.Text.Json.JsonDocument.
const MaxDepth = 64

// ErrInvalid bọc mọi lỗi đầu vào không chuẩn hoá được.
var ErrInvalid = errors.New("jcs: đầu vào không phải I-JSON hợp lệ")

// object giữ thứ tự khoá đã sắp theo UTF-16 khi tuần tự hoá.
type object struct {
	keys   []string
	values map[string]any
}

// Canonicalize trả dạng chuẩn của văn bản JSON mã hoá UTF-8.
func Canonicalize(data []byte) ([]byte, error) {
	v, err := parse(data)
	if err != nil {
		return nil, err
	}
	var b strings.Builder
	if err := write(&b, v); err != nil {
		return nil, err
	}
	return []byte(b.String()), nil
}

// FormatNumber là Number::toString của ECMAScript (ECMA-262 mục 6.1.6.1.20) cho số hữu hạn.
func FormatNumber(f float64) (string, error) {
	if math.IsNaN(f) || math.IsInf(f, 0) {
		return "", fmt.Errorf("%w: RFC 8785 không cho NaN, Infinity", ErrInvalid)
	}
	if f == 0 {
		return "0", nil
	}
	if f < 0 {
		s, err := FormatNumber(-f)
		return "-" + s, err
	}
	// 'e' với độ chính xác -1: chữ số ngắn nhất khứ hồi được, gần giá trị nhất — cùng tập chữ số ECMAScript dùng.
	s := strconv.FormatFloat(f, 'e', -1, 64)
	mantissa, expText, _ := strings.Cut(s, "e")
	exp, err := strconv.Atoi(expText)
	if err != nil {
		return "", fmt.Errorf("%w: %v", ErrInvalid, err)
	}
	digits := strings.TrimRight(strings.Replace(mantissa, ".", "", 1), "0")
	k, n := len(digits), exp+1 // giá trị = 0.d1...dk × 10^n
	switch {
	case k <= n && n <= 21:
		return digits + strings.Repeat("0", n-k), nil
	case 0 < n && n <= 21:
		return digits[:n] + "." + digits[n:], nil
	case -6 < n && n <= 0:
		return "0." + strings.Repeat("0", -n) + digits, nil
	}
	e := n - 1
	m := digits
	if k > 1 {
		m = digits[:1] + "." + digits[1:]
	}
	sign := "+"
	if e < 0 {
		sign, e = "-", -e
	}
	return m + "e" + sign + strconv.Itoa(e), nil
}

func write(b *strings.Builder, v any) error {
	switch t := v.(type) {
	case nil:
		b.WriteString("null")
	case bool:
		b.WriteString(strconv.FormatBool(t))
	case float64:
		s, err := FormatNumber(t)
		if err != nil {
			return err
		}
		b.WriteString(s)
	case string:
		writeString(b, t)
	case []any:
		b.WriteByte('[')
		for i, item := range t {
			if i > 0 {
				b.WriteByte(',')
			}
			if err := write(b, item); err != nil {
				return err
			}
		}
		b.WriteByte(']')
	case *object:
		b.WriteByte('{')
		for i, k := range sortedKeys(t.keys) {
			if i > 0 {
				b.WriteByte(',')
			}
			writeString(b, k)
			b.WriteByte(':')
			if err := write(b, t.values[k]); err != nil {
				return err
			}
		}
		b.WriteByte('}')
	default:
		return fmt.Errorf("%w: kiểu %T không thuộc mô hình JSON", ErrInvalid, v)
	}
	return nil
}

// sortedKeys sắp theo đơn vị mã UTF-16 (RFC 8785 mục 3.2.3), không theo byte UTF-8.
func sortedKeys(keys []string) []string {
	type entry struct {
		key   string
		units []uint16
	}
	entries := make([]entry, len(keys))
	for i, k := range keys {
		entries[i] = entry{k, utf16.Encode([]rune(k))}
	}
	slices.SortFunc(entries, func(a, b entry) int { return slices.Compare(a.units, b.units) })
	out := make([]string, len(entries))
	for i, e := range entries {
		out[i] = e.key
	}
	return out
}

func writeString(b *strings.Builder, s string) {
	b.WriteByte('"')
	for _, r := range s {
		switch r {
		case '"':
			b.WriteString(`\"`)
		case '\\':
			b.WriteString(`\\`)
		case '\b':
			b.WriteString(`\b`)
		case '\f':
			b.WriteString(`\f`)
		case '\n':
			b.WriteString(`\n`)
		case '\r':
			b.WriteString(`\r`)
		case '\t':
			b.WriteString(`\t`)
		default:
			if r < 0x20 {
				fmt.Fprintf(b, `\u%04x`, r)
			} else {
				b.WriteRune(r)
			}
		}
	}
	b.WriteByte('"')
}
