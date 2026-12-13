//go:build integration

package itest

import (
	"context"
	"crypto/rand"
	"crypto/rsa"
	"encoding/base64"
	"encoding/json"
	"math/big"
	"net"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/golang-jwt/jwt/v5"
	"github.com/jackc/pgx/v5/pgxpool"
	"github.com/redis/go-redis/v9"
	"github.com/santhosh-tekuri/jsonschema/v6"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/grpc/status"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	idv1 "gddd-cantho/libs/go/gen/proto/gddd/identity/v1"
	"gddd-cantho/libs/go/otel"
	"gddd-cantho/services-go/integration-gateway/internal/access"
	"gddd-cantho/services-go/integration-gateway/internal/adminapi"
	"gddd-cantho/services-go/integration-gateway/internal/anchor"
	"gddd-cantho/services-go/integration-gateway/internal/auth"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/idempotency"
	"gddd-cantho/services-go/integration-gateway/internal/outbox"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/webhook"
)

// Cán bộ giả lập. Phường A = 92TA, phường B = 92XB (mã giả lập cho kiểm thử, không phải dữ liệu thật).
const (
	wardA       = "92TA"
	wardB       = "92XB"
	officerA    = "0193b8a4-7c1e-7d2a-9f3b-00000000a001"
	officerB    = "0193b8a4-7c1e-7d2a-9f3b-00000000b001"
	officerNone = "0193b8a4-7c1e-7d2a-9f3b-00000000c001"
	officerCity = "0193b8a4-7c1e-7d2a-9f3b-00000000d001"
	officerSA   = "0193b8a4-7c1e-7d2a-9f3b-00000000e001"
	officerGone = "0193b8a4-7c1e-7d2a-9f3b-00000000f001"
	officerLog  = "0193b8a4-7c1e-7d2a-9f3b-00000000a101"
	issuer      = "http://keycloak.kiem-thu/realms/officers"
)

// fakeIdentity là AccessService giả trong tiến trình. Chỉ cài GetOfficerAccessContextByExternalId:
// service tra cán bộ theo sub, không theo officer.id (CC-106).
type fakeIdentity struct {
	idv1.UnimplementedAccessServiceServer
	officers map[string]*idv1.GetOfficerAccessContextResponse
	// revoked là các sid đã bị thu hồi (QT-SS7).
	revoked map[string]bool
}

// subjectOf là sub (officer.external_id) giả lập của một cán bộ.
func subjectOf(officer string) string { return "kc-" + officer[len(officer)-4:] }

func (f *fakeIdentity) GetOfficerAccessContextByExternalId(_ context.Context,
	r *idv1.GetOfficerAccessContextByExternalIdRequest) (*idv1.GetOfficerAccessContextByExternalIdResponse, error) {
	for id, o := range f.officers {
		if subjectOf(id) != r.GetExternalId() {
			continue
		}
		resp := &idv1.GetOfficerAccessContextByExternalIdResponse{AccessContext: o}
		if r.Sid != nil {
			active := r.GetSid() == "sid-"+id[len(id)-4:] && !f.revoked[r.GetSid()]
			resp.SessionActive = &active
		}
		return resp, nil
	}
	return nil, status.Error(codes.NotFound, "không có cán bộ")
}

func officerCtx(id, role string, perms []string, cityWide bool, units ...string) *idv1.GetOfficerAccessContextResponse {
	scopes := []*idv1.DataScope{{Id: id, ScopeKind: "admin_unit", AllowPersonalData: true}}
	return &idv1.GetOfficerAccessContextResponse{OfficerId: id, AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE,
		Roles: []*idv1.OfficerRole{{RoleCode: role, CanViewCaseContent: role != "system_admin"}}, PermissionCodes: perms,
		DataScopes: scopes, IsCityWide: cityWide, EffectiveAdminUnitCodes: units, CanViewCaseContent: role != "system_admin"}
}

type adminEnv struct {
	url    string
	key    *rsa.PrivateKey
	other  *rsa.PrivateKey
	ident  *fakeIdentity
	ledger *fakeLedger
}

