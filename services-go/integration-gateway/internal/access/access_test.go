package access

import (
	"errors"
	"testing"

	idv1 "gddd-cantho/libs/go/gen/proto/gddd/identity/v1"
)

func TestFromExternalResponse(t *testing.T) {
	yes, no := true, false
	active := &idv1.GetOfficerAccessContextResponse{OfficerId: "0193B8A4-7C1E-7D2A-9F3B-0000000000A1",
		AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE, PermissionCodes: []string{PermSyncResolve},
		Roles: []*idv1.OfficerRole{{RoleCode: "verification_officer"}}, EffectiveAdminUnitCodes: []string{"92TA"}}
	cases := []struct {
		name    string
		resp    *idv1.GetOfficerAccessContextByExternalIdResponse
		sid     string
		wantErr error
		anyErr  bool
	}{
		{name: "không sid, không kiểm phiên", resp: &idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: active}},
		{name: "sid, phiên còn hiệu lực", sid: "s-1",
			resp: &idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: active, SessionActive: &yes}},
		{name: "sid, phiên bị thu hồi", sid: "s-1", wantErr: ErrSessionInactive,
			resp: &idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: active, SessionActive: &no}},
		{name: "sid, thiếu trạng thái phiên thì đóng", sid: "s-1", wantErr: ErrSessionInactive,
			resp: &idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: active}},
		{name: "thiếu ngữ cảnh", anyErr: true, resp: &idv1.GetOfficerAccessContextByExternalIdResponse{}},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			c, err := FromExternalResponse(tc.resp, tc.sid)
			switch {
			case tc.wantErr != nil:
				if !errors.Is(err, tc.wantErr) {
					t.Fatalf("muốn %v, được %v", tc.wantErr, err)
				}
			case tc.anyErr:
				if err == nil {
					t.Fatal("phải lỗi")
				}
			default:
				if err != nil || c.OfficerID != "0193b8a4-7c1e-7d2a-9f3b-0000000000a1" || !c.Has(PermSyncResolve) ||
					c.AdminUnitCodes[0] != "92TA" {
					t.Fatalf("%+v %v", c, err)
				}
			}
		})
	}
}
