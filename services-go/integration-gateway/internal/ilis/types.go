// Package ilis là adapter đầu nối VNPT iLIS (docs/05 mục 5.2).
//
// iLIS thật chưa có tài liệu API (CẦN CHỐT: CC-08). Hình dạng bản ghi và đường dẫn ở đây theo
// đề xuất phía sàn của giả lập infra/mocks/ilis. Mọi khác biệt về giao thức nằm trong gói này;
// phần đồng bộ và gRPC chỉ dùng kiểu đã chuẩn hoá Parcel, Certificate, LandUser, Restriction.
//
// Chỉ đọc. Không có hàm ghi về iLIS (CLAUDE.md ràng buộc 3; chiều ghi trả biến động CẦN CHỐT:
// CC-09).
package ilis

import (
	"encoding/json"
	"errors"
	"fmt"
	"math/big"
	"strings"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/idmask"
)

// Parcel là thửa đất theo iLIS sau khi kiểm lược đồ. Diện tích lưu bằng phần trăm mét vuông
// (số nguyên) để so sánh không qua số thực.
type Parcel struct {
	IlisParcelID        string
	MapSheetNo          string
	ParcelNo            string
	AdminUnitCode       string // rỗng khi iLIS không trả phường, xã hiện hành
	AddressText         string
	LegacyAddressText   string
	LegacyAdminUnitCode string
	LandTypeCode        string
	AreaCentiM2         int64
	TermType            string // enum land_use_term_type
	TermEndDate         string // YYYY-MM-DD hoặc rỗng
	SourceUpdatedAt     time.Time
	Certificate         *Certificate
	// PreviousCertificates là Giấy chứng nhận cũ đã bị thay mà iLIS còn trả (previous_certificates của giả lập;
	// docs/05 mục 5.2 "Giấy chứng nhận bị thay", task T4.C1). CẦN CHỐT: CC-08 — iLIS thật trả lịch sử thế nào.
	PreviousCertificates []Certificate
	LandUsers            []LandUser
	Restrictions         []Restriction
}

// Certificate là Giấy chứng nhận theo iLIS.
type Certificate struct {
	IlisCertificateID   string
	CertificateNo       string
	IssuedDate          string
	IssuedBy            string
	Status              string // enum certificate_status
	IssuedAddressText   string
	IssuedAdminUnitCode string
	AreaCentiM2         int64 // 0 khi iLIS không trả
	TermType            string
	TermEndDate         string
	// ReplacedByCertificateNo là số Giấy chứng nhận mới đã thay giấy này, chỉ khi iLIS báo và status =
	// replaced; rỗng khi không báo. Không đoán từ dữ liệu khác (docs/05 mục 5.2).
	ReplacedByCertificateNo string
}

// LandUser là chủ sử dụng theo iLIS. NationalID là dữ liệu cá nhân dạng rõ: chỉ dùng để băm
// (ADR-011), không ghi log, không lưu, không đưa vào sự kiện.
type LandUser struct {
	OwnerKind  string // enum party_kind
	FullName   string
	NationalID string
	// NationalIDMasked dựng từ NationalID theo mẫu che chung (idmask); rỗng khi không dựng được.
	NationalIDMasked string
	ShareRatio       string // thập phân bốn chữ số hoặc rỗng
	IsPrimary        bool
}

// Restriction là văn bản hạn chế quyền theo iLIS.
type Restriction struct {
	DocumentNo       string
	RestrictionType  string
	IssuingAuthority string
	IssuedDate       string
	EffectiveFrom    string
	EffectiveTo      string
	Status           string
	Impact           string
	Source           string
}

// Page là một trang kết quả đồng bộ theo lô.
type Page struct {
	Items         []Parcel
	NextPageToken string
	// NextCursor là mốc source_updated_at lớn nhất (ilis_delta); rỗng với ilis_full.
	NextCursor string
}

// CertificateRecord là kết quả tra Giấy chứng nhận.
type CertificateRecord struct {
	IlisParcelID string
	Certificate  Certificate
}

