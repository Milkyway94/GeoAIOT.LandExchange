package events

import (
	"context"
	"time"
)

// IlisParcelSnapshotSynced là tên sự kiện ảnh dữ liệu thửa lấy về từ iLIS (catalog.yaml, topic
// gddd.domain.ilis, khoá phân vùng payload.ilis_parcel_id). Đề xuất của T1.C5.
const IlisParcelSnapshotSynced = "ilis.parcel_snapshot_synced"

// timestampLayout: RFC 3339 có múi giờ, tối đa sáu chữ số thập phân giây (types.v1 timestamp).
const timestampLayout = "2006-01-02T15:04:05.999999Z07:00"

// FormatTimestamp in mốc thời gian theo types.v1 timestamp.
func FormatTimestamp(t time.Time) string { return t.Format(timestampLayout) }

// Snapshot là payload ilis.parcel_snapshot_synced v1. Không có trường nào chứa họ tên đầy đủ
// hay số định danh dạng rõ (QT-E3, ADR-011): chủ sử dụng chỉ có băm có muối và dạng che.
type Snapshot struct {
	IlisParcelID    string                `json:"ilis_parcel_id"`
	ParcelID        *string               `json:"parcel_id"`
	SyncJobID       *string               `json:"sync_job_id"`
	SourceUpdatedAt *string               `json:"source_updated_at"`
	FetchedAt       string                `json:"fetched_at"`
	Parcel          SnapshotParcel        `json:"parcel"`
	Certificates    []SnapshotCertificate `json:"certificates"`
	LandUsers       []SnapshotLandUser    `json:"land_users"`
	Restrictions    []SnapshotRestriction `json:"restrictions"`
}

// SnapshotParcel là thông tin thửa.
type SnapshotParcel struct {
	MapSheetNo    string  `json:"map_sheet_no"`
	ParcelNo      string  `json:"parcel_no"`
	AdminUnitCode *string `json:"admin_unit_code"`
	AddressText   *string `json:"address_text"`
	AreaM2        string  `json:"area_m2"`
	LandTypeCode  string  `json:"land_type_code"`
	TermType      string  `json:"term_type"`
	TermEndDate   *string `json:"term_end_date"`
}

// SnapshotCertificate là Giấy chứng nhận.
type SnapshotCertificate struct {
	IlisCertificateID *string `json:"ilis_certificate_id"`
	CertificateNo     string  `json:"certificate_no"`
	IssuedDate        *string `json:"issued_date"`
	Status            string  `json:"status"`
	// ReplacedByCertificateNo: số giấy mới đã thay giấy này (task T4.C1); null khi iLIS không báo.
	ReplacedByCertificateNo *string `json:"replaced_by_certificate_no"`
}

// SnapshotLandUser là chủ sử dụng ở dạng băm và che.
type SnapshotLandUser struct {
	OwnerKind       string  `json:"owner_kind"`
	OwnerRefHash    *string `json:"owner_ref_hash"`
	OwnerRefMasked  *string `json:"owner_ref_masked"`
	OwnerNameMasked string  `json:"owner_name_masked"`
	ShareRatio      *string `json:"share_ratio"`
}

// SnapshotRestriction là văn bản hạn chế quyền.
type SnapshotRestriction struct {
	DocumentNo       string  `json:"document_no"`
	RestrictionType  string  `json:"restriction_type"`
	IssuingAuthority string  `json:"issuing_authority"`
	EffectiveFrom    string  `json:"effective_from"`
	EffectiveTo      *string `json:"effective_to"`
}

// NewIlisParcelSnapshotSynced dựng ilis.parcel_snapshot_synced. aggregate_id là
// ilis_parcel_id (EV-06: khoá text ghi nguyên).
func NewIlisParcelSnapshotSynced(ctx context.Context, s Snapshot, at time.Time) (Outbox, error) {
	if s.Certificates == nil {
		s.Certificates = []SnapshotCertificate{}
	}
	if s.LandUsers == nil {
		s.LandUsers = []SnapshotLandUser{}
	}
	if s.Restrictions == nil {
		s.Restrictions = []SnapshotRestriction{}
	}
	return newOutbox(ctx, IlisParcelSnapshotSynced, "ilis_parcel", s.IlisParcelID, at, s)
}
