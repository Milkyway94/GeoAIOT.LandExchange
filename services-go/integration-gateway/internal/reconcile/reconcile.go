// Package reconcile so khớp ảnh dữ liệu iLIS với bản sao của sàn và trả các phát hiện lệch
// (nhóm data_conflict, docs/05 mục 5.9, 5.10). Gói chỉ phát hiện và mô tả: không sửa dữ
// liệu, không tự hoà giải, không chọn bên nào đúng (docs/05 mục 5.11; CLAUDE.md ràng buộc 3).
package reconcile

import (
	"crypto/sha256"
	"crypto/subtle"
	"sort"
	"strings"

	"golang.org/x/text/unicode/norm"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
)

// Mã lỗi lấy đúng enum sync_error_code (db/common V001). e_treasury_ref thuộc đầu nối
// treasury, không sinh ở đầu nối iLIS.
const (
	CodeMismatchOwner  = "e_mismatch_owner"
	CodeAreaDiff       = "e_area_diff"
	CodeAddrUnresolved = "e_addr_unresolved"
	CodeCertNotFound   = "e_cert_not_found"
)

// Finding là một phát hiện lệch, ứng với một dòng sync_error_queue. PlatformValue và
// ExternalValue là dữ liệu đối chiếu cho cán bộ: tên chủ sử dụng giữ nguyên (cán bộ cần để
// quyết định, docs/05 mục 5.10), số định danh chỉ ở dạng đã che. Không bao giờ đưa hai giá trị
// này vào nhật ký kỹ thuật hay sự kiện.
type Finding struct {
	Code          string
	Message       string
	PlatformValue map[string]any
	ExternalValue map[string]any
	// Candidates là đơn vị ứng viên của e_addr_unresolved (sync_error_queue.admin_unit_candidate_codes,
	// AC-002); rỗng với mã lỗi khác.
	Candidates []string
}

// HashNationalID băm số định danh theo ADR-011: sha256(value || pepper).
func HashNationalID(nationalID, pepper string) []byte {
	if nationalID == "" {
		return nil
	}
	sum := sha256.Sum256([]byte(nationalID + pepper))
	return sum[:]
}

// AddressResult là kết quả giải phường, xã hiện hành của một thửa iLIS.
type AddressResult struct {
	// AdminUnitCode là mã hiện hành đã giải; rỗng khi chưa giải được.
	AdminUnitCode string
	// LookupCode là mã dùng tra bản sao của sàn (mã hiện hành, hoặc mã cũ khi chưa giải được).
	LookupCode string
	Finding    *Finding
}

// ResolveAddress giải phường, xã hiện hành. iLIS có mã hiện hành thì dùng. Không có thì tra
// danh mục hành chính có phiên bản (legacy là bản ghi của mã cũ, nil khi không có): đúng một
// đơn vị kế thừa không mơ hồ thì nhận; không có, nhiều hơn một, hoặc dòng ánh xạ đánh dấu mơ
// hồ thì sinh e_addr_unresolved để cán bộ chọn (docs/05 mục 5.10). Không có khái niệm cấp
// huyện: địa chỉ cũ chỉ giữ nguyên văn.
func ResolveAddress(p ilis.Parcel, legacy *platform.AdminUnit) AddressResult {
	if p.AdminUnitCode != "" {
		return AddressResult{AdminUnitCode: p.AdminUnitCode, LookupCode: p.AdminUnitCode}
	}
	res := AddressResult{LookupCode: p.LegacyAdminUnitCode}
	var candidates []string
	ambiguous := false
	if legacy != nil {
		for _, m := range legacy.Successors {
			candidates = append(candidates, m.NewUnitCode)
			ambiguous = ambiguous || m.IsAmbiguous
		}
		sort.Strings(candidates)
		if len(candidates) == 1 && !ambiguous {
			res.AdminUnitCode, res.LookupCode = candidates[0], candidates[0]
			return res
		}
	}
	reason := "Địa chỉ cũ trước 01/7/2025 tách vào nhiều phường, xã mới; cần cán bộ chọn đơn vị hành chính hiện hành."
	switch {
	case p.LegacyAdminUnitCode == "":
		reason = "iLIS không trả phường, xã hiện hành và không có mã đơn vị hành chính cũ."
	case legacy == nil:
		reason = "Mã đơn vị hành chính cũ không có trong danh mục hành chính theo phiên bản."
	case len(candidates) == 0:
		reason = "Đơn vị hành chính cũ chưa có dòng chuyển đổi sang phường, xã hiện hành."
	}
	if candidates == nil {
		candidates = []string{}
	}
	res.Finding = &Finding{
		Code:    CodeAddrUnresolved,
		Message: reason,
		ExternalValue: map[string]any{
			"ilis_parcel_id":         p.IlisParcelID,
			"map_sheet_no":           p.MapSheetNo,
			"parcel_no":              p.ParcelNo,
			"legacy_admin_unit_code": p.LegacyAdminUnitCode,
			"legacy_address_text":    p.LegacyAddressText,
		},
		PlatformValue: map[string]any{"candidate_admin_unit_codes": candidates},
		Candidates:    candidates,
	}
	return res
}