func (a *adminEnv) token(t *testing.T, officer string, ttl time.Duration, k *rsa.PrivateKey) string {
	t.Helper()
	tok := jwt.NewWithClaims(jwt.SigningMethodRS256, jwt.MapClaims{"iss": issuer, "aud": []string{"officer-portal", "gddd-admin-api"},
		"sub": subjectOf(officer), "sid": "sid-" + officer[len(officer)-4:], "exp": time.Now().Add(ttl).Unix(),
		"realm_access": map[string]any{"roles": []string{"verification_officer"}}})
	tok.Header["kid"] = "k1"
	s, err := tok.SignedString(k)
	if err != nil {
		t.Fatal(err)
	}
	return s
}

func (a *adminEnv) call(t *testing.T, method, path, token, body string, hdr map[string]string) (int, map[string]any, http.Header) {
	t.Helper()
	req, err := http.NewRequest(method, a.url+path, strings.NewReader(body))
	if err != nil {
		t.Fatal(err)
	}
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
	var out map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&out)
	return resp.StatusCode, out, resp.Header
}

func errorCode(m map[string]any) string {
	e, _ := m["error"].(map[string]any)
	s, _ := e["code"].(string)
	return s
}

// newAdminEnv dựng tuyến quản trị như cmd/integration-gateway: verifier JWKS thật (máy chủ JWKS
// giả), AccessService gRPC giả, PostgreSQL bằng svc_integration_gateway, Redis thật.
func newAdminEnv(t *testing.T) *adminEnv {
	t.Helper()
	reset(t)
	ctx := context.Background()
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		t.Fatal(err)
	}
	other, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		t.Fatal(err)
	}
	jwks := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		b64 := base64.RawURLEncoding.EncodeToString
		_ = json.NewEncoder(w).Encode(map[string]any{"keys": []map[string]any{{"kty": "RSA", "kid": "k1", "use": "sig",
			"alg": "RS256", "n": b64(key.N.Bytes()), "e": b64(big.NewInt(int64(key.E)).Bytes())}}})
	}))
	t.Cleanup(jwks.Close)
	vctx, cancel := context.WithCancel(ctx)
	t.Cleanup(cancel)
	verifier, err := auth.NewVerifier(vctx, auth.Realm{Issuer: issuer, Audience: "gddd-admin-api", JWKSURL: jwks.URL})
	if err != nil {
		t.Fatal(err)
	}

	resolveTrigger := []string{access.PermSyncResolve, access.PermSyncTrigger, "parcel.read"}
	gone := officerCtx(officerGone, "verification_officer", resolveTrigger, false, wardA)
	gone.AccountStatus = idv1.AccountStatus_ACCOUNT_STATUS_LOCKED
	fi := &fakeIdentity{officers: map[string]*idv1.GetOfficerAccessContextResponse{
		officerA:    officerCtx(officerA, "verification_officer", resolveTrigger, false, wardA),
		officerB:    officerCtx(officerB, "verification_officer", resolveTrigger, false, wardB),
		officerNone: officerCtx(officerNone, "receiving_officer", []string{"parcel.read"}, false, wardA),
		officerCity: officerCtx(officerCity, "unit_leader", resolveTrigger, true),
		// Dữ liệu phân quyền ghi sai: system_admin có mã quyền và phạm vi toàn thành phố. Tầng truy
		// vấn vẫn không trả bản ghi nào (ràng buộc 9, RLS-02).
		officerSA:   officerCtx(officerSA, "system_admin", resolveTrigger, true),
		officerGone: gone,
		// Quản trị hệ thống chỉ có integration.log.read: đọc lịch sử phiên đồng bộ (T2.C3).
		officerLog: officerCtx(officerLog, "system_admin", []string{access.PermIntegrationLogRead}, true),
	}, revoked: map[string]bool{}}
	lis, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	gs := grpc.NewServer()
	idv1.RegisterAccessServiceServer(gs, fi)
	fl := &fakeLedger{statuses: map[string]*bcv1.RecordAnchorStatus{}}
	bcv1.RegisterAnchorServiceServer(gs, fl)
	go func() { _ = gs.Serve(lis) }()
	t.Cleanup(gs.Stop)
	conn, err := grpc.NewClient(lis.Addr().String(), grpc.WithTransportCredentials(insecure.NewCredentials()))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = conn.Close() })

	st, err := store.Open(ctx, svcURL)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(st.Close)
	opts, err := redis.ParseURL(redisURL)
	if err != nil {
		t.Fatal(err)
	}
	rc := redis.NewClient(opts)
	t.Cleanup(func() { _ = rc.Close() })
	if err := rc.FlushDB(ctx).Err(); err != nil {
		t.Fatal(err)
	}
	admin := &adminapi.Handler{Verifier: verifier, Access: access.NewGRPCProvider(conn), Store: st,
		Idempotency: idempotency.NewRedis(rc, "integration-gateway"), Anchors: anchor.NewGRPCReader(conn),
		AnchorTimeout: 5 * time.Second, Logger: discard()}
	h := &webhook.Handler{Token: "x", Receipts: st, Audit: st, Ready: st.Ping, Logger: discard(), Extra: admin.Register}
	srv := httptest.NewServer(otel.HTTPMiddleware(discard(), "itest", h.Routes()))
	t.Cleanup(srv.Close)
	return &adminEnv{url: srv.URL, key: key, other: other, ident: fi, ledger: fl}
}

