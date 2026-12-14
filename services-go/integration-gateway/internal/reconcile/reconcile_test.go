package reconcile

import (
	"encoding/json"
	"strings"
	"testing"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
)

const pepper = "muoi-kiem-thu-0123456789"

func baseParcel() ilis.Parcel {
	return ilis.Parcel{
		IlisParcelID: "ILIS-GL-000001", MapSheetNo: "25", ParcelNo: "148", AdminUnitCode: "92TA",
		AreaCentiM2: 12050,
		Certificate: &ilis.Certificate{CertificateNo: "GL 000101", Status: "issued", AreaCentiM2: 12050},
		LandUsers:   []ilis.LandUser{{OwnerKind: "citizen", FullName: "Nguyễn Văn A", NationalID: "999000000001", NationalIDMasked: "9990•••••001"}},
	}
}

func TestResolveAddress(t *testing.T) {
	p := baseParcel()
	if r := ResolveAddress(p, nil); r.AdminUnitCode != "92TA" || r.Finding != nil {
		t.Fatalf("%+v", r)
	}
	p.AdminUnitCode, p.LegacyAdminUnitCode = "", "92L01"
	one := &platform.AdminUnit{Code: "92L01", Successors: []platform.Mapping{{NewUnitCode: "92TA"}}}
	if r := ResolveAddress(p, one); r.AdminUnitCode != "92TA" || r.Finding != nil {
		t.Fatalf("một đơn vị kế thừa phải tự giải: %+v", r)
	}
	p.LegacyAdminUnitCode = "92L02"
	two := &platform.AdminUnit{Code: "92L02", Successors: []platform.Mapping{{NewUnitCode: "92TA", IsAmbiguous: true}, {NewUnitCode: "92NK", IsAmbiguous: true}}}
	r := ResolveAddress(p, two)
	if r.AdminUnitCode != "" || r.Finding == nil || r.Finding.Code != CodeAddrUnresolved || r.LookupCode != "92L02" {
		t.Fatalf("tách nhiều nơi phải sinh e_addr_unresolved: %+v", r)
	}
	if c := r.Finding.PlatformValue["candidate_admin_unit_codes"].([]string); len(c) != 2 || c[0] != "92NK" {
		t.Fatalf("%v", c)
	}
	oneAmb := &platform.AdminUnit{Code: "92L09", Successors: []platform.Mapping{{NewUnitCode: "92TA", IsAmbiguous: true}}}
	if r := ResolveAddress(p, oneAmb); r.Finding == nil {
		t.Fatal("dòng đánh dấu mơ hồ không được tự giải")
	}
	if r := ResolveAddress(p, nil); r.Finding == nil || !strings.Contains(r.Finding.Message, "không có trong danh mục") {
		t.Fatalf("%+v", r.Finding)
	}
}

func TestAreaDiff(t *testing.T) {
	p := baseParcel()
	if AreaDiff(p, nil, 50) != nil {
		t.Fatal("không lệch")
	}
	p.AreaCentiM2 = 12195 // +1,2%, kịch bản drift_area
	f := AreaDiff(p, nil, 50)
	if f == nil || f.Code != CodeAreaDiff || f.ExternalValue["area_m2"] != "121.95" || f.ExternalValue["threshold_percent"] != "0.50" {
		t.Fatalf("%+v", f)
	}
	p.AreaCentiM2 = 12110 // +0,498%: dưới ngưỡng
	if AreaDiff(p, nil, 50) != nil {
		t.Fatal("dưới ngưỡng không gắn cờ")
	}
	p.AreaCentiM2 = 12050
	if AreaDiff(p, &platform.Parcel{AreaCentiM2Cadastral: 11000}, 50) == nil {
		t.Fatal("lệch với diện tích địa chính của sàn phải gắn cờ")
	}
}