// exceeds cho biết |a-b| vượt bp phần vạn của b (b là giá trị trên Giấy chứng nhận hoặc bản
// sao). Tính bằng số nguyên.
func exceeds(a, b, bp int64) bool {
	if b <= 0 {
		return false
	}
	d := a - b
	if d < 0 {
		d = -d
	}
	return d*10000 > bp*b
}

// AreaDiff so diện tích theo trích lục (thửa iLIS) với diện tích trên Giấy chứng nhận iLIS và
// với diện tích địa chính trên bản sao của sàn. bp là ngưỡng phần vạn (0,5% = 50).
// CẦN CHỐT: CC-64 — ngưỡng theo nhóm tỷ lệ bản đồ.
func AreaDiff(p ilis.Parcel, plat *platform.Parcel, bp int64) *Finding {
	ext := map[string]any{"area_m2": ilis.FormatCenti(p.AreaCentiM2)}
	pv := map[string]any{}
	hit := false
	if p.Certificate != nil && p.Certificate.AreaCentiM2 > 0 {
		ext["certificate_area_m2"] = ilis.FormatCenti(p.Certificate.AreaCentiM2)
		if exceeds(p.AreaCentiM2, p.Certificate.AreaCentiM2, bp) {
			hit = true
		}
	}
	if plat != nil && plat.AreaCentiM2Cadastral > 0 {
		pv["area_m2_cadastral"] = ilis.FormatCenti(plat.AreaCentiM2Cadastral)
		if exceeds(p.AreaCentiM2, plat.AreaCentiM2Cadastral, bp) {
			hit = true
		}
	}
	if !hit {
		return nil
	}
	ext["threshold_percent"] = formatBP(bp)
	return &Finding{
		Code:          CodeAreaDiff,
		Message:       "Diện tích lệch quá ngưỡng giữa trích lục bản đồ và Giấy chứng nhận hoặc bản sao của sàn.",
		PlatformValue: pv,
		ExternalValue: ext,
	}
}

func formatBP(bp int64) string { return ilis.FormatCenti(bp) }

// NormalizeName chuẩn hoá tên để so: NFC, bỏ khoảng trắng thừa, chữ thường. Khác dấu thanh
// vẫn là khác tên (docs/05: sai chính tả dấu là một nguyên nhân phải đưa cán bộ xem).
func NormalizeName(s string) string {
	return strings.ToLower(strings.Join(strings.Fields(norm.NFC.String(s)), " "))
}