// seedErrors ghi bốn bản ghi lỗi bằng tài khoản postgres (dữ liệu giả lập), trả id theo nhãn.
func seedErrors(t *testing.T) map[string]string {
	t.Helper()
	// Phạm vi nằm ở hai cột admin_unit_code, admin_unit_candidate_codes (land_parcel V008), không ở
	// platform_value. Bản ghi D không có địa bàn: chỉ cán bộ toàn thành phố thấy.
	rows := []struct{ label, code, ilisID, unit, cands, pv, ev string }{
		{"A", "e_mismatch_owner", "ILIS-KT-A", wardA, "{}", `{"owners":[{"full_name":"Người giả lập A"}]}`,
			`{"land_users":[{"full_name":"Người giả lập A1"}]}`},
		{"B", "e_area_diff", "ILIS-KT-B", wardB, "{}", `{"area_m2_cadastral":"100.00"}`, `{"area_m2":"120.00"}`},
		{"C", "e_addr_unresolved", "ILIS-KT-C", "", "{" + wardA + "," + wardB + "}", `{}`, `{"legacy_admin_unit_code":"92L02"}`},
		{"D", "e_addr_unresolved", "ILIS-KT-D", "", "{}", `{}`, `{"legacy_admin_unit_code":"92L99"}`},
	}
	out := map[string]string{}
	for i, r := range rows {
		var id string
		var parcel any
		if r.label == "A" || r.label == "B" {
			parcel = "0193b8a4-7c1e-7d2a-9f3b-0000000000" + []string{"a1", "b1"}[i]
		}
		if err := adminPool.QueryRow(context.Background(), `INSERT INTO land_parcel.sync_error_queue
			(endpoint_code, error_code, error_message, parcel_id, ilis_parcel_id, platform_value, external_value, locked_parcel,
			 admin_unit_code, admin_unit_candidate_codes)
			VALUES ('ilis', $1::common.sync_error_code, 'Lệch dữ liệu giả lập', $2::uuid, $3, $4::jsonb, $5::jsonb, $6,
			 nullif($7, ''), $8::text[])
			RETURNING id::text`, r.code, parcel, r.ilisID, r.pv, r.ev, parcel != nil, r.unit, r.cands).Scan(&id); err != nil {
			t.Fatal(err)
		}
		out[r.label] = id
	}
	return out
}

func listIDs(t *testing.T, body map[string]any) []string {
	t.Helper()
	data, ok := body["data"].([]any)
	if !ok {
		t.Fatalf("thiếu data: %v", body)
	}
	var ids []string
	for _, d := range data {
		ids = append(ids, d.(map[string]any)["id"].(string))
	}
	return ids
}

