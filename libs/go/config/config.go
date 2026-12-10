// Package config nạp cấu hình service Go từ tệp KEY=VALUE và biến môi trường, kiểm khoá bắt
// buộc lúc khởi động.
//
// Thứ tự ưu tiên (sau thắng trước): giá trị default trong thẻ struct, tệp theo thứ tự truyền
// vào, biến môi trường. Tên khoá là SCREAMING_SNAKE_CASE tiền tố GDDD_ (docs/02 mục 7).
//
// Ràng buộc 6 của CLAUDE.md: không có khoá cấu hình nào bật hoặc tắt ghi mốc sổ cái. Gói này
// không khai báo khoá như vậy, và Load từ chối mọi struct cấu hình khai báo một khoá có tên
// mang nghĩa bật tắt ghi mốc, để service dùng gói không thêm được khoá đó.
//
// Thẻ struct:
//
//	env:"GDDD_PG_URL"      tên khoá (bắt buộc với trường lá)
//	default:"info"         giá trị mặc định
//	required:"true"        thiếu thì Load trả lỗi
//	secret:"true"          không in giá trị trong Describe
//	prefix:"GDDD_KAFKA_"   (trên trường struct lồng) tiền tố ghép vào khoá của các trường con
package config

import (
	"bufio"
	"errors"
	"fmt"
	"os"
	"reflect"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"time"
)

// ErrAnchoringToggle báo struct cấu hình khai báo khoá bật tắt ghi mốc.
var ErrAnchoringToggle = errors.New("cấu hình không được có khoá bật/tắt ghi mốc sổ cái (ràng buộc 6, CLAUDE.md)")

// anchoringTogglePattern bắt tên khoá về ghi mốc hoặc sổ cái kèm nghĩa bật, tắt, bỏ qua.
var anchoringTogglePattern = regexp.MustCompile(`(?i)(ANCHOR|LEDGER|HASH_?CHAIN|BESU|NDACHAIN).*(ENABLE|DISABLE|SKIP|BYPASS|TOGGLE|_OFF$|_ON$)|(ENABLE|DISABLE|SKIP|BYPASS|NO)_.*(ANCHOR|LEDGER|HASH_?CHAIN)`)

// Options cấu hình Load.
type Options struct {
	// Files là các tệp KEY=VALUE nạp theo thứ tự; tệp không tồn tại là lỗi.
	Files []string
	// LookupEnv thay os.LookupEnv khi kiểm thử.
	LookupEnv func(string) (string, bool)
}

// Load điền cfg (con trỏ tới struct) và kiểm toàn bộ khoá bắt buộc. Lỗi liệt kê mọi khoá
// thiếu hoặc sai một lần, để người vận hành sửa một lượt.
func Load(cfg any, opts Options) error {
	rv := reflect.ValueOf(cfg)
	if rv.Kind() != reflect.Pointer || rv.Elem().Kind() != reflect.Struct {
		return errors.New("config.Load cần con trỏ tới struct")
	}
	fields, err := collect(rv.Elem(), "")
	if err != nil {
		return err
	}
	fileValues := map[string]string{}
	for _, path := range opts.Files {
		vals, err := readFile(path)
		if err != nil {
			return err
		}
		for k, v := range vals {
			fileValues[k] = v
		}
	}
	lookup := opts.LookupEnv
	if lookup == nil {
		lookup = os.LookupEnv
	}
	var problems []string
	for _, f := range fields {
		raw, found := f.def, f.hasDef
		if v, ok := fileValues[f.key]; ok {
			raw, found = v, true
		}
		if v, ok := lookup(f.key); ok {
			raw, found = v, true
		}
		if !found || (f.required && strings.TrimSpace(raw) == "") {
			if f.required {
				problems = append(problems, fmt.Sprintf("%s: thiếu (bắt buộc)", f.key))
			}
			continue
		}
		if err := set(f.value, raw); err != nil {
			problems = append(problems, fmt.Sprintf("%s: %v", f.key, err))
		}
	}
	if len(problems) > 0 {
		sort.Strings(problems)
		return fmt.Errorf("cấu hình không hợp lệ:\n  %s", strings.Join(problems, "\n  "))
	}
	if v, ok := cfg.(interface{ Validate() error }); ok {
		if err := v.Validate(); err != nil {
			return fmt.Errorf("cấu hình không hợp lệ: %w", err)
		}
	}
	return nil
}

type field struct {
	key      string
	def      string
	hasDef   bool
	required bool
	secret   bool
	value    reflect.Value
}

