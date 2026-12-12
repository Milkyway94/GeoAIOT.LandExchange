package identity

import (
	"errors"
	"testing"

	idv1 "gddd-cantho/libs/go/gen/proto/gddd/identity/v1"
)

func TestFromOfficerResponse(t *testing.T) {
	active, inactive := true, false
	ctx := &idv1.GetOfficerAccessContextResponse{OfficerId: "0193B8A4-7C1E-7D2A-9F3B-0000000000E1",
		AccountStatus:   idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE,
		Roles:           []*idv1.OfficerRole{{RoleCode: "unit_leader"}},
		PermissionCodes: []string{PermTemplatePublish}}
	o, err := FromOfficerResponse(&idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: ctx, SessionActive: &active}, "sid")
	if err != nil || o.ID != "0193b8a4-7c1e-7d2a-9f3b-0000000000e1" || !o.Has(PermTemplatePublish) || o.Has(PermTemplateDraft) ||
		o.PrimaryRole() != "unit_leader" {
		t.Fatalf("%+v %v", o, err)
	}
	for name, resp := range map[string]*idv1.GetOfficerAccessContextByExternalIdResponse{
		"phiên đã thu hồi":     {AccessContext: ctx, SessionActive: &inactive},
		"không trả trạng thái": {AccessContext: ctx},
	} {
		if _, err := FromOfficerResponse(resp, "sid"); !errors.Is(err, ErrSessionInactive) {
			t.Errorf("%s: %v", name, err)
		}
	}
	if _, err := FromOfficerResponse(&idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: ctx}, ""); err != nil {
		t.Fatalf("không gửi sid thì không kiểm phiên: %v", err)
	}
	locked := &idv1.GetOfficerAccessContextResponse{OfficerId: ctx.OfficerId, AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_LOCKED,
		PermissionCodes: []string{PermTemplatePublish}}
	o, _ = FromOfficerResponse(&idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: locked}, "")
	if o.Active || o.Has(PermTemplatePublish) {
		t.Fatal("tài khoản khoá không có quyền nào")
	}
	if _, err := FromOfficerResponse(&idv1.GetOfficerAccessContextByExternalIdResponse{}, ""); err == nil {
		t.Fatal("thiếu officer_id phải lỗi")
	}
}
