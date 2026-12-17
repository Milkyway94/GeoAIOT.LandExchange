// Package identity gọi AccessService của identity-service (gddd.identity.v1, task T2.C2):
//   - GetOfficerAccessContextByExternalId: cán bộ theo sub của token, kèm kiểm phiên theo sid
//     (CC-106, QT-SS7) — ở MỖI yêu cầu, không cache, để thay đổi quyền có hiệu lực ngay (AC-005);
//   - ResolveCitizenBySubject: công dân theo vneid_subject_id của token (CC-106);
//   - BatchGetOfficerNames: họ tên, đơn vị của cán bộ để dựng OfficerRef và nhãn người thực hiện
//     (task T2.C3); không lưu bản sao tên;
//   - GetCitizenContactPreferences: kênh, chủ đề và địa chỉ nhận thông báo của công dân (CC-154).
//     Giá trị trả về là dữ liệu cá nhân: không ghi nhật ký, không lưu CSDL, chỉ đi vào thông điệp
//     tác vụ (trường address, QT-E3).
//
// CẦN CHỐT: T2.4-RECIPIENT-CONTACT (CC-154) — RPC là đề xuất của tài liệu, chờ bộ phận an toàn
// thông tin chấp nhận.
package identity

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

// Mã quyền dùng ở notification-service (docs/06 mục 2.8, bảng identity.permission).
const (
	PermTemplateRead    = "template.read"
	PermTemplateDraft   = "template.draft"
	PermTemplatePublish = "template.publish"
	// Tin tức (docs/04 mục 3.24, PM-3): soạn và phát hành là hai mã khác nhau.
	PermNewsDraft   = "news.draft"
	PermNewsPublish = "news.publish"
)

// Lỗi phân loại.
var (
	// ErrNotFound: identity-service không có cán bộ hoặc công dân mang khoá này.
	ErrNotFound = errors.New("không có tài khoản ứng với token")
	// ErrSessionInactive: phiên (sid) đã thu hồi, đăng xuất, quá hạn hay không thuộc cán bộ.
	ErrSessionInactive = errors.New("phiên cán bộ không còn hiệu lực")
)

// Officer là ngữ cảnh phân quyền hiện hành của một cán bộ.
type Officer struct {
	ID              string
	Active          bool
	RoleCodes       []string
	PermissionCodes []string
}

// Has cho biết cán bộ đang hoạt động và có mã quyền.
func (o Officer) Has(permission string) bool {
	return o.Active && slices.Contains(o.PermissionCodes, permission)
}

// PrimaryRole trả vai trò đầu tiên (audit_log.actor_role_code); rỗng khi không có.
func (o Officer) PrimaryRole() string {
	if len(o.RoleCodes) == 0 {
		return ""
	}
	return o.RoleCodes[0]
}

// Citizen là công dân tra theo vneid_subject_id.
type Citizen struct {
	ID     string
	Active bool
}

// Contact là lựa chọn kênh và địa chỉ nhận thông báo của công dân. Phone, Email là dữ liệu cá nhân.
type Contact struct {
	Active   bool
	Channels []string
	Topics   []string
	Phone    string
	Email    string
}

// Client gọi AccessService.
type Client struct {
	c idv1.AccessServiceClient
}

// New dựng Client trên kết nối có sẵn.
func New(cc grpc.ClientConnInterface) *Client {
	return &Client{c: idv1.NewAccessServiceClient(cc)}
}

func classify(rpc string, err error) error {
	if status.Code(err) == codes.NotFound {
		return ErrNotFound
	}
	// Chỉ mã và thông điệp gRPC; identity-service không đưa dữ liệu cá nhân vào thông điệp lỗi.
	return fmt.Errorf("gọi AccessService.%s: %s", rpc, status.Code(err))
}

// OfficerBySubject tra cán bộ theo sub; sid khác rỗng thì kiểm luôn phiên.
func (cl *Client) OfficerBySubject(ctx context.Context, subject, sid string) (Officer, error) {
	req := &idv1.GetOfficerAccessContextByExternalIdRequest{ExternalId: subject}
	if sid != "" {
		req.Sid = &sid
	}
	resp, err := cl.c.GetOfficerAccessContextByExternalId(ctx, req)
	if err != nil {
		return Officer{}, classify("GetOfficerAccessContextByExternalId", err)
	}
	return FromOfficerResponse(resp, sid)
}

// FromOfficerResponse kiểm phiên rồi chuyển phản hồi thành Officer. Tài khoản khác ACTIVE thì
// không có quyền nào.
func FromOfficerResponse(resp *idv1.GetOfficerAccessContextByExternalIdResponse, sid string) (Officer, error) {
	if sid != "" && (resp.SessionActive == nil || !resp.GetSessionActive()) {
		return Officer{}, ErrSessionInactive
	}
	ac := resp.GetAccessContext()
	if ac == nil || uuid.Validate(ac.GetOfficerId()) != nil {
		return Officer{}, errors.New("AccessService trả ngữ cảnh thiếu officer_id dạng UUID")
	}
	o := Officer{ID: strings.ToLower(ac.GetOfficerId()), Active: ac.GetAccountStatus() == idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE}
	if !o.Active {
		return o, nil
	}
	for _, r := range ac.GetRoles() {
		o.RoleCodes = append(o.RoleCodes, r.GetRoleCode())
	}
	o.PermissionCodes = slices.Clone(ac.GetPermissionCodes())
	return o, nil
}

