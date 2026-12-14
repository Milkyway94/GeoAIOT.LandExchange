package main

import (
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"net/url"
	"regexp"
	"strings"
	"testing"
	"time"
)

const (
	testClient   = "keycloak-citizens"
	testSecret   = "dev-test-secret"
	testRedirect = "http://kc.test/realms/citizens/broker/vneid/endpoint"
	testVerifier = "kiem-thu-code-verifier-0123456789-abcdefghijklmnop"
)

func newTestServer(t *testing.T, mutate ...func(*Config)) (*Server, *httptest.Server) {
	t.Helper()
	cfg := Config{
		Issuer: "http://vneid.test", ClientID: testClient, ClientSecret: testSecret,
		RedirectPrefixes: []string{"http://kc.test/realms/citizens/broker/vneid/"},
		DefaultScenario:  ScenarioNormal, TimeoutDelay: 200 * time.Millisecond, SlowDelay: 10 * time.Millisecond,
	}
	for _, m := range mutate {
		m(&cfg)
	}
	store, err := LoadStore()
	if err != nil {
		t.Fatal(err)
	}
	s, err := NewServer(cfg, store, slog.New(slog.NewTextHandler(io.Discard, nil)))
	if err != nil {
		t.Fatal(err)
	}
	ts := httptest.NewServer(s.Handler())
	t.Cleanup(ts.Close)
	return s, ts
}

func noRedirect() *http.Client {
	return &http.Client{CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
}

var reqIDRe = regexp.MustCompile(`name="request_id" value="([^"]+)"`)

// login đi trọn bước authorize và đồng ý, trả tham số chuyển hướng về redirect_uri.
func login(t *testing.T, ts *httptest.Server, sub, scenario, decision string) url.Values {
	t.Helper()
	q := url.Values{
		"client_id": {testClient}, "redirect_uri": {testRedirect}, "response_type": {"code"},
		"scope": {"openid"}, "state": {"st-1"}, "nonce": {"n-1"},
		"code_challenge": {pkceS256(testVerifier)}, "code_challenge_method": {"S256"},
	}
	resp, err := http.Get(ts.URL + "/authorize?" + q.Encode())
	if err != nil {
		t.Fatal(err)
	}
	body, _ := io.ReadAll(resp.Body)
	resp.Body.Close()
	if resp.StatusCode != http.StatusOK || !strings.Contains(string(body), "GIẢ LẬP") {
		t.Fatalf("trang đồng ý: %d %s", resp.StatusCode, body)
	}
	m := reqIDRe.FindSubmatch(body)
	if m == nil {
		t.Fatal("không thấy request_id")
	}
	form := url.Values{"request_id": {string(m[1])}, "sub": {sub}, "decision": {decision}, "scenario": {scenario}}
	resp, err = noRedirect().PostForm(ts.URL+"/authorize/decision", form)
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	if resp.StatusCode != http.StatusFound {
		t.Fatalf("decision: %d", resp.StatusCode)
	}
	loc, _ := url.Parse(resp.Header.Get("Location"))
	if !strings.HasPrefix(loc.String(), testRedirect) {
		t.Fatalf("chuyển hướng sai: %s", loc)
	}
	return loc.Query()
}

func exchange(t *testing.T, ts *httptest.Server, code, verifier string, header map[string]string) (*http.Response, map[string]any) {
	t.Helper()
	form := url.Values{"grant_type": {"authorization_code"}, "code": {code}, "redirect_uri": {testRedirect},
		"client_id": {testClient}, "client_secret": {testSecret}, "code_verifier": {verifier}}
	req, _ := http.NewRequest(http.MethodPost, ts.URL+"/token", strings.NewReader(form.Encode()))
	req.Header.Set("Content-Type", "application/x-www-form-urlencoded")
	for k, v := range header {
		req.Header.Set(k, v)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	var out map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&out)
	return resp, out
}

func TestDiscoveryAndJWKS(t *testing.T) {
	_, ts := newTestServer(t)
	resp, err := http.Get(ts.URL + "/.well-known/openid-configuration")
	if err != nil {
		t.Fatal(err)
	}
	var d map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&d)
	resp.Body.Close()
	if d["issuer"] != "http://vneid.test" || d["token_endpoint"] != "http://vneid.test/token" {
		t.Fatalf("discovery sai: %v", d)
	}
	resp, _ = http.Get(ts.URL + "/jwks")
	var j struct{ Keys []map[string]string }
	_ = json.NewDecoder(resp.Body).Decode(&j)
	resp.Body.Close()
	if len(j.Keys) != 1 || j.Keys[0]["alg"] != "RS256" || j.Keys[0]["n"] == "" {
		t.Fatalf("jwks sai: %v", j)
	}
}

