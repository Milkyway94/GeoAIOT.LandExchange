package main

// Đường dẫn của giả lập là ĐỀ XUẤT phía sàn theo docs/05 mục 5.2 (đồng bộ toàn bộ ilis_full,
// đồng bộ thay đổi ilis_delta, tra cứu theo yêu cầu, ghi trả biến động). Không phải API iLIS thật.
// CẦN CHỐT: CC-08 — iLIS thật đặt hàm nào, phân trang và lấy thay đổi ra sao.
// CẦN CHỐT: CC-09 — có được ghi trả biến động qua API hay không.
// CẦN CHỐT: CC-12 — đi qua trục LGSP hay kênh riêng (ảnh hưởng xác thực).

import (
	"context"
	"encoding/base64"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"strconv"
	"strings"
	"time"
)

const (
	defaultPageSize = 50
	maxPageSize     = 500
	// retryAfterSeconds khớp giãn cách mặc định đầu tiên của nhóm rate_limit (docs/05 mục 5.9).
	retryAfterSeconds = 300
)

type Config struct {
	Addr             string
	DefaultScenario  string
	Token            string // rỗng thì không kiểm xác thực
	TimeoutDelay     time.Duration
	SlowDelay        time.Duration
	FlakyFailCount   int
	WritebackEnabled bool
	// WebhookURL rỗng thì không báo biến động cho sàn sau khi cấp Giấy chứng nhận mới (T3.13); sàn vẫn đọc được qua
	// ilis_delta theo lịch hoặc POST /api/v1/admin/sync-jobs.
	WebhookURL string
	// WebhookToken là mã Bearer gửi kèm thông báo biến động (khớp GDDD_ILIS_WEBHOOK_TOKEN của integration-gateway).
	WebhookToken string
	// DevSeed thêm các thửa ILIS-GL-DEV-* đối chiếu với dev seed của Compose (ILIS_MOCK_DEV_SEED=true).
	DevSeed bool
}

type Server struct {
	cfg      Config
	store    *Store
	flaky    *flakyCounter
	log      *slog.Logger
	now      func() time.Time
	notifier *notifier
}

func NewServer(cfg Config, store *Store, log *slog.Logger) *Server {
	return &Server{cfg: cfg, store: store, flaky: newFlakyCounter(), log: log, now: time.Now,
		notifier: newNotifier(cfg.WebhookURL, cfg.WebhookToken)}
}

type apiError struct {
	Code      string `json:"code"`
	Message   string `json:"message"`
	Simulated bool   `json:"simulated"`
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

func writeError(w http.ResponseWriter, status int, code, msg string) {
	writeJSON(w, status, map[string]apiError{"error": {Code: code, Message: msg, Simulated: true}})
}

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.HandleFunc("GET /ilis/v1/scenarios", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]any{"default": s.cfg.DefaultScenario, "scenarios": KnownScenarios()})
	})
	mux.Handle("GET /ilis/v1/parcels", s.wrap(s.listParcels))
	mux.Handle("GET /ilis/v1/parcels/changes", s.wrap(s.listChanges))
	mux.Handle("GET /ilis/v1/parcels/by-location", s.wrap(s.byLocation))
	mux.Handle("GET /ilis/v1/parcels/{id}", s.wrap(s.getParcel))
	mux.Handle("GET /ilis/v1/certificates/{no}", s.wrap(s.getCertificate))
	mux.Handle("POST /ilis/v1/registrations", s.wrap(s.postRegistration))
	// Chỉ cho kiểm thử, không chịu kịch bản, không cần mã truy cập (T3.13): giả lập cán bộ cấp Giấy chứng nhận mới
	// trên iLIS sau đăng ký biến động, và xoá trạng thái đã ghi.
	mux.HandleFunc("POST /mock/certificates", s.mockIssueCertificate)
	mux.HandleFunc("DELETE /mock/state", func(w http.ResponseWriter, _ *http.Request) {
		if err := s.store.Reset(); err != nil {
			writeError(w, http.StatusInternalServerError, "reset_failed", "Không nạp lại được dữ liệu giả lập")
			return
		}
		w.WriteHeader(http.StatusNoContent)
	})
	return mux
}

type reqCtx struct {
	scenario string
	target   string
}

type handlerFunc func(w http.ResponseWriter, r *http.Request, rc reqCtx)

