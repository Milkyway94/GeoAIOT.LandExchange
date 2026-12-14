package main

// Đường dẫn của giả lập là ĐỀ XUẤT phía sàn theo docs/05 mục 5.6. Không phải API thật của cơ quan thuế.
// CẦN CHỐT: CC-17 — sàn gửi tờ khai điện tử hay chỉ gửi dữ liệu để cơ quan thuế tự tính; thời gian trả lời cam kết;
// có kênh bất đồng bộ không. Giả lập theo kênh bất đồng bộ: gửi tờ khai nhận 202, tra lại sau để lấy thông báo.
//
// Số tiền trên thông báo do GIẢ LẬP tính (2% thuế thu nhập cá nhân, 0,5% lệ phí trước bạ theo docs/05 mục 5.6, trên
// giá lớn hơn giữa giá khai và giá tham chiếu) để có dữ liệu kiểm thử; sàn không tự tính lại (QT-15).

import (
	"errors"
	"fmt"
	"log/slog"
	"net/http"
	"sync"
	"time"
)

const (
	// ScenarioDeclarationRejected: cơ quan thuế không nhận tờ khai (thiếu thông tin), trạng thái rejected.
	ScenarioDeclarationRejected = "declaration_rejected"
	// ScenarioAmountMismatch: xác nhận đã nộp ghi lệch số tiền so với thông báo, trả 422.
	ScenarioAmountMismatch = "amount_mismatch"

	DeclProcessing = "processing"
	DeclDetermined = "determined"
	DeclRejected   = "rejected"

	// Tỷ lệ phần vạn của docs/05 mục 5.6 (giả lập dùng để sinh số).
	pitBasisPoints = 200
	regBasisPoints = 50
	// dueDays là hạn nộp giả lập kể từ ngày ra thông báo. CẦN CHỐT: CC-17.
	dueDays = 10
)

var (
	errNotFound           = errors.New("không có")
	errConflictingRequest = errors.New("mã tham chiếu đã dùng cho yêu cầu khác")
	errAmountMismatch     = errors.New("số tiền xác nhận lệch thông báo")
	errNotDetermined      = errors.New("chưa có thông báo")
)

// vnLocation: giờ Việt Nam cho mốc thời gian trả ra.
var vnLocation = time.FixedZone("Asia/Ho_Chi_Minh", 7*3600)

// PartyRef là bên giao dịch ở dạng tham chiếu, không có số định danh rõ (CẦN CHỐT: CC-17 — trường định danh thật).
type PartyRef struct {
	Role string `json:"role"`
	Ref  string `json:"ref"`
}

// DeclarationInput là tờ khai sàn gửi.
type DeclarationInput struct {
	DeclarationRef    string     `json:"declaration_ref"`
	CaseCode          string     `json:"case_code"`
	CaseType          string     `json:"case_type"`
	ParcelRef         string     `json:"parcel_ref"`
	DeclaredPriceVND  int64      `json:"declared_price_vnd"`
	ReferencePriceVND int64      `json:"reference_price_vnd"`
	Parties           []PartyRef `json:"parties"`
}

// NoticeItem là một khoản trên thông báo; fee_type, payer_role theo enum của db/transaction.
type NoticeItem struct {
	FeeType       string `json:"fee_type"`
	PayerRole     string `json:"payer_role"`
	AmountVND     int64  `json:"amount_vnd"`
	BudgetSubItem string `json:"budget_sub_item"`
}

// Notice là thông báo nghĩa vụ tài chính.
type Notice struct {
	TaxNoticeNo  string       `json:"tax_notice_no"`
	DeterminedAt time.Time    `json:"determined_at"`
	DueAt        time.Time    `json:"due_at"`
	Items        []NoticeItem `json:"items"`
	TotalVND     int64        `json:"total_vnd"`
	Exemption    *string      `json:"exemption"`
}

