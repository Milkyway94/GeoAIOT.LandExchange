// Package access đọc ngữ cảnh phân quyền của cán bộ từ identity-service
// (gddd.identity.v1.AccessService.GetOfficerAccessContext) ở MỖI yêu cầu, không cache, để thay
// đổi phạm vi có hiệu lực ngay (docs/06 mục 5.3, AC-005).
package access

import (
	"context"
	"errors"
	"fmt"
	"slices"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"

	idv1 "gddd-cantho/libs/go/gen/proto/gddd/identity/v1"
)

// Mã quyền dùng ở integration-gateway (docs/06 mục 2.2; bảng identity.permission).
const (
	// PermSyncResolve: xem và xử lý hàng đợi lỗi đồng bộ.
	PermSyncResolve = "parcel.sync.resolve"
	// PermSyncTrigger: chạy đồng bộ iLIS thủ công và xem lịch sử phiên.
	PermSyncTrigger = "parcel.sync.trigger"
)

// ErrOfficerNotFound báo identity-service không có cán bộ mang mã này.
var ErrOfficerNotFound = errors.New("không có cán bộ")

// Context là ngữ cảnh phân quyền hiện hành của một cán bộ.
type Context struct {
	OfficerID       string
	Active          bool
	RoleCodes       []string
	PermissionCodes []string
	IsCityWide      bool
	// AdminUnitCodes là mã phường, xã đã giải từ phạm vi; rỗng khi IsCityWide.
	AdminUnitCodes     []string
	CanViewCaseContent bool
	// AllowPersonalData: có ít nhất một dòng phạm vi đang hiệu lực cho xem dữ liệu cá nhân (AC-003).
	AllowPersonalData bool
}

// Has cho biết cán bộ đang hoạt động và có mã quyền.
func (c Context) Has(permission string) bool {
	return c.Active && slices.Contains(c.PermissionCodes, permission)
}

// PrimaryRole trả vai trò đầu tiên (audit_log.actor_role_code); rỗng khi không có.
func (c Context) PrimaryRole() string {
	if len(c.RoleCodes) == 0 {
		return ""
	}
	return c.RoleCodes[0]
}

// Provider trả ngữ cảnh phân quyền theo officer.id.
type Provider interface {
	OfficerAccess(ctx context.Context, officerID string) (Context, error)
}

// GRPCProvider gọi AccessService của identity-service.
type GRPCProvider struct {
	client idv1.AccessServiceClient
}

// NewGRPCProvider dựng GRPCProvider trên kết nối có sẵn.
func NewGRPCProvider(conn grpc.ClientConnInterface) *GRPCProvider {
	return &GRPCProvider{client: idv1.NewAccessServiceClient(conn)}
}

// OfficerAccess gọi GetOfficerAccessContext. NOT_FOUND thành ErrOfficerNotFound.
func (p *GRPCProvider) OfficerAccess(ctx context.Context, officerID string) (Context, error) {
	resp, err := p.client.GetOfficerAccessContext(ctx, &idv1.GetOfficerAccessContextRequest{OfficerId: officerID})
	if err != nil {
		if status.Code(err) == codes.NotFound {
			return Context{}, ErrOfficerNotFound
		}
		return Context{}, fmt.Errorf("gọi AccessService.GetOfficerAccessContext: %w", err)
	}
	return FromResponse(resp), nil
}

// FromResponse chuyển phản hồi gRPC thành Context. Tài khoản khác ACTIVE thì không có quyền nào.
func FromResponse(resp *idv1.GetOfficerAccessContextResponse) Context {
	c := Context{OfficerID: resp.GetOfficerId(),
		Active: resp.GetAccountStatus() == idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE}
	if !c.Active {
		return c
	}
	for _, r := range resp.GetRoles() {
		c.RoleCodes = append(c.RoleCodes, r.GetRoleCode())
	}
	c.PermissionCodes = slices.Clone(resp.GetPermissionCodes())
	c.IsCityWide = resp.GetIsCityWide()
	if !c.IsCityWide {
		c.AdminUnitCodes = slices.Clone(resp.GetEffectiveAdminUnitCodes())
	}
	c.CanViewCaseContent = resp.GetCanViewCaseContent()
	for _, s := range resp.GetDataScopes() {
		c.AllowPersonalData = c.AllowPersonalData || s.GetAllowPersonalData()
	}
	return c
}
