package template

import (
	"errors"
	"strings"
	"testing"
	"time"
)

var t0 = time.Date(2026, 12, 1, 0, 0, 0, 0, time.UTC)

var allChannels = []string{"in_app", "zalo", "sms", "email"}

func ver(no int, status string, eff time.Time, body string) Version {
	return Version{Code: "case_state_changed", VersionNo: no, Status: status, Topic: "case_state", Channels: allChannels,
		EffectiveFrom: eff, Placeholders: []string{"case_code"}, Title: "Hồ sơ {{case_code}}", Body: body, ShortBody: "HS {{case_code}}"}
}

func versions() []Version {
	return []Version{
		ver(1, StatusPublished, t0, "Bản 1: {{case_code}}"),
		ver(2, StatusPublished, t0.Add(48*time.Hour), "Bản 2: {{case_code}}"),
		ver(3, StatusWithdrawn, t0.Add(72*time.Hour), "Bản 3: {{case_code}}"),
		ver(4, StatusDraft, time.Time{}, "Bản 4: {{case_code}}"),
	}
}

func TestPickVersioning(t *testing.T) {
	cases := []struct {
		name   string
		pinned int
		at     time.Time
		want   int
		err    error
	}{
		{"trước khi bản 2 hiệu lực dùng bản 1", 0, t0.Add(time.Hour), 1, nil},
		{"sau khi bản 2 hiệu lực dùng bản 2", 0, t0.Add(49 * time.Hour), 2, nil},
		{"bản 3 đã thu hồi và bản nháp 4 không được chọn", 0, t0.Add(100 * time.Hour), 2, nil},
		{"ghim bản 1 vẫn dùng được sau khi có bản 2", 1, t0.Add(100 * time.Hour), 1, nil},
		{"ghim bản đã thu hồi bị từ chối", 3, t0.Add(100 * time.Hour), 0, ErrVersionNotUsable},
		{"ghim bản nháp bị từ chối", 4, t0.Add(100 * time.Hour), 0, ErrVersionNotUsable},
		{"ghim bản chưa hiệu lực bị từ chối", 2, t0.Add(time.Hour), 0, ErrVersionNotUsable},
		{"ghim bản không có", 9, t0, 0, ErrUnknownTemplate},
		{"chưa bản nào hiệu lực", 0, t0.Add(-time.Hour), 0, ErrVersionNotUsable},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			v, err := Pick("case_state_changed", versions(), tc.pinned, tc.at)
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
	if _, err := Pick("khong_co", nil, 0, t0); !errors.Is(err, ErrUnknownTemplate) {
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
	inApp := v
	inApp.Channels = []string{"in_app"}
	noShort := v
	noShort.ShortBody = ""
	bad := []struct {
		name string
		v    Version
		ch   string
		vars map[string]string
		err  error
	}{
		{"thiếu biến", v, "email", map[string]string{}, ErrVariables},
		{"thừa biến", v, "email", map[string]string{"case_code": "x", "full_name": "Nguyễn Văn A"}, ErrVariables},
		{"giá trị rỗng", v, "email", map[string]string{"case_code": " "}, ErrVariables},
		{"chèn cú pháp mẫu", v, "email", map[string]string{"case_code": "{{x}}"}, ErrVariables},
		{"giá trị quá dài", v, "email", map[string]string{"case_code": strings.Repeat("a", MaxValueRunes+1)}, ErrVariables},
		{"số định danh", v, "email", map[string]string{"case_code": "092012345417"}, ErrPersonalDataValue},
		{"số điện thoại", v, "zalo", map[string]string{"case_code": "gọi 0912345678"}, ErrPersonalDataValue},
		{"thư điện tử", v, "sms", map[string]string{"case_code": "a@b.vn"}, ErrPersonalDataValue},
		{"kênh lạ", v, "fax", map[string]string{"case_code": "x"}, ErrUnknownChannel},
		{"kênh ngoài channels của mẫu", inApp, "sms", map[string]string{"case_code": "x"}, ErrChannelNotAllowed},
		{"sms mà không có short_body", noShort, "sms", map[string]string{"case_code": "x"}, ErrVersionNotUsable},
	}
	for _, tc := range bad {
		t.Run(tc.name, func(t *testing.T) {
			if _, err := tc.v.Render(tc.ch, tc.vars); !errors.Is(err, tc.err) {
				t.Fatalf("muốn %v, được %v", tc.err, err)
			}
		})
	}
}

func TestValidateContent(t *testing.T) {
	good := ver(1, StatusDraft, time.Time{}, "{{case_code}}")
	if err := ValidateContent(good, allChannels); err != nil {
		t.Fatal(err)
	}
	mutations := map[string]func(*Version){
		"biến chưa khai":          func(v *Version) { v.Body = "{{case_code}} {{full_name}}" },
		"biến khai mà không dùng": func(v *Version) { v.Placeholders = []string{"case_code", "x"} },
		"biến khai hai lần":       func(v *Version) { v.Placeholders = []string{"case_code", "case_code"} },
		"tên biến sai":            func(v *Version) { v.Placeholders = []string{"Case"} },
		"cú pháp sai":             func(v *Version) { v.Body = "{{case_code}} {{ Hoa }}" },
		"thiếu title":             func(v *Version) { v.Title = " " },
		"thiếu short_body":        func(v *Version) { v.ShortBody = "" },
	}
	for name, mut := range mutations {
		t.Run(name, func(t *testing.T) {
			v := good
			mut(&v)
			if err := ValidateContent(v, allChannels); !errors.Is(err, ErrInvalidDraftFields) {
				t.Fatalf("phải lỗi: %v", err)
			}
		})
	}
	noShort := good
	noShort.ShortBody = ""
	if err := ValidateContent(noShort, []string{"in_app", "email"}); err != nil {
		t.Fatalf("mẫu không có sms, zalo không cần short_body: %v", err)
	}
}

func TestSeeds(t *testing.T) {
	seeds, err := Seeds()
	if err != nil {
		t.Fatal(err)
	}
	var codes []string
	for _, s := range seeds {
		codes = append(codes, s.Code)
		if s.Version().Status != StatusDraft || s.Version().VersionNo != 1 {
			t.Fatalf("mẫu khởi tạo chỉ là bản nháp v1: %+v", s.Version())
		}
	}
	if strings.Join(codes, ",") != "case_rejected,case_state_changed,officer_session_revoked,supplement_requested" {
		t.Fatalf("danh sách mẫu khởi tạo: %v", codes)
	}
	bad := seeds[0]
	bad.SampleData = map[string]string{"case_code": "0912345678", "legal_basis": "x", "appeal_deadline": "y"}
	if err := bad.Validate(); !errors.Is(err, ErrInvalidDraftFields) {
		t.Fatalf("dữ liệu mẫu chứa số điện thoại phải lỗi: %v", err)
	}
	bad = seeds[0]
	bad.Topic = "security"
	if err := bad.Validate(); err == nil {
		t.Fatal("topic ngoài chk_nt_topic phải lỗi")
	}
}