// Declaration là tờ khai và kết quả.
type Declaration struct {
	ID           string           `json:"declaration_id"`
	Input        DeclarationInput `json:"-"`
	Ref          string           `json:"declaration_ref"`
	CaseCode     string           `json:"case_code"`
	Status       string           `json:"status"`
	ReceivedAt   time.Time        `json:"received_at"`
	Notice       *Notice          `json:"notice"`
	RejectReason *string          `json:"reject_reason"`
	readyAt      time.Time
	rejected     bool
}

// Confirmation là xác nhận đã nộp.
type Confirmation struct {
	ConfirmationRef string    `json:"confirmation_ref"`
	TaxNoticeNo     string    `json:"tax_notice_no"`
	AmountVND       int64     `json:"amount_vnd"`
	TreasuryRef     string    `json:"treasury_ref"`
	PaidAt          time.Time `json:"paid_at"`
	Status          string    `json:"status"`
	ConfirmedAt     time.Time `json:"confirmed_at"`
}

// Store giữ trạng thái trong bộ nhớ.
type Store struct {
	mu       sync.Mutex
	seq      int
	decls    map[string]*Declaration
	byRef    map[string]string
	byNotice map[string]string
	confirms map[string]*Confirmation
}

func NewStore() *Store {
	s := &Store{}
	s.Reset()
	return s
}

func (s *Store) Reset() {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.seq = 0
	s.decls, s.byRef, s.byNotice, s.confirms = map[string]*Declaration{}, map[string]string{}, map[string]string{}, map[string]*Confirmation{}
}

func sameInput(a, b DeclarationInput) bool {
	if a.CaseCode != b.CaseCode || a.CaseType != b.CaseType || a.ParcelRef != b.ParcelRef ||
		a.DeclaredPriceVND != b.DeclaredPriceVND || a.ReferencePriceVND != b.ReferencePriceVND || len(a.Parties) != len(b.Parties) {
		return false
	}
	for i := range a.Parties {
		if a.Parties[i] != b.Parties[i] {
			return false
		}
	}
	return true
}

// Submit ghi tờ khai; cùng declaration_ref cùng nội dung trả tờ khai cũ.
func (s *Store) Submit(in DeclarationInput, now time.Time, delay time.Duration, reject bool) (Declaration, bool, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if id, ok := s.byRef[in.DeclarationRef]; ok {
		d := s.decls[id]
		if !sameInput(d.Input, in) {
			return Declaration{}, false, errConflictingRequest
		}
		s.advance(d, now)
		return *d, false, nil
	}
	s.seq++
	d := &Declaration{ID: fmt.Sprintf("TK-GL-%06d", s.seq), Input: in, Ref: in.DeclarationRef, CaseCode: in.CaseCode,
		Status: DeclProcessing, ReceivedAt: now.In(vnLocation), readyAt: now.Add(delay), rejected: reject}
	s.decls[d.ID] = d
	s.byRef[in.DeclarationRef] = d.ID
	s.advance(d, now)
	return *d, true, nil
}

// advance chuyển tờ khai sang kết quả khi đã đủ thời gian xử lý giả lập.
func (s *Store) advance(d *Declaration, now time.Time) {
	if d.Status != DeclProcessing || now.Before(d.readyAt) {
		return
	}
	if d.rejected {
		reason := "Tờ khai thiếu thông tin bên nhận chuyển nhượng (giả lập)"
		d.Status, d.RejectReason = DeclRejected, &reason
		return
	}
	base := max(d.Input.DeclaredPriceVND, d.Input.ReferencePriceVND)
	pitPayer, regPayer := noticePayerRoles(d.Input.CaseType)
	items := []NoticeItem{
		{FeeType: "personal_income_tax", PayerRole: pitPayer, AmountVND: base * pitBasisPoints / 10000, BudgetSubItem: "1012"},
		{FeeType: "registration_fee", PayerRole: regPayer, AmountVND: base * regBasisPoints / 10000, BudgetSubItem: "2801"},
	}
	var total int64
	for _, it := range items {
		total += it.AmountVND
	}
	at := now.In(vnLocation)
	n := &Notice{TaxNoticeNo: "TB-GL-" + d.ID[len(d.ID)-6:], DeterminedAt: at, DueAt: at.AddDate(0, 0, dueDays),
		Items: items, TotalVND: total}
	d.Status, d.Notice = DeclDetermined, n
	s.byNotice[n.TaxNoticeNo] = d.ID
}

