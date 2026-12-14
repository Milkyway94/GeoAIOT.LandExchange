package main

// Bộ dữ liệu GIẢ LẬP của iLIS. Hình dạng bản ghi là ĐỀ XUẤT phía sàn, dựng theo các bảng
// bản sao đọc ở db/shared (land_parcel) và db/land_parcel V002 (certificate, parcel_owner,
// parcel_restriction, parcel_geometry). API iLIS thật chưa có tài liệu.
// CẦN CHỐT: CC-08 (danh mục hàm, xác thực, định dạng, phân trang, cơ chế lấy thay đổi).

import (
	_ "embed"
	"encoding/json"
	"fmt"
	"math"
	"sort"
	"sync"
	"time"
)

//go:embed data/parcels.json
var parcelsJSON []byte

//go:embed data/admin-units.json
var adminUnitsJSON []byte

// devSeedParcelsJSON là bản đối chiếu của dev seed infra/compose/gia-lap (task T3.13, V3 G-07).
//
//go:embed data/dev-seed-parcels.json
var devSeedParcelsJSON []byte

// areaDriftFactor làm diện tích lệch 1,2%, vượt ngưỡng gắn cờ 0,5% của e_area_diff.
// CẦN CHỐT: CC-64 (ngưỡng lệch diện tích theo nhóm tỷ lệ bản đồ).
const areaDriftFactor = 1.012

type Certificate struct {
	IlisCertificateID   string  `json:"ilis_certificate_id"`
	CertificateNo       string  `json:"certificate_no"`
	IssuedDate          *string `json:"issued_date"`
	IssuedBy            string  `json:"issued_by"`
	Status              string  `json:"status"` // enum certificate_status
	IssuedAddressText   string  `json:"issued_address_text"`
	IssuedAdminUnitCode string  `json:"issued_admin_unit_code"`
	AreaM2              float64 `json:"area_m2"`
	TermType            string  `json:"term_type"` // enum land_use_term_type
	TermEndDate         *string `json:"term_end_date"`
}

type LandUser struct {
	OwnerKind        string   `json:"owner_kind"` // enum party_kind
	FullName         string   `json:"full_name"`
	NationalID       string   `json:"national_id"`
	NationalIDMasked string   `json:"national_id_masked"`
	ShareRatio       *float64 `json:"share_ratio"`
	IsPrimary        bool     `json:"is_primary"`
}

type Restriction struct {
	DocumentNo       string  `json:"document_no"`
	RestrictionType  string  `json:"restriction_type"` // enum restriction_type
	IssuingAuthority string  `json:"issuing_authority"`
	IssuedDate       *string `json:"issued_date"`
	EffectiveFrom    string  `json:"effective_from"`
	EffectiveTo      *string `json:"effective_to"`
	Status           string  `json:"status"` // enum restriction_status
	Impact           string  `json:"impact"` // enum restriction_impact
	Source           string  `json:"source"` // enum restriction_source
}

type drift struct {
	OwnerFullName string `json:"owner_full_name"`
}

