package main

// Đường dẫn của giả lập là ĐỀ XUẤT phía sàn theo docs/05 mục 5.7 và mục 5.12 (recheck_before_notary,
// notary_disclaimer). Không phải API thật của tổ chức công chứng.
// CẦN CHỐT: CC-18 — liên thông qua hệ thống công chứng tập trung của Sở Tư pháp hay từng tổ chức; định dạng và tiêu
// chuẩn chữ ký số trên tệp hợp đồng (PAdES, XAdES hay CAdES); cách kiểm chuỗi chứng thư và dấu thời gian.
// Tệp hợp đồng không đi qua webhook: webhook chỉ mang mã băm SHA-256 và định dạng chữ ký của tệp (giả lập).

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"log/slog"
	"net/http"
	"sync"
	"time"
)

const (
	DossierReceived  = "received"
	DossierNotarized = "notarized"
	DossierRefused   = "refused"

	// officeName là tên tổ chức công chứng GIẢ LẬP.
	officeName = "Văn phòng công chứng giả lập số 1"
)

var (
	errNotFound           = errors.New("không có")
	errConflictingRequest = errors.New("dossier_ref đã dùng cho hồ sơ khác")
	errFinal              = errors.New("hồ sơ đã có kết quả")
)

var vnLocation = time.FixedZone("Asia/Ho_Chi_Minh", 7*3600)

// Article55Result là kết quả kiểm bốn khoản Điều 55 kèm kiểm bổ sung "không bị hạn chế quyền" sàn gửi kèm.
type Article55Result struct {
	Clause1        string `json:"clause_1"`
	Clause2        string `json:"clause_2"`
	Clause3        string `json:"clause_3"`
	Clause4        string `json:"clause_4"`
	NotRestricted  string `json:"not_restricted"`
	CourtDataAsOf  string `json:"court_data_as_of"`
	CourtDataNotes string `json:"court_data_note"`
}

// DossierInput là hồ sơ sàn chuyển sang công chứng.
type DossierInput struct {
	DossierRef          string          `json:"dossier_ref"`
	CaseCode            string          `json:"case_code"`
	CaseType            string          `json:"case_type"`
	ParcelRef           string          `json:"parcel_ref"`
	PriceVND            int64           `json:"price_vnd"`
	Article55           Article55Result `json:"article55"`
	RestrictionRecheck  string          `json:"restriction_recheck_result"`
	RestrictionCheckAt  time.Time       `json:"restriction_recheck_at"`
	PartyRefs           []string        `json:"party_refs"`
	AuthorizationDocRef string          `json:"authorization_document_ref"`
}

// Dossier là hồ sơ và kết quả.
type Dossier struct {
	ID            string       `json:"dossier_id"`
	Ref           string       `json:"dossier_ref"`
	CaseCode      string       `json:"case_code"`
	Status        string       `json:"status"`
	ReceivedAt    time.Time    `json:"received_at"`
	NotaryRef     *string      `json:"notary_ref"`
	ContractNo    *string      `json:"contract_no"`
	NotarizedAt   *time.Time   `json:"notarized_at"`
	RefusalReason *string      `json:"refusal_reason"`
	Input         DossierInput `json:"-"`
}

type Store struct {
	mu    sync.Mutex
	seq   int
	byID  map[string]*Dossier
	byRef map[string]string
}

func NewStore() *Store { return &Store{byID: map[string]*Dossier{}, byRef: map[string]string{}} }

func (s *Store) Reset() {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.seq, s.byID, s.byRef = 0, map[string]*Dossier{}, map[string]string{}
}

func (s *Store) Submit(in DossierInput, now time.Time) (Dossier, bool, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if id, ok := s.byRef[in.DossierRef]; ok {
		d := s.byID[id]
		if d.Input.CaseCode != in.CaseCode || d.Input.PriceVND != in.PriceVND || d.Input.ParcelRef != in.ParcelRef {
			return Dossier{}, false, errConflictingRequest
		}
		return *d, false, nil
	}
	s.seq++
	d := &Dossier{ID: fmt.Sprintf("CC-GL-%06d", s.seq), Ref: in.DossierRef, CaseCode: in.CaseCode,
		Status: DossierReceived, ReceivedAt: now.In(vnLocation), Input: in}
	s.byID[d.ID] = d
	s.byRef[in.DossierRef] = d.ID
	return *d, true, nil
}

func (s *Store) Get(id string) (Dossier, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	d, ok := s.byID[id]
	if !ok {
		return Dossier{}, errNotFound
	}
	return *d, nil
}

func (s *Store) Decide(id, outcome, reason string, now time.Time) (Dossier, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	d, ok := s.byID[id]
	if !ok {
		return Dossier{}, errNotFound
	}
	if d.Status != DossierReceived {
		return Dossier{}, errFinal
	}
	ref := "KQ-GL-" + d.ID[len(d.ID)-6:]
	d.NotaryRef, d.Status = &ref, outcome
	if outcome == DossierNotarized {
		no := "HDCC-GL-" + d.ID[len(d.ID)-6:]
		at := now.In(vnLocation)
		d.ContractNo, d.NotarizedAt = &no, &at
	} else {
		d.RefusalReason = &reason
	}
	return *d, nil
}

type Config struct {
	BaseConfig
}

type Server struct {
	*base
	store *Store
}