func sameSet(got []string, want ...string) bool {
	if len(got) != len(want) {
		return false
	}
	m := map[string]bool{}
	for _, g := range got {
		m[g] = true
	}
	for _, w := range want {
		if !m[w] {
			return false
		}
	}
	return true
}

func TestAdminSyncErrorsScope(t *testing.T) {
	a := newAdminEnv(t)
	ids := seedErrors(t)
	tokA, tokB := a.token(t, officerA, time.Minute, a.key), a.token(t, officerB, time.Minute, a.key)

	// Cán bộ phường A thấy lỗi phường A và lỗi địa chỉ có A là ứng viên (AC-002); không thấy B, D.
	st, body, _ := a.call(t, "GET", "/api/v1/admin/sync-errors", tokA, "", nil)
	if st != 200 || !sameSet(listIDs(t, body), ids["A"], ids["C"]) {
		t.Fatalf("phường A: %d %v", st, body)
	}
	if meta := body["meta"].(map[string]any); meta["total_items"].(float64) != 2 || meta["total_pages"].(float64) != 1 {
		t.Fatalf("meta: %v", meta)
	}
	st, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors?error_code=e_addr_unresolved&status=open", tokA, "", nil)
	if st != 200 || !sameSet(listIDs(t, body), ids["C"]) {
		t.Fatalf("lọc: %d %v", st, body)
	}
	st, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors", tokB, "", nil)
	if st != 200 || !sameSet(listIDs(t, body), ids["B"], ids["C"]) {
		t.Fatalf("phường B: %d %v", st, body)
	}
	st, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors", a.token(t, officerCity, time.Minute, a.key), "", nil)
	if st != 200 || !sameSet(listIDs(t, body), ids["A"], ids["B"], ids["C"], ids["D"]) {
		t.Fatalf("toàn thành phố: %d %v", st, body)
	}
	st, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors", a.token(t, officerSA, time.Minute, a.key), "", nil)
	if st != 200 || len(listIDs(t, body)) != 0 {
		t.Fatalf("system_admin không được thấy bản ghi nào (ràng buộc 9): %d %v", st, body)
	}

	// Chi tiết: phường A xem được A; lỗi phường B trả 404, không 403 (docs/06 mục 7.1 chặng 3).
	st, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors/"+ids["A"], tokA, "", nil)
	d, _ := body["data"].(map[string]any)
	if st != 200 || d["platform_value"] == nil || d["error_code"] != "e_mismatch_owner" {
		t.Fatalf("chi tiết A: %d %v", st, body)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'audit.entry_recorded'
		AND payload->>'action_code' = 'sync_error.read' AND actor_kind = 'officer' AND actor_id = $1::uuid
		AND payload->>'target_id' = $2`, officerA, ids["A"]); n < 1 {
		t.Fatal("AC-056: lượt xem dữ liệu chủ sử dụng phải vào nhật ký kiểm toán")
	}
	st, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors/"+ids["B"], tokA, "", nil)
	if st != 404 || errorCode(body) != "NOT_FOUND" {
		t.Fatalf("chi tiết B từ phường A: %d %v", st, body)
	}
	note := `{"resolution_action":"confirm_platform","resolution_note":"Đối chiếu Giấy chứng nhận giả lập, giữ dữ liệu sàn."}`
	st, body, _ = a.call(t, "POST", "/api/v1/admin/sync-errors/"+ids["B"]+"/resolve", tokA, note, nil)
	if st != 404 || errorCode(body) != "NOT_FOUND" {
		t.Fatalf("xử lý B từ phường A: %d %v", st, body)
	}
	if s := queryStrings(t, `SELECT status::text FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, ids["B"]); joined(s) != "open" {
		t.Fatalf("bản ghi B không được đổi: %v", s)
	}
}

