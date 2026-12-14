// Package access đọc ngữ cảnh phân quyền của cán bộ từ identity-service
// (gddd.identity.v1.AccessService.GetOfficerAccessContextByExternalId, CC-106, task T2.C2) ở MỖI
// yêu cầu, không cache, để thay đổi phạm vi có hiệu lực ngay (docs/06 mục 5.3, AC-005). Tra theo
// sub của token (officer.external_id); có sid thì kiểm luôn phiên (QT-SS7, KC-03).
package access

import (
	"context"
	"errors"
	"fmt"
	"slices"
	"strings"

	"github.com/google/uuid"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"

	idv1 "gddd-cantho/libs/go/gen/proto/gddd/identity/v1"
)

// Mã quyền dùng ở integration-gateway (docs/06 mục 2.2; bảng identity.permission).
const (
	// PermSyncResolve: xem và xử lý hàng đợi lỗi đồng bộ.
	PermSyncResolve = "parcel.sync.resolve"
	// PermSyncTrigger: chạy đồng bộ iLIS thủ công.
	PermSyncTrigger = "parcel.sync.trigger"
	// PermIntegrationLogRead: xem lịch sử phiên đồng bộ GET /admin/sync-jobs (task T2.C3).
	PermIntegrationLogRead = "integration.log.read"
	// PermIntegrationRead: xem danh sách và trạng thái đầu nối GET /admin/integrations, /admin/integrations/{code}
	// (identity V005, task T3.C1, docs/04 QT-IL8).
	PermIntegrationRead = "integration.read"
)

// ErrOfficerNotFound báo identity-service không có cán bộ mang mã này.
var ErrOfficerNotFound = errors.New("không có cán bộ")

// ErrSessionInactive báo phiên (sid) đã bị thu hồi, đăng xuất, quá hạn hay không thuộc cán bộ;
// identity-service không trả trạng thái phiên khi đã gửi sid cũng tính là không hoạt động (đóng).
var ErrSessionInactive = errors.New("phiên cán bộ không còn hiệu lực")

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

// Provider trả ngữ cảnh phân quyền theo sub của token realm cán bộ (officer.external_id). sid
// rỗng thì không kiểm phiên.
type Provider interface {
	OfficerAccess(ctx context.Context, subject, sid string) (Context, error)
}

// GRPCProvider gọi AccessService của identity-service.
type GRPCProvider struct {
	client idv1.AccessServiceClient
}

// NewGRPCProvider dựng GRPCProvider trên kết nối có sẵn.
func NewGRPCProvider(conn grpc.ClientConnInterface) *GRPCProvider {
	return &GRPCProvider{client: idv1.NewAccessServiceClient(conn)}
}

// OfficerAccess gọi GetOfficerAccessContextByExternalId. NOT_FOUND thành ErrOfficerNotFound; có
// sid mà session_active khác true thành ErrSessionInactive.
func (p *GRPCProvider) OfficerAccess(ctx context.Context, subject, sid string) (Context, error) {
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
	return FromExternalResponse(resp, sid)
}

// FromExternalResponse kiểm phiên rồi chuyển phản hồi tra theo external_id thành Context.
func FromExternalResponse(resp *idv1.GetOfficerAccessContextByExternalIdResponse, sid string) (Context, error) {
	if sid != "" && (resp.SessionActive == nil || !resp.GetSessionActive()) {
		return Context{}, ErrSessionInactive
	}
	ac := resp.GetAccessContext()
	if ac == nil || uuid.Validate(ac.GetOfficerId()) != nil {
		return Context{}, fmt.Errorf("AccessService trả ngữ cảnh thiếu officer_id dạng UUID")
	}
	c := FromResponse(ac)
	c.OfficerID = strings.ToLower(c.OfficerID)
	return c, nil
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

// Các mã quyền nhật ký gọi kết nối (docs/06 mục 2.2 dòng "Nhật ký gọi kết nối", task T3.1).
const (
	// PermIntegrationVerboseEnable: bật, tắt ghi tạm nội dung thông điệp (Duyệt: cần người duyệt khác).
	PermIntegrationVerboseEnable = "integration.log.verbose_enable"
	// PermIntegrationLogExport: kết xuất nhật ký gọi kết nối.
	PermIntegrationLogExport = "integration.log.export"
	// PermConfigIntegration: cấu hình đầu nối và lịch đồng bộ.
	PermConfigIntegration = "config.integration"
)

// ByIDProvider đọc ngữ cảnh phân quyền theo identity.officer.id (người duyệt ghi tạm nội dung, QT-IL3).
type ByIDProvider interface {
	OfficerAccessByID(ctx context.Context, officerID string) (Context, error)
}

// OfficerAccessByID gọi AccessService.GetOfficerAccessContext. NOT_FOUND thành ErrOfficerNotFound.
func (p *GRPCProvider) OfficerAccessByID(ctx context.Context, officerID string) (Context, error) {
	resp, err := p.client.GetOfficerAccessContext(ctx, &idv1.GetOfficerAccessContextRequest{OfficerId: officerID})
	if err != nil {
		if status.Code(err) == codes.NotFound {
			return Context{}, ErrOfficerNotFound
		}
		return Context{}, fmt.Errorf("gọi AccessService.GetOfficerAccessContext: %w", err)
	}
	c := FromResponse(resp)
	c.OfficerID = strings.ToLower(c.OfficerID)
	return c, nil
}
