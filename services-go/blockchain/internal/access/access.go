// Package access đọc ngữ cảnh phân quyền của cán bộ từ identity-service
// (gddd.identity.v1.AccessService.GetOfficerAccessContextByExternalId, T2.C2) theo claim sub và sid
// của token, ở MỖI yêu cầu, không cache, để thay đổi quyền, phạm vi và thu hồi phiên có hiệu lực
// ngay (docs/06 mục 5.3, AC-005, KC-03). Theo mẫu services-go/integration-gateway/internal/access.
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

// Mã quyền dùng ở blockchain-service (docs/06 mục 2.4; bảng identity.permission).
const (
	// PermAuditRead: xem nhật ký kiểm toán (theo phạm vi; quản trị hệ thống toàn thành phố) và trạng
	// thái các lớp sổ cái (docs/06 mục 2.5 cuối).
	PermAuditRead = "audit.read"
	// PermAuditReadOwn: xem nhật ký của chính mình.
	PermAuditReadOwn = "audit.read_own"
	// PermSecurityAlertRead: xem và ghi nhận đã xem cảnh báo bảo mật (docs/06 mục 2.4: quản trị hệ thống
	// "Có", lãnh đạo đơn vị "Phạm vi").
	PermSecurityAlertRead = "security.alert.read"
)

// maxNameBatch là số officer_id tối đa một lần gọi BatchGetOfficerNames (access_service.proto).
const maxNameBatch = 200

// OfficerName là họ tên và đơn vị của một cán bộ (OfficerRef của OpenAPI).
type OfficerName struct {
	FullName string
	UnitName string
}

// ErrOfficerNotFound báo identity-service không có cán bộ mang sub này.
var ErrOfficerNotFound = errors.New("không có cán bộ")

// Context là ngữ cảnh phân quyền hiện hành của một cán bộ.
type Context struct {
	OfficerID       string
	Active          bool
	RoleCodes       []string
	PermissionCodes []string
	// Roles là vai trò đang hiệu lực kèm mã quyền của riêng từng vai trò (OfficerRole.permission_codes, T2.C10),
	// dùng chọn vai trò thẩm quyền theo docs/06 AC-060.
	Roles      []Role
	IsCityWide bool
	// AdminUnitCodes là mã phường, xã đã giải từ phạm vi; rỗng khi IsCityWide.
	AdminUnitCodes []string
	// HasUnscopedRole: có vai trò đang hiệu lực với role.requires_data_scope = false (quản trị hệ
	// thống, D-01). docs/06 mục 2.4 ghi "Có" (không theo phạm vi) cho quyền của vai trò này.
	HasUnscopedRole    bool
	CanViewCaseContent bool
	// SessionActive: kết quả kiểm phiên theo sid; nil khi không gửi sid.
	SessionActive *bool
}

// Role là một vai trò đang hiệu lực và mã quyền của riêng vai trò đó.
type Role struct {
	Code            string
	PermissionCodes []string
}

// authorityOrder là thứ tự cố định chọn vai trò thẩm quyền (docs/06 AC-060).
var authorityOrder = []string{"receiving_officer", "verification_officer", "unit_leader", "statistics_officer", "system_admin"}

// AuthorityRole chọn vai trò thẩm quyền của thao tác cần mã quyền permission (docs/06 AC-060): vai trò đầu tiên theo
// thứ tự cố định có mã quyền đó. Khi identity-service không trả mã quyền theo vai trò (mọi danh sách rỗng): đúng một
// vai trò thì trả vai trò đó, nhiều vai trò thì rỗng (không đoán).
func (c Context) AuthorityRole(permission string) string {
	anyPerms := false
	for _, r := range c.Roles {
		anyPerms = anyPerms || len(r.PermissionCodes) > 0
	}
	if !anyPerms {
		if len(c.RoleCodes) == 1 {
			return c.RoleCodes[0]
		}
		return ""
	}
	for _, code := range authorityOrder {
		for _, r := range c.Roles {
			if r.Code == code && slices.Contains(r.PermissionCodes, permission) {
				return code
			}
		}
	}
	return ""
}

// Has cho biết cán bộ đang hoạt động và có mã quyền.
func (c Context) Has(permission string) bool {
	return c.Active && slices.Contains(c.PermissionCodes, permission)
}

// Provider trả ngữ cảnh phân quyền theo sub (và sid nếu có) và họ tên cán bộ.
type Provider interface {
	OfficerAccessBySubject(ctx context.Context, subject, sid string) (Context, error)
	// OfficerNames trả họ tên, đơn vị theo officer.id; id không có thì vắng trong kết quả.
	OfficerNames(ctx context.Context, ids []string) (map[string]OfficerName, error)
}

// GRPCProvider gọi AccessService của identity-service.
type GRPCProvider struct {
	client idv1.AccessServiceClient
}

// NewGRPCProvider dựng GRPCProvider trên kết nối có sẵn.
func NewGRPCProvider(conn grpc.ClientConnInterface) *GRPCProvider {
	return &GRPCProvider{client: idv1.NewAccessServiceClient(conn)}
}

// OfficerAccessBySubject gọi GetOfficerAccessContextByExternalId. NOT_FOUND thành ErrOfficerNotFound.
func (p *GRPCProvider) OfficerAccessBySubject(ctx context.Context, subject, sid string) (Context, error) {
	req := &idv1.GetOfficerAccessContextByExternalIdRequest{ExternalId: subject}
	if sid != "" {
		req.Sid = &sid
	}
	resp, err := p.client.GetOfficerAccessContextByExternalId(ctx, req)
	if err != nil {
		if status.Code(err) == codes.NotFound {
			return Context{}, ErrOfficerNotFound
		}
		return Context{}, fmt.Errorf("gọi AccessService.GetOfficerAccessContextByExternalId: %w", err)
	}
	c := FromResponse(resp.GetAccessContext())
	if resp.SessionActive != nil {
		v := resp.GetSessionActive()
		c.SessionActive = &v
	}
	return c, nil
}

// OfficerNames gọi BatchGetOfficerNames (T2.C3), mỗi lần tối đa 200 id.
func (p *GRPCProvider) OfficerNames(ctx context.Context, ids []string) (map[string]OfficerName, error) {
	out := map[string]OfficerName{}
	for start := 0; start < len(ids); start += maxNameBatch {
		end := min(start+maxNameBatch, len(ids))
		resp, err := p.client.BatchGetOfficerNames(ctx, &idv1.BatchGetOfficerNamesRequest{OfficerIds: ids[start:end]})
		if err != nil {
			return nil, fmt.Errorf("gọi AccessService.BatchGetOfficerNames: %w", err)
		}
		for _, o := range resp.GetOfficers() {
			out[o.GetOfficerId()] = OfficerName{FullName: o.GetFullName(), UnitName: o.GetUnitName()}
		}
	}
	return out, nil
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
		c.Roles = append(c.Roles, Role{Code: r.GetRoleCode(), PermissionCodes: slices.Clone(r.GetPermissionCodes())})
		c.HasUnscopedRole = c.HasUnscopedRole || !r.GetRequiresDataScope()
	}
	c.PermissionCodes = slices.Clone(resp.GetPermissionCodes())
	c.IsCityWide = resp.GetIsCityWide()
	if !c.IsCityWide {
		c.AdminUnitCodes = slices.Clone(resp.GetEffectiveAdminUnitCodes())
	}
	c.CanViewCaseContent = resp.GetCanViewCaseContent()
	return c
}
