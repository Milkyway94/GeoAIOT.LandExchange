package main

// Cấp Giấy chứng nhận mới sau đăng ký biến động (task T3.13, V3 G-07). Trên iLIS thật, việc này do cán bộ Văn phòng
// Đăng ký đất đai làm trên iLIS (hoặc qua chiều ghi trả biến động, CẦN CHỐT: CC-09); sàn chỉ đọc lại qua đồng bộ
// (ràng buộc 3, docs/04 QT-F15a, CC-212). Giả lập ghi nhận trong bộ nhớ: Giấy chứng nhận mới status issued, giấy cũ
// chuyển sang previous_certificates với status replaced, source_updated_at tăng để ilis_delta đọc được.

import (
	"errors"
	"fmt"
	"strings"
	"time"
)

// firstIssuedCertSeq là số đầu của Giấy chứng nhận giả lập do giả lập cấp ("GL 100001"), tách khỏi dải số của bộ
// dữ liệu gốc (GL 0000xx, GL 0001xx).
const firstIssuedCertSeq = 100000

var (
	errNotFound         = errors.New("không có thửa đất")
	errCertificateTaken = errors.New("số Giấy chứng nhận đã có trên thửa khác")
	errNoCertificate    = errors.New("thửa chưa có Giấy chứng nhận để thay")
)

// IssueInput là yêu cầu cấp Giấy chứng nhận mới cho một thửa.
type IssueInput struct {
	IlisParcelID  string
	CertificateNo string // rỗng thì giả lập tự sinh số
	IssuedDate    string // YYYY-MM-DD; rỗng thì ngày hiện tại giờ Việt Nam
	LandUsers     []LandUser
}

// IssueResult là kết quả cấp. Created = false khi thửa đã mang đúng số Giấy chứng nhận này (gọi lại an toàn).
type IssueResult struct {
	Parcel   Parcel
	Replaced *Certificate
	Created  bool
}

var vnZone = time.FixedZone("Asia/Ho_Chi_Minh", 7*3600)

// IssueCertificate cấp Giấy chứng nhận mới cho thửa: giấy hiện hành chuyển replaced, giấy mới issued, chủ sử dụng đổi
// theo LandUsers nếu có. Không sửa phần tử cũ tại chỗ: thay nguyên phần tử trong slice.
func (s *Store) IssueCertificate(in IssueInput, now time.Time) (IssueResult, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	i, ok := s.byID[in.IlisParcelID]
	if !ok {
		return IssueResult{}, errNotFound
	}
	cur := s.parcels[i]
	if cur.Certificate == nil {
		return IssueResult{}, errNoCertificate
	}
	no := strings.TrimSpace(in.CertificateNo)
	if no != "" && cur.Certificate.CertificateNo == no {
		return IssueResult{Parcel: cur}, nil
	}
	if no == "" {
		no = s.nextCertificateNo()
	} else if s.certificateTaken(no) {
		return IssueResult{}, errCertificateTaken
	}
	issued := in.IssuedDate
	if issued == "" {
		issued = now.In(vnZone).Format(time.DateOnly)
	}
	old := *cur.Certificate
	old.Status = "replaced"
	next := clone(cur)
	next.Simulated = cur.Simulated
	next.Drift = cur.Drift
	next.Certificate = &Certificate{
		IlisCertificateID: "ILIS-GCN-" + strings.ReplaceAll(no, " ", ""), CertificateNo: no, IssuedDate: &issued,
		IssuedBy: old.IssuedBy, Status: "issued", IssuedAddressText: addressOf(cur, old),
		IssuedAdminUnitCode: unitOf(cur, old), AreaM2: cur.AreaM2, TermType: cur.TermType, TermEndDate: cur.TermEndDate,
	}
	next.PreviousCertificates = append(next.PreviousCertificates, old)
	if len(in.LandUsers) > 0 {
		next.LandUsers = append([]LandUser(nil), in.LandUsers...)
	}
	next.SourceUpdatedAt = s.nextSourceUpdatedAt(now)
	s.parcels[i] = next
	return IssueResult{Parcel: next, Replaced: &old, Created: true}, nil
}

func addressOf(p Parcel, old Certificate) string {
	if p.AddressText != nil {
		return *p.AddressText
	}
	return old.IssuedAddressText
}

func unitOf(p Parcel, old Certificate) string {
	if p.AdminUnitCode != nil {
		return *p.AdminUnitCode
	}
	return old.IssuedAdminUnitCode
}

// nextCertificateNo sinh số "GL 1xxxxx" chưa dùng. Gọi khi đã giữ khoá.
func (s *Store) nextCertificateNo() string {
	for {
		s.certSeq++
		no := fmt.Sprintf("GL %06d", firstIssuedCertSeq+s.certSeq)
		if !s.certificateTaken(no) {
			return no
		}
	}
}

// certificateTaken cho biết số đã có trên bất kỳ thửa nào (hiện hành hoặc đã thay). Gọi khi đã giữ khoá.
func (s *Store) certificateTaken(no string) bool {
	for _, p := range s.parcels {
		if p.Certificate != nil && p.Certificate.CertificateNo == no {
			return true
		}
		for _, c := range p.PreviousCertificates {
			if c.CertificateNo == no {
				return true
			}
		}
	}
	return false
}

// nextSourceUpdatedAt là mốc biến động mới: không lùi sau mốc lớn nhất đang có (con trỏ ilis_delta của sàn là mốc
// lớn nhất đã đọc), làm tròn giây vì con trỏ trao đổi dạng RFC 3339 không có phần lẻ giây. Gọi khi đã giữ khoá.
// Trả mốc UTC: land-parcel-service chỉ ghi được mốc có độ lệch 0 (Npgsql, timestamptz).
func (s *Store) nextSourceUpdatedAt(now time.Time) time.Time {
	t := now.UTC().Truncate(time.Second)
	for _, p := range s.parcels {
		if !p.SourceUpdatedAt.Before(t) {
			t = p.SourceUpdatedAt.UTC().Truncate(time.Second).Add(time.Second)
		}
	}
	return t
}

// Reset nạp lại bộ dữ liệu gốc, bỏ mọi Giấy chứng nhận giả lập đã cấp (DELETE /mock/state).
func (s *Store) Reset() error {
	fresh, err := LoadStore(s.devSeed)
	if err != nil {
		return err
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.parcels, s.byID, s.certSeq = fresh.parcels, fresh.byID, 0
	return nil
}
