package main

import (
	"context"
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"time"
)

// Yêu cầu ký có xác nhận của người ký (docs/05 mục 5.16, task T2.C11; giả lập ở task T2.20). Bên gọi gửi mã băm và
// signer_ref; giả lập "đẩy lời mời xuống thiết bị" rồi tự xác nhận sau CA_MOCK_SIGN_CONFIRM_DELAY. Chữ ký là chữ ký
// RSA thật bằng khoá giả lập của người ký, tra lại được ở GET /ca/v1/signatures/{signature_id}, nên document-service
// kiểm được chuỗi, thu hồi như mọi chữ ký khác. Không có nhánh nào trả signature_id mà không ký.

// Kịch bản của yêu cầu ký. Chọn bằng header X-Mock-Scenario ở lời gọi tạo yêu cầu (áp cho riêng yêu cầu đó), hoặc
// kịch bản toàn cục (CA_MOCK_SCENARIO, PUT /ca/v1/scenario).
const (
	ScenarioSignDeclined         = "sign_declined"          // người ký từ chối trên thiết bị: rejected, declined_by_signer
	ScenarioSignProviderRejected = "sign_provider_rejected" // nhà cung cấp từ chối: rejected, provider_rejected
	ScenarioSignExpired          = "sign_expired"           // người ký không xác nhận: hết hạn thì expired
	ScenarioSignMismatch         = "sign_mismatch"          // dữ liệu lệch: ký một mã băm khác mã băm được gửi
	ScenarioSignNoAccount        = "sign_no_account"        // không có tài khoản ký cho signer_ref: 404
	ScenarioSignTimeout          = "sign_timeout"           // không phản hồi trong CA_MOCK_TIMEOUT_DELAY
	// Công dân ký bằng chứng thư không mang số định danh (UID/serialNumber): signer_ref là số định danh nhưng giả lập
	// dùng tài khoản thứ hai của công dân đó, chủ thể chỉ có CN (task T2.22, QT-SIG6 nhánh c,
	// signer_identity_unverifiable). Không áp cho tài khoản cán bộ, tổ chức.
	ScenarioCitizenNoNationalID = "citizen_no_national_id"
)

// HeaderScenario là header chọn kịch bản cho từng lời gọi (cùng tên với giả lập iLIS, VNeID, TSA).
const HeaderScenario = "X-Mock-Scenario"

// Trạng thái yêu cầu ký theo docs/05 mục 5.16.
const (
	signPending  = "pending"
	signSigned   = "signed"
	signRejected = "rejected"
	signExpired  = "expired"
)

const (
	defaultSignTTL       = 300 * time.Second
	maxSignTTL           = 3600 * time.Second
	maxSignRequests      = 10000
	maxDisplayTextLength = 200
)

var signScenarios = map[string]bool{
	ScenarioSignDeclined: true, ScenarioSignProviderRejected: true, ScenarioSignExpired: true,
	ScenarioSignMismatch: true, ScenarioSignNoAccount: true, ScenarioSignTimeout: true,
	ScenarioCitizenNoNationalID: true,
}

// signRequest là một lời mời ký. DỮ LIỆU GIẢ LẬP, chỉ trong bộ nhớ.
type signRequest struct {
	id          string
	signerRef   string
	keyID       string
	hash        string
	digest      []byte
	scenario    string
	confirmAt   time.Time
	expiresAt   time.Time
	status      string
	reason      string
	signatureID string
}

type signRequestView struct {
	RequestID   string  `json:"request_id"`
	Status      string  `json:"status"`
	SignatureID *string `json:"signature_id"`
	Reason      *string `json:"reason"`
	ExpiresAt   string  `json:"expires_at"`
}

func (r *signRequest) view() signRequestView {
	v := signRequestView{RequestID: r.id, Status: r.status, ExpiresAt: r.expiresAt.UTC().Format(time.RFC3339)}
	if r.signatureID != "" {
		id := r.signatureID
		v.SignatureID = &id
	}
	if r.reason != "" {
		reason := r.reason
		v.Reason = &reason
	}
	return v
}

// SignOptions là cấu hình yêu cầu ký của giả lập.
type SignOptions struct {
	ConfirmDelay time.Duration // khoảng tự xác nhận sau khi tạo
	TimeoutDelay time.Duration // độ trễ của kịch bản sign_timeout
}

// requestScenario chọn kịch bản của một lời gọi: header trước, rồi kịch bản toàn cục.
func (s *Server) requestScenario(r *http.Request) string {
	if h := r.Header.Get(HeaderScenario); h != "" && (signScenarios[h] || scenarios[h]) {
		return h
	}
	return s.currentScenario()
}

