package adminapi

import (
	"testing"

	"gddd-cantho/services-go/blockchain/internal/access"
)

// QT-AA1: nhãn hiển thị "<họ tên> (<tên vai trò thẩm quyền>)", không bao giờ dạng officer:<uuid>.
func TestActorLabelQTAA1(t *testing.T) {
	cases := []struct{ name, role, want string }{
		{"Nguyễn Văn A", "verification_officer", "Nguyễn Văn A (Cán bộ xác thực)"},
		{"", "unit_leader", "Lãnh đạo đơn vị"},
		{"  ", "system_admin", "Quản trị hệ thống"},
		{"Trần Thị B", "", "Trần Thị B"},
		{"Trần Thị B", "statistics_officer", "Trần Thị B"},
		{"", "", "Cán bộ"},
	}
	for _, c := range cases {
		if got := ActorLabel(c.name, c.role); got != c.want {
			t.Errorf("ActorLabel(%q, %q) = %q, muốn %q", c.name, c.role, got, c.want)
		}
	}
}

// docs/06 AC-060: vai trò thẩm quyền theo thứ tự cố định và mã quyền của riêng từng vai trò.
func TestAuthorityRoleAC060(t *testing.T) {
	ctx := access.Context{Active: true, RoleCodes: []string{"system_admin", "unit_leader"},
		Roles: []access.Role{{Code: "system_admin", PermissionCodes: []string{"audit.read", "security.alert.read"}},
			{Code: "unit_leader", PermissionCodes: []string{"audit.read_own", "security.alert.read"}}}}
	if got := ctx.AuthorityRole("security.alert.read"); got != "unit_leader" {
		t.Fatalf("security.alert.read: %q", got)
	}
	if got := ctx.AuthorityRole("audit.read"); got != "system_admin" {
		t.Fatalf("audit.read: %q", got)
	}
	if got := ctx.AuthorityRole("case.approve"); got != "" {
		t.Fatalf("không vai trò nào có quyền: %q", got)
	}
	old := access.Context{RoleCodes: []string{"system_admin", "unit_leader"}, Roles: []access.Role{{Code: "system_admin"}, {Code: "unit_leader"}}}
	if got := old.AuthorityRole("audit.read"); got != "" {
		t.Fatalf("identity cũ, nhiều vai trò: phải rỗng, được %q", got)
	}
	one := access.Context{RoleCodes: []string{"system_admin"}, Roles: []access.Role{{Code: "system_admin"}}}
	if got := one.AuthorityRole("audit.read"); got != "system_admin" {
		t.Fatalf("identity cũ, một vai trò: %q", got)
	}
	if p := permissionFor(access.Context{Active: true, PermissionCodes: []string{"audit.read_own"}}, actionProofRead); p != "audit.read_own" {
		t.Fatalf("proof không có audit.read: %q", p)
	}
}
