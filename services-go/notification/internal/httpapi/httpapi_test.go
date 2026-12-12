package httpapi

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"gddd-cantho/services-go/notification/internal/auth"
	"gddd-cantho/services-go/notification/internal/identity"
	"gddd-cantho/services-go/notification/internal/outbox"
	"gddd-cantho/services-go/notification/internal/store"
)

const (
	me      = "0193b8a4-7c1e-7d2a-9f3b-0000000000c1"
	other   = "0193b8a4-7c1e-7d2a-9f3b-0000000000c2"
	nid     = "0193b8a4-7c1e-7d2a-9f3b-0000000000f1"
	officer = "0193b8a4-7c1e-7d2a-9f3b-0000000000e1"
	draftID = "0193b8a4-7c1e-7d2a-9f3b-0000000000d1"
)

// fakeVerifier: token "<subject>" hợp lệ; "sai" không hợp lệ; rỗng là thiếu token.
type fakeVerifier struct{}

func (fakeVerifier) FromRequest(r *http.Request) (auth.Principal, error) {
	tok, _ := strings.CutPrefix(r.Header.Get("Authorization"), "Bearer ")
	switch tok {
	case "":
		return auth.Principal{}, auth.ErrMissingToken
	case "sai":
		return auth.Principal{}, auth.ErrInvalidToken
	}
	return auth.Principal{Subject: tok, SessionID: "sid-" + tok, Name: "Cán bộ " + tok}, nil
}

// fakeDirectory: công dân "vneid-me" → me, "vneid-khoa" bị khoá; cán bộ theo sub có quyền ghi
// trong perms; "revoked" là phiên đã thu hồi.
type fakeDirectory struct{ perms map[string][]string }

func (d fakeDirectory) CitizenBySubject(_ context.Context, sub string) (identity.Citizen, error) {
	switch sub {
	case "vneid-me":
		return identity.Citizen{ID: me, Active: true}, nil
	case "vneid-khoa":
		return identity.Citizen{ID: other, Active: false}, nil
	case "vneid-loi":
		return identity.Citizen{}, errors.New("identity-service không trả lời")
	}
	return identity.Citizen{}, identity.ErrNotFound
}

func (d fakeDirectory) OfficerBySubject(_ context.Context, sub, sid string) (identity.Officer, error) {
	if sub == "revoked" {
		return identity.Officer{}, identity.ErrSessionInactive
	}
	p, ok := d.perms[sub]
	if !ok {
		return identity.Officer{}, identity.ErrNotFound
	}
	if sid != "sid-"+sub {
		return identity.Officer{}, errors.New("sid không được chuyển")
	}
	id := officer
	if sub == "leader" {
		id = other
	}
	return identity.Officer{ID: id, Active: sub != "locked", RoleCodes: []string{"unit_leader"}, PermissionCodes: p}, nil
}

type fakeInbox struct {
	gotRec              store.Recipient
	gotUnread           bool
	gotLimit, gotOffset int
}

func (f *fakeInbox) ListInbox(_ context.Context, r store.Recipient, unread bool, limit, offset int) ([]store.InboxItem, int, error) {
	f.gotRec, f.gotUnread, f.gotLimit, f.gotOffset = r, unread, limit, offset
	return []store.InboxItem{{ID: nid}}, 41, nil
}

func (f *fakeInbox) MarkRead(_ context.Context, r store.Recipient, id string) (store.InboxItem, error) {
	f.gotRec = r
	if id != nid {
		return store.InboxItem{}, store.ErrNotFound
	}
	return store.InboxItem{ID: id, Status: "read"}, nil
}

func server(t *testing.T, ready error, tpl Templates) (*httptest.Server, *fakeInbox) {
	t.Helper()
	in := &fakeInbox{}
	dir := fakeDirectory{perms: map[string][]string{
		"admin":  {"template.read", "template.draft"},
		"leader": {"template.read", "template.publish"},
		"recv":   {"template.read"},
		"locked": {"template.read"},
		"none":   {},
	}}
	h := &Handler{Inbox: in, Templates: tpl, Citizen: fakeVerifier{}, Officer: fakeVerifier{}, Directory: dir,
		Ready: func(context.Context) error { return ready }, Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Now: func() time.Time { return time.Date(2026, 12, 13, 8, 0, 0, 0, time.UTC) }}
	ts := httptest.NewServer(h.Routes())
	t.Cleanup(ts.Close)
	return ts, in
}

func doBody(t *testing.T, ts *httptest.Server, method, path, token, body string, hdr map[string]string) (int, map[string]any) {
	t.Helper()
	var rd io.Reader
	if body != "" {
		rd = strings.NewReader(body)
	}
	req, _ := http.NewRequest(method, ts.URL+path, rd)
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
	}
	for k, v := range hdr {
		req.Header.Set(k, v)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = resp.Body.Close() }()
	var m map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&m)
	return resp.StatusCode, m
}