func TestCodeFlowIssuesSignedIdentity(t *testing.T) {
	s, ts := newTestServer(t)
	q := login(t, ts, "vneid-gl-0009", "", "approve")
	if q.Get("state") != "st-1" || q.Get("code") == "" {
		t.Fatalf("thiếu code/state: %v", q)
	}
	resp, tok := exchange(t, ts, q.Get("code"), testVerifier, nil)
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("token: %d %v", resp.StatusCode, tok)
	}
	claims, err := s.keys.verify(tok["id_token"].(string))
	if err != nil {
		t.Fatal(err)
	}
	want := map[string]any{"iss": "http://vneid.test", "aud": testClient, "sub": "vneid-gl-0009",
		"nonce": "n-1", "personal_id": "999000000009", "identity_level": LevelTwo,
		"org_tax_code": "999000000010", "simulated": true}
	for k, v := range want {
		if claims[k] != v {
			t.Errorf("claim %s = %v, muốn %v", k, claims[k], v)
		}
	}
	// userinfo bằng access_token
	req, _ := http.NewRequest(http.MethodGet, ts.URL+"/userinfo", nil)
	req.Header.Set("Authorization", "Bearer "+tok["access_token"].(string))
	resp, err = http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	var ui map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&ui)
	resp.Body.Close()
	if resp.StatusCode != http.StatusOK || ui["full_name"] != "Bùi Thị L (giả lập)" {
		t.Fatalf("userinfo: %d %v", resp.StatusCode, ui)
	}
	// mã dùng một lần
	if resp, _ := exchange(t, ts, q.Get("code"), testVerifier, nil); resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("dùng lại mã phải 400, nhận %d", resp.StatusCode)
	}
}

func TestLevelOneCitizen(t *testing.T) {
	s, ts := newTestServer(t)
	q := login(t, ts, "vneid-gl-0011", "", "approve")
	_, tok := exchange(t, ts, q.Get("code"), testVerifier, nil)
	claims, err := s.keys.verify(tok["id_token"].(string))
	if err != nil || claims["identity_level"] != LevelOne {
		t.Fatalf("mức định danh: %v %v", claims["identity_level"], err)
	}
}

func TestTokenRejections(t *testing.T) {
	_, ts := newTestServer(t)
	t.Run("pkce sai", func(t *testing.T) {
		q := login(t, ts, "vneid-gl-0001", "", "approve")
		if resp, out := exchange(t, ts, q.Get("code"), "sai-verifier", nil); resp.StatusCode != 400 || out["error"] != "invalid_grant" {
			t.Fatalf("%d %v", resp.StatusCode, out)
		}
	})
	t.Run("client sai", func(t *testing.T) {
		form := url.Values{"grant_type": {"authorization_code"}, "code": {"x"}, "client_id": {testClient}, "client_secret": {"sai"}}
		resp, _ := http.PostForm(ts.URL+"/token", form)
		resp.Body.Close()
		if resp.StatusCode != http.StatusUnauthorized {
			t.Fatalf("%d", resp.StatusCode)
		}
	})
	t.Run("redirect_uri lạ không chuyển hướng", func(t *testing.T) {
		q := url.Values{"client_id": {testClient}, "redirect_uri": {"http://evil.test/cb"}, "response_type": {"code"}, "scope": {"openid"}}
		resp, _ := noRedirect().Get(ts.URL + "/authorize?" + q.Encode())
		resp.Body.Close()
		if resp.StatusCode != http.StatusBadRequest {
			t.Fatalf("%d", resp.StatusCode)
		}
	})
	t.Run("userinfo không token", func(t *testing.T) {
		resp, _ := http.Get(ts.URL + "/userinfo")
		resp.Body.Close()
		if resp.StatusCode != http.StatusUnauthorized {
			t.Fatalf("%d", resp.StatusCode)
		}
	})
}

func TestDenyAndAccessDenied(t *testing.T) {
	_, ts := newTestServer(t)
	for _, c := range []struct{ decision, scenario string }{{"deny", ""}, {"approve", ScenarioAccessDenied}} {
		q := login(t, ts, "vneid-gl-0001", c.scenario, c.decision)
		if q.Get("error") != "access_denied" || q.Get("code") != "" || q.Get("state") != "st-1" {
			t.Fatalf("%+v: %v", c, q)
		}
	}
}