// stallOrFail xử lý hai kịch bản lỗi chung của đường ký: dịch vụ lỗi (503) và không phản hồi. Trả true khi đã trả lời.
func (s *Server) stallOrFail(w http.ResponseWriter, r *http.Request, scenario string) bool {
	switch scenario {
	case ScenarioSigningDown:
		writeError(w, http.StatusServiceUnavailable, "unavailable", "Dịch vụ ký từ xa giả lập đang lỗi")
		return true
	case ScenarioSignTimeout:
		wait(r.Context(), s.signOpts.TimeoutDelay)
		writeError(w, http.StatusGatewayTimeout, "timeout", "Dịch vụ ký từ xa giả lập không phản hồi kịp")
		return true
	}
	return false
}

func wait(ctx context.Context, d time.Duration) {
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-ctx.Done():
	case <-t.C:
	}
}

type createSignRequestBody struct {
	SignerRef        string `json:"signer_ref"`
	HashAlgorithm    string `json:"hash_algorithm"`
	Hash             string `json:"hash"`
	DisplayText      string `json:"display_text"`
	ExpiresInSeconds *int   `json:"expires_in_seconds"`
}

func (b createSignRequestBody) validate() ([]byte, time.Duration, string) {
	if b.SignerRef == "" {
		return nil, 0, "Thiếu signer_ref"
	}
	if b.HashAlgorithm != "SHA-256" {
		return nil, 0, "Chỉ nhận SHA-256"
	}
	digest, err := base64.StdEncoding.DecodeString(b.Hash)
	if err != nil || len(digest) != sha256.Size {
		return nil, 0, errBadDigest.Error()
	}
	if len([]rune(b.DisplayText)) > maxDisplayTextLength {
		return nil, 0, "display_text dài quá 200 ký tự"
	}
	ttl := defaultSignTTL
	if b.ExpiresInSeconds != nil {
		ttl = time.Duration(*b.ExpiresInSeconds) * time.Second
		if ttl <= 0 || ttl > maxSignTTL {
			return nil, 0, "expires_in_seconds phải từ 1 đến 3600"
		}
	}
	return digest, ttl, ""
}

// resolveSigner tìm hoặc mở tài khoản ký cho signer_ref: hồ sơ khoá có sẵn (cán bộ), hoặc số định danh công dân.
func (s *Server) resolveSigner(ref, scenario string) (*signer, error) {
	if scenario == ScenarioCitizenNoNationalID && IsNationalID(ref) {
		return s.ca.CitizenSignerWithoutNationalID(ref, s.now())
	}
	if sg, ok := s.ca.signerByRef(ref); ok {
		return sg, nil
	}
	if IsNationalID(ref) {
		return s.ca.CitizenSigner(ref, s.now())
	}
	return nil, errUnknownKey
}

func (s *Server) createSignRequest(w http.ResponseWriter, r *http.Request) {
	if !s.authorized(w, r) {
		return
	}
	scenario := s.requestScenario(r)
	if s.stallOrFail(w, r, scenario) {
		return
	}
	var body createSignRequestBody
	if err := json.NewDecoder(io.LimitReader(r.Body, maxBody)).Decode(&body); err != nil {
		writeError(w, http.StatusBadRequest, "bad_request", "Thân yêu cầu không hợp lệ")
		return
	}
	digest, ttl, problem := body.validate()
	if problem != "" {
		writeError(w, http.StatusBadRequest, "bad_request", problem)
		return
	}
	if scenario == ScenarioSignNoAccount {
		writeError(w, http.StatusNotFound, "signer_not_found", "Không có tài khoản ký cho người ký này")
		return
	}
	sg, err := s.resolveSigner(body.SignerRef, scenario)
	if errors.Is(err, errUnknownKey) {
		writeError(w, http.StatusNotFound, "signer_not_found", "Không có tài khoản ký cho người ký này")
		return
	}
	if err != nil {
		writeError(w, http.StatusInternalServerError, "sign_failed", "Không mở được tài khoản ký")
		return
	}
	id, err := newSignatureID()
	if err != nil {
		writeError(w, http.StatusInternalServerError, "sign_failed", "Không tạo được yêu cầu ký")
		return
	}
	now := s.now()
	req := &signRequest{
		id: id, signerRef: body.SignerRef, keyID: sg.keyID, hash: body.Hash, digest: digest, scenario: scenario,
		confirmAt: now.Add(s.signOpts.ConfirmDelay), expiresAt: now.Add(ttl), status: signPending,
	}
	s.storeSignRequest(req)
	writeJSON(w, http.StatusCreated, req.view())
}

func (s *Server) storeSignRequest(req *signRequest) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.signRequests[req.id] = req
	s.signReqOrder = append(s.signReqOrder, req.id)
	if len(s.signReqOrder) > maxSignRequests {
		delete(s.signRequests, s.signReqOrder[0])
		s.signReqOrder = s.signReqOrder[1:]
	}
}