func do(t *testing.T, ts *httptest.Server, method, path, token string) (int, map[string]any) {
	t.Helper()
	return doBody(t, ts, method, path, token, "", nil)
}

func errCode(b map[string]any) any {
	if e, ok := b["error"].(map[string]any); ok {
		return e["code"]
	}
	return nil
}

func TestHealth(t *testing.T) {
	ts, _ := server(t, nil, nil)
	if c, _ := do(t, ts, "GET", "/healthz", ""); c != 200 {
		t.Fatal(c)
	}
	if c, _ := do(t, ts, "GET", "/readyz", ""); c != 200 {
		t.Fatal(c)
	}
	ts2, _ := server(t, errors.New("db"), nil)
	if c, _ := do(t, ts2, "GET", "/readyz", ""); c != 503 {
		t.Fatal(c)
	}
}

func TestInboxFourRoutesScopedToCaller(t *testing.T) {
	ts, in := server(t, nil, nil)
	code, body := do(t, ts, "GET", "/api/v1/notifications?page=3&page_size=10&unread_only=true&recipient_id="+other, "vneid-me")
	if code != 200 {
		t.Fatalf("%d %v", code, body)
	}
	if in.gotRec != (store.Recipient{Kind: "citizen", ID: me}) || !in.gotUnread || in.gotLimit != 10 || in.gotOffset != 20 {
		t.Fatalf("công dân tra qua ResolveCitizenBySubject, phạm vi lấy từ token: %+v", in)
	}
	meta := body["meta"].(map[string]any)
	if meta["total_items"].(float64) != 41 || meta["total_pages"].(float64) != 5 {
		t.Fatalf("meta: %v", meta)
	}
	if c, _ := do(t, ts, "GET", "/api/v1/admin/notifications", "none"); c != 200 || in.gotRec != (store.Recipient{Kind: "officer", ID: officer}) {
		t.Fatalf("cán bộ tra qua ExternalId, không cần mã quyền: %d %+v", c, in.gotRec)
	}
	if c, b := do(t, ts, "POST", "/api/v1/notifications/"+nid+"/read", "vneid-me"); c != 200 || b["data"].(map[string]any)["status"] != "read" {
		t.Fatalf("%d %v", c, b)
	}
	if c, _ := do(t, ts, "POST", "/api/v1/admin/notifications/"+nid+"/read", "none"); c != 200 || in.gotRec.Kind != "officer" {
		t.Fatalf("cán bộ đánh dấu đã đọc: %d", c)
	}
	if c, _ := do(t, ts, "POST", "/api/v1/notifications/"+other+"/read", "vneid-me"); c != 404 {
		t.Fatalf("thông báo không thuộc người gọi phải 404: %d", c)
	}
	if c, _ := do(t, ts, "POST", "/api/v1/notifications/abc/read", "vneid-me"); c != 404 {
		t.Fatalf("id sai dạng phải 404: %d", c)
	}
	for _, q := range []string{"page=0", "page_size=101", "unread_only=x", "page=a"} {
		if c, b := do(t, ts, "GET", "/api/v1/notifications?"+q, "vneid-me"); c != 400 {
			t.Errorf("%s: %d %v", q, c, b)
		}
	}
	cases := []struct {
		method, path, tok string
		code              int
		err               string
	}{
		{"GET", "/api/v1/notifications", "", 401, "AUTH_REQUIRED"},
		{"GET", "/api/v1/notifications", "sai", 401, "AUTH_TOKEN_INVALID"},
		{"GET", "/api/v1/notifications", "vneid-khong-co", 401, "AUTH_TOKEN_INVALID"},
		{"GET", "/api/v1/notifications", "vneid-khoa", 403, "PERMISSION_DENIED"},
		{"GET", "/api/v1/notifications", "vneid-loi", 500, "INTERNAL_ERROR"},
		{"GET", "/api/v1/admin/notifications", "revoked", 401, "AUTH_TOKEN_INVALID"},
		{"GET", "/api/v1/admin/notifications", "khong-co", 401, "AUTH_TOKEN_INVALID"},
		{"GET", "/api/v1/admin/notifications", "locked", 403, "PERMISSION_DENIED"},
		{"POST", "/api/v1/admin/notifications/" + nid + "/read", "", 401, "AUTH_REQUIRED"},
	}
	for _, c := range cases {
		if code, b := do(t, ts, c.method, c.path, c.tok); code != c.code || errCode(b) != c.err {
			t.Errorf("%s %s %s: %d %v", c.method, c.path, c.tok, code, b)
		}
	}
}

