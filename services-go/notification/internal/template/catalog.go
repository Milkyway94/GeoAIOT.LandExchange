package template

import (
	"bufio"
	"bytes"
	"embed"
	"encoding/json"
	"fmt"
	"path"
	"sort"
	"strings"
)

// Danh mục mẫu dựng sẵn: mỗi tệp catalog/<code>.v<N>.json là một phiên bản.
//
// CẦN CHỐT: T2.4-TEMPLATE-CONTENT — nội dung các mẫu là đề xuất của task T2.4, chờ Văn phòng
// Đăng ký đất đai duyệt câu chữ. Sửa câu chữ là thêm tệp phiên bản mới, không sửa tệp cũ.
//
//go:embed catalog/*.json catalog/versions.lock
var catalogFS embed.FS

// LockFile là đường dẫn tệp khoá trong catalogFS.
const LockFile = "catalog/versions.lock"

// Builtin đọc danh mục dựng sẵn và kiểm khoá: phiên bản nào đã khoá mà nội dung đổi hay bị xoá
// thì lỗi, service không khởi động (phiên bản đã phát hành không sửa tại chỗ).
func Builtin() (*Registry, error) {
	versions, err := loadVersions()
	if err != nil {
		return nil, err
	}
	reg, err := NewRegistry(versions)
	if err != nil {
		return nil, err
	}
	lock, err := ReadLock()
	if err != nil {
		return nil, err
	}
	if err := VerifyLock(reg, lock); err != nil {
		return nil, err
	}
	return reg, nil
}

func loadVersions() ([]Version, error) {
	entries, err := catalogFS.ReadDir("catalog")
	if err != nil {
		return nil, fmt.Errorf("đọc danh mục mẫu: %w", err)
	}
	var out []Version
	for _, e := range entries {
		if path.Ext(e.Name()) != ".json" {
			continue
		}
		raw, err := catalogFS.ReadFile("catalog/" + e.Name())
		if err != nil {
			return nil, err
		}
		var v Version
		dec := json.NewDecoder(bytes.NewReader(raw))
		dec.DisallowUnknownFields()
		if err := dec.Decode(&v); err != nil {
			return nil, fmt.Errorf("đọc mẫu %s: %w", e.Name(), err)
		}
		if want := fmt.Sprintf("%s.v%d.json", v.Code, v.VersionNo); want != e.Name() {
			return nil, fmt.Errorf("tệp %s phải tên %s", e.Name(), want)
		}
		out = append(out, v)
	}
	return out, nil
}

// ReadLock đọc versions.lock: mỗi dòng "<code>@v<N> <sha256>".
func ReadLock() (map[string]string, error) {
	raw, err := catalogFS.ReadFile(LockFile)
	if err != nil {
		return nil, fmt.Errorf("đọc %s: %w", LockFile, err)
	}
	return ParseLock(raw)
}

// ParseLock phân tích nội dung tệp khoá.
func ParseLock(raw []byte) (map[string]string, error) {
	out := map[string]string{}
	sc := bufio.NewScanner(bytes.NewReader(raw))
	for n := 1; sc.Scan(); n++ {
		line := strings.TrimSpace(sc.Text())
		if line == "" || strings.HasPrefix(line, "#") {
			continue
		}
		f := strings.Fields(line)
		if len(f) != 2 || len(f[1]) != 64 {
			return nil, fmt.Errorf("%s dòng %d sai dạng", LockFile, n)
		}
		out[f[0]] = f[1]
	}
	return out, sc.Err()
}

// VerifyLock đối chiếu danh mục với tệp khoá: mọi phiên bản phải có trong khoá với đúng băm,
// mọi dòng khoá phải còn phiên bản tương ứng.
func VerifyLock(reg *Registry, lock map[string]string) error {
	var problems []string
	present := map[string]bool{}
	for _, v := range reg.Versions() {
		present[v.Key()] = true
		want, ok := lock[v.Key()]
		switch {
		case !ok:
			problems = append(problems, v.Key()+" chưa có trong versions.lock")
		case want != v.Hash():
			problems = append(problems, v.Key()+" đã bị sửa nội dung sau khi khoá; thêm phiên bản mới thay vì sửa")
		}
	}
	for key := range lock {
		if !present[key] {
			problems = append(problems, key+" có trong versions.lock nhưng tệp phiên bản đã bị xoá")
		}
	}
	if len(problems) > 0 {
		sort.Strings(problems)
		return fmt.Errorf("khoá mẫu thông báo không khớp: %s", strings.Join(problems, "; "))
	}
	return nil
}

// LockLines sinh nội dung tệp khoá cho danh mục (dùng khi thêm phiên bản mới).
func LockLines(reg *Registry) string {
	var b strings.Builder
	b.WriteString("# Băm SHA-256 nội dung từng phiên bản mẫu thông báo. Chỉ THÊM dòng, không sửa, không xoá.\n")
	for _, v := range reg.Versions() {
		fmt.Fprintf(&b, "%s %s\n", v.Key(), v.Hash())
	}
	return b.String()
}
