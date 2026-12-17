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

	"gddd-cantho/libs/go/apperr"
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

// isSelfApproval: 403 PUBLISH_SELF_APPROVAL_FORBIDDEN kèm đúng details [{"field":"drafted_by","issue":"same_as_drafter"}]
// (docs/04 mục 1.5, QT-NW2, QT-TP2, task T4.C3).
func isSelfApproval(b map[string]any) bool {
	e, ok := b["error"].(map[string]any)
	if !ok || e["code"] != "PUBLISH_SELF_APPROVAL_FORBIDDEN" {
		return false
	}
	d, ok := e["details"].([]any)
	if !ok || len(d) != 1 {
		return false
	}
	m, ok := d[0].(map[string]any)
	return ok && m["field"] == "drafted_by" && m["issue"] == "same_as_drafter"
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
	gotCreate store.TemplateCreate
	gotBy     outbox.Officer
	gotIf     int
	gotIn     store.DraftInput
	gotEff    *time.Time
	gotReason string
}

func (f *fakeTemplates) ListTemplates(context.Context, int, int) ([]store.TemplateHeader, int, error) {
	return []store.TemplateHeader{{Code: "case_state_changed", Name: "x", Topic: "case_state", Channels: []string{"in_app"}, Status: "published"}}, 1, f.err
}

func (f *fakeTemplates) CreateTemplate(_ context.Context, in store.TemplateCreate) (store.TemplateHeader, error) {
	f.gotCreate = in
	return store.TemplateHeader{Code: in.Code, Name: in.Name, Topic: in.Topic, Channels: in.Channels, Status: "draft", Version: 1}, f.err
}

func (f *fakeTemplates) GetTemplate(context.Context, string) (store.TemplateHeader, []store.TemplateVersion, error) {
	return store.TemplateHeader{Code: "case_state_changed", Channels: []string{"in_app"}}, []store.TemplateVersion{{ID: draftID, VersionNo: 1}}, f.err
}

