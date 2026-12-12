package main

// Nhà cung cấp OpenID Connect tối thiểu giả lập VNeID (docs/05 mục 5.3, docs/04 mục 2.1):
// discovery, authorize (trang chọn công dân giả lập), token (authorization code + PKCE S256),
// userinfo, JWKS. Keycloak realm "citizens" môi giới sang đây; sàn không gọi thẳng VNeID.
// Giao thức VNeID thật: CẦN CHỐT T2.1-VNEID-PROTOCOL (docs/04 mục 2.1: OIDC chuẩn hay giao diện
// riêng, có PKCE không, có acr không).

import (
	"context"
	"crypto/subtle"
	"encoding/json"
	"log/slog"
	"net/http"
	"net/url"
	"strings"
	"sync"
	"time"
)

const (
	pendingTTL     = 10 * time.Minute
	codeTTL        = 60 * time.Second
	tokenTTL       = 5 * time.Minute
	maxFormBytes   = 64 << 10
	headerSimulate = "X-Mock-Simulated"
	headerClass    = "X-Mock-Error-Class"
)

type Config struct {
	Addr             string
	Issuer           string // URL trình duyệt thấy, cũng là iss của token
	ClientID         string
	ClientSecret     string
	RedirectPrefixes []string // redirect_uri phải bắt đầu bằng một trong các tiền tố này
	DefaultScenario  string
	TimeoutDelay     time.Duration
	SlowDelay        time.Duration
}

type authzRequest struct {
	ClientID      string
	RedirectURI   string
	State         string
	Nonce         string
	Challenge     string
	ChallengeMeth string
	Scope         string
	Expires       time.Time
}

type codeGrant struct {
	authzRequest
	Sub      string
	Scenario string
	AuthTime time.Time
	Expires  time.Time
}

type accessGrant struct {
	Sub      string
	Scenario string
}

type Server struct {
	cfg   Config
	store *Store
	log   *slog.Logger
	keys  *signer
	rogue *signer // khoá không công bố, cho kịch bản bad_signature
	now   func() time.Time

	mu      sync.Mutex
	pending map[string]authzRequest
	codes   map[string]codeGrant
	access  map[string]accessGrant
}

func NewServer(cfg Config, store *Store, log *slog.Logger) (*Server, error) {
	keys, err := newSigner()
	if err != nil {
		return nil, err
	}
	rogue, err := newSigner()
	if err != nil {
		return nil, err
	}
	rogue.kid = keys.kid // cùng kid, khác khoá: người kiểm phải thấy chữ ký sai
	return &Server{
		cfg: cfg, store: store, log: log, keys: keys, rogue: rogue, now: time.Now,
		pending: map[string]authzRequest{}, codes: map[string]codeGrant{}, access: map[string]accessGrant{},
	}, nil
}

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.HandleFunc("GET /.well-known/openid-configuration", s.discovery)
	mux.HandleFunc("GET /jwks", s.jwks)
	mux.HandleFunc("GET /scenarios", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]any{"scenarios": KnownScenarios(), "default": s.cfg.DefaultScenario})
	})
	mux.HandleFunc("GET /authorize", s.authorize)
	mux.HandleFunc("POST /authorize/decision", s.decision)
	mux.HandleFunc("POST /token", s.token)
	mux.HandleFunc("GET /userinfo", s.userinfo)
	mux.HandleFunc("POST /userinfo", s.userinfo)
	return s.logged(mux)
}

// logged ghi một dòng nhật ký mỗi yêu cầu. Không ghi chuỗi truy vấn, mã, token hay số định danh.
func (s *Server) logged(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		start := time.Now()
		rec := &statusRecorder{ResponseWriter: w, status: http.StatusOK}
		rec.Header().Set(headerSimulate, "true")
		next.ServeHTTP(rec, r)
		if r.URL.Path != "/healthz" {
			s.log.Info("request", "method", r.Method, "path", r.URL.Path, "status", rec.status,
				"ms", time.Since(start).Milliseconds())
		}
	})
}

type statusRecorder struct {
	http.ResponseWriter
	status int
}

