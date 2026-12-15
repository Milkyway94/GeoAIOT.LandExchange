package identity

import (
	"context"
	"errors"
	"fmt"
	"strings"
	"testing"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"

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

// fakeAccess chỉ hiện thực BatchGetOfficerNames; ghi các lô đã gọi.
type fakeAccess struct {
	idv1.AccessServiceClient
	batches [][]string
}

func (f *fakeAccess) BatchGetOfficerNames(_ context.Context, r *idv1.BatchGetOfficerNamesRequest, _ ...grpc.CallOption) (*idv1.BatchGetOfficerNamesResponse, error) {
	f.batches = append(f.batches, r.GetOfficerIds())
	out := &idv1.BatchGetOfficerNamesResponse{}
	for _, id := range r.GetOfficerIds() {
		out.Officers = append(out.Officers, &idv1.OfficerName{OfficerId: strings.ToUpper(id), FullName: " Tên " + id[len(id)-3:] + " ", UnitName: "Đơn vị"})
	}
	// Bản ghi lạ không thuộc lô bị bỏ.
	out.Officers = append(out.Officers, &idv1.OfficerName{OfficerId: "0193b8a4-7c1e-7d2a-9f3b-ffffffffffff", FullName: "Lạ"})
	return out, nil
}

func TestOfficerNamesBatchesAndDedups(t *testing.T) {
	f := &fakeAccess{}
	cl := &Client{c: f}
	var ids []string
	for i := 0; i < MaxOfficerNamesPerCall+5; i++ {
		ids = append(ids, fmt.Sprintf("0193b8a4-7c1e-7d2a-9f3b-%012d", i))
	}
	ids = append(ids, strings.ToUpper(ids[0]), "khong-phai-uuid")
	got, err := cl.OfficerNames(context.Background(), ids)
	if err != nil {
		t.Fatal(err)
	}
	if len(f.batches) != 2 || len(f.batches[0]) != MaxOfficerNamesPerCall || len(f.batches[1]) != 5 {
		t.Fatalf("chia lô %d, bỏ trùng và id sai dạng: %d lô", MaxOfficerNamesPerCall, len(f.batches))
	}
	if len(got) != MaxOfficerNamesPerCall+5 || got[ids[1]].FullName != "Tên 001" || got[ids[1]].UnitName != "Đơn vị" {
		t.Fatalf("%d %+v", len(got), got[ids[1]])
	}
	if n, err := cl.OfficerNames(context.Background(), nil); err != nil || len(n) != 0 || len(f.batches) != 2 {
		t.Fatal("không có id thì không gọi")
	}
}

// fakeLeaders hiện thực ListOfficersForAssignment.
type fakeLeaders struct {
	idv1.AccessServiceClient
	req *idv1.ListOfficersForAssignmentRequest
}

func (f *fakeLeaders) ListOfficersForAssignment(_ context.Context, r *idv1.ListOfficersForAssignmentRequest, _ ...grpc.CallOption) (*idv1.ListOfficersForAssignmentResponse, error) {
	f.req = r
	return &idv1.ListOfficersForAssignmentResponse{Officers: []*idv1.OfficerName{
		{OfficerId: "0193B8A4-7C1E-7D2A-9F3B-0000000000A1"}, {OfficerId: "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"},
		{OfficerId: "khong-phai-uuid"}, {OfficerId: "0193b8a4-7c1e-7d2a-9f3b-0000000000a2"}}}, nil
}

func TestOfficersInUnit(t *testing.T) {
	f := &fakeLeaders{}
	got, err := (&Client{c: f}).OfficersInUnit(context.Background(), "unit_leader", "92TA")
	if err != nil {
		t.Fatal(err)
	}
	if f.req.GetRoleCode() != "unit_leader" || f.req.GetAdminUnitCode() != "92TA" {
		t.Fatalf("yêu cầu sai: %+v", f.req)
	}
	if len(got) != 2 || got[0] != "0193b8a4-7c1e-7d2a-9f3b-0000000000a1" || got[1] != "0193b8a4-7c1e-7d2a-9f3b-0000000000a2" {
		t.Fatalf("bỏ trùng, bỏ id sai dạng, chữ thường: %v", got)
	}
}

// fakeCityWide hiện thực ListCityWideOfficersByRole.
type fakeCityWide struct {
	idv1.AccessServiceClient
	req *idv1.ListCityWideOfficersByRoleRequest
	err error
}

func (f *fakeCityWide) ListCityWideOfficersByRole(_ context.Context, r *idv1.ListCityWideOfficersByRoleRequest, _ ...grpc.CallOption) (*idv1.ListCityWideOfficersByRoleResponse, error) {
	f.req = r
	if f.err != nil {
		return nil, f.err
	}
	return &idv1.ListCityWideOfficersByRoleResponse{Officers: []*idv1.OfficerName{
		{OfficerId: "0193B8A4-7C1E-7D2A-9F3B-0000000000B1"}, {OfficerId: "0193b8a4-7c1e-7d2a-9f3b-0000000000b1"},
		{OfficerId: ""}}}, nil
}

func TestCityWideOfficers(t *testing.T) {
	f := &fakeCityWide{}
	got, err := (&Client{c: f}).CityWideOfficers(context.Background(), "unit_leader")
	if err != nil || f.req.GetRoleCode() != "unit_leader" {
		t.Fatalf("%v %+v", err, f.req)
	}
	if len(got) != 1 || got[0] != "0193b8a4-7c1e-7d2a-9f3b-0000000000b1" {
		t.Fatalf("bỏ trùng, bỏ id rỗng, chữ thường: %v", got)
	}
	f.err = status.Error(codes.Unavailable, "ngừng")
	if _, err := (&Client{c: f}).CityWideOfficers(context.Background(), "unit_leader"); err == nil {
		t.Fatal("lỗi gRPC phải trả lỗi để thử lại")
	}
}