func collect(v reflect.Value, prefix string) ([]field, error) {
	var out []field
	t := v.Type()
	for i := 0; i < t.NumField(); i++ {
		sf := t.Field(i)
		if !sf.IsExported() {
			continue
		}
		fv := v.Field(i)
		if sf.Type.Kind() == reflect.Struct && sf.Type != reflect.TypeOf(time.Duration(0)) {
			if _, leaf := sf.Tag.Lookup("env"); !leaf {
				sub, err := collect(fv, prefix+sf.Tag.Get("prefix"))
				if err != nil {
					return nil, err
				}
				out = append(out, sub...)
				continue
			}
		}
		name, ok := sf.Tag.Lookup("env")
		if !ok {
			continue
		}
		key := prefix + name
		if anchoringTogglePattern.MatchString(key) || (sf.Type.Kind() == reflect.Bool && isAnchoringKey(key)) {
			return nil, fmt.Errorf("%w: %s", ErrAnchoringToggle, key)
		}
		def, hasDef := sf.Tag.Lookup("default")
		out = append(out, field{
			key:      key,
			def:      def,
			hasDef:   hasDef,
			required: sf.Tag.Get("required") == "true",
			secret:   sf.Tag.Get("secret") == "true",
			value:    fv,
		})
	}
	return out, nil
}

func isAnchoringKey(key string) bool {
	k := strings.ToUpper(key)
	return strings.Contains(k, "ANCHOR") || strings.Contains(k, "LEDGER")
}

func set(v reflect.Value, raw string) error {
	raw = strings.TrimSpace(raw)
	if v.Type() == reflect.TypeOf(time.Duration(0)) {
		d, err := time.ParseDuration(raw)
		if err != nil {
			return fmt.Errorf("không phải khoảng thời gian (vd 30s, 5m): %q", raw)
		}
		v.SetInt(int64(d))
		return nil
	}
	switch v.Kind() {
	case reflect.String:
		v.SetString(raw)
	case reflect.Bool:
		b, err := strconv.ParseBool(raw)
		if err != nil {
			return fmt.Errorf("không phải true/false: %q", raw)
		}
		v.SetBool(b)
	case reflect.Int, reflect.Int32, reflect.Int64:
		n, err := strconv.ParseInt(raw, 10, v.Type().Bits())
		if err != nil {
			return fmt.Errorf("không phải số nguyên: %q", raw)
		}
		v.SetInt(n)
	case reflect.Uint, reflect.Uint32, reflect.Uint64:
		n, err := strconv.ParseUint(raw, 10, v.Type().Bits())
		if err != nil {
			return fmt.Errorf("không phải số nguyên không âm: %q", raw)
		}
		v.SetUint(n)
	case reflect.Slice:
		if v.Type().Elem().Kind() != reflect.String {
			return fmt.Errorf("kiểu %s chưa hỗ trợ", v.Type())
		}
		var items []string
		for _, p := range strings.Split(raw, ",") {
			if p = strings.TrimSpace(p); p != "" {
				items = append(items, p)
			}
		}
		v.Set(reflect.ValueOf(items))
	default:
		return fmt.Errorf("kiểu %s chưa hỗ trợ", v.Type())
	}
	return nil
}

// readFile đọc tệp KEY=VALUE: bỏ dòng trống và dòng bắt đầu bằng #, bỏ tiền tố "export ",
// bỏ một cặp nháy bao ngoài giá trị.
func readFile(path string) (map[string]string, error) {
	f, err := os.Open(path)
	if err != nil {
		return nil, fmt.Errorf("mở tệp cấu hình %s: %w", path, err)
	}
	defer func() { _ = f.Close() }()
	out := map[string]string{}
	sc := bufio.NewScanner(f)
	lineNo := 0
	for sc.Scan() {
		lineNo++
		line := strings.TrimSpace(sc.Text())
		if line == "" || strings.HasPrefix(line, "#") {
			continue
		}
		line = strings.TrimPrefix(line, "export ")
		k, v, ok := strings.Cut(line, "=")
		if !ok || strings.TrimSpace(k) == "" {
			return nil, fmt.Errorf("%s dòng %d: thiếu dấu '='", path, lineNo)
		}
		v = strings.TrimSpace(v)
		if len(v) >= 2 && (v[0] == '"' && v[len(v)-1] == '"' || v[0] == '\'' && v[len(v)-1] == '\'') {
			v = v[1 : len(v)-1]
		}
		out[strings.TrimSpace(k)] = v
	}
	if err := sc.Err(); err != nil {
		return nil, fmt.Errorf("đọc tệp cấu hình %s: %w", path, err)
	}
	return out, nil
}

// Describe liệt kê khoá và giá trị đã nạp để ghi nhật ký lúc khởi động; khoá secret in "***".
func Describe(cfg any) (map[string]string, error) {
	rv := reflect.ValueOf(cfg)
	if rv.Kind() == reflect.Pointer {
		rv = rv.Elem()
	}
	if rv.Kind() != reflect.Struct {
		return nil, errors.New("config.Describe cần struct")
	}
	fields, err := collect(rv, "")
	if err != nil {
		return nil, err
	}
	out := make(map[string]string, len(fields))
	for _, f := range fields {
		if f.secret {
			out[f.key] = "***"
			continue
		}
		out[f.key] = fmt.Sprint(f.value.Interface())
	}
	return out, nil
}