// OwnerMismatch so chủ sử dụng iLIS với chủ đang hiệu lực trên bản sao của sàn: tập tên đã
// chuẩn hoá phải trùng, và với mọi chủ có băm số định danh ở cả hai phía thì tập băm phải trùng.
func OwnerMismatch(users []ilis.LandUser, owners []platform.Owner, pepper string) *Finding {
	if len(owners) == 0 {
		return nil // sàn chưa có chủ sử dụng để đối chiếu
	}
	extNames := make([]string, 0, len(users))
	var extHashes [][]byte
	extView := make([]map[string]any, 0, len(users))
	for _, u := range users {
		extNames = append(extNames, NormalizeName(u.FullName))
		if h := HashNationalID(u.NationalID, pepper); h != nil {
			extHashes = append(extHashes, h)
		}
		extView = append(extView, map[string]any{"full_name": u.FullName, "national_id_masked": u.NationalIDMasked, "owner_kind": u.OwnerKind})
	}
	platNames := make([]string, 0, len(owners))
	var platHashes [][]byte
	platView := make([]map[string]any, 0, len(owners))
	for _, o := range owners {
		platNames = append(platNames, NormalizeName(o.FullName))
		if len(o.NationalIDHash) > 0 {
			platHashes = append(platHashes, o.NationalIDHash)
		}
		platView = append(platView, map[string]any{"full_name": o.FullName, "national_id_masked": o.NationalIDMasked})
	}
	// Thứ tự cố định: iLIS và bản sao có thể trả chủ sử dụng theo thứ tự khác nhau giữa các lượt,
	// mà quy tắc lệch tái phát so platform_value, external_value bằng jsonb (docs/03 mục 10.5).
	sortView(extView)
	sortView(platView)
	sameNames := equalSorted(extNames, platNames)
	sameIDs := len(extHashes) == 0 || len(platHashes) == 0 || equalHashes(extHashes, platHashes)
	if sameNames && sameIDs {
		return nil
	}
	msg := "Tên chủ sử dụng trên sàn khác hồ sơ địa chính iLIS."
	if sameNames {
		msg = "Số định danh chủ sử dụng trên sàn khác hồ sơ địa chính iLIS."
	}
	return &Finding{
		Code:          CodeMismatchOwner,
		Message:       msg,
		PlatformValue: map[string]any{"owners": platView},
		ExternalValue: map[string]any{"land_users": extView},
	}
}

// sortView sắp các phần tử theo full_name, national_id_masked, owner_kind (khoá vắng là chuỗi rỗng).
func sortView(v []map[string]any) {
	key := func(m map[string]any) string {
		var b strings.Builder
		for _, k := range []string{"full_name", "national_id_masked", "owner_kind"} {
			s, _ := m[k].(string)
			b.WriteString(s)
			b.WriteByte(0)
		}
		return b.String()
	}
	sort.SliceStable(v, func(i, j int) bool { return key(v[i]) < key(v[j]) })
}

func equalSorted(a, b []string) bool {
	if len(a) != len(b) {
		return false
	}
	a2 := append([]string(nil), a...)
	b2 := append([]string(nil), b...)
	sort.Strings(a2)
	sort.Strings(b2)
	for i := range a2 {
		if a2[i] != b2[i] {
			return false
		}
	}
	return true
}

func equalHashes(a, b [][]byte) bool {
	if len(a) != len(b) {
		return false
	}
	used := make([]bool, len(b))
outer:
	for _, x := range a {
		for j, y := range b {
			if !used[j] && subtle.ConstantTimeCompare(x, y) == 1 {
				used[j] = true
				continue outer
			}
		}
		return false
	}
	return true
}

// CertificateNotFound sinh e_cert_not_found khi Giấy chứng nhận đang hiệu lực trên bản sao của
// sàn không tìm thấy trên iLIS. missing là số Giấy chứng nhận iLIS trả không có.
func CertificateNotFound(p ilis.Parcel, missing []string) *Finding {
	if len(missing) == 0 {
		return nil
	}
	sort.Strings(missing)
	ext := map[string]any{"ilis_parcel_id": p.IlisParcelID, "certificate_found": false}
	if p.Certificate != nil {
		ext["parcel_certificate_no"] = p.Certificate.CertificateNo
	}
	return &Finding{
		Code:          CodeCertNotFound,
		Message:       "Giấy chứng nhận đang ghi nhận trên sàn không tìm thấy trên iLIS.",
		PlatformValue: map[string]any{"certificate_nos": missing},
		ExternalValue: ext,
	}
}

// ActiveCertificates trả số Giấy chứng nhận đang hiệu lực (issued) trên bản sao của sàn.
func ActiveCertificates(plat *platform.Parcel) []string {
	if plat == nil {
		return nil
	}
	var out []string
	for _, c := range plat.Certificates {
		if c.Status == "issued" && c.CertificateNo != "" {
			out = append(out, c.CertificateNo)
		}
	}
	return out
}