func TestAdminResolveAudited(t *testing.T) {
	a := newAdminEnv(t)
	ids := seedErrors(t)
	tokA := a.token(t, officerA, time.Minute, a.key)
	path := "/api/v1/admin/sync-errors/" + ids["A"] + "/resolve"
	st, body, _ := a.call(t, "POST", path, tokA,
		`{"resolution_action":"confirm_external","resolution_note":"Đối chiếu văn bản thừa kế giả lập: iLIS đúng.","unlock_parcel":true}`, nil)
	d, _ := body["data"].(map[string]any)
	if st != 200 || d["status"] != "resolved" || d["resolution_action"] != "confirm_external" ||
		d["resolved_by"].(map[string]any)["id"] != officerA {
		t.Fatalf("%d %v", st, body)
	}
	if got := queryStrings(t, `SELECT status::text || ' ' || resolution_action || ' ' || resolved_by::text || ' ' ||
		(resolved_at IS NOT NULL)::text || ' ' || version::text FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, ids["A"]); joined(got) !=
		"resolved confirm_external "+officerA+" true 2" {
		t.Fatalf("phán quyết: %v", got)
	}
	// Không cột giá trị nào bị sửa (không ghi đè, không tự hoà giải).
	if got := queryStrings(t, `SELECT platform_value->'owners'->0->>'full_name' FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, ids["A"]); joined(got) != "Người giả lập A" {
		t.Fatalf("giá trị đối chiếu bị đổi: %v", got)
	}
	// Quyết định vào hộp thư ra cùng giao dịch: audit.entry_recorded do cán bộ, có ledger_record.
	got := queryStrings(t, `SELECT payload::text FROM land_parcel.integration_outbox_event WHERE event_name = 'audit.entry_recorded'
		AND payload->>'action_code' = 'sync_error.resolve' AND actor_kind = 'officer' AND actor_id = $1::uuid`, officerA)
	if len(got) != 1 {
		t.Fatalf("muốn một bản ghi kiểm toán quyết định, được %d", len(got))
	}
	var p map[string]any
	if err := json.Unmarshal([]byte(got[0]), &p); err != nil {
		t.Fatal(err)
	}
	lr, _ := p["ledger_record"].(map[string]any)
	det, _ := p["details"].(map[string]any)
	if p["category"] != "data_edit" || p["target_id"] != ids["A"] || p["admin_unit_code"] != wardA ||
		lr["record_type"] != "sync_error_resolution" || lr["record_id"] != joined(queryStrings(t, `SELECT resolution_audit_log_id::text FROM land_parcel.sync_error_queue
			WHERE id = $1::uuid`, ids["A"])) || lr["record_id"] == ids["A"] || lr["source_table"] != "sync_error_queue" ||
		len(lr["record_hash"].(string)) != 64 || det["unlock_parcel_requested"] != true || p["session_id"] == nil {
		t.Fatalf("kiểm toán: %v", p)
	}
	// Xử lý lại bản ghi đã đóng: 409, không ghi đè phán quyết.
	st, body, _ = a.call(t, "POST", path, tokA, `{"resolution_action":"no_action","resolution_note":"Thử ghi đè phán quyết đã có."}`, nil)
	if st != 409 || errorCode(body) != "CONFLICT_STALE_VERSION" {
		t.Fatalf("%d %v", st, body)
	}
	// select_admin_unit: chỉ trong danh sách ứng viên (QT-I3).
	cpath := "/api/v1/admin/sync-errors/" + ids["C"] + "/resolve"
	st, body, _ = a.call(t, "POST", cpath, tokA, `{"resolution_action":"select_admin_unit","admin_unit_code":"92ZZ","resolution_note":"Chọn theo hình học thửa giả lập."}`, nil)
	if st != 400 || errorCode(body) != "VALIDATION_FAILED" {
		t.Fatalf("%d %v", st, body)
	}
	st, body, _ = a.call(t, "POST", cpath, tokA, `{"resolution_action":"select_admin_unit","admin_unit_code":"`+wardA+`","resolution_note":"Chọn theo hình học thửa giả lập."}`, nil)
	if st != 200 || body["data"].(map[string]any)["status"] != "resolved" {
		t.Fatalf("%d %v", st, body)
	}
	// Đếm trên mọi bản ghi (B, D ngoài phạm vi phường A vẫn được đếm).
	if n := queryInt(t, `SELECT pending_error_count FROM land_parcel.integration_endpoint WHERE code = 'ilis'`); n != 2 {
		t.Fatalf("pending_error_count: %d", n)
	}
	// QT-I6: mỗi quyết định phát sync.error_resolved trong cùng giao dịch, khớp schema hợp đồng.
	resolved := outboxEnvelopes(t, `event_name = 'sync.error_resolved'`)
	if len(resolved) != 2 {
		t.Fatalf("muốn hai sync.error_resolved, được %d", len(resolved))
	}
	sch := compileSchema(t, "sync.error_resolved")
	for _, raw := range resolved {
		validateRaw(t, sch, raw)
	}
	got = queryStrings(t, `SELECT (payload->>'sync_error_id') || ':' || (payload->>'resolution_action') || ':' ||
		COALESCE(payload->>'admin_unit_code', 'null') || ':' || COALESCE(payload->>'ilis_parcel_id', 'null') || ':' ||
		(payload->>'unlock_parcel') || ':' || actor_kind || ':' || actor_id::text
		FROM land_parcel.integration_outbox_event WHERE event_name = 'sync.error_resolved' ORDER BY payload->>'resolution_action'`)
	want := ids["A"] + ":confirm_external:null:ILIS-KT-A:true:officer:" + officerA + "," +
		ids["C"] + ":select_admin_unit:" + wardA + ":ILIS-KT-C:false:officer:" + officerA
	if joined(got) != want {
		t.Fatalf("sync.error_resolved:\n%s\n%s", joined(got), want)
	}
}

