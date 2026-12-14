package main

// Đường chỉ cho kiểm thử POST /mock/certificates (task T3.13, V3 G-07) và thông báo biến động gửi sàn.

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"strings"
	"time"
)

const webhookTimeout = 5 * time.Second

type issueRequest struct {
	IlisParcelID  string     `json:"ilis_parcel_id"`
	AdminUnitCode string     `json:"admin_unit_code"`
	MapSheetNo    string     `json:"map_sheet_no"`
	ParcelNo      string     `json:"parcel_no"`
	CertificateNo string     `json:"certificate_no"`
	IssuedDate    string     `json:"issued_date"`
	LandUsers     []LandUser `json:"land_users"`
}

// validate kiểm thân yêu cầu; trả mã lỗi và thông điệp, rỗng khi hợp lệ.
func (r issueRequest) validate() (string, string) {
	byLocation := r.AdminUnitCode != "" || r.MapSheetNo != "" || r.ParcelNo != ""
	if r.IlisParcelID == "" && (r.AdminUnitCode == "" || r.MapSheetNo == "" || r.ParcelNo == "") {
		return "missing_field", "Cần ilis_parcel_id, hoặc đủ admin_unit_code, map_sheet_no, parcel_no"
	}
	if r.IlisParcelID != "" && byLocation {
		return "ambiguous_target", "Chỉ gửi ilis_parcel_id hoặc bộ admin_unit_code, map_sheet_no, parcel_no"
	}
	if r.IssuedDate != "" {
		if _, err := time.Parse(time.DateOnly, r.IssuedDate); err != nil {
			return "invalid_issued_date", "issued_date phải dạng YYYY-MM-DD"
		}
	}
	for _, u := range r.LandUsers {
		if (u.OwnerKind != "citizen" && u.OwnerKind != "organization") || strings.TrimSpace(u.FullName) == "" ||
			strings.TrimSpace(u.NationalID) == "" {
			return "invalid_land_users", "land_users cần owner_kind (citizen, organization), full_name, national_id"
		}
	}
	return "", ""
}

// mockIssueCertificate giả lập cán bộ cấp Giấy chứng nhận mới trên iLIS sau đăng ký biến động: giấy mới issued, giấy
// cũ replaced, source_updated_at tăng, rồi báo sàn qua webhook iLIS (nếu cấu hình) để chạy ilis_delta.
func (s *Server) mockIssueCertificate(w http.ResponseWriter, r *http.Request) {
	var req issueRequest
	dec := json.NewDecoder(http.MaxBytesReader(w, r.Body, 1<<16))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&req); err != nil {
		writeError(w, http.StatusBadRequest, "invalid_body", "Nội dung không đúng lược đồ")
		return
	}
	if code, msg := req.validate(); code != "" {
		writeError(w, http.StatusBadRequest, code, msg)
		return
	}
	id := req.IlisParcelID
	if id == "" {
		p, ok := s.store.FindByLocation(req.AdminUnitCode, req.MapSheetNo, req.ParcelNo)
		if !ok {
			writeError(w, http.StatusNotFound, "parcel_not_found", "Không có thửa đất trên iLIS (giả lập)")
			return
		}
		id = p.IlisParcelID
	}
	res, err := s.store.IssueCertificate(IssueInput{IlisParcelID: id, CertificateNo: req.CertificateNo,
		IssuedDate: req.IssuedDate, LandUsers: req.LandUsers}, s.now())
	if !s.writeIssueError(w, err) {
		return
	}
	status := http.StatusOK
	hook := "not_sent"
	if res.Created {
		status = http.StatusCreated
		hook = s.notify(r.Context(), res.Parcel, "certificate_issued")
	}
	v := clone(res.Parcel)
	writeJSON(w, status, map[string]any{"data": map[string]any{
		"ilis_parcel_id": v.IlisParcelID, "certificate": v.Certificate, "previous_certificates": v.PreviousCertificates,
		"source_updated_at": v.SourceUpdatedAt.Format(time.RFC3339), "webhook": hook, "simulated": true,
	}})
}

// notifier gửi thông báo biến động tới POST /api/v1/webhooks/ilis của integration-gateway.
type notifier struct {
	url    string
	token  string
	client *http.Client
}

func newNotifier(url, token string) *notifier {
	return &notifier{url: url, token: token, client: &http.Client{Timeout: webhookTimeout}}
}

// notify báo sàn thửa vừa có biến động. Trả trạng thái gửi (disabled, sent, failed); lỗi gửi không làm hỏng yêu cầu
// gốc vì sàn còn ilis_delta theo lịch. Không ghi nội dung thông báo vào nhật ký.
func (s *Server) notify(ctx context.Context, p Parcel, event string) string {
	n := s.notifier
	if n == nil || n.url == "" {
		return "disabled"
	}
	body, err := json.Marshal(map[string]any{
		"webhook_ref":       fmt.Sprintf("ILIS-GL-WH-%s-%d", p.IlisParcelID, p.SourceUpdatedAt.Unix()),
		"event_type":        event,
		"ilis_parcel_id":    p.IlisParcelID,
		"source_updated_at": p.SourceUpdatedAt.Format(time.RFC3339),
		"simulated":         true,
	})
	if err != nil {
		return "failed"
	}
	ctx, cancel := context.WithTimeout(context.WithoutCancel(ctx), webhookTimeout)
	defer cancel()
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, n.url, bytes.NewReader(body))
	if err != nil {
		return "failed"
	}
	req.Header.Set("Content-Type", "application/json")
	if n.token != "" {
		req.Header.Set("Authorization", "Bearer "+n.token)
	}
	resp, err := n.client.Do(req)
	if err != nil {
		s.log.Warn("ilis-mock: gửi thông báo biến động lỗi", "err", err)
		return "failed"
	}
	defer func() { _ = resp.Body.Close() }()
	if resp.StatusCode >= 300 {
		s.log.Warn("ilis-mock: sàn từ chối thông báo biến động", "status", resp.StatusCode)
		return "failed"
	}
	return "sent"
}
