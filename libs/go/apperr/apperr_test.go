package apperr

import (
	"bufio"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"os"
	"regexp"
	"strconv"
	"strings"
	"testing"
	"time"

	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
)

// docRow là một dòng mã lỗi của bảng docs/04 mục 1.5: cột HTTP và cột cuối "Câu hiển thị".
type docRow struct {
	httpStatus int
	message    string
}

// docsTable đọc bảng mã lỗi ở docs/04-api.md mục 1.5 (chỉ đọc, không sửa hợp đồng).
// Dòng có dạng | `MÃ` | HTTP | Nghĩa | Việc client | Câu hiển thị |; câu không chứa ký tự |.
func docsTable(t *testing.T) map[Code]docRow {
	t.Helper()
	f, err := os.Open("../../../docs/04-api.md")
	if err != nil {
		t.Fatalf("mở docs/04-api.md: %v", err)
	}
	defer func() { _ = f.Close() }()
	row := regexp.MustCompile("^\\| `([A-Z0-9_]+)` \\| (\\d{3}) \\|")
	out := map[Code]docRow{}
	inSection := false
	sc := bufio.NewScanner(f)
	sc.Buffer(make([]byte, 1<<20), 1<<20)
	for sc.Scan() {
		line := sc.Text()
		switch {
		case strings.HasPrefix(line, "### 1.5 "):
			inSection = true
			continue
		case strings.HasPrefix(line, "### 1.6 "):
			inSection = false
		}
		if !inSection {
			continue
		}
		if m := row.FindStringSubmatch(line); m != nil {
			n, _ := strconv.Atoi(m[2])
			cells := strings.Split(strings.Trim(strings.TrimSpace(line), "|"), "|")
			out[Code(m[1])] = docRow{httpStatus: n, message: strings.TrimSpace(cells[len(cells)-1])}
		}
	}
	if len(out) == 0 {
		t.Fatal("không đọc được dòng nào của bảng mục 1.5")
	}
	return out
}

func TestTableMatchesDocs04(t *testing.T) {
	docs := docsTable(t)
	if len(docs) != 55 {
		t.Errorf("docs/04 mục 1.5 có %d mã, cần 55", len(docs))
	}
	for code, row := range docs {
		if !code.Known() {
			t.Errorf("mã %s có ở docs/04 mục 1.5 nhưng thiếu trong apperr", code)
			continue
		}
		if code.HTTPStatus() != row.httpStatus {
			t.Errorf("mã %s: HTTP %d, docs/04 ghi %d", code, code.HTTPStatus(), row.httpStatus)
		}
	}
	for _, code := range All() {
		if _, ok := docs[code]; !ok {
			t.Errorf("mã %s có trong apperr nhưng không có ở docs/04 mục 1.5", code)
		}
	}
}

// TestMessagesMatchDocs04 so câu hiển thị từng mã với cột cuối "Câu hiển thị" của docs/04 mục 1.5.
func TestMessagesMatchDocs04(t *testing.T) {
	for code, row := range docsTable(t) {
		if !code.Known() {
			continue
		}
		if row.message == "" {
			t.Errorf("mã %s: docs/04 mục 1.5 không có câu hiển thị", code)
			continue
		}
		if code.Message() != row.message {
			t.Errorf("mã %s: câu hiển thị %q, docs/04 ghi %q", code, code.Message(), row.message)
		}
	}
}

func TestDBConstraintGroupHasNineCodes(t *testing.T) {
	n := 0
	for _, c := range All() {
		if c.IsDBConstraint() {
			n++
		}
	}
	if n != 9 {
		t.Fatalf("nhóm ràng buộc cơ sở dữ liệu có %d mã, docs/04 mục 1.5 ghi 9", n)
	}
}

func TestMessagesAreVietnameseAndNonEmpty(t *testing.T) {
	for _, c := range All() {
		m := c.Message()
		if m == "" || strings.Contains(m, "_") {
			t.Errorf("mã %s: message %q rỗng hoặc chứa định danh kỹ thuật", c, m)
		}
	}
}

