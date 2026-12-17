package template

import (
	"errors"
	"strings"
	"testing"
)

func TestDeploymentValuesNeutralWhenUnset(t *testing.T) {
	got := Deployment{}.Values()
	want := map[string]string{
		VarPlatformName:       "Sàn giao dịch đất đai",
		VarPlatformShortName:  "Sàn GDĐĐ",
		VarRegistryOfficeName: "Văn phòng Đăng ký đất đai",
		VarSupportHotline:     "tổng đài hỗ trợ của Văn phòng Đăng ký đất đai",
	}
	for k, v := range want {
		if got[k] != v {
			t.Errorf("%s = %q, muốn %q", k, got[k], v)
		}
	}
}

func TestDeploymentValuesFromConfig(t *testing.T) {
	d := Deployment{LocalityName: " tỉnh Thử Nghiệm ", RegistryOfficeName: "Văn phòng Đăng ký đất đai tỉnh Thử Nghiệm",
		SupportHotline: "1900 0000 (giả lập)"}
	got := d.Values()
	if got[VarPlatformName] != "Sàn giao dịch đất đai tỉnh Thử Nghiệm" || got[VarPlatformShortName] != "Sàn GDĐĐ tỉnh Thử Nghiệm" {
		t.Fatalf("tên sàn = %q / %q", got[VarPlatformName], got[VarPlatformShortName])
	}
	d.LocalityShortName = "Thử Nghiệm"
	if got := d.Values()[VarPlatformShortName]; got != "Sàn GDĐĐ Thử Nghiệm" {
		t.Fatalf("tên ngắn = %q", got)
	}
	if got := (Deployment{LocalityName: "tỉnh Thử Nghiệm"}).Values()[VarRegistryOfficeName]; got != "Văn phòng Đăng ký đất đai tỉnh Thử Nghiệm" {
		t.Fatalf("văn phòng ghép tên địa phương = %q", got)
	}
	if got[VarRegistryOfficeName] != d.RegistryOfficeName || got[VarSupportHotline] != d.SupportHotline {
		t.Fatalf("giá trị = %v", got)
	}
}

func TestDeploymentValidate(t *testing.T) {
	if err := (Deployment{LocalityName: "tỉnh Thử Nghiệm"}).Validate(); err != nil {
		t.Fatal(err)
	}
	for _, d := range []Deployment{
		{LocalityName: "{{case_code}}"},
		{SupportHotline: "1900\n0000"},
		{RegistryOfficeName: strings.Repeat("a", MaxDeploymentValueRunes+1)},
	} {
		if err := d.Validate(); !errors.Is(err, ErrDeploymentValue) {
			t.Errorf("Validate(%+v) = %v, muốn ErrDeploymentValue", d, err)
		}
	}
}

func deploymentVersion() Version {
	return Version{Code: "x", VersionNo: 2, Status: StatusPublished, Channels: []string{"in_app", "sms"},
		Placeholders: []string{"case_code", VarPlatformName, VarPlatformShortName},
		Title:        "Hồ sơ {{case_code}}", Body: "Hồ sơ {{case_code}} trên {{platform_name}}.",
		ShortBody: "{{platform_short_name}}: hồ sơ {{case_code}}."}
}

func TestRenderFillsDeploymentPlaceholders(t *testing.T) {
	v := deploymentVersion()
	d := Deployment{LocalityName: "tỉnh Thử Nghiệm"}
	got, err := v.Render("in_app", map[string]string{"case_code": "HS-1"}, d)
	if err != nil || got.Body != "Hồ sơ HS-1 trên Sàn giao dịch đất đai tỉnh Thử Nghiệm." {
		t.Fatalf("Render = %+v, %v", got, err)
	}
	got, err = v.Render("sms", map[string]string{"case_code": "HS-1"}, Deployment{})
	if err != nil || got.Body != "Sàn GDĐĐ: hồ sơ HS-1." {
		t.Fatalf("Render trung tính = %+v, %v", got, err)
	}
}

func TestRenderRejectsCallerDeploymentPlaceholder(t *testing.T) {
	v := deploymentVersion()
	_, err := v.Render("in_app", map[string]string{"case_code": "HS-1", VarPlatformName: "Sàn khác"}, Deployment{})
	if !errors.Is(err, ErrVariables) {
		t.Fatalf("err = %v, muốn ErrVariables", err)
	}
}

func TestPreviewChannelUsesDeploymentOverSample(t *testing.T) {
	v := deploymentVersion()
	_, body, missing := v.PreviewChannel("in_app", map[string]string{"case_code": "HS-1", VarPlatformName: "Sàn khác"},
		Deployment{LocalityName: "tỉnh Thử Nghiệm"})
	if len(missing) != 0 || body != "Hồ sơ HS-1 trên Sàn giao dịch đất đai tỉnh Thử Nghiệm." {
		t.Fatalf("body = %q, missing = %v", body, missing)
	}
}

// Mẫu khởi tạo không viết cứng tên địa phương: dựng với hai bản triển khai khác nhau thì mỗi bản chỉ thấy tên của mình.
func TestSeedsTakeLocalityFromDeployment(t *testing.T) {
	seeds, err := Seeds()
	if err != nil {
		t.Fatal(err)
	}
	a := Deployment{LocalityName: "tỉnh Thử Nghiệm A", RegistryOfficeName: "Văn phòng A"}
	b := Deployment{LocalityName: "tỉnh Thử Nghiệm B", RegistryOfficeName: "Văn phòng B"}
	usesDeployment := 0
	for _, s := range seeds {
		ta, ba, sa, err := s.Version().Preview(s.SampleData, a)
		if err != nil {
			t.Fatal(err)
		}
		tb, bb, sb, err := s.Version().Preview(s.SampleData, b)
		if err != nil {
			t.Fatal(err)
		}
		textA, textB := ta+ba+sa, tb+bb+sb
		if strings.Contains(textA, "Thử Nghiệm B") || strings.Contains(textB, "Thử Nghiệm A") {
			t.Errorf("%s lẫn địa phương: %q / %q", s.Code, textA, textB)
		}
		if textA != textB {
			usesDeployment++
		}
		for _, p := range s.Placeholders {
			if _, ok := s.SampleData[p]; IsDeploymentPlaceholder(p) && ok {
				t.Errorf("%s: sample_data không được mang biến của bản triển khai %s", s.Code, p)
			}
		}
	}
	if usesDeployment == 0 {
		t.Fatal("không mẫu khởi tạo nào dùng biến của bản triển khai")
	}
}