func NewServer(cfg Config, store *Store, log *slog.Logger) *Server {
	b := newBase("notary-mock", cfg.BaseConfig, nil, log)
	b.schemaHeader = "X-Notary-Schema-Version"
	b.contractBody = map[string]any{"data": map[string]any{"status": false}}
	return &Server{base: b, store: store}
}

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.Handle("POST /notary/v1/dossiers", s.wrap(s.submit))
	mux.Handle("GET /notary/v1/dossiers/{id}", s.wrap(s.get))
	mux.HandleFunc("GET /mock/scenarios", s.listScenarios)
	mux.HandleFunc("PUT /mock/scenario", s.setScenario)
	mux.HandleFunc("POST /mock/dossiers/{id}/decide", s.decide)
	mux.HandleFunc("DELETE /mock/state", func(w http.ResponseWriter, _ *http.Request) {
		s.store.Reset()
		w.WriteHeader(http.StatusNoContent)
	})
	return mux
}

// checkValues là enum verification_result của sàn: pass, fail, manual_check (notary_service.proto, docs/05 mục 5.7a;
// task T3.8 đổi manual_review của T3.1 sang manual_check). Từ vựng thật của đối tác chưa có đặc tả (CC-18).
var checkValues = map[string]bool{"pass": true, "fail": true, "manual_check": true}

func (s *Server) submit(w http.ResponseWriter, _ *http.Request, rc reqCtx) {
	var in DossierInput
	if !decodeBytes(w, rc.body, &in) {
		return
	}
	a := in.Article55
	if !validText(in.DossierRef) || !validText(in.CaseCode) || !validText(in.ParcelRef) || in.PriceVND < 0 ||
		in.RestrictionCheckAt.IsZero() || len(in.PartyRefs) < 2 ||
		!checkValues[a.Clause1] || !checkValues[a.Clause2] || !checkValues[a.Clause3] || !checkValues[a.Clause4] ||
		!checkValues[a.NotRestricted] {
		writeError(w, http.StatusBadRequest, "invalid_request",
			"Cần dossier_ref, case_code, parcel_ref, price_vnd, restriction_recheck_at, ít nhất hai party_refs và kết quả "+
				"bốn khoản Điều 55 cùng kiểm bổ sung not_restricted (pass, fail, manual_check)")
		return
	}
	// recheck_before_notary (docs/05 mục 5.12): kiểm lại ngăn chặn ngay trước khi gửi; có ngăn chặn thì không nhận.
	if in.RestrictionRecheck != "clear" {
		writeError(w, http.StatusUnprocessableEntity, "restriction_active",
			"Thửa đất có ngăn chặn theo kết quả kiểm lại, không nhận công chứng (giả lập)")
		return
	}
	d, created, err := s.store.Submit(in, s.now())
	if err != nil {
		s.storeError(w, err)
		return
	}
	status := http.StatusOK
	if created {
		status = http.StatusCreated
	}
	writeJSON(w, status, map[string]any{"data": d})
}

func (s *Server) get(w http.ResponseWriter, r *http.Request, _ reqCtx) {
	d, err := s.store.Get(r.PathValue("id"))
	if err != nil {
		s.storeError(w, err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": d})
}

// decide giả lập tổ chức công chứng ra kết quả rồi gửi webhook có chữ ký về sàn.
func (s *Server) decide(w http.ResponseWriter, r *http.Request) {
	rc := s.pickScenario(r)
	if !s.isKnown(rc.scenario) {
		writeError(w, http.StatusBadRequest, "mock_unknown_scenario", "Kịch bản giả lập không có: "+rc.scenario)
		return
	}
	var in struct {
		Outcome       string `json:"outcome"`
		RefusalReason string `json:"refusal_reason"`
	}
	if !decodeReader(w, r.Body, &in) {
		return
	}
	if (in.Outcome != DossierNotarized && in.Outcome != DossierRefused) || (in.Outcome == DossierRefused && !validText(in.RefusalReason)) {
		writeError(w, http.StatusBadRequest, "invalid_request", "outcome là notarized hoặc refused; refused cần refusal_reason")
		return
	}
	d, err := s.store.Decide(r.PathValue("id"), in.Outcome, in.RefusalReason, s.now())
	if err != nil {
		s.storeError(w, err)
		return
	}
	wh, err := s.emitWebhook(r.Context(), rc.scenario, webhookPayload(d))
	if err != nil {
		writeError(w, http.StatusInternalServerError, "internal", "Không dựng được webhook (giả lập)")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": map[string]any{"dossier": d, "webhook": wh}})
}

// webhookPayload là thân webhook kết quả công chứng (đề xuất phía sàn, CẦN CHỐT: CC-18).
func webhookPayload(d Dossier) map[string]any {
	m := map[string]any{"notary_ref": *d.NotaryRef, "dossier_ref": d.Ref, "case_code": d.CaseCode,
		"outcome": d.Status, "notary_office": officeName}
	if d.Status == DossierNotarized {
		sum := sha256.Sum256([]byte("hop-dong-gia-lap:" + *d.ContractNo))
		m["contract_no"] = *d.ContractNo
		m["notarized_at"] = d.NotarizedAt.Format(time.RFC3339)
		m["document"] = map[string]any{"sha256": hex.EncodeToString(sum[:]), "signature_format": "PAdES"}
	} else {
		m["refusal_reason"] = *d.RefusalReason
	}
	return m
}

func (s *Server) storeError(w http.ResponseWriter, err error) {
	switch {
	case errors.Is(err, errNotFound):
		writeError(w, http.StatusNotFound, "not_found", "Không có hồ sơ công chứng (giả lập)")
	case errors.Is(err, errConflictingRequest):
		writeError(w, http.StatusConflict, "conflicting_request", "dossier_ref đã dùng cho hồ sơ có nội dung khác (giả lập)")
	case errors.Is(err, errFinal):
		writeError(w, http.StatusConflict, "already_final", "Hồ sơ đã có kết quả công chứng (giả lập)")
	default:
		writeError(w, http.StatusInternalServerError, "internal", "Lỗi giả lập")
	}
}
