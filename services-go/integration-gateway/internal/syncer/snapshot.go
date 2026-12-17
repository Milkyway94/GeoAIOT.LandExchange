package syncer

import (
	"encoding/hex"
	"strings"
	"time"
	"unicode"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/idmask"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
)

// BuildSnapshot dựng payload ilis.parcel_snapshot_synced từ một thửa iLIS. Họ tên đầy đủ và số
// định danh dạng rõ không vào payload (QT-E3): chỉ băm có muối (ADR-011, cùng cách băm với
// parcel_owner.national_id_hash) và dạng che.
func BuildSnapshot(p ilis.Parcel, adminUnitCode, parcelID, jobID, pepper string, fetchedAt time.Time) events.Snapshot {
	s := events.Snapshot{
		IlisParcelID: p.IlisParcelID,
		ParcelID:     optional(parcelID),
		SyncJobID:    optional(jobID),
		FetchedAt:    events.FormatTimestamp(fetchedAt),
		Parcel: events.SnapshotParcel{
			MapSheetNo:    p.MapSheetNo,
			ParcelNo:      p.ParcelNo,
			AdminUnitCode: optional(adminUnitCode),
			AddressText:   optional(firstNonEmpty(p.AddressText, p.LegacyAddressText)),
			AreaM2:        ilis.FormatCenti(p.AreaCentiM2),
			LandTypeCode:  p.LandTypeCode,
			TermType:      p.TermType,
			TermEndDate:   optional(p.TermEndDate),
		},
	}
	if !p.SourceUpdatedAt.IsZero() {
		v := events.FormatTimestamp(p.SourceUpdatedAt)
		s.SourceUpdatedAt = &v
	}
	// Giấy hiện hành và giấy đã bị thay mà iLIS còn trả, cùng một danh sách (docs/05 mục 5.2, task T4.C1).
	var certs []ilis.Certificate
	if p.Certificate != nil {
		certs = append(certs, *p.Certificate)
	}
	for _, c := range append(certs, p.PreviousCertificates...) {
		s.Certificates = append(s.Certificates, events.SnapshotCertificate{
			IlisCertificateID: optional(c.IlisCertificateID), CertificateNo: c.CertificateNo,
			IssuedDate: optional(c.IssuedDate), Status: c.Status,
			ReplacedByCertificateNo: optional(c.ReplacedByCertificateNo),
		})
	}
	for _, u := range p.LandUsers {
		lu := events.SnapshotLandUser{OwnerKind: u.OwnerKind, OwnerNameMasked: MaskName(u.FullName),
			ShareRatio: optional(u.ShareRatio)}
		if h := reconcile.HashNationalID(u.NationalID, pepper); h != nil {
			v := hex.EncodeToString(h)
			lu.OwnerRefHash = &v
			// Dạng che luôn dựng lại từ national_id theo mẫu chung; national_id_masked do iLIS gửi
			// không bao giờ được chuyển tiếp (iLIS có thể che kiểu khác, ví dụ "999******001").
			lu.OwnerRefMasked = MaskRef(u.NationalID)
		}
		s.LandUsers = append(s.LandUsers, lu)
	}
	for _, r := range p.Restrictions {
		s.Restrictions = append(s.Restrictions, events.SnapshotRestriction{
			DocumentNo: r.DocumentNo, RestrictionType: r.RestrictionType, IssuingAuthority: r.IssuingAuthority,
			EffectiveFrom: r.EffectiveFrom, EffectiveTo: optional(r.EffectiveTo),
		})
	}
	return s
}

// MaskRef che số định danh hoặc mã số thuế theo mẫu chung (docs/09 mục 9.4), xem idmask.NationalID.
// Không tin dạng che do iLIS gửi.
func MaskRef(ref string) *string { return idmask.NationalID(ref) }

// MaskName che họ tên: chỉ giữ chữ cái đầu của mỗi từ bắt đầu bằng chữ cái, ví dụ
// "Nguyễn Văn An" thành "N. V. A.".
func MaskName(name string) string {
	var parts []string
	for _, w := range strings.Fields(name) {
		first := []rune(w)[0]
		if unicode.IsLetter(first) {
			parts = append(parts, string(unicode.ToUpper(first))+".")
		}
	}
	return strings.Join(parts, " ")
}

func optional(s string) *string {
	if s == "" {
		return nil
	}
	return &s
}

func firstNonEmpty(v ...string) string {
	for _, s := range v {
		if s != "" {
			return s
		}
	}
	return ""
}