// outboxEnvelopes trả vỏ sự kiện (JSON) của các dòng hộp thư ra thoả điều kiện.
func outboxEnvelopes(t *testing.T, where string) [][]byte {
	t.Helper()
	rows, err := adminPool.Query(context.Background(), `SELECT id::text, event_name, event_version, aggregate_type,
		aggregate_id, occurred_at, actor_kind, actor_id::text, actor_label, request_id, payload
		FROM land_parcel.integration_outbox_event WHERE `+where+` ORDER BY created_at, id`)
	if err != nil {
		t.Fatal(err)
	}
	defer rows.Close()
	var out [][]byte
	for rows.Next() {
		var e events.Outbox
		var payload []byte
		if err := rows.Scan(&e.ID, &e.EventName, &e.EventVersion, &e.AggregateType, &e.AggregateID, &e.OccurredAt,
			&e.ActorKind, &e.ActorID, &e.ActorLabel, &e.RequestID, &payload); err != nil {
			t.Fatal(err)
		}
		e.Payload = payload
		raw, err := json.Marshal(outbox.ToEnvelope(e))
		if err != nil {
			t.Fatal(err)
		}
		out = append(out, raw)
	}
	if err := rows.Err(); err != nil {
		t.Fatal(err)
	}
	return out
}

func compileSchema(t *testing.T, eventName string) *jsonschema.Schema {
	t.Helper()
	path, err := filepath.Abs(filepath.Join(repoRoot, "contracts", "events", "schemas", eventName+".v1.schema.json"))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	sch, err := c.Compile(path)
	if err != nil {
		t.Fatal(err)
	}
	return sch
}

func validateRaw(t *testing.T, sch *jsonschema.Schema, raw []byte) {
	t.Helper()
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := sch.Validate(doc); err != nil {
		t.Fatalf("không khớp schema: %v\n%s", err, raw)
	}
}

// Phiên (sid) bị thu hồi: 401 dù token còn hạn (QT-SS7, KC-03); identity-service tra theo sub.
func TestAdminSessionRevoked(t *testing.T) {
	a := newAdminEnv(t)
	seedErrors(t)
	tok := a.token(t, officerA, time.Minute, a.key)
	if st, body, _ := a.call(t, "GET", "/api/v1/admin/sync-errors", tok, "", nil); st != 200 {
		t.Fatalf("%d %v", st, body)
	}
	a.ident.revoked["sid-a001"] = true
	st, body, _ := a.call(t, "GET", "/api/v1/admin/sync-errors", tok, "", nil)
	if st != 401 || errorCode(body) != "AUTH_TOKEN_INVALID" {
		t.Fatalf("phiên bị thu hồi: %d %v", st, body)
	}
}