type Parcel struct {
	IlisParcelID        string          `json:"ilis_parcel_id"`
	MapSheetNo          string          `json:"map_sheet_no"`
	ParcelNo            string          `json:"parcel_no"`
	AdminUnitCode       *string         `json:"admin_unit_code"`
	AddressText         *string         `json:"address_text"`
	LegacyAddressText   *string         `json:"legacy_address_text"`
	LegacyAdminUnitCode *string         `json:"legacy_admin_unit_code"`
	LandTypeCode        string          `json:"land_type_code"`
	AreaM2              float64         `json:"area_m2"`
	TermType            string          `json:"term_type"`
	TermEndDate         *string         `json:"term_end_date"`
	OwnershipForm       *string         `json:"ownership_form"` // enum ownership_form
	UseOrigin           string          `json:"use_origin"`
	SourceUpdatedAt     time.Time       `json:"source_updated_at"`
	SRID                int             `json:"srid"` // CẦN CHỐT: hệ quy chiếu (CLAUDE.md, VN-2000 hay EPSG:4326)
	Geometry            json.RawMessage `json:"geometry"`
	Certificate         *Certificate    `json:"certificate"`
	LandUsers           []LandUser      `json:"land_users"`
	Restrictions        []Restriction   `json:"restrictions"`
	// PreviousCertificates là Giấy chứng nhận cũ đã bị thay (status replaced) sau đăng ký biến động (T3.13). Trường
	// ĐỀ XUẤT phía sàn, chỉ có khi thửa đã được cấp Giấy chứng nhận mới; adapter hiện bỏ qua trường lạ.
	// CẦN CHỐT: CC-08 — iLIS thật trả lịch sử Giấy chứng nhận thế nào.
	PreviousCertificates []Certificate `json:"previous_certificates,omitempty"`
	Simulated            bool          `json:"is_simulated"`
	Drift                *drift        `json:"drift,omitempty"`
}

type AdminUnitMapping struct {
	OldUnitCode string `json:"old_unit_code"`
	NewUnitCode string `json:"new_unit_code"`
	IsAmbiguous bool   `json:"is_ambiguous"`
}

type adminUnits struct {
	Mapping []AdminUnitMapping `json:"mapping"`
}

// Store giữ bộ dữ liệu giả lập. Bản ghi chỉ đổi qua IssueCertificate (cấp Giấy chứng nhận mới sau đăng ký biến
// động, T3.13): phần tử bị thay nguyên khối dưới khoá, không sửa tại chỗ, nên bản sao đã trả ra không đổi theo.
type Store struct {
	mu      sync.RWMutex
	parcels []Parcel
	byID    map[string]int
	mapping []AdminUnitMapping
	certSeq int
	devSeed bool
}

func decodeParcels(name string, raw []byte) ([]Parcel, error) {
	var doc struct {
		Parcels []Parcel `json:"parcels"`
	}
	if err := json.Unmarshal(raw, &doc); err != nil {
		return nil, fmt.Errorf("đọc %s: %w", name, err)
	}
	return doc.Parcels, nil
}

// LoadStore nạp bộ dữ liệu giả lập. includeDevSeed thêm các thửa đối chiếu với dev seed
// infra/compose/gia-lap (ILIS-GL-DEV-*); Compose bật qua ILIS_MOCK_DEV_SEED, kiểm thử tích hợp của
// integration-gateway không bật để giữ đúng bộ dữ liệu gốc (V3 lần 2, L5).
func LoadStore(includeDevSeed bool) (*Store, error) {
	parcels, err := decodeParcels("parcels.json", parcelsJSON)
	if err != nil {
		return nil, err
	}
	if includeDevSeed {
		devSeed, err := decodeParcels("dev-seed-parcels.json", devSeedParcelsJSON)
		if err != nil {
			return nil, err
		}
		parcels = append(parcels, devSeed...)
	}
	var units adminUnits
	if err := json.Unmarshal(adminUnitsJSON, &units); err != nil {
		return nil, fmt.Errorf("đọc admin-units.json: %w", err)
	}
	sort.SliceStable(parcels, func(i, j int) bool {
		return parcels[i].IlisParcelID < parcels[j].IlisParcelID
	})
	byID := make(map[string]int, len(parcels))
	for i := range parcels {
		if _, dup := byID[parcels[i].IlisParcelID]; dup {
			return nil, fmt.Errorf("trùng ilis_parcel_id %s", parcels[i].IlisParcelID)
		}
		parcels[i].Simulated = true
		byID[parcels[i].IlisParcelID] = i
	}
	return &Store{parcels: parcels, byID: byID, mapping: units.Mapping, devSeed: includeDevSeed}, nil
}

