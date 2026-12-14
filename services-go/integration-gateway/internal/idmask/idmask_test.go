package idmask

import "testing"

func TestNationalID(t *testing.T) {
	if got := NationalID("092012345417"); got == nil || *got != "0920•••••417" {
		t.Fatalf("được %v", got)
	}
	if NationalIDOrEmpty("999******001") != "" || NationalIDOrEmpty("") != "" {
		t.Fatal("chuỗi đã che kiểu khác hoặc rỗng thì không dựng dạng che")
	}
	if NationalIDOrEmpty("1234567") != "•••••••" {
		t.Fatal("không quá 7 chữ số thì che toàn bộ")
	}
}