// Miền giá trị enum lấy đúng từ db/ (common V001 land_use_term_type, party_kind; land_parcel
// V001 certificate_status, restriction_*).
var (
	termTypes          = set("indefinite", "fixed_term")
	partyKinds         = set("citizen", "organization")
	certificateStatus  = set("issued", "processing", "not_issued", "revoked", "replaced")
	restrictionTypes   = set("seizure", "mortgage", "planning_recovery", "court_order", "other")
	restrictionStatus  = set("active", "expiring", "expired", "released", "pending_review")
	restrictionImpacts = set("block_all", "partial_limit", "informational")
	restrictionSources = set("ilis_sync", "enforcement_agency", "planning_db", "court_manual", "bank_manual", "officer_manual")
)

func set(vals ...string) map[string]struct{} {
	m := make(map[string]struct{}, len(vals))
	for _, v := range vals {
		m[v] = struct{}{}
	}
	return m
}

// wire* là hình dạng JSON của giả lập (đề xuất, CẦN CHỐT: CC-08). Trường lạ bị bỏ qua.
type wireParcel struct {
	IlisParcelID         string            `json:"ilis_parcel_id"`
	MapSheetNo           string            `json:"map_sheet_no"`
	ParcelNo             string            `json:"parcel_no"`
	AdminUnitCode        *string           `json:"admin_unit_code"`
	AddressText          *string           `json:"address_text"`
	LegacyAddressText    *string           `json:"legacy_address_text"`
	LegacyAdminUnitCode  *string           `json:"legacy_admin_unit_code"`
	LandTypeCode         string            `json:"land_type_code"`
	AreaM2               json.Number       `json:"area_m2"`
	TermType             string            `json:"term_type"`
	TermEndDate          *string           `json:"term_end_date"`
	SourceUpdatedAt      string            `json:"source_updated_at"`
	Certificate          *wireCertificate  `json:"certificate"`
	PreviousCertificates []wireCertificate `json:"previous_certificates"`
	LandUsers            []wireLandUser    `json:"land_users"`
	Restrictions         []wireRestrict    `json:"restrictions"`
}

type wireCertificate struct {
	IlisCertificateID   *string      `json:"ilis_certificate_id"`
	CertificateNo       string       `json:"certificate_no"`
	IssuedDate          *string      `json:"issued_date"`
	IssuedBy            *string      `json:"issued_by"`
	Status              string       `json:"status"`
	IssuedAddressText   *string      `json:"issued_address_text"`
	IssuedAdminUnitCode *string      `json:"issued_admin_unit_code"`
	AreaM2              *json.Number `json:"area_m2"`
	TermType            string       `json:"term_type"`
	TermEndDate         *string      `json:"term_end_date"`
	// ReplacedByCertificateNo: trường đề xuất phía sàn (docs/05 mục 5.2, CC-08); giả lập hiện không trả.
	ReplacedByCertificateNo *string `json:"replaced_by_certificate_no"`
}

type wireLandUser struct {
	OwnerKind        string       `json:"owner_kind"`
	FullName         string       `json:"full_name"`
	NationalID       string       `json:"national_id"`
	NationalIDMasked string       `json:"national_id_masked"`
	ShareRatio       *json.Number `json:"share_ratio"`
	IsPrimary        bool         `json:"is_primary"`
}

type wireRestrict struct {
	DocumentNo       string  `json:"document_no"`
	RestrictionType  string  `json:"restriction_type"`
	IssuingAuthority string  `json:"issuing_authority"`
	IssuedDate       *string `json:"issued_date"`
	EffectiveFrom    string  `json:"effective_from"`
	EffectiveTo      *string `json:"effective_to"`
	Status           string  `json:"status"`
	Impact           string  `json:"impact"`
	Source           string  `json:"source"`
}

type wirePage struct {
	Items         []json.RawMessage `json:"items"`
	NextPageToken *string           `json:"next_page_token"`
	NextCursor    *string           `json:"next_cursor"`
}