// noticePayerRoles chọn vai bên nộp theo case_type (docs/05 mục 5.7a): giả lập chọn vai để
// kiểm luồng, không phải quy tắc sàn; hệ thống thật lấy bên nộp từ thông báo (CẦN CHỐT: CC-17).
func noticePayerRoles(caseType string) (pit, reg string) {
	switch caseType {
	case "gift":
		return "donee", "donee"
	case "inheritance":
		return "heir", "heir"
	default:
		return "transferor", "transferee"
	}
}

func (s *Store) Get(id string, now time.Time) (Declaration, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	d, ok := s.decls[id]
	if !ok {
		return Declaration{}, errNotFound
	}
	s.advance(d, now)
	return *d, nil
}

// Confirm ghi xác nhận đã nộp; cùng confirmation_ref trả xác nhận cũ.
func (s *Store) Confirm(noticeNo string, c Confirmation, now time.Time, forceMismatch bool) (Confirmation, bool, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if old, ok := s.confirms[c.ConfirmationRef]; ok {
		if old.TaxNoticeNo != noticeNo || old.AmountVND != c.AmountVND || old.TreasuryRef != c.TreasuryRef {
			return Confirmation{}, false, errConflictingRequest
		}
		return *old, false, nil
	}
	id, ok := s.byNotice[noticeNo]
	if !ok {
		return Confirmation{}, false, errNotFound
	}
	d := s.decls[id]
	if d.Notice == nil {
		return Confirmation{}, false, errNotDetermined
	}
	if forceMismatch || c.AmountVND != d.Notice.TotalVND {
		return Confirmation{}, false, errAmountMismatch
	}
	c.TaxNoticeNo, c.Status, c.ConfirmedAt = noticeNo, "confirmed", now.In(vnLocation)
	s.confirms[c.ConfirmationRef] = &c
	return c, true, nil
}

// Config là cấu hình giả lập.
type Config struct {
	BaseConfig
	// ProcessingDelay là thời gian giả lập cơ quan thuế xử lý tờ khai.
	ProcessingDelay time.Duration
}

// Server phục vụ HTTP.
type Server struct {
	*base
	cfg   Config
	store *Store
}

func NewServer(cfg Config, store *Store, log *slog.Logger) *Server {
	b := newBase("tax-mock", cfg.BaseConfig, map[string]string{
		ScenarioDeclarationRejected: "", ScenarioAmountMismatch: "data_conflict"}, log)
	b.schemaHeader = "X-Tax-Schema-Version"
	b.contractBody = map[string]any{"data": map[string]any{"status": 3, "notice": "không phải đối tượng"}}
	return &Server{base: b, cfg: cfg, store: store}
}

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.Handle("POST /tax/v1/declarations", s.wrap(s.submit))
	mux.Handle("GET /tax/v1/declarations/{id}", s.wrap(s.get))
	mux.Handle("POST /tax/v1/notices/{no}/payment-confirmations", s.wrap(s.confirm))
	mux.HandleFunc("GET /mock/scenarios", s.listScenarios)
	mux.HandleFunc("PUT /mock/scenario", s.setScenario)
	mux.HandleFunc("DELETE /mock/state", func(w http.ResponseWriter, _ *http.Request) {
		s.store.Reset()
		w.WriteHeader(http.StatusNoContent)
	})
	return mux
}

var caseTypes = map[string]bool{"transfer": true, "gift": true, "mortgage": true, "inheritance": true, "lease": true}

// zeroPriceCaseTypes: tặng cho, thừa kế được khai giá 0 (tax_service.proto trường 5, T3.C2).
// CẦN CHỐT: CC-211 — cách khai với Chi cục Thuế khi không có giá.
var zeroPriceCaseTypes = map[string]bool{"gift": true, "inheritance": true}