func TestTransportScenarios(t *testing.T) {
	_, ts := newTestServer(t)
	cases := map[string]int{ScenarioHTTP500: 500, ScenarioHTTP502: 502, ScenarioHTTP503: 503,
		ScenarioHTTP504: 504, ScenarioHTTP429: 429, ScenarioHTTP401: 401, ScenarioTimeout: 504}
	for scenario, want := range cases {
		t.Run(scenario, func(t *testing.T) {
			// kịch bản chọn trên trang đồng ý (đường đi qua Keycloak)
			q := login(t, ts, "vneid-gl-0002", scenario, "approve")
			resp, _ := exchange(t, ts, q.Get("code"), testVerifier, nil)
			if resp.StatusCode != want || resp.Header.Get(headerClass) == "" {
				t.Fatalf("muốn %d, nhận %d (class %q)", want, resp.StatusCode, resp.Header.Get(headerClass))
			}
		})
	}
	t.Run("header đè kịch bản", func(t *testing.T) {
		q := login(t, ts, "vneid-gl-0002", "", "approve")
		resp, _ := exchange(t, ts, q.Get("code"), testVerifier, map[string]string{HeaderScenario: ScenarioHTTP503})
		if resp.StatusCode != 503 {
			t.Fatalf("%d", resp.StatusCode)
		}
	})
	t.Run("slow vẫn trả token", func(t *testing.T) {
		q := login(t, ts, "vneid-gl-0002", ScenarioSlow, "approve")
		if resp, _ := exchange(t, ts, q.Get("code"), testVerifier, nil); resp.StatusCode != 200 {
			t.Fatalf("%d", resp.StatusCode)
		}
	})
}

func TestContractScenarios(t *testing.T) {
	s, ts := newTestServer(t)
	t.Run("contract thiếu claim", func(t *testing.T) {
		q := login(t, ts, "vneid-gl-0001", ScenarioContract, "approve")
		_, tok := exchange(t, ts, q.Get("code"), testVerifier, nil)
		claims, err := s.keys.verify(tok["id_token"].(string))
		if err != nil {
			t.Fatal(err)
		}
		if _, has := claims["personal_id"]; has {
			t.Fatal("contract phải bỏ personal_id")
		}
	})
	t.Run("bad_signature", func(t *testing.T) {
		q := login(t, ts, "vneid-gl-0001", ScenarioBadSignature, "approve")
		_, tok := exchange(t, ts, q.Get("code"), testVerifier, nil)
		if _, err := s.keys.verify(tok["id_token"].(string)); err == nil {
			t.Fatal("chữ ký phải sai")
		}
	})
	t.Run("wrong_issuer và expired", func(t *testing.T) {
		for _, sc := range []string{ScenarioWrongIssuer, ScenarioExpired} {
			q := login(t, ts, "vneid-gl-0001", sc, "approve")
			_, tok := exchange(t, ts, q.Get("code"), testVerifier, nil)
			claims, err := s.keys.verify(tok["id_token"].(string))
			if err != nil {
				t.Fatal(err)
			}
			bad := claims["iss"] != "http://vneid.test" || int64(claims["exp"].(float64)) < time.Now().Unix()
			if !bad {
				t.Fatalf("%s: id_token phải sai iss hoặc đã hết hạn: %v", sc, claims)
			}
		}
	})
}

func TestLoadConfig(t *testing.T) {
	t.Setenv("VNEID_MOCK_SCENARIO", "khong_co")
	if _, err := loadConfig(); err == nil {
		t.Fatal("kịch bản lạ phải lỗi")
	}
	t.Setenv("VNEID_MOCK_SCENARIO", "")
	t.Setenv("VNEID_MOCK_REDIRECT_PREFIXES", "http://a/, http://b/")
	cfg, err := loadConfig()
	if err != nil || len(cfg.RedirectPrefixes) != 2 || cfg.validate() == nil {
		t.Fatalf("cfg=%+v err=%v (thiếu client phải không hợp lệ)", cfg, err)
	}
}

func TestMaskedID(t *testing.T) {
	cases := map[string]string{
		"999000000001": "9990•••••001",
		"12345678":     "1234•678",
		"1234567":      "•••••••",
		"":             "",
	}
	for id, want := range cases {
		if got := (Citizen{PersonalID: id}).MaskedID(); got != want {
			t.Fatalf("%q: được %q, cần %q", id, got, want)
		}
	}
}