// Chính sách hàng sync_error_queue (V008) có hiệu lực với tài khoản dịch vụ: không biến phiên thì
// không thấy dòng nào; phiên cán bộ phường A chỉ thấy A và C; phiên system thấy hết.
func TestSyncErrorRowLevelSecurity(t *testing.T) {
	reset(t)
	seedErrors(t)
	ctx := context.Background()
	pool, err := pgxpool.New(ctx, svcURL)
	if err != nil {
		t.Fatal(err)
	}
	defer pool.Close()
	count := func(setup string, args ...any) int {
		t.Helper()
		tx, err := pool.Begin(ctx)
		if err != nil {
			t.Fatal(err)
		}
		defer func() { _ = tx.Rollback(ctx) }()
		if setup != "" {
			if _, err := tx.Exec(ctx, setup, args...); err != nil {
				t.Fatal(err)
			}
		}
		var n int
		if err := tx.QueryRow(ctx, `SELECT count(*) FROM land_parcel.sync_error_queue`).Scan(&n); err != nil {
			t.Fatal(err)
		}
		return n
	}
	if n := count(""); n != 0 {
		t.Fatalf("không biến phiên: %d", n)
	}
	officer := `SELECT set_config('app.actor_kind', 'officer', true), set_config('app.actor_id', $1, true),
		set_config('app.roles', '{verification_officer}', true), set_config('app.admin_unit_codes', $2, true),
		set_config('app.city_wide', 'off', true)`
	if n := count(officer, officerA, "{"+wardA+"}"); n != 2 {
		t.Fatalf("phường A: %d", n)
	}
	if n := count(`SELECT set_config('app.actor_kind', 'system', true)`); n != 4 {
		t.Fatalf("system: %d", n)
	}
}

// Hàm tạo phân vùng tháng integration_call_log chạy được bằng svc_integration_gateway, gọi lại
// không tạo trùng (docs/10 mục 10.6).
func TestEnsureCallLogPartitions(t *testing.T) {
	ctx := context.Background()
	st, err := store.Open(ctx, svcURL)
	if err != nil {
		t.Fatal(err)
	}
	defer st.Close()
	if _, err := st.EnsureCallLogPartitions(ctx, 3); err != nil {
		t.Fatal(err)
	}
	if n, err := st.EnsureCallLogPartitions(ctx, 3); err != nil || n != 0 {
		t.Fatalf("gọi lại: %d %v", n, err)
	}
	if n := queryInt(t, `SELECT count(*) FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid
		WHERE i.inhparent = 'land_parcel.integration_call_log'::regclass AND c.relname <> 'integration_call_log_default'`); n < 4 {
		t.Fatalf("phân vùng tháng: %d", n)
	}
}

