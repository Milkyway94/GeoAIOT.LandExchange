package access

import (
	"testing"

	idv1 "gddd-cantho/libs/go/gen/proto/gddd/identity/v1"
)

func TestFromResponse(t *testing.T) {
	resp := &idv1.GetOfficerAccessContextResponse{OfficerId: "o1", AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE,
		Roles:           []*idv1.OfficerRole{{RoleCode: "unit_leader", RequiresDataScope: true, CanViewCaseContent: true}},
		PermissionCodes: []string{PermAuditRead}, EffectiveAdminUnitCodes: []string{"31117"}, CanViewCaseContent: true}
	c := FromResponse(resp)
	if !c.Has(PermAuditRead) || c.HasUnscopedRole || len(c.AdminUnitCodes) != 1 || !c.CanViewCaseContent {
		t.Fatalf("lãnh đạo đơn vị: %+v", c)
	}
	resp.Roles = []*idv1.OfficerRole{{RoleCode: "system_admin", RequiresDataScope: false}}
	resp.CanViewCaseContent = false
	if c := FromResponse(resp); !c.HasUnscopedRole || c.CanViewCaseContent {
		t.Fatalf("quản trị hệ thống: %+v", c)
	}
	resp.AccountStatus = idv1.AccountStatus_ACCOUNT_STATUS_LOCKED
	if c := FromResponse(resp); c.Has(PermAuditRead) || c.HasUnscopedRole {
		t.Fatal("tài khoản bị khoá không có quyền nào")
	}
}