// wrap kiểm xác thực, chọn kịch bản và áp các kịch bản lỗi kỹ thuật trước khi vào handler.
func (s *Server) wrap(h handlerFunc) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		start := s.now()
		rc := reqCtx{scenario: s.cfg.DefaultScenario, target: r.Header.Get(HeaderTarget)}
		if v := strings.TrimSpace(r.Header.Get(HeaderScenario)); v != "" {
			rc.scenario = v
		}
		rec := &statusRecorder{ResponseWriter: w, status: http.StatusOK}
		defer func() {
			// Không ghi nội dung thông điệp: tránh đưa dữ liệu cá nhân vào log (docs/05 mục 5.13).
			s.log.Info("ilis-mock", "method", r.Method, "path", r.URL.Path, "scenario", rc.scenario,
				"status", rec.status, "duration_ms", time.Since(start).Milliseconds())
		}()
		if !isKnown(rc.scenario) {
			writeError(rec, http.StatusBadRequest, "mock_unknown_scenario",
				"Kịch bản giả lập không có: "+rc.scenario)
			return
		}
		rec.Header().Set("X-Mock-Simulated", "true")
		if c := errorClass[rc.scenario]; c != "" {
			rec.Header().Set("X-Mock-Error-Class", c)
		}
		if !s.authorized(r) {
			writeError(rec, http.StatusUnauthorized, "unauthorized", "Thiếu hoặc sai mã truy cập (giả lập)")
			return
		}
		if s.applyTransport(rec, r, rc) {
			return
		}
		h(rec, r, rc)
	})
}

func (s *Server) authorized(r *http.Request) bool {
	if s.cfg.Token == "" {
		return true
	}
	// CẦN CHỐT: CC-08 — xác thực thật có thể là mTLS (integration_endpoint.auth_method = 'mtls'
	// ở db/land_parcel V001), OAuth 2.0 hay API key. Giả lập dùng Bearer cho đơn giản.
	return r.Header.Get("Authorization") == "Bearer "+s.cfg.Token
}

// applyTransport xử lý kịch bản không cần dữ liệu. Trả true khi đã trả lời.
func (s *Server) applyTransport(w http.ResponseWriter, r *http.Request, rc reqCtx) bool {
	switch rc.scenario {
	case ScenarioTimeout:
		if !sleepCtx(r.Context(), s.cfg.TimeoutDelay) {
			return true // phía gọi đã huỷ, không còn ai nhận
		}
		writeError(w, http.StatusGatewayTimeout, "upstream_timeout", "iLIS không phản hồi trong thời hạn (giả lập)")
		return true
	case ScenarioSlow:
		return !sleepCtx(r.Context(), s.cfg.SlowDelay)
	case ScenarioHTTP429:
		w.Header().Set("Retry-After", strconv.Itoa(retryAfterSeconds))
		writeError(w, http.StatusTooManyRequests, "rate_limited", "Vượt giới hạn tần suất gọi (giả lập)")
		return true
	case ScenarioHTTP401:
		writeError(w, http.StatusUnauthorized, "unauthorized", "Chứng thư hoặc mã truy cập không hợp lệ (giả lập)")
		return true
	case ScenarioHTTP403:
		writeError(w, http.StatusForbidden, "forbidden", "Tài khoản kết nối không có quyền (giả lập)")
		return true
	case ScenarioHTTP500, ScenarioHTTP502, ScenarioHTTP503, ScenarioHTTP504:
		writeError(w, statusOf[rc.scenario], "upstream_error", "Lỗi phía iLIS (giả lập)")
		return true
	case ScenarioFlaky:
		id := r.Header.Get(HeaderRequestID)
		n := parseFailCount(r.Header.Get(HeaderFailCount), s.cfg.FlakyFailCount)
		if id != "" && s.flaky.shouldFail(id, n) {
			writeError(w, http.StatusServiceUnavailable, "upstream_unavailable", "iLIS tạm thời không phục vụ (giả lập)")
			return true
		}
	case ScenarioContract:
		// Sai lược đồ: kiểu sai, thiếu trường bắt buộc, phiên bản lạ. Adapter phải phân loại contract.
		w.Header().Set("X-Ilis-Schema-Version", "999")
		writeJSON(w, http.StatusOK, map[string]any{
			"items":           []any{map[string]any{"ilis_parcel_id": 12345, "area_m2": "không phải số"}},
			"next_page_token": 7,
		})
		return true
	}
	return false
}

func sleepCtx(ctx context.Context, d time.Duration) bool {
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-t.C:
		return true
	case <-ctx.Done():
		return false
	}
}