type wireCertificateRecord struct {
	IlisParcelID string           `json:"ilis_parcel_id"`
	Certificate  *wireCertificate `json:"certificate"`
}

// errSchema là lỗi sai lược đồ (nhóm contract).
type errSchema struct{ msg string }

func (e *errSchema) Error() string { return "sai lược đồ: " + e.msg }

func schemaErr(format string, args ...any) error {
	return &errSchema{msg: fmt.Sprintf(format, args...)}
}

// IsSchemaError cho biết lỗi là sai lược đồ.
func IsSchemaError(err error) bool {
	var s *errSchema
	return errors.As(err, &s)
}

func str(p *string) string {
	if p == nil {
		return ""
	}
	return strings.TrimSpace(*p)
}

// ParseCenti đọc số thập phân dạng chuỗi thành phần trăm đơn vị (diện tích mét vuông hai chữ
// số thập phân). Nhiều hơn hai chữ số thập phân là sai lược đồ.
func ParseCenti(s string) (int64, error) {
	r, ok := new(big.Rat).SetString(strings.TrimSpace(s))
	if !ok {
		return 0, schemaErr("không phải số: %q", s)
	}
	r.Mul(r, big.NewRat(100, 1))
	if !r.IsInt() || !r.Num().IsInt64() {
		return 0, schemaErr("quá hai chữ số thập phân: %q", s)
	}
	return r.Num().Int64(), nil
}

// FormatCenti in số phần trăm đơn vị thành chuỗi hai chữ số thập phân, ví dụ "125.40".
func FormatCenti(v int64) string {
	sign := ""
	if v < 0 {
		sign, v = "-", -v
	}
	return fmt.Sprintf("%s%d.%02d", sign, v/100, v%100)
}

func parseRatio(n *json.Number) (string, error) {
	if n == nil {
		return "", nil
	}
	r, ok := new(big.Rat).SetString(n.String())
	if !ok || r.Sign() < 0 || r.Cmp(big.NewRat(1, 1)) > 0 {
		return "", schemaErr("share_ratio ngoài khoảng 0–1: %q", n.String())
	}
	return r.FloatString(4), nil
}

func checkDate(field, s string, required bool) error {
	if s == "" {
		if required {
			return schemaErr("thiếu %s", field)
		}
		return nil
	}
	if _, err := time.Parse(time.DateOnly, s); err != nil {
		return schemaErr("%s không phải ngày YYYY-MM-DD: %q", field, s)
	}
	return nil
}

func inSet(m map[string]struct{}, field, v string) error {
	if _, ok := m[v]; !ok {
		return schemaErr("%s ngoài miền giá trị: %q", field, v)
	}
	return nil
}

// decodeParcel đọc và kiểm một thửa. Mọi sai lệch lược đồ trả lỗi nhóm contract.
func decodeParcel(raw []byte) (Parcel, error) {
	var w wireParcel
	if err := unmarshalNumber(raw, &w); err != nil {
		return Parcel{}, schemaErr("%v", err)
	}
	return w.toParcel()
}