func (r *statusRecorder) WriteHeader(code int) {
	r.status = code
	r.ResponseWriter.WriteHeader(code)
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

// oauthError trả lỗi theo RFC 6749 mục 5.2, thêm cờ simulated.
func oauthError(w http.ResponseWriter, status int, code, desc string) {
	writeJSON(w, status, map[string]any{"error": code, "error_description": desc, "simulated": true})
}

func (s *Server) discovery(w http.ResponseWriter, _ *http.Request) {
	iss := s.cfg.Issuer
	writeJSON(w, http.StatusOK, map[string]any{
		"issuer":                                iss,
		"authorization_endpoint":                iss + "/authorize",
		"token_endpoint":                        iss + "/token",
		"userinfo_endpoint":                     iss + "/userinfo",
		"jwks_uri":                              iss + "/jwks",
		"response_types_supported":              []string{"code"},
		"grant_types_supported":                 []string{"authorization_code"},
		"subject_types_supported":               []string{"public"},
		"id_token_signing_alg_values_supported": []string{"RS256"},
		"code_challenge_methods_supported":      []string{"S256"},
		"token_endpoint_auth_methods_supported": []string{"client_secret_post", "client_secret_basic"},
		"scopes_supported":                      []string{"openid"},
		"claims_supported": []string{"sub", "personal_id", "full_name", "birthdate", "permanent_address",
			"identity_level", "org_vneid_id", "org_name", "org_tax_code", "org_title", "org_identity_level"},
	})
}

func (s *Server) jwks(w http.ResponseWriter, _ *http.Request) {
	writeJSON(w, http.StatusOK, map[string]any{"keys": []map[string]string{s.keys.jwk()}})
}

func (s *Server) redirectAllowed(uri string) bool {
	u, err := url.Parse(uri)
	if err != nil || u.Scheme == "" || u.Host == "" || u.Fragment != "" {
		return false
	}
	for _, p := range s.cfg.RedirectPrefixes {
		if p != "" && strings.HasPrefix(uri, p) {
			return true
		}
	}
	return false
}

func redirectWith(w http.ResponseWriter, r *http.Request, base string, params url.Values) {
	u, _ := url.Parse(base) // đã kiểm ở redirectAllowed
	q := u.Query()
	for k, vs := range params {
		for _, v := range vs {
			q.Add(k, v)
		}
	}
	u.RawQuery = q.Encode()
	http.Redirect(w, r, u.String(), http.StatusFound)
}

func (s *Server) authorize(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	clientID, redirectURI := q.Get("client_id"), q.Get("redirect_uri")
	// Sai client hoặc redirect_uri: không chuyển hướng (RFC 6749 mục 4.1.2.1).
	if clientID != s.cfg.ClientID {
		oauthError(w, http.StatusBadRequest, "invalid_request", "client_id không được cấp (giả lập)")
		return
	}
	if !s.redirectAllowed(redirectURI) {
		oauthError(w, http.StatusBadRequest, "invalid_request", "redirect_uri không được đăng ký (giả lập)")
		return
	}
	state := q.Get("state")
	fail := func(code, desc string) {
		redirectWith(w, r, redirectURI, url.Values{"error": {code}, "error_description": {desc}, "state": {state}})
	}
	if q.Get("response_type") != "code" {
		fail("unsupported_response_type", "chỉ hỗ trợ response_type=code")
		return
	}
	if !containsWord(q.Get("scope"), "openid") {
		fail("invalid_scope", "thiếu scope openid")
		return
	}
	challenge, method := q.Get("code_challenge"), q.Get("code_challenge_method")
	if challenge != "" && method != "S256" {
		fail("invalid_request", "chỉ hỗ trợ code_challenge_method=S256")
		return
	}
	req := authzRequest{
		ClientID: clientID, RedirectURI: redirectURI, State: state, Nonce: q.Get("nonce"),
		Challenge: challenge, ChallengeMeth: method, Scope: q.Get("scope"), Expires: s.now().Add(pendingTTL),
	}
	id := randomToken(24)
	s.mu.Lock()
	s.gcLocked()
	s.pending[id] = req
	s.mu.Unlock()
	renderConsent(w, consentPage{RequestID: id, Citizens: s.store.All(), Scenarios: KnownScenarios(),
		DefaultScenario: s.cfg.DefaultScenario})
}

func containsWord(list, word string) bool {
	for _, f := range strings.Fields(list) {
		if f == word {
			return true
		}
	}
	return false
}

func (s *Server) decision(w http.ResponseWriter, r *http.Request) {
	r.Body = http.MaxBytesReader(w, r.Body, maxFormBytes)
	if err := r.ParseForm(); err != nil {
		oauthError(w, http.StatusBadRequest, "invalid_request", "biểu mẫu không đọc được")
		return
	}
	id := r.PostForm.Get("request_id")
	s.mu.Lock()
	req, ok := s.pending[id]
	delete(s.pending, id) // dùng một lần
	s.mu.Unlock()
	if !ok || s.now().After(req.Expires) {
		oauthError(w, http.StatusBadRequest, "invalid_request", "phiên đăng nhập VNeID giả lập không còn hiệu lực")
		return
	}
	scenario := pick("", r.PostForm.Get("scenario"), s.cfg.DefaultScenario)
	if r.PostForm.Get("decision") != "approve" || scenario == ScenarioAccessDenied {
		w.Header().Set(headerClass, errorClass[ScenarioAccessDenied])
		redirectWith(w, r, req.RedirectURI, url.Values{"error": {"access_denied"},
			"error_description": {"công dân không đồng ý chia sẻ thông tin (giả lập)"}, "state": {req.State}})
		return
	}
	sub := r.PostForm.Get("sub")
	if _, found := s.store.Get(sub); !found {
		oauthError(w, http.StatusBadRequest, "invalid_request", "không có công dân giả lập này")
		return
	}
	code := randomToken(32)
	now := s.now()
	s.mu.Lock()
	s.codes[code] = codeGrant{authzRequest: req, Sub: sub, Scenario: scenario, AuthTime: now, Expires: now.Add(codeTTL)}
	s.mu.Unlock()
	redirectWith(w, r, req.RedirectURI, url.Values{"code": {code}, "state": {req.State}, "iss": {s.cfg.Issuer}})
}

// clientAuth nhận client_secret_basic hoặc client_secret_post.
func (s *Server) clientAuth(r *http.Request) (string, bool) {
	id, secret, ok := r.BasicAuth()
	if ok {
		if u, err := url.QueryUnescape(id); err == nil {
			id = u
		}
		if u, err := url.QueryUnescape(secret); err == nil {
			secret = u
		}
	} else {
		id, secret = r.PostForm.Get("client_id"), r.PostForm.Get("client_secret")
	}
	good := id == s.cfg.ClientID &&
		subtle.ConstantTimeCompare([]byte(secret), []byte(s.cfg.ClientSecret)) == 1
	return id, good
}

// applyTransport áp kịch bản nhóm transport, rate_limit. Trả false khi đã viết phản hồi lỗi.
func (s *Server) applyTransport(w http.ResponseWriter, r *http.Request, scenario string) bool {
	if c := errorClass[scenario]; c != "" {
		w.Header().Set(headerClass, c)
	}
	switch scenario {
	case ScenarioSlow:
		if !sleepCtx(r.Context(), s.cfg.SlowDelay) {
			return false
		}
	case ScenarioTimeout:
		if !sleepCtx(r.Context(), s.cfg.TimeoutDelay) {
			return false
		}
		oauthError(w, http.StatusGatewayTimeout, "temporarily_unavailable", "hết thời gian chờ (giả lập)")
		return false
	}
	if st, ok := statusOf[scenario]; ok {
		if st == http.StatusTooManyRequests {
			w.Header().Set("Retry-After", "60")
		}
		oauthError(w, st, "temporarily_unavailable", "lỗi giả lập theo kịch bản "+scenario)
		return false
	}
	return true
}

func sleepCtx(ctx context.Context, d time.Duration) bool {
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-ctx.Done():
		return false
	case <-t.C:
		return true
	}
}

