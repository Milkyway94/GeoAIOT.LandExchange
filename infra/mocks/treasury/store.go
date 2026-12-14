package main

// Trạng thái trong bộ nhớ của giả lập: tài khoản tạm giữ cọc, bút toán (sao kê) và đề nghị giải ngân, hoàn trả.
// Mọi số tài khoản, mã giao dịch là DỮ LIỆU GIẢ LẬP. Tiền là số nguyên đồng.

import (
	"errors"
	"fmt"
	"sort"
	"sync"
	"time"
)

// Trạng thái tài khoản tạm giữ (đề xuất phía sàn, CẦN CHỐT: CC-15).
const (
	AccountOpen   = "open"
	AccountClosed = "closed"
)

// Loại đề nghị chi; khớp escrow_movement_type release_out, refund_out ở phía sàn.
const (
	KindRelease = "release"
	KindRefund  = "refund"
)

// Trạng thái đề nghị chi.
const (
	DisbursementExecuted = "executed"
	DisbursementRejected = "rejected"
)

var (
	errNotFound            = errors.New("không có")
	errAccountClosed       = errors.New("tài khoản tạm giữ đã đóng")
	errInsufficientBalance = errors.New("số dư tài khoản tạm giữ không đủ")
	errConflictingRequest  = errors.New("mã tham chiếu đã dùng cho yêu cầu khác")
)

// vnLocation là múi giờ của ngày giá trị (value_date) trên sao kê.
var vnLocation = time.FixedZone("Asia/Ho_Chi_Minh", 7*3600)

type Account struct {
	AccountNo         string     `json:"account_no"`
	AccountMasked     string     `json:"account_masked"`
	CaseCode          string     `json:"case_code"`
	ExpectedAmountVND int64      `json:"expected_amount_vnd"`
	BalanceVND        int64      `json:"balance_vnd"`
	Status            string     `json:"status"`
	ClientRef         string     `json:"client_ref"`
	CreatedAt         time.Time  `json:"created_at"`
	ClosedAt          *time.Time `json:"closed_at"`
	// Shared: tài khoản dùng chung mở sẵn lúc khởi động (TREASURY_MOCK_PRESET_ACCOUNTS, T3.13): tài khoản tạm giữ cọc
	// chung hoặc tài khoản thu ngân sách của transaction-service. Không gắn hồ sơ, không tự đóng khi số dư về 0.
	Shared bool `json:"shared"`
}

// PresetAccount là một tài khoản dùng chung mở sẵn (số tài khoản và nhãn giả lập).
type PresetAccount struct {
	AccountNo string
	Label     string
}

type Entry struct {
	TreasuryRef string    `json:"treasury_ref"`
	AccountNo   string    `json:"account_no"`
	Direction   string    `json:"direction"` // credit: tiền vào; debit: tiền ra
	AmountVND   int64     `json:"amount_vnd"`
	Memo        string    `json:"memo"`
	ValueDate   string    `json:"value_date"`
	OccurredAt  time.Time `json:"occurred_at"`
}

type Disbursement struct {
	RequestID      string     `json:"request_id"`
	RequestRef     string     `json:"request_ref"`
	AccountNo      string     `json:"account_no"`
	Kind           string     `json:"kind"`
	AmountVND      int64      `json:"amount_vnd"`
	BeneficiaryRef string     `json:"beneficiary_ref"`
	LegalBasis     string     `json:"legal_basis"`
	Status         string     `json:"status"`
	RejectReason   *string    `json:"reject_reason"`
	TreasuryRef    *string    `json:"treasury_ref"`
	CreatedAt      time.Time  `json:"created_at"`
	ExecutedAt     *time.Time `json:"executed_at"`
}

type Store struct {
	mu            sync.Mutex
	presets       []PresetAccount
	seq           int
	accounts      map[string]*Account
	byClientRef   map[string]string
	entries       []Entry
	disbursements map[string]*Disbursement
	byRequestRef  map[string]string
}

// NewStore tạo kho trong bộ nhớ, mở sẵn các tài khoản dùng chung (mở lại sau mỗi lần Reset).
func NewStore(presets ...PresetAccount) *Store {
	s := &Store{presets: append([]PresetAccount(nil), presets...)}
	s.reset()
	return s
}

func (s *Store) reset() {
	s.seq = 0
	s.accounts = map[string]*Account{}
	s.byClientRef = map[string]string{}
	s.entries = nil
	s.disbursements = map[string]*Disbursement{}
	s.byRequestRef = map[string]string{}
	for _, p := range s.presets {
		s.accounts[p.AccountNo] = &Account{
			AccountNo: p.AccountNo, AccountMasked: "•••• " + p.AccountNo[len(p.AccountNo)-4:], Status: AccountOpen,
			ClientRef: "preset:" + p.Label, Shared: true,
		}
	}
}

// Reset xoá toàn bộ trạng thái (DELETE /mock/state).
func (s *Store) Reset() {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.reset()
}

func (s *Store) next() int {
	s.seq++
	return s.seq
}

// CreateAccount mở tài khoản tạm giữ cho một hồ sơ; cùng client_ref thì trả lại tài khoản cũ (created = false).
func (s *Store) CreateAccount(caseCode, clientRef string, expected int64, now time.Time) (Account, bool, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if no, ok := s.byClientRef[clientRef]; ok {
		a := s.accounts[no]
		if a.CaseCode != caseCode || a.ExpectedAmountVND != expected {
			return Account{}, false, errConflictingRequest
		}
		return *a, false, nil
	}
	// Số tài khoản giả lập: tiền tố 9999 không trùng dạng số tài khoản thật; bỏ qua số đã có (tài khoản mở sẵn).
	no := fmt.Sprintf("9999%08d", s.next())
	for s.accounts[no] != nil {
		no = fmt.Sprintf("9999%08d", s.next())
	}
	a := &Account{
		AccountNo: no, AccountMasked: "•••• " + no[len(no)-4:], CaseCode: caseCode,
		ExpectedAmountVND: expected, Status: AccountOpen, ClientRef: clientRef, CreatedAt: now,
	}
	s.accounts[no] = a
	s.byClientRef[clientRef] = no
	return *a, true, nil
}