// view trả bản ghi để trả ra API, đã áp kịch bản lệch dữ liệu nếu có.
func (s *Server) view(p Parcel, rc reqCtx) Parcel {
	if isDrift(rc.scenario) && (rc.target == "" || rc.target == p.IlisParcelID) {
		return s.store.applyDrift(p, rc.scenario)
	}
	return clone(p)
}

type page struct {
	Items         []Parcel `json:"items"`
	NextPageToken *string  `json:"next_page_token"`
	SnapshotAt    string   `json:"snapshot_at"`
	NextCursor    *string  `json:"next_cursor,omitempty"`
}

func parsePaging(r *http.Request) (offset, size int, ok bool) {
	size = defaultPageSize
	if v := r.URL.Query().Get("page_size"); v != "" {
		n, err := strconv.Atoi(v)
		if err != nil || n < 1 || n > maxPageSize {
			return 0, 0, false
		}
		size = n
	}
	if t := r.URL.Query().Get("page_token"); t != "" {
		raw, err := base64.RawURLEncoding.DecodeString(t)
		if err != nil {
			return 0, 0, false
		}
		n, err := strconv.Atoi(string(raw))
		if err != nil || n < 0 {
			return 0, 0, false
		}
		offset = n
	}
	return offset, size, true
}

func (s *Server) paginate(all []Parcel, r *http.Request, rc reqCtx) (page, bool) {
	offset, size, ok := parsePaging(r)
	if !ok {
		return page{}, false
	}
	end := min(offset+size, len(all))
	items := make([]Parcel, 0, max(end-offset, 0))
	for i := offset; i < end; i++ {
		items = append(items, s.view(all[i], rc))
	}
	p := page{Items: items, SnapshotAt: s.now().Format(time.RFC3339)}
	if end < len(all) {
		tok := base64.RawURLEncoding.EncodeToString([]byte(strconv.Itoa(end)))
		p.NextPageToken = &tok
	}
	return p, true
}

// listParcels phục vụ ilis_full: toàn bộ danh mục, lọc tuỳ chọn theo phường, xã hiện hành.
func (s *Server) listParcels(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	unit := r.URL.Query().Get("admin_unit_code")
	var all []Parcel
	for _, p := range s.store.All() {
		if unit == "" || (p.AdminUnitCode != nil && *p.AdminUnitCode == unit) {
			all = append(all, p)
		}
	}
	pg, ok := s.paginate(all, r, rc)
	if !ok {
		writeError(w, http.StatusBadRequest, "invalid_paging", "page_size hoặc page_token không hợp lệ")
		return
	}
	writeJSON(w, http.StatusOK, pg)
}

// listChanges phục vụ ilis_delta: bản ghi có source_updated_at sau mốc since.
func (s *Server) listChanges(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	since, err := time.Parse(time.RFC3339, r.URL.Query().Get("since"))
	if err != nil {
		writeError(w, http.StatusBadRequest, "invalid_since", "since phải là thời điểm RFC 3339 kèm múi giờ")
		return
	}
	var all []Parcel
	var cursor time.Time
	for _, p := range s.store.All() {
		if p.SourceUpdatedAt.After(since) {
			all = append(all, p)
			if p.SourceUpdatedAt.After(cursor) {
				cursor = p.SourceUpdatedAt
			}
		}
	}
	pg, ok := s.paginate(all, r, rc)
	if !ok {
		writeError(w, http.StatusBadRequest, "invalid_paging", "page_size hoặc page_token không hợp lệ")
		return
	}
	next := since.Format(time.RFC3339)
	if !cursor.IsZero() {
		next = cursor.Format(time.RFC3339)
	}
	pg.NextCursor = &next
	writeJSON(w, http.StatusOK, pg)
}

func (s *Server) getParcel(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	p, ok := s.store.Get(r.PathValue("id"))
	if !ok {
		writeError(w, http.StatusNotFound, "parcel_not_found", "Không có thửa đất trên iLIS (giả lập)")
		return
	}
	writeJSON(w, http.StatusOK, s.view(p, rc))
}

func (s *Server) byLocation(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	q := r.URL.Query()
	unit, sheet, no := q.Get("admin_unit_code"), q.Get("map_sheet_no"), q.Get("parcel_no")
	if unit == "" || sheet == "" || no == "" {
		writeError(w, http.StatusBadRequest, "missing_parameter", "Cần admin_unit_code, map_sheet_no, parcel_no")
		return
	}
	p, ok := s.store.FindByLocation(unit, sheet, no)
	if !ok {
		writeError(w, http.StatusNotFound, "parcel_not_found", "Không có thửa đất trên iLIS (giả lập)")
		return
	}
	writeJSON(w, http.StatusOK, s.view(p, rc))
}