func TestFromDB(t *testing.T) {
	cause := errors.New("pq: raise exception")
	e := FromDB(CaseTypeIncompatible, "chk_case_type_compatibility: open transfer blocks mortgage", cause)
	if e.Code != CaseTypeIncompatible || e.Reason == "" {
		t.Fatalf("được %+v", e)
	}
	// QT-ER3: mã không thuộc nhóm ràng buộc cơ sở dữ liệu thì thành INTERNAL_ERROR, giữ reason.
	e = FromDB(NotFound, "unknown trigger text", cause)
	if e.Code != InternalError || e.Reason != "unknown trigger text" {
		t.Fatalf("QT-ER3: được %+v", e)
	}
	if !errors.Is(e, cause) {
		t.Fatal("phải unwrap được lỗi gốc")
	}
}

func TestUnknownCodeBecomesInternal(t *testing.T) {
	if New(Code("MADE_UP")).Code != InternalError {
		t.Fatal("mã ngoài bảng phải thành INTERNAL_ERROR")
	}
}

func TestWriteHTTP(t *testing.T) {
	rec := httptest.NewRecorder()
	err := New(ValidationFailed, WithDetails(FieldDetail{Field: "state", Issue: "current_state_not_allowed", Value: "suspended"}))
	WriteHTTP(rec, err, "req-123")
	if rec.Code != http.StatusBadRequest {
		t.Fatalf("HTTP %d", rec.Code)
	}
	var body Body
	if err := json.Unmarshal(rec.Body.Bytes(), &body); err != nil {
		t.Fatal(err)
	}
	if body.Error.Code != ValidationFailed || body.Error.RequestID != "req-123" || len(body.Error.Details) != 1 {
		t.Fatalf("thân lỗi sai: %+v", body)
	}
	ts, perr := time.Parse(time.RFC3339, body.Error.OccurredAt)
	if perr != nil {
		t.Fatalf("occurred_at không phải RFC 3339: %v", perr)
	}
	if _, off := ts.Zone(); off != 7*3600 {
		t.Fatalf("occurred_at phải ở múi +07:00, được %s", body.Error.OccurredAt)
	}
}

func TestWriteHTTPHidesUntypedError(t *testing.T) {
	rec := httptest.NewRecorder()
	WriteHTTP(rec, errors.New("pq: relation transaction_case does not exist"), "r")
	if rec.Code != http.StatusInternalServerError || strings.Contains(rec.Body.String(), "transaction_case") {
		t.Fatalf("lộ chuỗi kỹ thuật: %d %s", rec.Code, rec.Body.String())
	}
}

func TestGRPCRoundTrip(t *testing.T) {
	orig := New(CasePartialAreaExceeded,
		WithReason("partial area 120.50 exceeds parcel area 100.00"),
		WithDetails(FieldDetail{Field: "partial_area_m2", Issue: "exceeds"}))
	st := ToStatus(orig)
	if st.Code() != codes.FailedPrecondition {
		t.Fatalf("mã gRPC %s", st.Code())
	}
	back := FromStatus(st.Err())
	if back.Code != orig.Code || back.Reason != orig.Reason || len(back.Details) != 1 {
		t.Fatalf("mất thông tin khi qua gRPC: %+v", back)
	}
}

// TestSignerCertificateNotRegistered: mã thêm ở T2.C11 (docs/04 mục 1.5, 3.6a QT-SB3) là 422, gRPC
// FAILED_PRECONDITION theo dòng 422 mặc định của contracts/proto/LOI.md; details giữ nguyên qua gRPC.
func TestSignerCertificateNotRegistered(t *testing.T) {
	if SignerCertificateNotRegistered.HTTPStatus() != http.StatusUnprocessableEntity {
		t.Fatalf("HTTP %d", SignerCertificateNotRegistered.HTTPStatus())
	}
	orig := New(SignerCertificateNotRegistered, WithDetails(FieldDetail{Field: "provider_signer_ref", Issue: "certificate_revoked"}))
	st := ToStatus(orig)
	if st.Code() != codes.FailedPrecondition {
		t.Fatalf("mã gRPC %s", st.Code())
	}
	back := FromStatus(st.Err())
	if back.Code != SignerCertificateNotRegistered || len(back.Details) != 1 || back.Details[0].Field != "provider_signer_ref" {
		t.Fatalf("mất thông tin khi qua gRPC: %+v", back)
	}
}