func (s *Server) token(w http.ResponseWriter, r *http.Request) {
	r.Body = http.MaxBytesReader(w, r.Body, maxFormBytes)
	if err := r.ParseForm(); err != nil {
		oauthError(w, http.StatusBadRequest, "invalid_request", "biểu mẫu không đọc được")
		return
	}
	code := r.PostForm.Get("code")
	s.mu.Lock()
	grant, found := s.codes[code]
	delete(s.codes, code) // mã dùng một lần, kể cả khi lời gọi này lỗi
	s.mu.Unlock()

	scenario := pick(r.Header.Get(HeaderScenario), grant.Scenario, s.cfg.DefaultScenario)
	if !s.applyTransport(w, r, scenario) {
		return
	}
	clientID, ok := s.clientAuth(r)
	if !ok || scenario == ScenarioHTTP401 {
		w.Header().Set("WWW-Authenticate", `Basic realm="vneid-mock"`)
		oauthError(w, http.StatusUnauthorized, "invalid_client", "xác thực client thất bại (giả lập)")
		return
	}
	if r.PostForm.Get("grant_type") != "authorization_code" {
		oauthError(w, http.StatusBadRequest, "unsupported_grant_type", "chỉ hỗ trợ authorization_code")
		return
	}
	if !found || s.now().After(grant.Expires) || grant.ClientID != clientID ||
		grant.RedirectURI != r.PostForm.Get("redirect_uri") {
		oauthError(w, http.StatusBadRequest, "invalid_grant", "mã uỷ quyền không hợp lệ hoặc đã dùng")
		return
	}
	if grant.Challenge != "" && pkceS256(r.PostForm.Get("code_verifier")) != grant.Challenge {
		oauthError(w, http.StatusBadRequest, "invalid_grant", "code_verifier không khớp")
		return
	}
	citizen, _ := s.store.Get(grant.Sub)
	resp, err := s.issueTokens(citizen, grant, scenario)
	if err != nil {
		s.log.Error("ký token", "err", err)
		oauthError(w, http.StatusInternalServerError, "server_error", "không ký được token")
		return
	}
	writeJSON(w, http.StatusOK, resp)
}

