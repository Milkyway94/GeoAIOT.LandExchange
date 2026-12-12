package syncer

import (
	"encoding/hex"
	"strings"
	"time"
	"unicode"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
)

// maskChar là ký tự che, cùng dạng national_id_masked ("0920•••••417").
const maskChar = "•"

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
	if c := p.Certificate; c != nil {
		s.Certificates = append(s.Certificates, events.SnapshotCertificate{
			IlisCertificateID: optional(c.IlisCertificateID), CertificateNo: c.CertificateNo,
			IssuedDate: optional(c.IssuedDate), Status: c.Status,
		})
	}
	for _, u := range p.LandUsers {
		lu := events.SnapshotLandUser{OwnerKind: u.OwnerKind, OwnerNameMasked: MaskName(u.FullName),
			ShareRatio: optional(u.ShareRatio)}
		if h := reconcile.HashNationalID(u.NationalID, pepper); h != nil {
			v := hex.EncodeToString(h)
			lu.OwnerRefHash = &v
			m := MaskRef(u.NationalID)
			lu.OwnerRefMasked = &m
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

// MaskRef che số định danh hoặc mã số thuế: giữ 4 ký tự đầu và 3 ký tự cuối như
// national_id_masked; chuỗi ngắn hơn 8 ký tự che toàn bộ. Không tin dạng che do iLIS gửi.
func MaskRef(ref string) string {
	r := []rune(strings.TrimSpace(ref))
	if len(r) < 8 {
		return strings.Repeat(maskChar, len(r))
	}
	return string(r[:4]) + strings.Repeat(maskChar, len(r)-7) + string(r[len(r)-3:])
}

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