// fakeTemplates ghi lời gọi và trả lỗi theo cấu hình.
type fakeTemplates struct {
	err       error
	gotBy     outbox.Officer
	gotIf     int
	gotIn     store.DraftInput
	gotEff    *time.Time
	gotReason string
}

func (f *fakeTemplates) ListTemplates(context.Context, int, int) ([]store.TemplateHeader, int, error) {
	return []store.TemplateHeader{{Code: "case_state_changed", Name: "x", Topic: "case_state", Channels: []string{"in_app"}, Status: "published"}}, 1, f.err
}

func (f *fakeTemplates) GetTemplate(context.Context, string) (store.TemplateHeader, []store.TemplateVersion, error) {
	return store.TemplateHeader{Code: "case_state_changed", Channels: []string{"in_app"}}, []store.TemplateVersion{{ID: draftID, VersionNo: 1}}, f.err
}

func (f *fakeTemplates) GetDraft(context.Context, string, string) (store.TemplateHeader, store.TemplateVersion, error) {
	sb := "HS {{case_code}}"
	return store.TemplateHeader{Code: "case_state_changed", Channels: []string{"in_app", "sms"}},
		store.TemplateVersion{ID: draftID, Code: "case_state_changed", VersionNo: 2, Status: "draft", Title: "Hồ sơ {{case_code}}",
			Body: "Nội dung {{case_code}}", ShortBody: &sb, Placeholders: []string{"case_code"},
			SampleData: map[string]string{"case_code": "HS-2026-000001"}}, f.err
}

func (f *fakeTemplates) CreateDraft(_ context.Context, _, by string, in store.DraftInput) (store.TemplateVersion, error) {
	f.gotBy.ID, f.gotIn = by, in
	return store.TemplateVersion{ID: draftID, Version: 1, Status: "draft"}, f.err
}

func (f *fakeTemplates) UpdateDraft(_ context.Context, _, _ string, ifMatch int, in store.DraftInput) (store.TemplateVersion, error) {
	f.gotIf, f.gotIn = ifMatch, in
	return store.TemplateVersion{ID: draftID, Version: ifMatch + 1}, f.err
}

func (f *fakeTemplates) Publish(_ context.Context, _, _ string, by outbox.Officer, eff *time.Time, _ string, _ time.Time) (store.TemplateVersion, error) {
	f.gotBy, f.gotEff = by, eff
	return store.TemplateVersion{ID: draftID, Status: "published"}, f.err
}

func (f *fakeTemplates) Withdraw(_ context.Context, _ string, _ int, by outbox.Officer, reason string, _ time.Time) (store.TemplateVersion, error) {
	f.gotBy, f.gotReason = by, reason
	return store.TemplateVersion{ID: draftID, Status: "withdrawn"}, f.err
}

const tplBase = "/api/v1/admin/templates/case_state_changed"

func TestTemplatePermissions(t *testing.T) {
	tpl := &fakeTemplates{}
	ts, _ := server(t, nil, tpl)
	draft := `{"title":"Hồ sơ {{case_code}}","body":"{{case_code}}","placeholders":["case_code"]}`
	cases := []struct {
		name, method, path, tok, body string
		hdr                           map[string]string
		code                          int
	}{
		{"đọc danh sách cần template.read", "GET", "/api/v1/admin/templates", "recv", "", nil, 200},
		{"không quyền", "GET", "/api/v1/admin/templates", "none", "", nil, 403},
		{"chi tiết", "GET", tplBase, "recv", "", nil, 200},
		{"soạn cần template.draft", "POST", tplBase + "/drafts", "leader", draft, nil, 403},
		{"quản trị soạn được", "POST", tplBase + "/drafts", "admin", draft, nil, 201},
		{"quản trị không phát hành được (QT-TP3)", "POST", tplBase + "/drafts/" + draftID + "/publish", "admin", `{}`, nil, 403},
		{"lãnh đạo phát hành", "POST", tplBase + "/drafts/" + draftID + "/publish", "leader", `{}`, nil, 200},
		{"lãnh đạo không sửa bản nháp", "PATCH", tplBase + "/drafts/" + draftID, "leader", `{}`, map[string]string{"If-Match": `"1"`}, 403},
		{"thu hồi cần template.publish", "POST", tplBase + "/versions/1/withdraw", "admin", `{"reason":"x"}`, nil, 403},
		{"lãnh đạo thu hồi", "POST", tplBase + "/versions/1/withdraw", "leader", `{"reason":"Sai căn cứ"}`, nil, 200},
		{"phiên đã thu hồi", "GET", "/api/v1/admin/templates", "revoked", "", nil, 401},
	}
	for _, c := range cases {
		if code, b := doBody(t, ts, c.method, c.path, c.tok, c.body, c.hdr); code != c.code {
			t.Errorf("%s: %d %v", c.name, code, b)
		}
	}
	if tpl.gotBy.ID != other || tpl.gotBy.Label != "Cán bộ leader" || tpl.gotBy.SessionID != "sid-leader" || tpl.gotReason != "Sai căn cứ" {
		t.Fatalf("tác nhân kiểm toán: %+v %q", tpl.gotBy, tpl.gotReason)
	}
}