func (s *Server) issueTokens(c Citizen, g codeGrant, scenario string) (map[string]any, error) {
	now := s.now()
	jti := randomToken(16)
	access, err := s.keys.sign(map[string]any{
		"iss": s.cfg.Issuer, "sub": c.Sub, "aud": g.ClientID, "iat": now.Unix(),
		"exp": now.Add(tokenTTL).Unix(), "jti": jti, "scope": g.Scope, "simulated": true,
	})
	if err != nil {
		return nil, err
	}
	s.mu.Lock()
	s.access[jti] = accessGrant{Sub: c.Sub, Scenario: scenario}
	s.mu.Unlock()

	claims := s.identityClaims(c, scenario)
	claims["iss"] = s.cfg.Issuer
	claims["aud"] = g.ClientID
	claims["iat"] = now.Unix()
	claims["exp"] = now.Add(tokenTTL).Unix()
	claims["auth_time"] = g.AuthTime.Unix()
	if g.Nonce != "" {
		claims["nonce"] = g.Nonce
	}
	idSigner := s.keys
	switch scenario {
	case ScenarioBadSignature:
		idSigner = s.rogue
	case ScenarioWrongIssuer:
		claims["iss"] = "https://vneid-gia-mao.invalid"
	case ScenarioExpired:
		claims["iat"] = now.Add(-2 * tokenTTL).Unix()
		claims["exp"] = now.Add(-tokenTTL).Unix()
	}
	idToken, err := idSigner.sign(claims)
	if err != nil {
		return nil, err
	}
	return map[string]any{
		"access_token": access, "token_type": "Bearer", "expires_in": int(tokenTTL.Seconds()),
		"id_token": idToken, "scope": g.Scope,
	}, nil
}

// identityClaims trả claim định danh; kịch bản contract bỏ số định danh và mức định danh.
func (s *Server) identityClaims(c Citizen, scenario string) map[string]any {
	claims := c.Claims()
	if scenario == ScenarioContract {
		delete(claims, "personal_id")
		delete(claims, "identity_level")
		claims["schema_version"] = "999"
	}
	return claims
}

func (s *Server) userinfo(w http.ResponseWriter, r *http.Request) {
	raw, ok := strings.CutPrefix(r.Header.Get("Authorization"), "Bearer ")
	var grant accessGrant
	if ok {
		claims, err := s.keys.verify(strings.TrimSpace(raw))
		jti, _ := claims["jti"].(string)
		exp, _ := claims["exp"].(float64)
		s.mu.Lock()
		g, known := s.access[jti]
		s.mu.Unlock()
		ok = err == nil && known && claims["iss"] == s.cfg.Issuer && int64(exp) > s.now().Unix()
		grant = g
	}
	if !ok {
		w.Header().Set("WWW-Authenticate", `Bearer error="invalid_token"`)
		oauthError(w, http.StatusUnauthorized, "invalid_token", "access token không hợp lệ (giả lập)")
		return
	}
	scenario := pick(r.Header.Get(HeaderScenario), grant.Scenario, s.cfg.DefaultScenario)
	if !s.applyTransport(w, r, scenario) {
		return
	}
	c, _ := s.store.Get(grant.Sub)
	writeJSON(w, http.StatusOK, s.identityClaims(c, scenario))
}

// gcLocked xoá yêu cầu, mã, token đã hết hạn. Gọi khi đang giữ s.mu.
func (s *Server) gcLocked() {
	now := s.now()
	for k, v := range s.pending {
		if now.After(v.Expires) {
			delete(s.pending, k)
		}
	}
	for k, v := range s.codes {
		if now.After(v.Expires) {
			delete(s.codes, k)
		}
	}
	const maxAccess = 10000 // giả lập máy dev: chặn bộ nhớ tăng mãi
	if len(s.access) > maxAccess {
		s.access = map[string]accessGrant{}
	}
}