func (w wireParcel) toParcel() (Parcel, error) {
	if strings.TrimSpace(w.IlisParcelID) == "" || w.MapSheetNo == "" || w.ParcelNo == "" || w.LandTypeCode == "" {
		return Parcel{}, schemaErr("thiếu ilis_parcel_id, map_sheet_no, parcel_no hoặc land_type_code")
	}
	area, err := ParseCenti(w.AreaM2.String())
	if err != nil || area <= 0 {
		return Parcel{}, schemaErr("area_m2 không hợp lệ: %q", w.AreaM2.String())
	}
	if err := inSet(termTypes, "term_type", w.TermType); err != nil {
		return Parcel{}, err
	}
	if err := checkDate("term_end_date", str(w.TermEndDate), w.TermType == "fixed_term"); err != nil {
		return Parcel{}, err
	}
	// CẦN CHỐT: CC-08 — docs/05 mục 5.11 nguyên tắc 4: so sánh theo source_updated_at; iLIS thật
	// có trả trường này không chưa biết. Thiếu thì coi là sai lược đồ, không suy đoán.
	updated, err := time.Parse(time.RFC3339, w.SourceUpdatedAt)
	if err != nil {
		return Parcel{}, schemaErr("source_updated_at phải là RFC 3339 có múi giờ: %q", w.SourceUpdatedAt)
	}
	p := Parcel{
		IlisParcelID:        strings.TrimSpace(w.IlisParcelID),
		MapSheetNo:          w.MapSheetNo,
		ParcelNo:            w.ParcelNo,
		AdminUnitCode:       str(w.AdminUnitCode),
		AddressText:         str(w.AddressText),
		LegacyAddressText:   str(w.LegacyAddressText),
		LegacyAdminUnitCode: str(w.LegacyAdminUnitCode),
		LandTypeCode:        w.LandTypeCode,
		AreaCentiM2:         area,
		TermType:            w.TermType,
		TermEndDate:         str(w.TermEndDate),
		SourceUpdatedAt:     updated,
	}
	if w.Certificate != nil {
		c, err := w.Certificate.toCertificate()
		if err != nil {
			return Parcel{}, err
		}
		p.Certificate = &c
	}
	for _, wc := range w.PreviousCertificates {
		c, err := wc.toCertificate()
		if err != nil {
			return Parcel{}, err
		}
		if p.Certificate != nil && c.CertificateNo == p.Certificate.CertificateNo {
			continue // trùng giấy hiện hành: giữ bản hiện hành
		}
		p.PreviousCertificates = append(p.PreviousCertificates, c)
	}
	for _, u := range w.LandUsers {
		lu, err := u.toLandUser()
		if err != nil {
			return Parcel{}, err
		}
		p.LandUsers = append(p.LandUsers, lu)
	}
	for _, r := range w.Restrictions {
		rr, err := r.toRestriction()
		if err != nil {
			return Parcel{}, err
		}
		p.Restrictions = append(p.Restrictions, rr)
	}
	return p, nil
}

func (w wireCertificate) toCertificate() (Certificate, error) {
	if strings.TrimSpace(w.CertificateNo) == "" {
		return Certificate{}, schemaErr("thiếu certificate_no")
	}
	if err := inSet(certificateStatus, "certificate.status", w.Status); err != nil {
		return Certificate{}, err
	}
	if w.TermType != "" {
		if err := inSet(termTypes, "certificate.term_type", w.TermType); err != nil {
			return Certificate{}, err
		}
	}
	if err := checkDate("certificate.issued_date", str(w.IssuedDate), false); err != nil {
		return Certificate{}, err
	}
	var area int64
	if w.AreaM2 != nil {
		a, err := ParseCenti(w.AreaM2.String())
		if err != nil || a < 0 {
			return Certificate{}, schemaErr("certificate.area_m2 không hợp lệ")
		}
		area = a
	}
	replacedBy := ""
	if w.Status == "replaced" {
		replacedBy = str(w.ReplacedByCertificateNo)
	}
	return Certificate{
		ReplacedByCertificateNo: replacedBy,
		IlisCertificateID:       str(w.IlisCertificateID),
		CertificateNo:           strings.TrimSpace(w.CertificateNo),
		IssuedDate:              str(w.IssuedDate),
		IssuedBy:                str(w.IssuedBy),
		Status:                  w.Status,
		IssuedAddressText:       str(w.IssuedAddressText),
		IssuedAdminUnitCode:     str(w.IssuedAdminUnitCode),
		AreaCentiM2:             area,
		TermType:                w.TermType,
		TermEndDate:             str(w.TermEndDate),
	}, nil
}