func TestTemplateRequestsAndErrors(t *testing.T) {
	tpl := &fakeTemplates{}
	ts, _ := server(t, nil, tpl)
	// PATCH: If-Match bắt buộc, chuyển đúng version.
	if c, _ := doBody(t, ts, "PATCH", tplBase+"/drafts/"+draftID, "admin", `{"title":"T"}`, nil); c != 400 {
		t.Fatalf("thiếu If-Match: %d", c)
	}
	if c, _ := doBody(t, ts, "PATCH", tplBase+"/drafts/"+draftID, "admin", `{"title":"T"}`, map[string]string{"If-Match": `W/"3"`}); c != 200 ||
		tpl.gotIf != 3 || *tpl.gotIn.Title != "T" || tpl.gotIn.Body != nil {
		t.Fatalf("PATCH: %d %+v", c, tpl.gotIn)
	}
	for name, body := range map[string]string{"trường lạ": `{"publish":true,"title":"x","body":"y"}`, "thiếu body": `{"title":"x"}`, "rỗng": ``} {
		if c, _ := doBody(t, ts, "POST", tplBase+"/drafts", "admin", body, nil); c != 400 {
			t.Errorf("tạo bản nháp %s: %d", name, c)
		}
	}
	if c, b := doBody(t, ts, "POST", tplBase+"/drafts/"+draftID+"/preview", "admin", "", nil); c != 201 ||
		b["data"].(map[string]any)["title"] != "Hồ sơ HS-2026-000001" || b["data"].(map[string]any)["short_body"] != "HS HS-2026-000001" {
		t.Fatalf("xem thử với sample_data của bản nháp: %d %v", c, b)
	}
	if c, b := doBody(t, ts, "POST", tplBase+"/drafts/"+draftID+"/preview", "admin", `{"sample_data":{"case_code":"0912345678"}}`, nil); c != 400 {
		t.Fatalf("xem thử với số điện thoại phải 400: %d %v", c, b)
	}
	if c, _ := doBody(t, ts, "POST", tplBase+"/drafts/"+draftID+"/publish", "leader", `{"effective_from":"2026-12-01T00:00:00Z"}`, nil); c != 400 {
		t.Fatalf("phát hành hồi tố phải 400: %d", c)
	}
	if c, _ := doBody(t, ts, "POST", tplBase+"/versions/1/withdraw", "leader", `{"reason":"  "}`, nil); c != 400 {
		t.Fatalf("thu hồi thiếu lý do phải 400: %d", c)
	}
	if c, _ := doBody(t, ts, "POST", "/api/v1/admin/templates/Sai-Ma/drafts", "admin", `{"title":"x","body":"y"}`, nil); c != 404 {
		t.Fatalf("mã sai dạng phải 404: %d", c)
	}
	mapping := []struct {
		err  error
		code int
		want string
	}{
		{store.ErrNotFound, 404, "NOT_FOUND"},
		{&store.OpenDraftError{DraftID: draftID}, 409, "CONFLICT_DUPLICATE"},
		{store.ErrStaleVersion, 409, "CONFLICT_STALE_VERSION"},
		{store.ErrSelfPublish, 403, "PUBLISH_SELF_APPROVAL_FORBIDDEN"},
		{store.ErrNotDraft, 422, "CASE_INVALID_TRANSITION"},
		{&store.InUseError{Pending: 3}, 422, "CASE_INVALID_TRANSITION"},
	}
	for _, m := range mapping {
		tpl.err = m.err
		var c int
		var b map[string]any
		switch m.err.(type) {
		case *store.InUseError:
			c, b = doBody(t, ts, "POST", tplBase+"/versions/1/withdraw", "leader", `{"reason":"x"}`, nil)
		default:
			if errors.Is(m.err, store.ErrSelfPublish) {
				c, b = doBody(t, ts, "POST", tplBase+"/drafts/"+draftID+"/publish", "leader", `{}`, nil)
			} else {
				c, b = doBody(t, ts, "POST", tplBase+"/drafts", "admin", `{"title":"x","body":"y"}`, nil)
			}
		}
		if c != m.code || errCode(b) != m.want {
			t.Errorf("%v: %d %v", m.err, c, b)
		}
		if od, ok := m.err.(*store.OpenDraftError); ok && !strings.Contains(toJSON(b), od.DraftID) {
			t.Errorf("409 phải kèm draft_id: %v", b)
		}
	}
}

func toJSON(v any) string {
	b, _ := json.Marshal(v)
	return string(b)
}