func validDeclaredPrice(caseType string, price int64) bool {
	if zeroPriceCaseTypes[caseType] {
		return price >= 0
	}
	return price > 0
}

func (s *Server) submit(w http.ResponseWriter, _ *http.Request, rc reqCtx) {
	var in DeclarationInput
	if !decodeBytes(w, rc.body, &in) {
		return
	}
	if !validText(in.DeclarationRef) || !validText(in.CaseCode) || !caseTypes[in.CaseType] ||
		!validDeclaredPrice(in.CaseType, in.DeclaredPriceVND) || in.ReferencePriceVND < 0 || len(in.Parties) == 0 {
		writeError(w, http.StatusBadRequest, "invalid_request",
			"Cần declaration_ref, case_code, case_type, declared_price_vnd > 0 (tặng cho, thừa kế được 0), reference_price_vnd >= 0 và parties")
		return
	}
	for _, p := range in.Parties {
		if !validText(p.Role) || !validText(p.Ref) {
			writeError(w, http.StatusBadRequest, "invalid_request", "Mỗi bên cần role và ref")
			return
		}
	}
	d, created, err := s.store.Submit(in, s.now(), s.cfg.ProcessingDelay, rc.scenario == ScenarioDeclarationRejected)
	if err != nil {
		s.storeError(w, err)
		return
	}
	status := http.StatusOK
	if created {
		status = http.StatusAccepted
	}
	writeJSON(w, status, map[string]any{"data": d})
}

func (s *Server) get(w http.ResponseWriter, r *http.Request, _ reqCtx) {
	d, err := s.store.Get(r.PathValue("id"), s.now())
	if err != nil {
		s.storeError(w, err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": d})
}

func (s *Server) confirm(w http.ResponseWriter, r *http.Request, rc reqCtx) {
	var in struct {
		ConfirmationRef string    `json:"confirmation_ref"`
		AmountVND       int64     `json:"amount_vnd"`
		TreasuryRef     string    `json:"treasury_ref"`
		PaidAt          time.Time `json:"paid_at"`
	}
	if !decodeBytes(w, rc.body, &in) {
		return
	}
	if !validText(in.ConfirmationRef) || !validText(in.TreasuryRef) || in.AmountVND <= 0 || in.PaidAt.IsZero() {
		writeError(w, http.StatusBadRequest, "invalid_request", "Cần confirmation_ref, treasury_ref, amount_vnd > 0 và paid_at")
		return
	}
	c, created, err := s.store.Confirm(r.PathValue("no"), Confirmation{ConfirmationRef: in.ConfirmationRef,
		AmountVND: in.AmountVND, TreasuryRef: in.TreasuryRef, PaidAt: in.PaidAt}, s.now(), rc.scenario == ScenarioAmountMismatch)
	if err != nil {
		s.storeError(w, err)
		return
	}
	status := http.StatusOK
	if created {
		status = http.StatusCreated
	}
	writeJSON(w, status, map[string]any{"data": c})
}

func (s *Server) storeError(w http.ResponseWriter, err error) {
	switch {
	case errors.Is(err, errNotFound):
		writeError(w, http.StatusNotFound, "not_found", "Không có tờ khai hoặc thông báo (giả lập)")
	case errors.Is(err, errConflictingRequest):
		writeError(w, http.StatusConflict, "conflicting_request", "Mã tham chiếu đã dùng cho yêu cầu có nội dung khác (giả lập)")
	case errors.Is(err, errAmountMismatch):
		writeError(w, http.StatusUnprocessableEntity, "amount_mismatch", "Số tiền xác nhận không khớp thông báo thuế (giả lập)")
	case errors.Is(err, errNotDetermined):
		writeError(w, http.StatusConflict, "not_determined", "Tờ khai chưa có thông báo nghĩa vụ (giả lập)")
	default:
		writeError(w, http.StatusInternalServerError, "internal", "Lỗi giả lập")
	}
}