// Account trả tài khoản kèm bút toán của nó.
func (s *Store) Account(no string) (Account, []Entry, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	a, ok := s.accounts[no]
	if !ok {
		return Account{}, nil, errNotFound
	}
	var out []Entry
	for _, e := range s.entries {
		if e.AccountNo == no {
			out = append(out, e)
		}
	}
	return *a, out, nil
}

// Deposit ghi có tài khoản tạm giữ (chỉ cho kiểm thử: tiền về từ Cổng thanh toán).
func (s *Store) Deposit(no string, amount int64, memo string, now time.Time) (Entry, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	a, ok := s.accounts[no]
	if !ok {
		return Entry{}, errNotFound
	}
	if a.Status != AccountOpen {
		return Entry{}, errAccountClosed
	}
	if memo == "" {
		memo = StandardMemo(a.CaseCode)
	}
	e := s.appendEntry(no, "credit", amount, memo, now)
	a.BalanceVND += amount
	return e, nil
}

// StandardMemo là nội dung chuyển khoản chuẩn chứa mã hồ sơ. CẦN CHỐT: CC-15 — định dạng thật do Kho bạc quy định.
func StandardMemo(caseCode string) string { return "GDDD " + caseCode + " NOP TIEN DAT COC" }

func (s *Store) appendEntry(no, direction string, amount int64, memo string, now time.Time) Entry {
	e := Entry{
		TreasuryRef: fmt.Sprintf("KBGL%010d", s.next()), AccountNo: no, Direction: direction, AmountVND: amount,
		Memo: memo, ValueDate: now.In(vnLocation).Format(time.DateOnly), OccurredAt: now,
	}
	s.entries = append(s.entries, e)
	return e
}

// DisbursementInput là đề nghị giải ngân hoặc hoàn trả của sàn. Sàn không có quyền rút tiền: Kho bạc quyết định.
type DisbursementInput struct {
	RequestRef     string
	AccountNo      string
	Kind           string
	AmountVND      int64
	BeneficiaryRef string
	LegalBasis     string
}

// RequestDisbursement ghi đề nghị; reject khác rỗng thì Kho bạc từ chối, không thì thực hiện ngay (giả lập).
// Cùng request_ref với cùng nội dung trả lại đề nghị cũ (created = false).
func (s *Store) RequestDisbursement(in DisbursementInput, reject string, now time.Time) (Disbursement, bool, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if id, ok := s.byRequestRef[in.RequestRef]; ok {
		d := s.disbursements[id]
		if d.AccountNo != in.AccountNo || d.Kind != in.Kind || d.AmountVND != in.AmountVND {
			return Disbursement{}, false, errConflictingRequest
		}
		return *d, false, nil
	}
	a, ok := s.accounts[in.AccountNo]
	if !ok {
		return Disbursement{}, false, errNotFound
	}
	if reject == "" {
		switch {
		case a.Status != AccountOpen:
			return Disbursement{}, false, errAccountClosed
		case a.BalanceVND < in.AmountVND:
			return Disbursement{}, false, errInsufficientBalance
		}
	}
	d := &Disbursement{
		RequestID: fmt.Sprintf("DNGL%08d", s.next()), RequestRef: in.RequestRef, AccountNo: in.AccountNo,
		Kind: in.Kind, AmountVND: in.AmountVND, BeneficiaryRef: in.BeneficiaryRef, LegalBasis: in.LegalBasis,
		CreatedAt: now,
	}
	if reject != "" {
		d.Status = DisbursementRejected
		d.RejectReason = &reject
	} else {
		e := s.appendEntry(in.AccountNo, "debit", in.AmountVND, fmt.Sprintf("GDDD %s %s", a.CaseCode, kindMemo(in.Kind)), now)
		d.Status = DisbursementExecuted
		d.TreasuryRef = &e.TreasuryRef
		d.ExecutedAt = &now
		a.BalanceVND -= in.AmountVND
		if a.BalanceVND == 0 && !a.Shared {
			a.Status = AccountClosed
			a.ClosedAt = &now
		}
	}
	s.disbursements[d.RequestID] = d
	s.byRequestRef[in.RequestRef] = d.RequestID
	return *d, true, nil
}

func kindMemo(kind string) string {
	if kind == KindRelease {
		return "GIAI NGAN TIEN DAT COC"
	}
	return "HOAN TRA TIEN DAT COC"
}

// Disbursement trả một đề nghị theo request_id.
func (s *Store) Disbursement(id string) (Disbursement, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	d, ok := s.disbursements[id]
	if !ok {
		return Disbursement{}, errNotFound
	}
	return *d, nil
}

// Statement trả bút toán có ngày giá trị trong [from, to] (YYYY-MM-DD, giờ Việt Nam), theo thứ tự thời gian.
func (s *Store) Statement(from, to string) []Entry {
	s.mu.Lock()
	defer s.mu.Unlock()
	out := make([]Entry, 0, len(s.entries))
	for _, e := range s.entries {
		if (from == "" || e.ValueDate >= from) && (to == "" || e.ValueDate <= to) {
			out = append(out, e)
		}
	}
	sort.SliceStable(out, func(i, j int) bool { return out[i].OccurredAt.Before(out[j].OccurredAt) })
	return out
}
