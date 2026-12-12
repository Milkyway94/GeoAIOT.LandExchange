package template

import (
	"errors"
	"os"
	"strings"
	"testing"
	"time"
)

var t0 = time.Date(2026, 12, 1, 0, 0, 0, 0, time.UTC)

func ver(no int, status string, eff time.Time, body string) Version {
	return Version{Code: "case_state_changed", VersionNo: no, Status: status, Topic: "case_state", EffectiveFrom: eff,
		Placeholders: []string{"case_code"}, Title: "Hồ sơ {{case_code}}", Body: body, ShortBody: "HS {{case_code}}"}
}

func testRegistry(t *testing.T) *Registry {
	t.Helper()
	r, err := NewRegistry([]Version{
		ver(1, StatusPublished, t0, "Bản 1: {{case_code}}"),
		ver(2, StatusPublished, t0.Add(48*time.Hour), "Bản 2: {{case_code}}"),
		ver(3, StatusWithdrawn, t0.Add(72*time.Hour), "Bản 3: {{case_code}}"),
	})
	if err != nil {
		t.Fatal(err)
	}
	return r
}

func TestResolveVersioning(t *testing.T) {
	r := testRegistry(t)
	cases := []struct {
		name   string
		pinned int
		at     time.Time
		want   int
		err    error
	}{
		{"trước khi bản 2 hiệu lực dùng bản 1", 0, t0.Add(time.Hour), 1, nil},
		{"sau khi bản 2 hiệu lực dùng bản 2", 0, t0.Add(49 * time.Hour), 2, nil},
		{"bản 3 đã thu hồi không được chọn", 0, t0.Add(100 * time.Hour), 2, nil},
		{"ghim bản 1 vẫn dùng được sau khi có bản 2", 1, t0.Add(100 * time.Hour), 1, nil},
		{"ghim bản đã thu hồi bị từ chối", 3, t0.Add(100 * time.Hour), 0, ErrVersionNotUsable},
		{"ghim bản chưa hiệu lực bị từ chối", 2, t0.Add(time.Hour), 0, ErrVersionNotUsable},
		{"ghim bản không có", 9, t0, 0, ErrUnknownTemplate},
		{"chưa bản nào hiệu lực", 0, t0.Add(-time.Hour), 0, ErrVersionNotUsable},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			v, err := r.Resolve("case_state_changed", tc.pinned, tc.at)
			if tc.err != nil {
				if !errors.Is(err, tc.err) {
					t.Fatalf("muốn %v, được %v", tc.err, err)
				}
				return
			}
			if err != nil || v.VersionNo != tc.want {
				t.Fatalf("muốn v%d, được v%d (%v)", tc.want, v.VersionNo, err)
			}
		})
	}
	if _, err := r.Resolve("khong_co", 0, t0); !errors.Is(err, ErrUnknownTemplate) {
		t.Fatalf("mẫu không có: %v", err)
	}
}

func TestRenderByChannelAndVariables(t *testing.T) {
	v := ver(1, StatusPublished, t0, "Bản 1: {{case_code}}")
	got, err := v.Render("in_app", map[string]string{"case_code": "HS-2026-000123"})
	if err != nil || got.Body != "Bản 1: HS-2026-000123" || got.Title != "Hồ sơ HS-2026-000123" {
		t.Fatalf("in_app: %+v %v", got, err)
	}
	got, _ = v.Render("sms", map[string]string{"case_code": "HS-1"})
	if got.Body != "HS HS-1" {
		t.Fatalf("sms phải dùng short_body: %q", got.Body)
	}
	bad := []struct {
		name string
		ch   string
		vars map[string]string
		err  error
	}{
		{"thiếu biến", "email", map[string]string{}, ErrVariables},
		{"thừa biến", "email", map[string]string{"case_code": "x", "full_name": "Nguyễn Văn A"}, ErrVariables},
		{"giá trị rỗng", "email", map[string]string{"case_code": " "}, ErrVariables},
		{"chèn cú pháp mẫu", "email", map[string]string{"case_code": "{{x}}"}, ErrVariables},
		{"giá trị quá dài", "email", map[string]string{"case_code": strings.Repeat("a", MaxValueRunes+1)}, ErrVariables},
		{"số định danh", "email", map[string]string{"case_code": "092012345417"}, ErrPersonalDataValue},
		{"số điện thoại", "zalo", map[string]string{"case_code": "gọi 0912345678"}, ErrPersonalDataValue},
		{"thư điện tử", "sms", map[string]string{"case_code": "a@b.vn"}, ErrPersonalDataValue},
		{"kênh lạ", "fax", map[string]string{"case_code": "x"}, ErrUnknownChannel},
	}
	for _, tc := range bad {
		t.Run(tc.name, func(t *testing.T) {
			if _, err := v.Render(tc.ch, tc.vars); !errors.Is(err, tc.err) {
				t.Fatalf("muốn %v, được %v", tc.err, err)
			}
		})
	}
}

