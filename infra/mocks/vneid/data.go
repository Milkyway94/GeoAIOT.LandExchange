package main

// Bộ công dân GIẢ LẬP của VNeID. Trường trả về theo docs/05 mục 5.3 ("họ và tên, số định danh cá
// nhân, ngày sinh, nơi thường trú, mức định danh") và định danh tổ chức (docs/06 mục 1.2). Tên claim
// là ĐỀ XUẤT phía sàn, VNeID chưa cấp tài liệu kỹ thuật.
// CẦN CHỐT: T2.1-VNEID-CLAIMS (danh mục scope, tên claim, cách trả mức định danh — docs/04 mục 2.1).

import (
	_ "embed"
	"encoding/json"
	"fmt"
	"sort"
)

//go:embed data/citizens.json
var citizensJSON []byte

// Mức định danh, đúng enum identity_level ở db/identity/migrations/V001__init.sql.
const (
	LevelOne = "level_1"
	LevelTwo = "level_2"
)

type Organization struct {
	VneidOrgID    string `json:"vneid_org_id"`
	Name          string `json:"name"`
	TaxCode       string `json:"tax_code"`
	Title         string `json:"title"`
	IdentityLevel string `json:"identity_level"`
}

type Citizen struct {
	Sub              string        `json:"sub"`
	PersonalID       string        `json:"personal_id"`
	FullName         string        `json:"full_name"`
	Birthdate        string        `json:"birthdate"`
	PermanentAddress string        `json:"permanent_address"`
	IdentityLevel    string        `json:"identity_level"`
	Organization     *Organization `json:"organization,omitempty"`
}

// MaskedID che số định danh như màn Onboarding: 4 chữ số đầu, 3 chữ số cuối.
func (c Citizen) MaskedID() string {
	id := c.PersonalID
	if len(id) < 8 {
		return "***"
	}
	mask := make([]byte, len(id)-7)
	for i := range mask {
		mask[i] = '*'
	}
	return id[:4] + string(mask) + id[len(id)-3:]
}

// Claims là các claim định danh trả trong id_token và userinfo.
func (c Citizen) Claims() map[string]any {
	out := map[string]any{
		"sub":               c.Sub,
		"personal_id":       c.PersonalID,
		"full_name":         c.FullName,
		"birthdate":         c.Birthdate,
		"permanent_address": c.PermanentAddress,
		"identity_level":    c.IdentityLevel,
		"simulated":         true,
	}
	if o := c.Organization; o != nil {
		// Phẳng hoá: Keycloak ánh xạ claim đơn thành thuộc tính người dùng dễ hơn mảng đối tượng.
		// CẦN CHỐT: T2.1-VNEID-CLAIMS — một người đại diện nhiều tổ chức thì VNeID trả thế nào.
		out["org_vneid_id"] = o.VneidOrgID
		out["org_name"] = o.Name
		out["org_tax_code"] = o.TaxCode
		out["org_title"] = o.Title
		out["org_identity_level"] = o.IdentityLevel
	}
	return out
}

type Store struct {
	bySub map[string]Citizen
	order []string
}

func LoadStore() (*Store, error) {
	var doc struct {
		Citizens []Citizen `json:"citizens"`
	}
	if err := json.Unmarshal(citizensJSON, &doc); err != nil {
		return nil, fmt.Errorf("đọc citizens.json: %w", err)
	}
	s := &Store{bySub: make(map[string]Citizen, len(doc.Citizens))}
	for _, c := range doc.Citizens {
		if c.Sub == "" || c.PersonalID == "" || c.FullName == "" {
			return nil, fmt.Errorf("công dân giả lập thiếu trường bắt buộc: %+v", c)
		}
		if c.IdentityLevel != LevelOne && c.IdentityLevel != LevelTwo {
			return nil, fmt.Errorf("identity_level không thuộc enum: %s", c.IdentityLevel)
		}
		if _, dup := s.bySub[c.Sub]; dup {
			return nil, fmt.Errorf("trùng sub: %s", c.Sub)
		}
		s.bySub[c.Sub] = c
		s.order = append(s.order, c.Sub)
	}
	sort.Strings(s.order)
	return s, nil
}

func (s *Store) Get(sub string) (Citizen, bool) {
	c, ok := s.bySub[sub]
	return c, ok
}

func (s *Store) All() []Citizen {
	out := make([]Citizen, 0, len(s.order))
	for _, sub := range s.order {
		out = append(out, s.bySub[sub])
	}
	return out
}