func (w wireLandUser) toLandUser() (LandUser, error) {
	if err := inSet(partyKinds, "land_users.owner_kind", w.OwnerKind); err != nil {
		return LandUser{}, err
	}
	if strings.TrimSpace(w.FullName) == "" {
		return LandUser{}, schemaErr("thiếu land_users.full_name")
	}
	ratio, err := parseRatio(w.ShareRatio)
	if err != nil {
		return LandUser{}, err
	}
	return LandUser{
		OwnerKind:  w.OwnerKind,
		FullName:   w.FullName,
		NationalID: strings.TrimSpace(w.NationalID),
		// Dựng lại theo mẫu che chung (docs/09 mục 9.4); bỏ national_id_masked do iLIS gửi vì iLIS có
		// thể che kiểu khác ("999******001"), không chuyển nguyên chuỗi đó đi đâu.
		NationalIDMasked: idmask.NationalIDOrEmpty(w.NationalID),
		ShareRatio:       ratio,
		IsPrimary:        w.IsPrimary,
	}, nil
}

func (w wireRestrict) toRestriction() (Restriction, error) {
	if w.DocumentNo == "" || w.IssuingAuthority == "" {
		return Restriction{}, schemaErr("thiếu restrictions.document_no hoặc issuing_authority")
	}
	for _, c := range []struct {
		m     map[string]struct{}
		field string
		v     string
	}{
		{restrictionTypes, "restrictions.restriction_type", w.RestrictionType},
		{restrictionStatus, "restrictions.status", w.Status},
		{restrictionImpacts, "restrictions.impact", w.Impact},
		{restrictionSources, "restrictions.source", w.Source},
	} {
		if err := inSet(c.m, c.field, c.v); err != nil {
			return Restriction{}, err
		}
	}
	if err := checkDate("restrictions.effective_from", w.EffectiveFrom, true); err != nil {
		return Restriction{}, err
	}
	if err := checkDate("restrictions.effective_to", str(w.EffectiveTo), false); err != nil {
		return Restriction{}, err
	}
	return Restriction{
		DocumentNo:       w.DocumentNo,
		RestrictionType:  w.RestrictionType,
		IssuingAuthority: w.IssuingAuthority,
		IssuedDate:       str(w.IssuedDate),
		EffectiveFrom:    w.EffectiveFrom,
		EffectiveTo:      str(w.EffectiveTo),
		Status:           w.Status,
		Impact:           w.Impact,
		Source:           w.Source,
	}, nil
}

func decodePage(raw []byte, wantCursor bool) (Page, error) {
	var w wirePage
	if err := unmarshalNumber(raw, &w); err != nil {
		return Page{}, schemaErr("%v", err)
	}
	if w.Items == nil {
		return Page{}, schemaErr("thiếu items")
	}
	out := Page{Items: make([]Parcel, 0, len(w.Items)), NextPageToken: str(w.NextPageToken)}
	for _, it := range w.Items {
		p, err := decodeParcel(it)
		if err != nil {
			return Page{}, err
		}
		out.Items = append(out.Items, p)
	}
	if wantCursor {
		if w.NextCursor == nil {
			return Page{}, schemaErr("thiếu next_cursor")
		}
		if _, err := time.Parse(time.RFC3339, *w.NextCursor); err != nil {
			return Page{}, schemaErr("next_cursor không phải RFC 3339: %q", *w.NextCursor)
		}
		out.NextCursor = *w.NextCursor
	}
	return out, nil
}

func decodeCertificateRecord(raw []byte) (CertificateRecord, error) {
	var w wireCertificateRecord
	if err := unmarshalNumber(raw, &w); err != nil {
		return CertificateRecord{}, schemaErr("%v", err)
	}
	if w.Certificate == nil || w.IlisParcelID == "" {
		return CertificateRecord{}, schemaErr("thiếu certificate hoặc ilis_parcel_id")
	}
	c, err := w.Certificate.toCertificate()
	if err != nil {
		return CertificateRecord{}, err
	}
	return CertificateRecord{IlisParcelID: w.IlisParcelID, Certificate: c}, nil
}

func unmarshalNumber(raw []byte, v any) error {
	dec := json.NewDecoder(strings.NewReader(string(raw)))
	dec.UseNumber()
	return dec.Decode(v)
}