func (f *fakeTemplates) GetDraft(context.Context, string, string) (store.TemplateHeader, store.TemplateVersion, error) {
	sb := "HS {{case_code}}"
	return store.TemplateHeader{Code: "case_state_changed", Channels: []string{"in_app", "sms"}},
		store.TemplateVersion{ID: draftID, Code: "case_state_changed", VersionNo: 2, Status: "draft", Title: "Hồ sơ {{case_code}}",
			Body: "Nội dung {{case_code}}", ShortBody: &sb, Placeholders: []string{"case_code"},
			SampleData: map[string]any{"case_code": "HS-2026-000001"}, DraftedBy: officer}, f.err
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

const newTpl = `{"code":"account_locked","name":"Tài khoản bị khoá","topic":"account_security","channels":["in_app"],"description":null}`

func TestTemplatePermissions(t *testing.T) {
	tpl := &fakeTemplates{}
	ts, _ := server(t, nil, tpl)
	draft := `{"title":"Hồ sơ {{case_code}}","body":"{{case_code}}"}`
	cases := []struct {
		name, method, path, tok, body string
		hdr                           map[string]string
		code                          int
	}{
		{"đọc danh sách cần template.read", "GET", "/api/v1/admin/templates", "recv", "", nil, 200},
		{"không quyền", "GET", "/api/v1/admin/templates", "none", "", nil, 403},
		{"chi tiết", "GET", tplBase, "recv", "", nil, 200},
		{"tạo mẫu cần template.draft", "POST", "/api/v1/admin/templates", "leader", newTpl, nil, 403},
		{"quản trị tạo mẫu", "POST", "/api/v1/admin/templates", "admin", newTpl, nil, 201},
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
	if c, b := doBody(t, ts, "PATCH", tplBase+"/drafts/"+draftID, "admin", `{"title":"T"}`, map[string]string{"If-Match": `W/"3"`}); c != 200 ||
		tpl.gotIf != 3 || *tpl.gotIn.Title != "T" || tpl.gotIn.Body != nil || b["data"].(map[string]any)["version"] != float64(4) {
		t.Fatalf("PATCH (ContentTemplateVersion trả version, T2.C5): %d %+v %v", c, tpl.gotIn, b)
	}
	for name, body := range map[string]string{"trường lạ": `{"publish":true,"title":"x","body":"y"}`, "thiếu body": `{"title":"x"}`, "rỗng": ``} {
		if c, _ := doBody(t, ts, "POST", tplBase+"/drafts", "admin", body, nil); c != 400 {
			t.Errorf("tạo bản nháp %s: %d", name, c)
		}
	}
	if c, b := doBody(t, ts, "POST", tplBase+"/drafts/"+draftID+"/preview", "admin", "", nil); c != 201 ||
		toJSON(b["data"]) != `{"body":"Nội dung HS-2026-000001","channel":"in_app","missing_placeholders":[],"title":"Hồ sơ HS-2026-000001"}` {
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
		if errors.Is(m.err, store.ErrSelfPublish) && !isSelfApproval(b) {
			t.Errorf("mẫu thông báo: 403 phải kèm details drafted_by/same_as_drafter: %v", b)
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

func TestCreateTemplate(t *testing.T) {
	tpl := &fakeTemplates{}
	ts, _ := server(t, nil, tpl)
	c, b := doBody(t, ts, "POST", "/api/v1/admin/templates", "admin", newTpl, nil)
	if c != 201 || tpl.gotCreate.Code != "account_locked" || tpl.gotCreate.Topic != "account_security" || tpl.gotCreate.Description != nil {
		t.Fatalf("%d %v %+v", c, b, tpl.gotCreate)
	}
	d := b["data"].(map[string]any)
	if d["kind"] != "notification_template" || d["status"] != "draft" || d["open_draft_id"] != nil || d["versions"] != nil {
		t.Fatalf("phản hồi ContentTemplate: %v", d)
	}
	for name, body := range map[string]string{
		"thiếu code":    `{"name":"x","topic":"case_state","channels":["in_app"]}`,
		"code sai dạng": `{"code":"Sai-Ma","name":"x","topic":"case_state","channels":["in_app"]}`,
		"tên rỗng":      `{"code":"m","name":" ","topic":"case_state","channels":["in_app"]}`,
		"chủ đề lạ":     `{"code":"m","name":"x","topic":"khac","channels":["in_app"]}`,
		"không kênh":    `{"code":"m","name":"x","topic":"case_state","channels":[]}`,
		"kênh trùng":    `{"code":"m","name":"x","topic":"case_state","channels":["in_app","in_app"]}`,
		"kênh lạ":       `{"code":"m","name":"x","topic":"case_state","channels":["fax"]}`,
		"trường lạ":     `{"code":"m","name":"x","topic":"case_state","channels":["in_app"],"kind":"administrative_form"}`,
	} {
		if c, b := doBody(t, ts, "POST", "/api/v1/admin/templates", "admin", body, nil); c != 400 || errCode(b) != "VALIDATION_FAILED" {
			t.Errorf("%s: %d %v", name, c, b)
		}
	}
	tpl.err = apperrDuplicate()
	if c, b := doBody(t, ts, "POST", "/api/v1/admin/templates", "admin", newTpl, nil); c != 409 || errCode(b) != "CONFLICT_DUPLICATE" {
		t.Fatalf("trùng code: %d %v", c, b)
	}
}

func TestDraftBodyFollowsSchema(t *testing.T) {
	tpl := &fakeTemplates{}
	ts, _ := server(t, nil, tpl)
	ifm := map[string]string{"If-Match": `"1"`}
	for name, body := range map[string]string{
		"placeholders không nhận": `{"title":"x","body":"y","placeholders":["a"]}`,
		"title rỗng":              `{"title":"","body":"y"}`,
		"body null":               `{"title":"x","body":null}`,
		"short_body rỗng":         `{"title":"x","body":"y","short_body":""}`,
		"sample_data null":        `{"title":"x","body":"y","sample_data":null}`,
		"sample_data mảng":        `{"title":"x","body":"y","sample_data":["a"]}`,
	} {
		if c, b := doBody(t, ts, "POST", tplBase+"/drafts", "admin", body, nil); c != 400 {
			t.Errorf("tạo bản nháp, %s: %d %v", name, c, b)
		}
	}
	c, _ := doBody(t, ts, "POST", tplBase+"/drafts", "admin",
		`{"title":"x","body":"y","short_body":"z","change_note":null,"sample_data":{"so":12,"co":true,"chu":"a"}}`, nil)
	if c != 201 || *tpl.gotIn.ShortBody != "z" || *tpl.gotIn.ChangeNote != "" || (*tpl.gotIn.SampleData)["so"] != json.Number("12") {
		t.Fatalf("tạo: %d %+v", c, tpl.gotIn)
	}
	if c, _ := doBody(t, ts, "PATCH", tplBase+"/drafts/"+draftID, "admin", `{}`, ifm); c != 400 {
		t.Fatalf("PATCH rỗng (minProperties 1): %d", c)
	}
	if c, _ := doBody(t, ts, "PATCH", tplBase+"/drafts/"+draftID, "admin", `{"short_body":null}`, ifm); c != 200 ||
		tpl.gotIn.ShortBody == nil || *tpl.gotIn.ShortBody != "" || tpl.gotIn.Title != nil || tpl.gotIn.SampleData != nil {
		t.Fatalf("short_body null là xoá, trường vắng giữ nguyên: %d %+v", c, tpl.gotIn)
	}
	if c, _ := doBody(t, ts, "PATCH", tplBase+"/drafts/"+draftID, "admin", `{"change_note":"Sửa câu chữ"}`, ifm); c != 200 ||
		tpl.gotIn.ShortBody != nil || *tpl.gotIn.ChangeNote != "Sửa câu chữ" {
		t.Fatalf("PATCH change_note: %d %+v", c, tpl.gotIn)
	}
}

func TestPreviewFollowsSchema(t *testing.T) {
	tpl := &fakeTemplates{}
	ts, _ := server(t, nil, tpl)
	path := tplBase + "/drafts/" + draftID + "/preview"
	c, b := doBody(t, ts, "POST", path, "admin", `{"channel":"sms","sample_data":{"case_code":"HS-2026-000009","thua":"x"}}`, nil)
	if c != 201 || toJSON(b["data"]) != `{"body":"HS HS-2026-000009","channel":"sms","missing_placeholders":[],"title":"Hồ sơ HS-2026-000009"}` {
		t.Fatalf("sms dùng short_body, biến thừa bỏ qua: %d %v", c, b)
	}
	c, b = doBody(t, ts, "POST", path, "admin", `{"sample_data":{}}`, nil)
	if c != 400 || !strings.Contains(toJSON(b), `"code":"VALIDATION_FAILED"`) ||
		!strings.Contains(toJSON(b), `"field":"sample_data.case_code"`) {
		t.Fatalf("thiếu placeholder phải 400 VALIDATION_FAILED kèm details: %d %v", c, b)
	}
	if c, b := doBody(t, ts, "POST", path, "admin", `{"sample_data":{"case_code":12345}}`, nil); c != 201 ||
		b["data"].(map[string]any)["title"] != "Hồ sơ 12345" {
		t.Fatalf("giá trị số: %d %v", c, b)
	}
	for name, body := range map[string]string{"kênh lạ": `{"channel":"fax"}`, "trường lạ": `{"x":1}`,
		"số điện thoại": `{"sample_data":{"case_code":"0912345678"}}`, "sample_data null": `{"sample_data":null}`} {
		if c, b := doBody(t, ts, "POST", path, "admin", body, nil); c != 400 {
			t.Errorf("%s: %d %v", name, c, b)
		}
	}
}

// fakeNames trả tên cho officer; err khác nil thì lỗi.
type fakeNames struct {
	err error
	got []string
}

func (f *fakeNames) OfficerNames(_ context.Context, ids []string) (map[string]identity.OfficerName, error) {
	f.got = append(f.got, ids...)
	if f.err != nil {
		return nil, f.err
	}
	return map[string]identity.OfficerName{officer: {ID: officer, FullName: "Lê Văn Soạn", UnitName: "Văn phòng Đăng ký đất đai"}}, nil
}

func TestOfficerRefNames(t *testing.T) {
	tpl := &fakeTemplates{}
	names := &fakeNames{}
	h := &Handler{Templates: tpl, Citizen: fakeVerifier{}, Officer: fakeVerifier{}, Names: names,
		Directory: fakeDirectory{perms: map[string][]string{"admin": {"template.read", "template.draft"}}},
		Logger:    slog.New(slog.NewTextHandler(io.Discard, nil))}
	ts := httptest.NewServer(h.Routes())
	t.Cleanup(ts.Close)
	c, b := doBody(t, ts, "POST", tplBase+"/drafts", "admin", `{"title":"x","body":"y"}`, nil)
	if c != 201 {
		t.Fatalf("%d %v", c, b)
	}
	// fakeTemplates.CreateDraft không đặt DraftedBy: dùng GetTemplate với phiên bản soạn bởi officer.
	tpl2 := &namedTemplates{fakeTemplates: tpl}
	h.Templates = tpl2
	_, b = do(t, ts, "GET", tplBase, "admin")
	v := b["data"].(map[string]any)["versions"].([]any)[0].(map[string]any)
	if toJSON(v["drafted_by"]) != `{"full_name":"Lê Văn Soạn","id":"`+officer+`","unit_name":"Văn phòng Đăng ký đất đai"}` ||
		v["published_by"] != nil {
		t.Fatalf("OfficerRef: %v", v)
	}
	names.err = errors.New("Unavailable")
	_, b = do(t, ts, "GET", tplBase, "admin")
	v = b["data"].(map[string]any)["versions"].([]any)[0].(map[string]any)
	if toJSON(v["drafted_by"]) != `{"id":"`+officer+`"}` {
		t.Fatalf("không tra được tên thì chỉ id: %v", v)
	}
}

type namedTemplates struct{ *fakeTemplates }

func (n *namedTemplates) GetTemplate(context.Context, string) (store.TemplateHeader, []store.TemplateVersion, error) {
	return store.TemplateHeader{Code: "case_state_changed", Channels: []string{"in_app"}},
		[]store.TemplateVersion{{ID: draftID, VersionNo: 1, DraftedBy: officer}}, nil
}

func apperrDuplicate() error {
	return apperr.New(apperr.ConflictDuplicate, apperr.WithDetails(apperr.FieldDetail{Field: "code", Issue: "Mã mẫu đã có"}))
}

// QT-TP9 (task T4.C1): /admin/templates/** chỉ phục vụ mẫu thông báo. Không nhận kind (biểu mẫu hành chính tạo ở
// /admin/document-templates của document-service), mọi mục trả về có kind = notification_template, và service
// không có tuyến /admin/document-templates.
func TestTemplatesServeOnlyNotificationTemplates(t *testing.T) {
	ts, _ := server(t, nil, &fakeTemplates{})
	form := `{"code":"mau_don","name":"Mẫu đơn","topic":"case_state","channels":["in_app"],"description":null,"kind":"administrative_form"}`
	if code, b := doBody(t, ts, "POST", "/api/v1/admin/templates", "admin", form, nil); code != 400 {
		t.Fatalf("kind administrative_form phải 400: %d %v", code, b)
	}
	code, b := doBody(t, ts, "GET", "/api/v1/admin/templates", "recv", "", nil)
	items, _ := b["data"].([]any)
	if code != 200 || len(items) == 0 {
		t.Fatalf("danh sách: %d %v", code, b)
	}
	for _, it := range items {
		if k := it.(map[string]any)["kind"]; k != "notification_template" {
			t.Fatalf("chỉ mẫu thông báo, được kind %v", k)
		}
	}
	if code, _ := doBody(t, ts, "GET", "/api/v1/admin/document-templates", "recv", "", nil); code != 404 {
		t.Fatalf("biểu mẫu hành chính không do notification-service phục vụ: %d", code)
	}
}