func TestNewRegistryRejectsBadVersions(t *testing.T) {
	good := ver(1, StatusPublished, t0, "{{case_code}}")
	mutations := map[string]func(*Version){
		"bản nháp":                func(v *Version) { v.Status = "draft" },
		"topic lạ":                func(v *Version) { v.Topic = "khac" },
		"biến chưa khai":          func(v *Version) { v.Body = "{{case_code}} {{full_name}}" },
		"biến khai mà không dùng": func(v *Version) { v.Placeholders = []string{"case_code", "x"} },
		"thiếu effective_from":    func(v *Version) { v.EffectiveFrom = time.Time{} },
		"thiếu short_body":        func(v *Version) { v.ShortBody = "" },
	}
	for name, mut := range mutations {
		t.Run(name, func(t *testing.T) {
			v := good
			mut(&v)
			if _, err := NewRegistry([]Version{v}); err == nil {
				t.Fatal("phải lỗi")
			}
		})
	}
	if _, err := NewRegistry([]Version{good, good}); err == nil {
		t.Fatal("trùng phiên bản phải lỗi")
	}
}

func TestBuiltinCatalogMatchesLock(t *testing.T) {
	if os.Getenv("GDDD_PRINT_TEMPLATE_LOCK") == "1" {
		versions, err := loadVersions()
		if err != nil {
			t.Fatal(err)
		}
		reg, err := NewRegistry(versions)
		if err != nil {
			t.Fatal(err)
		}
		t.Log("\n" + LockLines(reg))
	}
	reg, err := Builtin()
	if err != nil {
		t.Fatal(err)
	}
	for _, code := range []string{"case_state_changed", "supplement_requested", "case_rejected"} {
		if _, err := reg.Resolve(code, 0, time.Date(2026, 12, 13, 0, 0, 0, 0, time.UTC)); err != nil {
			t.Errorf("thiếu mẫu %s: %v", code, err)
		}
	}
}

func TestVerifyLockDetectsEditAndDeletion(t *testing.T) {
	r := testRegistry(t)
	lock, err := ParseLock([]byte(LockLines(r)))
	if err != nil {
		t.Fatal(err)
	}
	if err := VerifyLock(r, lock); err != nil {
		t.Fatalf("khoá khớp phải đạt: %v", err)
	}
	// Sửa tại chỗ nội dung bản 1 đã khoá.
	edited, _ := NewRegistry([]Version{
		ver(1, StatusPublished, t0, "Bản 1 đã sửa: {{case_code}}"),
		ver(2, StatusPublished, t0.Add(48*time.Hour), "Bản 2: {{case_code}}"),
		ver(3, StatusWithdrawn, t0.Add(72*time.Hour), "Bản 3: {{case_code}}"),
	})
	if err := VerifyLock(edited, lock); err == nil || !strings.Contains(err.Error(), "case_state_changed@v1 đã bị sửa") {
		t.Fatalf("sửa tại chỗ phải bị phát hiện: %v", err)
	}
	// Xoá bản 3.
	deleted, _ := NewRegistry([]Version{
		ver(1, StatusPublished, t0, "Bản 1: {{case_code}}"),
		ver(2, StatusPublished, t0.Add(48*time.Hour), "Bản 2: {{case_code}}"),
	})
	if err := VerifyLock(deleted, lock); err == nil || !strings.Contains(err.Error(), "case_state_changed@v3") {
		t.Fatalf("xoá phiên bản phải bị phát hiện: %v", err)
	}
	// Thu hồi (đổi trạng thái) không đổi băm nội dung.
	withdrawn := ver(1, StatusWithdrawn, t0, "Bản 1: {{case_code}}")
	if withdrawn.Hash() != ver(1, StatusPublished, t0, "Bản 1: {{case_code}}").Hash() {
		t.Fatal("thu hồi không được đổi băm nội dung")
	}
	if _, err := ParseLock([]byte("a@v1 ngan")); err == nil {
		t.Fatal("dòng khoá sai dạng phải lỗi")
	}
}