// clone trả bản sao sâu, không còn khối drift.
func clone(p Parcel) Parcel {
	out := p
	out.Drift = nil
	if p.Certificate != nil {
		c := *p.Certificate
		out.Certificate = &c
	}
	out.LandUsers = append([]LandUser(nil), p.LandUsers...)
	out.Restrictions = append([]Restriction(nil), p.Restrictions...)
	if out.Restrictions == nil {
		out.Restrictions = []Restriction{}
	}
	out.PreviousCertificates = append([]Certificate(nil), p.PreviousCertificates...)
	return out
}

func (s *Store) Get(id string) (Parcel, bool) {
	s.mu.RLock()
	defer s.mu.RUnlock()
	i, ok := s.byID[id]
	if !ok {
		return Parcel{}, false
	}
	return s.parcels[i], true
}

// All trả bản chụp danh sách thửa (slice mới; phần tử không bị sửa tại chỗ về sau).
func (s *Store) All() []Parcel {
	s.mu.RLock()
	defer s.mu.RUnlock()
	return append([]Parcel(nil), s.parcels...)
}

func (s *Store) FindByLocation(unit, sheet, no string) (Parcel, bool) {
	s.mu.RLock()
	defer s.mu.RUnlock()
	for _, p := range s.parcels {
		if p.AdminUnitCode != nil && *p.AdminUnitCode == unit && p.MapSheetNo == sheet && p.ParcelNo == no {
			return p, true
		}
	}
	return Parcel{}, false
}

// FindByCertificate tìm Giấy chứng nhận theo số, cả giấy hiện hành lẫn giấy đã bị thay (status replaced).
func (s *Store) FindByCertificate(no string) (Parcel, Certificate, bool) {
	s.mu.RLock()
	defer s.mu.RUnlock()
	for _, p := range s.parcels {
		if p.Certificate != nil && p.Certificate.CertificateNo == no {
			return p, *p.Certificate, true
		}
		for _, c := range p.PreviousCertificates {
			if c.CertificateNo == no {
				return p, c, true
			}
		}
	}
	return Parcel{}, Certificate{}, false
}

// ambiguousLegacyUnit trả mã đơn vị cũ đầu tiên tách vào từ hai đơn vị mới trở lên.
func (s *Store) ambiguousLegacyUnit() string {
	count := map[string]int{}
	for _, m := range s.mapping {
		count[m.OldUnitCode]++
	}
	for _, m := range s.mapping {
		if count[m.OldUnitCode] > 1 {
			return m.OldUnitCode
		}
	}
	return ""
}

// NewUnitsOf trả các đơn vị mới mà đơn vị cũ được chuyển vào.
func (s *Store) NewUnitsOf(old string) []string {
	var out []string
	for _, m := range s.mapping {
		if m.OldUnitCode == old {
			out = append(out, m.NewUnitCode)
		}
	}
	return out
}

func round2(v float64) float64 { return math.Round(v*100) / 100 }

// applyDrift trả bản sao đã áp kịch bản lệch dữ liệu. Bản gốc không đổi.
func (s *Store) applyDrift(p Parcel, kind string) Parcel {
	out := clone(p)
	switch kind {
	case ScenarioDriftOwner:
		if p.Drift != nil && len(out.LandUsers) > 0 {
			out.LandUsers[0].FullName = p.Drift.OwnerFullName
		}
	case ScenarioDriftArea:
		// Diện tích thửa (trích lục) lệch, diện tích trên Giấy chứng nhận giữ nguyên.
		out.AreaM2 = round2(p.AreaM2 * areaDriftFactor)
	case ScenarioDriftAddress:
		legacy := s.ambiguousLegacyUnit()
		if p.LegacyAdminUnitCode != nil {
			legacy = *p.LegacyAdminUnitCode
		}
		text := "Địa chỉ cũ không rõ phường, xã mới (giả lập, địa chỉ trước 01/7/2025)"
		if p.LegacyAddressText != nil {
			text = *p.LegacyAddressText
		}
		out.AdminUnitCode = nil
		out.AddressText = nil
		out.LegacyAdminUnitCode = &legacy
		out.LegacyAddressText = &text
	}
	return out
}