// TestPrivacyRequestInvalidTransition: mã thêm ở T4.C1 (docs/04 mục 1.5, QT-PR12, QT-PR14) là 422, gRPC
// FAILED_PRECONDITION; lý do cụ thể ở details[].issue và giữ nguyên qua gRPC.
func TestPrivacyRequestInvalidTransition(t *testing.T) {
	if PrivacyRequestInvalidTransition.HTTPStatus() != http.StatusUnprocessableEntity {
		t.Fatalf("HTTP %d", PrivacyRequestInvalidTransition.HTTPStatus())
	}
	orig := New(PrivacyRequestInvalidTransition, WithDetails(FieldDetail{Field: "status", Issue: "already_closed"}))
	st := ToStatus(orig)
	if st.Code() != codes.FailedPrecondition {
		t.Fatalf("mã gRPC %s", st.Code())
	}
	back := FromStatus(st.Err())
	if back.Code != PrivacyRequestInvalidTransition || len(back.Details) != 1 || back.Details[0].Issue != "already_closed" {
		t.Fatalf("mất thông tin khi qua gRPC: %+v", back)
	}
}

// TestDocumentDestroyed: mã thêm ở T4.C1 (docs/04 mục 1.5, QT-RT11) là 410. Mã gRPC tạm, CẦN CHỐT: LOI-410.
func TestDocumentDestroyed(t *testing.T) {
	if DocumentDestroyed.HTTPStatus() != http.StatusGone {
		t.Fatalf("HTTP %d", DocumentDestroyed.HTTPStatus())
	}
	back := FromStatus(ToStatus(New(DocumentDestroyed)).Err())
	if back.Code != DocumentDestroyed || back.Code.HTTPStatus() != http.StatusGone {
		t.Fatalf("mất thông tin khi qua gRPC: %+v", back)
	}
}

func TestFromForeignStatus(t *testing.T) {
	tests := []struct {
		in   codes.Code
		want Code
	}{
		{codes.NotFound, NotFound},
		{codes.InvalidArgument, ValidationFailed},
		{codes.Unavailable, InternalError},
		{codes.DeadlineExceeded, InternalError},
	}
	for _, tc := range tests {
		got := FromStatus(status.Error(tc.in, "x"))
		if got.Code != tc.want {
			t.Errorf("%s: được %s, muốn %s", tc.in, got.Code, tc.want)
		}
	}
	if FromStatus(errors.New("plain")).Code != InternalError {
		t.Error("lỗi thường phải thành INTERNAL_ERROR")
	}
}

func TestToStatusUntyped(t *testing.T) {
	st := ToStatus(errors.New("secret detail"))
	if st.Code() != codes.Internal || strings.Contains(st.Message(), "secret") {
		t.Fatalf("được %s %q", st.Code(), st.Message())
	}
	if !IsGRPCCode(New(NotFound), codes.NotFound) {
		t.Fatal("IsGRPCCode sai")
	}
}

func TestErrorsIsByCode(t *testing.T) {
	err := New(NotFound, WithCause(errors.New("x")))
	if !errors.Is(err, New(NotFound)) || errors.Is(err, New(PermissionDenied)) {
		t.Fatal("errors.Is so theo mã sai")
	}
	if CodeOf(errors.New("y")) != InternalError || CodeOf(err) != NotFound {
		t.Fatal("CodeOf sai")
	}
}