// CitizenBySubject tra công dân theo vneid_subject_id.
func (cl *Client) CitizenBySubject(ctx context.Context, subject string) (Citizen, error) {
	resp, err := cl.c.ResolveCitizenBySubject(ctx, &idv1.ResolveCitizenBySubjectRequest{VneidSubjectId: subject})
	if err != nil {
		return Citizen{}, classify("ResolveCitizenBySubject", err)
	}
	if uuid.Validate(resp.GetCitizenId()) != nil {
		return Citizen{}, errors.New("AccessService trả citizen_id không phải UUID")
	}
	return Citizen{ID: strings.ToLower(resp.GetCitizenId()),
		Active: resp.GetAccountStatus() == idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE}, nil
}

// ContactOf trả lựa chọn kênh và địa chỉ nhận của công dân.
func (cl *Client) ContactOf(ctx context.Context, citizenID string) (Contact, error) {
	resp, err := cl.c.GetCitizenContactPreferences(ctx, &idv1.GetCitizenContactPreferencesRequest{CitizenId: citizenID})
	if err != nil {
		return Contact{}, classify("GetCitizenContactPreferences", err)
	}
	return Contact{
		Active:   resp.GetAccountStatus() == idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE,
		Channels: slices.Clone(resp.GetNotificationChannels()),
		Topics:   slices.Clone(resp.GetNotificationTopics()),
		Phone:    strings.TrimSpace(resp.GetPhone()),
		Email:    strings.TrimSpace(resp.GetEmail()),
	}, nil
}

// MaxOfficerNamesPerCall là số id tối đa mỗi lời gọi BatchGetOfficerNames (access_service.proto).
const MaxOfficerNamesPerCall = 200

// OfficerName là họ tên và đơn vị của một cán bộ (OfficerName của AccessService).
type OfficerName struct {
	ID       string
	FullName string
	UnitName string
}

// OfficerNames tra họ tên, đơn vị của các cán bộ theo officer.id, chia lô MaxOfficerNamesPerCall.
// id trùng hay không phải UUID bỏ qua; id không có ở identity-service vắng mặt trong kết quả.
func (cl *Client) OfficerNames(ctx context.Context, ids []string) (map[string]OfficerName, error) {
	uniq := make([]string, 0, len(ids))
	for _, id := range ids {
		id = strings.ToLower(id)
		if uuid.Validate(id) == nil && !slices.Contains(uniq, id) {
			uniq = append(uniq, id)
		}
	}
	out := make(map[string]OfficerName, len(uniq))
	for start := 0; start < len(uniq); start += MaxOfficerNamesPerCall {
		batch := uniq[start:min(start+MaxOfficerNamesPerCall, len(uniq))]
		resp, err := cl.c.BatchGetOfficerNames(ctx, &idv1.BatchGetOfficerNamesRequest{OfficerIds: batch})
		if err != nil {
			return nil, classify("BatchGetOfficerNames", err)
		}
		for _, o := range resp.GetOfficers() {
			id := strings.ToLower(o.GetOfficerId())
			if slices.Contains(batch, id) {
				out[id] = OfficerName{ID: id, FullName: strings.TrimSpace(o.GetFullName()), UnitName: strings.TrimSpace(o.GetUnitName())}
			}
		}
	}
	return out, nil
}

// OfficersInUnit trả mã cán bộ ACTIVE có vai trò đang hiệu lực roleCode và phạm vi dữ liệu phủ
// adminUnitCode (AccessService.ListOfficersForAssignment, task T2.C3; không bao giờ có system_admin).
// Không có ai: danh sách rỗng. id không phải UUID bỏ qua, trùng bỏ qua.
func (cl *Client) OfficersInUnit(ctx context.Context, roleCode, adminUnitCode string) ([]string, error) {
	resp, err := cl.c.ListOfficersForAssignment(ctx, &idv1.ListOfficersForAssignmentRequest{RoleCode: roleCode,
		AdminUnitCode: adminUnitCode})
	if err != nil {
		return nil, classify("ListOfficersForAssignment", err)
	}
	return officerIDs(resp.GetOfficers()), nil
}

// CityWideOfficers trả mã cán bộ ACTIVE có vai trò đang hiệu lực roleCode và phạm vi dữ liệu toàn thành phố
// (AccessService.ListCityWideOfficersByRole, task T4.C2; không bao giờ có system_admin): người nhận của sự kiện
// không gắn phường, xã. Không có ai: danh sách rỗng. id không phải UUID bỏ qua, trùng bỏ qua.
func (cl *Client) CityWideOfficers(ctx context.Context, roleCode string) ([]string, error) {
	resp, err := cl.c.ListCityWideOfficersByRole(ctx, &idv1.ListCityWideOfficersByRoleRequest{RoleCode: roleCode})
	if err != nil {
		return nil, classify("ListCityWideOfficersByRole", err)
	}
	return officerIDs(resp.GetOfficers()), nil
}

func officerIDs(officers []*idv1.OfficerName) []string {
	out := make([]string, 0, len(officers))
	for _, o := range officers {
		id := strings.ToLower(o.GetOfficerId())
		if uuid.Validate(id) == nil && !slices.Contains(out, id) {
			out = append(out, id)
		}
	}
	return out
}