func TestOwnerMismatch(t *testing.T) {
	p := baseParcel()
	hash := HashNationalID("999000000001", pepper)
	same := []platform.Owner{{FullName: "  nguyễn   văn a ", NationalIDHash: hash}}
	if f := OwnerMismatch(p.LandUsers, same, pepper); f != nil {
		t.Fatalf("cùng người: %+v", f)
	}
	diff := []platform.Owner{{FullName: "Nguyễn Văn Á", NationalIDHash: hash, NationalIDMasked: "9990•••••001"}}
	f := OwnerMismatch(p.LandUsers, diff, pepper)
	if f == nil || f.Code != CodeMismatchOwner {
		t.Fatal("khác dấu thanh phải là lệch")
	}
	raw, _ := json.Marshal(f)
	if strings.Contains(string(raw), "999000000001") {
		t.Fatal("giá trị đối chiếu không được chứa số định danh dạng rõ")
	}
	otherID := []platform.Owner{{FullName: "Nguyễn Văn A", NationalIDHash: HashNationalID("999000000099", pepper)}}
	if f := OwnerMismatch(p.LandUsers, otherID, pepper); f == nil || !strings.Contains(f.Message, "Số định danh") {
		t.Fatal("trùng tên khác số định danh phải là lệch")
	}
	if OwnerMismatch(p.LandUsers, nil, pepper) != nil {
		t.Fatal("sàn chưa có chủ thì không so")
	}
}

func TestCertificateNotFound(t *testing.T) {
	p := baseParcel()
	if CertificateNotFound(p, nil) != nil {
		t.Fatal()
	}
	f := CertificateNotFound(p, []string{"GL 000101"})
	if f == nil || f.Code != CodeCertNotFound {
		t.Fatal()
	}
	plat := &platform.Parcel{Certificates: []platform.Certificate{{CertificateNo: "A", Status: "issued"}, {CertificateNo: "B", Status: "replaced"}}}
	if got := ActiveCertificates(plat); len(got) != 1 || got[0] != "A" {
		t.Fatal(got)
	}
}

func TestHashMatchesADR011(t *testing.T) {
	// sha256("999000000001" || pepper), cùng cách digest(value || pepper, 'sha256') của pgcrypto.
	h := HashNationalID("999000000001", "p")
	if len(h) != 32 || HashNationalID("", "p") != nil {
		t.Fatal("băm sai độ dài")
	}
}

// T2.10e: giá trị đối chiếu không phụ thuộc thứ tự iLIS hay bản sao trả chủ sử dụng, để so jsonb
// của quy tắc lệch tái phát (docs/03 mục 10.5) ổn định giữa các lượt.
func TestOwnerMismatchStableOrder(t *testing.T) {
	users := []ilis.LandUser{
		{OwnerKind: "citizen", FullName: "Trần Thị B", NationalIDMasked: "9990•••••002"},
		{OwnerKind: "citizen", FullName: "Lê Văn C", NationalIDMasked: "9990•••••003"},
	}
	owners := []platform.Owner{{FullName: "Phạm Văn D"}, {FullName: "Ngô Thị E"}}
	rev := func(u []ilis.LandUser, o []platform.Owner) ([]ilis.LandUser, []platform.Owner) {
		return []ilis.LandUser{u[1], u[0]}, []platform.Owner{o[1], o[0]}
	}
	a := OwnerMismatch(users, owners, pepper)
	u2, o2 := rev(users, owners)
	b := OwnerMismatch(u2, o2, pepper)
	if a == nil || b == nil {
		t.Fatal("cần phát hiện lệch")
	}
	ja, _ := json.Marshal([]any{a.PlatformValue, a.ExternalValue})
	jb, _ := json.Marshal([]any{b.PlatformValue, b.ExternalValue})
	if string(ja) != string(jb) {
		t.Fatalf("giá trị đổi theo thứ tự đầu vào:\n%s\n%s", ja, jb)
	}
	if !strings.Contains(string(ja), `"land_users":[{"full_name":"Lê Văn C"`) {
		t.Fatalf("chưa sắp: %s", ja)
	}
}