func (s *Server) getCertificate(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	p, c, ok := s.store.FindByCertificate(r.PathValue("no"))
	if !ok || rc.scenario == ScenarioCertNotFound {
		// Sàn có số Giấy chứng nhận nhưng iLIS không có: adapter ghi e_cert_not_found.
		writeError(w, http.StatusNotFound, "certificate_not_found", "Không có Giấy chứng nhận trên iLIS (giả lập)")
		return
	}
	v := s.view(p, rc)
	// Giấy đã bị thay (replaced) vẫn tra được, kèm chủ sử dụng hiện hành của thửa.
	if v.Certificate == nil || v.Certificate.CertificateNo != c.CertificateNo {
		v.Certificate = &c
	}
	writeJSON(w, http.StatusOK, map[string]any{
		"certificate": v.Certificate, "ilis_parcel_id": v.IlisParcelID, "land_users": v.LandUsers,
	})
}

type registrationRequest struct {
	IlisParcelID     string `json:"ilis_parcel_id"`
	CaseCode         string `json:"case_code"`
	NewCertificateNo string `json:"new_certificate_no"`
	RegisteredAt     string `json:"registered_at"`
}

// postRegistration giả lập chiều ghi trả biến động sau bước 7. CẦN CHỐT: CC-09.
func (s *Server) postRegistration(w http.ResponseWriter, r *http.Request, _ reqCtx) {
	if !s.cfg.WritebackEnabled {
		writeError(w, http.StatusForbidden, "writeback_not_permitted",
			"iLIS không mở chiều ghi trả biến động (giả lập, CC-09)")
		return
	}
	var req registrationRequest
	dec := json.NewDecoder(http.MaxBytesReader(w, r.Body, 1<<16))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&req); err != nil {
		writeError(w, http.StatusBadRequest, "invalid_body", "Nội dung không đúng lược đồ")
		return
	}
	if req.IlisParcelID == "" || req.CaseCode == "" || req.NewCertificateNo == "" {
		writeError(w, http.StatusBadRequest, "missing_field", "Thiếu ilis_parcel_id, case_code hoặc new_certificate_no")
		return
	}
	if _, err := time.Parse(time.RFC3339, req.RegisteredAt); err != nil {
		writeError(w, http.StatusBadRequest, "invalid_registered_at", "registered_at phải là RFC 3339 kèm múi giờ")
		return
	}
	// T3.13 (V3 G-07): ghi nhận biến động, cấp Giấy chứng nhận new_certificate_no (giấy cũ replaced). Gọi lại cùng
	// số thì không cấp lần hai.
	res, err := s.store.IssueCertificate(IssueInput{IlisParcelID: req.IlisParcelID, CertificateNo: req.NewCertificateNo}, s.now())
	if !s.writeIssueError(w, err) {
		return
	}
	if res.Created {
		s.notify(r.Context(), res.Parcel, "registration")
	}
	writeJSON(w, http.StatusAccepted, map[string]any{
		"registration_id": "REG-GL-" + req.CaseCode, "status": "accepted", "simulated": true,
		"certificate": res.Parcel.Certificate,
	})
}

// writeIssueError trả lỗi của IssueCertificate. Trả true khi không có lỗi.
func (s *Server) writeIssueError(w http.ResponseWriter, err error) bool {
	switch {
	case err == nil:
		return true
	case errors.Is(err, errNotFound):
		writeError(w, http.StatusNotFound, "parcel_not_found", "Không có thửa đất trên iLIS (giả lập)")
	case errors.Is(err, errCertificateTaken):
		writeError(w, http.StatusConflict, "certificate_no_taken", "Số Giấy chứng nhận đã dùng cho thửa khác (giả lập)")
	case errors.Is(err, errNoCertificate):
		writeError(w, http.StatusConflict, "no_current_certificate", "Thửa chưa có Giấy chứng nhận để cấp đổi (giả lập)")
	default:
		writeError(w, http.StatusInternalServerError, "internal_error", "Lỗi giả lập")
	}
	return false
}

type statusRecorder struct {
	http.ResponseWriter
	status int
}

func (r *statusRecorder) WriteHeader(code int) {
	r.status = code
	r.ResponseWriter.WriteHeader(code)
}
