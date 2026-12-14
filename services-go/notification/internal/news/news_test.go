package news

import (
	"strings"
	"testing"
)

func TestSlugFromTitle(t *testing.T) {
	cases := []struct{ in, want string }{
		{"Hướng dẫn nộp hồ sơ chuyển nhượng (dữ liệu giả lập)", "huong-dan-nop-ho-so-chuyen-nhuong-du-lieu-gia-lap"},
		{"  Đăng ký đất đai — phường Ninh Kiều  ", "dang-ky-dat-dai-phuong-ninh-kieu"},
		{"Thông báo số 12/2026", "thong-bao-so-12-2026"},
		{"!!!", ""},
	}
	for _, c := range cases {
		if got := SlugFromTitle(c.in); got != c.want {
			t.Errorf("SlugFromTitle(%q) = %q, muốn %q", c.in, got, c.want)
		}
		if got := SlugFromTitle(c.in); got != "" && !ValidSlug(got) {
			t.Errorf("slug dựng ra không hợp lệ: %q", got)
		}
	}
	long := SlugFromTitle(strings.Repeat("ab ", 200))
	if len(long) > MaxSlugLen || !ValidSlug(long) {
		t.Fatalf("slug dài phải cắt gọn và hợp lệ: %d %q", len(long), long)
	}
}

func TestValidSlugAndCategory(t *testing.T) {
	for _, s := range []string{"a", "tin-1", "huong-dan-2026"} {
		if !ValidSlug(s) {
			t.Errorf("%q phải hợp lệ", s)
		}
	}
	for _, s := range []string{"", "-a", "a-", "a--b", "Hoa", "có-dấu", "a_b", strings.Repeat("a", MaxSlugLen+1)} {
		if ValidSlug(s) {
			t.Errorf("%q phải không hợp lệ", s)
		}
	}
	if !ValidCategory("price_notice") || ValidCategory("auction") || ValidCategory("") {
		t.Fatal("ValidCategory theo enum news_category")
	}
}

func TestContentValidate(t *testing.T) {
	ok := Content{Title: "Tiêu đề", Summary: "Tóm tắt", Body: "Toàn văn"}
	if err := ok.Validate(); err != nil {
		t.Fatal(err)
	}
	cases := []struct {
		c     Content
		field string
	}{
		{Content{Title: " ", Summary: "s", Body: "b"}, "title"},
		{Content{Title: "t", Summary: "", Body: "b"}, "summary"},
		{Content{Title: "t", Summary: "s", Body: "a\x00b"}, "body"},
		{Content{Title: strings.Repeat("ạ", MaxTitleRunes+1), Summary: "s", Body: "b"}, "title"},
		{Content{Title: "t", Summary: strings.Repeat("x", MaxSummaryRunes+1), Body: "b"}, "summary"},
	}
	for _, c := range cases {
		err := c.c.Validate()
		fe, isFE := err.(*FieldError)
		if !isFE || fe.Field != c.field || !IsFieldError(err) {
			t.Errorf("%+v: muốn lỗi trường %s, có %v", c.c, c.field, err)
		}
	}
	if err := ValidateReason("  "); err == nil {
		t.Fatal("lý do thu hồi rỗng phải lỗi")
	}
	if err := ValidateReason("Văn bản đã được thay thế"); err != nil {
		t.Fatal(err)
	}
}

func TestValidateAttachmentKeys(t *testing.T) {
	if err := ValidateAttachmentKeys([]string{"doc/a.pdf", "doc/b.pdf"}); err != nil {
		t.Fatal(err)
	}
	if err := ValidateAttachmentKeys(nil); err != nil {
		t.Fatal(err)
	}
	many := make([]string, MaxAttachmentKeys+1)
	for i := range many {
		many[i] = string(rune('a'+i%26)) + strings.Repeat("x", i)
	}
	for name, keys := range map[string][]string{"rỗng": {""}, "khoảng trắng": {" a"}, "trùng": {"a", "a"},
		"ký tự điều khiển": {"a\nb"}, "quá dài": {strings.Repeat("k", MaxAttachmentKeyLen+1)}, "quá nhiều": many} {
		if err := ValidateAttachmentKeys(keys); !IsFieldError(err) {
			t.Errorf("%s: phải lỗi trường, được %v", name, err)
		}
	}
}