func (s *Server) getSignRequest(w http.ResponseWriter, r *http.Request) {
	if !s.authorized(w, r) {
		return
	}
	if s.stallOrFail(w, r, s.requestScenario(r)) {
		return
	}
	view, ok, err := s.advance(r.PathValue("request_id"), false)
	s.writeSignRequest(w, view, ok, err)
}

// cancelSignRequest: bên gọi huỷ lời mời (ví dụ đã quá hạn phía sàn). Yêu cầu còn chờ thành expired,
// reason cancelled_by_relying_party; yêu cầu đã kết thúc giữ nguyên (gọi lại không lỗi).
func (s *Server) cancelSignRequest(w http.ResponseWriter, r *http.Request) {
	if !s.authorized(w, r) {
		return
	}
	if s.stallOrFail(w, r, s.requestScenario(r)) {
		return
	}
	view, ok, err := s.advance(r.PathValue("request_id"), true)
	s.writeSignRequest(w, view, ok, err)
}

func (s *Server) writeSignRequest(w http.ResponseWriter, view signRequestView, ok bool, err error) {
	switch {
	case !ok:
		writeError(w, http.StatusNotFound, "not_found", "Không có yêu cầu ký")
	case err != nil:
		writeError(w, http.StatusInternalServerError, "sign_failed", "Ký thất bại")
	default:
		writeJSON(w, http.StatusOK, view)
	}
}

// advance đưa yêu cầu tới trạng thái đúng ở thời điểm hiện tại (xác nhận, từ chối, hết hạn), rồi huỷ nếu được yêu
// cầu. Trạng thái cuối không đổi nữa.
func (s *Server) advance(id string, cancel bool) (signRequestView, bool, error) {
	s.mu.Lock()
	req, ok := s.signRequests[id]
	s.mu.Unlock()
	if !ok {
		return signRequestView{}, false, nil
	}
	s.signMu.Lock()
	defer s.signMu.Unlock()
	if req.status == signPending {
		if err := s.settle(req, s.now()); err != nil {
			return signRequestView{}, true, err
		}
	}
	if cancel && req.status == signPending {
		req.status, req.reason = signExpired, "cancelled_by_relying_party"
	}
	return req.view(), true, nil
}

// settle áp kịch bản khi tới lúc người ký xác nhận (trước hạn), hoặc hết hạn.
func (s *Server) settle(req *signRequest, now time.Time) error {
	confirmed := req.scenario != ScenarioSignExpired && !now.Before(req.confirmAt) && req.confirmAt.Before(req.expiresAt)
	if !confirmed {
		if !now.Before(req.expiresAt) {
			req.status, req.reason = signExpired, "expired_unconfirmed"
		}
		return nil
	}
	switch req.scenario {
	case ScenarioSignDeclined:
		req.status, req.reason = signRejected, "declined_by_signer"
		return nil
	case ScenarioSignProviderRejected:
		req.status, req.reason = signRejected, "provider_rejected"
		return nil
	}
	digest, hash := req.digest, req.hash
	if req.scenario == ScenarioSignMismatch {
		// Dữ liệu lệch: nhà cung cấp ký mã băm khác; bản ghi chữ ký mang mã băm thật đã ký để bên gọi phát hiện.
		other := sha256.Sum256(append([]byte("lech-du-lieu-gia-lap:"), req.digest...))
		digest, hash = other[:], base64.StdEncoding.EncodeToString(other[:])
	}
	sig, sg, err := s.ca.Sign(req.keyID, digest)
	if err != nil {
		return err
	}
	rec, err := s.remember(req.signerRef, "SHA-256", hash, sig, s.view(sg))
	if err != nil {
		return err
	}
	req.status, req.signatureID = signSigned, rec.SignatureID
	return nil
}

// getSigner trả chứng thư và chuỗi của một tài khoản ký theo signer_ref (QT-SB3: document-service kiểm rồi ghi số
// sê-ri, tổ chức cấp, chủ thể, hiệu lực lấy từ chứng thư). Công dân chưa có tài khoản: 404.
func (s *Server) getSigner(w http.ResponseWriter, r *http.Request) {
	if !s.authorized(w, r) {
		return
	}
	if s.stallOrFail(w, r, s.requestScenario(r)) {
		return
	}
	ref := r.PathValue("signer_ref")
	scenario := s.requestScenario(r)
	sg, ok := s.ca.signerByRef(ref)
	if scenario == ScenarioCitizenNoNationalID && IsNationalID(ref) {
		sg, ok = s.ca.citizenSignerWithoutNationalIDByRef(ref)
	}
	if !ok || scenario == ScenarioSignNoAccount {
		writeError(w, http.StatusNotFound, "signer_not_found", "Không có tài khoản ký cho người ký này")
		return
	}
	v := s.view(sg)
	v.KeyID = ref
	writeJSON(w, http.StatusOK, v)
}
