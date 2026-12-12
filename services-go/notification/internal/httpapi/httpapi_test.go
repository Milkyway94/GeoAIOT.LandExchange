package httpapi

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"testing"

	"gddd-cantho/services-go/notification/internal/auth"
	"gddd-cantho/services-go/notification/internal/store"
)

const (
	me    = "0193b8a4-7c1e-7d2a-9f3b-0000000000c1"
	other = "0193b8a4-7c1e-7d2a-9f3b-0000000000c2"
	nid   = "0193b8a4-7c1e-7d2a-9f3b-0000000000f1"
)

type fakeAuth struct{ kind string }

func (f fakeAuth) Kind() string { return f.kind }
func (f fakeAuth) FromRequest(r *http.Request) (string, error) {
	switch r.Header.Get("Authorization") {
	case "":
		return "", auth.ErrMissingToken
	case "Bearer me":
		return me, nil
	}
	return "", auth.ErrInvalidToken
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

func server(t *testing.T, ready error) (*httptest.Server, *fakeInbox) {
	t.Helper()
	in := &fakeInbox{}
	h := &Handler{Inbox: in, Citizen: fakeAuth{"citizen"}, Officer: fakeAuth{"officer"},
		Ready: func(context.Context) error { return ready }, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	ts := httptest.NewServer(h.Routes())
	t.Cleanup(ts.Close)
	return ts, in
}

func do(t *testing.T, ts *httptest.Server, method, path, token string) (int, map[string]any) {
	t.Helper()
	req, _ := http.NewRequest(method, ts.URL+path, nil)
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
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

func TestHealth(t *testing.T) {
	ts, _ := server(t, nil)
	if c, _ := do(t, ts, "GET", "/healthz", ""); c != 200 {
		t.Fatal(c)
	}
	if c, _ := do(t, ts, "GET", "/readyz", ""); c != 200 {
		t.Fatal(c)
	}
	ts2, _ := server(t, errors.New("db"))
	if c, _ := do(t, ts2, "GET", "/readyz", ""); c != 503 {
		t.Fatal(c)
	}
}

func TestListScopedToCaller(t *testing.T) {
	ts, in := server(t, nil)
	code, body := do(t, ts, "GET", "/api/v1/notifications?page=3&page_size=10&unread_only=true&recipient_id="+other, "me")
	if code != 200 {
		t.Fatalf("%d %v", code, body)
	}
	if in.gotRec != (store.Recipient{Kind: "citizen", ID: me}) || !in.gotUnread || in.gotLimit != 10 || in.gotOffset != 20 {
		t.Fatalf("phạm vi phải lấy từ token, không từ tham số: %+v", in)
	}
	meta := body["meta"].(map[string]any)
	if meta["total_items"].(float64) != 41 || meta["total_pages"].(float64) != 5 {
		t.Fatalf("meta: %v", meta)
	}
	do(t, ts, "GET", "/api/v1/admin/notifications", "me")
	if in.gotRec.Kind != "officer" {
		t.Fatal("đường admin phải dùng realm cán bộ")
	}
	for _, q := range []string{"page=0", "page_size=101", "unread_only=x", "page=a"} {
		if c, b := do(t, ts, "GET", "/api/v1/notifications?"+q, "me"); c != 400 {
			t.Errorf("%s: %d %v", q, c, b)
		}
	}
	if c, b := do(t, ts, "GET", "/api/v1/notifications", ""); c != 401 || b["error"].(map[string]any)["code"] != "AUTH_REQUIRED" {
		t.Errorf("thiếu token: %d %v", c, b)
	}
	if c, b := do(t, ts, "GET", "/api/v1/notifications", "sai"); c != 401 || b["error"].(map[string]any)["code"] != "AUTH_TOKEN_INVALID" {
		t.Errorf("token sai: %d %v", c, b)
	}
}

func TestMarkRead(t *testing.T) {
	ts, _ := server(t, nil)
	if c, b := do(t, ts, "POST", "/api/v1/notifications/"+nid+"/read", "me"); c != 200 || b["data"].(map[string]any)["status"] != "read" {
		t.Fatalf("%d %v", c, b)
	}
	if c, _ := do(t, ts, "POST", "/api/v1/notifications/"+other+"/read", "me"); c != 404 {
		t.Fatalf("thông báo không thuộc người gọi phải 404: %d", c)
	}
	if c, _ := do(t, ts, "POST", "/api/v1/notifications/abc/read", "me"); c != 404 {
		t.Fatalf("id sai dạng phải 404: %d", c)
	}
	if c, _ := do(t, ts, "POST", "/api/v1/admin/notifications/"+nid+"/read", ""); c != 401 {
		t.Fatalf("thiếu token phải 401: %d", c)
	}
}