func TestAdminAuthErrors(t *testing.T) {
	a := newAdminEnv(t)
	seedErrors(t)
	cases := []struct {
		name, token, want string
		status            int
	}{
		{"thiếu token", "", "AUTH_REQUIRED", 401},
		{"sai chữ ký", a.token(t, officerA, time.Minute, a.other), "AUTH_TOKEN_INVALID", 401},
		{"hết hạn", a.token(t, officerA, -time.Minute, a.key), "AUTH_TOKEN_INVALID", 401},
		{"không có cán bộ", a.token(t, "0193b8a4-7c1e-7d2a-9f3b-0000000000ff", time.Minute, a.key), "AUTH_TOKEN_INVALID", 401},
		{"thiếu quyền", a.token(t, officerNone, time.Minute, a.key), "PERMISSION_DENIED", 403},
		{"tài khoản bị khoá", a.token(t, officerGone, time.Minute, a.key), "PERMISSION_DENIED", 403},
	}
	for _, tc := range cases {
		for _, req := range []struct{ method, path, body string }{
			{"GET", "/api/v1/admin/sync-errors", ""},
			{"GET", "/api/v1/admin/sync-jobs", ""},
			{"POST", "/api/v1/admin/sync-jobs", `{"endpoint_code":"ilis","job_type":"ilis_delta"}`},
		} {
			st, body, _ := a.call(t, req.method, req.path, tc.token, req.body,
				map[string]string{"Idempotency-Key": "0193b8a4-7c1e-7d2a-9f3b-000000000001"})
			if st != tc.status || errorCode(body) != tc.want {
				t.Errorf("%s %s %s: %d %v", tc.name, req.method, req.path, st, body)
			}
		}
	}
	tok := strings.Split(a.token(t, officerA, time.Minute, a.key), ".")
	st, body, _ := a.call(t, "GET", "/api/v1/admin/sync-errors", tok[0]+"."+tok[1]+".", "", nil)
	if st != 401 || errorCode(body) != "AUTH_TOKEN_INVALID" {
		t.Fatalf("token không chữ ký: %d %v", st, body)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_job`); n != 0 {
		t.Fatalf("yêu cầu bị từ chối không được xếp phiên: %d", n)
	}
}

func TestAdminSyncJobs(t *testing.T) {
	a := newAdminEnv(t)
	tok := a.token(t, officerA, time.Minute, a.key)
	key := map[string]string{"Idempotency-Key": "0193b8a4-7c1e-7d2a-9f3b-0000000000aa"}
	body := `{"endpoint_code":"ilis","job_type":"ilis_delta"}`
	st, resp, _ := a.call(t, "POST", "/api/v1/admin/sync-jobs", tok, body, nil)
	if st != 400 || errorCode(resp) != "IDEMPOTENCY_KEY_REQUIRED" {
		t.Fatalf("%d %v", st, resp)
	}
	st, resp, _ = a.call(t, "POST", "/api/v1/admin/sync-jobs", tok, body, key)
	d, _ := resp["data"].(map[string]any)
	if st != 201 || d["trigger_kind"] != "manual" || d["triggered_by"] != officerA || d["status"] != "queued" {
		t.Fatalf("%d %v", st, resp)
	}
	st, resp, hdr := a.call(t, "POST", "/api/v1/admin/sync-jobs", tok, body, key)
	if st != 200 || hdr.Get("Idempotent-Replay") != "true" || resp["data"].(map[string]any)["id"] != d["id"] {
		t.Fatalf("phát lại: %d %v", st, resp)
	}
	st, resp, _ = a.call(t, "POST", "/api/v1/admin/sync-jobs", tok, `{"endpoint_code":"ilis","job_type":"ilis_full"}`, key)
	if st != 409 || errorCode(resp) != "IDEMPOTENCY_KEY_REUSED" {
		t.Fatalf("%d %v", st, resp)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_job WHERE trigger_kind = 'manual' AND triggered_by = $1::uuid`, officerA); n != 1 {
		t.Fatalf("phiên thủ công: %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'audit.entry_recorded'
		AND payload->>'action_code' = 'sync_job.trigger' AND actor_id = $1::uuid`, officerA); n != 1 {
		t.Fatalf("kiểm toán chạy đồng bộ thủ công: %d", n)
	}
	// GET dùng integration.log.read (T2.C3): parcel.sync.trigger không đủ.
	st, resp, _ = a.call(t, "GET", "/api/v1/admin/sync-jobs", tok, "", nil)
	if st != 403 || errorCode(resp) != "PERMISSION_DENIED" {
		t.Fatalf("parcel.sync.trigger đọc lịch sử: %d %v", st, resp)
	}
	logTok := a.token(t, officerLog, time.Minute, a.key)
	st, resp, _ = a.call(t, "POST", "/api/v1/admin/sync-jobs", logTok, body,
		map[string]string{"Idempotency-Key": "0193b8a4-7c1e-7d2a-9f3b-0000000000ab"})
	if st != 403 || errorCode(resp) != "PERMISSION_DENIED" {
		t.Fatalf("integration.log.read không chạy được phiên: %d %v", st, resp)
	}
	st, resp, _ = a.call(t, "GET", "/api/v1/admin/sync-jobs?page=1&page_size=10", logTok, "", nil)
	if st != 200 || len(resp["data"].([]any)) != 1 || resp["meta"].(map[string]any)["total_items"].(float64) != 1 {
		t.Fatalf("%d %v", st, resp)
	}
}
