package apperr

import (
	"bufio"
	"os"
	"regexp"
	"strconv"
	"strings"
	"testing"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
)

// Quy ước lỗi gRPC là hợp đồng contracts/proto/LOI.md (task T1.C3). Kiểm thử này đọc thẳng bảng
// mục 3 và mục 4 của tệp đó; Gddd.Errors (.NET) có kiểm thử cùng nội dung đọc cùng tệp, nên hai
// thư viện không lệch nhau được mà không đỏ.
const loiPath = "../../../contracts/proto/LOI.md"

var (
	loiTick  = regexp.MustCompile("`([A-Z0-9_]+)`")
	loiRow3  = regexp.MustCompile("^\\| (\\d{3}) \\| `([A-Z_]+)` \\| (.*) \\|$")
	loiRow4  = regexp.MustCompile("^\\| (.+?) \\| `([A-Z0-9_]+)` \\|$")
	loiTitle = regexp.MustCompile(`^## (\d+)\. `)
)

// loiTables trả (gRPC mặc định theo HTTP, ngoại lệ theo mã, bảng ngược, mã mặc định của bảng ngược).
func loiTables(t *testing.T) (map[int]codes.Code, map[Code]codes.Code, map[codes.Code]Code, Code) {
	t.Helper()
	f, err := os.Open(loiPath)
	if err != nil {
		t.Fatalf("mở %s: %v", loiPath, err)
	}
	defer func() { _ = f.Close() }()

	byHTTP := map[int]codes.Code{}
	exceptions := map[Code]codes.Code{}
	reverse := map[codes.Code]Code{}
	var fallback Code
	section := 0
	sc := bufio.NewScanner(f)
	sc.Buffer(make([]byte, 1<<20), 1<<20)
	for sc.Scan() {
		line := sc.Text()
		if m := loiTitle.FindStringSubmatch(line); m != nil {
			section, _ = strconv.Atoi(m[1])
			continue
		}
		switch section {
		case 3:
			m := loiRow3.FindStringSubmatch(line)
			if m == nil {
				continue
			}
			httpStatus, _ := strconv.Atoi(m[1])
			byHTTP[httpStatus] = grpcCodeByName(t, m[2])
			for _, part := range strings.Split(m[3], ";") {
				lhs, rhs, ok := strings.Cut(part, "→")
				if !ok {
					continue
				}
				target := loiTick.FindStringSubmatch(rhs)
				for _, c := range loiTick.FindAllStringSubmatch(lhs, -1) {
					exceptions[Code(c[1])] = grpcCodeByName(t, target[1])
				}
			}
		case 4:
			m := loiRow4.FindStringSubmatch(line)
			if m == nil {
				continue
			}
			if g := loiTick.FindStringSubmatch(m[1]); g != nil && !strings.HasPrefix(m[1], "còn lại") {
				reverse[grpcCodeByName(t, g[1])] = Code(m[2])
			} else {
				fallback = Code(m[2])
			}
		}
	}
	if len(byHTTP) == 0 || len(exceptions) == 0 || len(reverse) == 0 || fallback == "" {
		t.Fatalf("không đọc được bảng mục 3, 4 của %s", loiPath)
	}
	return byHTTP, exceptions, reverse, fallback
}

func grpcCodeByName(t *testing.T, name string) codes.Code {
	t.Helper()
	var c codes.Code
	if err := c.UnmarshalJSON([]byte(strconv.Quote(name))); err != nil {
		t.Fatalf("mã gRPC lạ trong LOI.md: %s", name)
	}
	return c
}

func TestGRPCCodesMatchLOI(t *testing.T) {
	byHTTP, exceptions, _, _ := loiTables(t)
	if len(exceptions) != 9 {
		t.Errorf("LOI.md mục 3 có %d ngoại lệ, kiểm thử chờ 9", len(exceptions))
	}
	for c := range exceptions {
		if !c.Known() {
			t.Errorf("ngoại lệ %s ở LOI.md không phải mã chương 04", c)
		}
	}
	for _, c := range All() {
		want, ok := exceptions[c]
		if !ok {
			want, ok = byHTTP[c.HTTPStatus()]
		}
		if !ok {
			// Chỉ mã trong danh sách chờ hợp đồng được thiếu dòng; mã khác thiếu dòng là lỗi.
			want, ok = pendingLOIRows[c]
		}
		if !ok {
			t.Errorf("mã %s (HTTP %d) không có dòng trong LOI.md mục 3", c, c.HTTPStatus())
			continue
		}
		if c.GRPCCode() != want {
			t.Errorf("mã %s: apperr %s, LOI.md %s", c, c.GRPCCode(), want)
		}
	}
}

// pendingLOIRows là mã mà dòng HTTP của nó chưa có trong LOI.md mục 3. CẦN CHỐT: LOI-410 —
// DOCUMENT_DESTROYED (410, task T4.C1). Giá trị tạm theo tiêu chí mục 3; khi contract-owner thêm dòng,
// TestPendingLOIRowsStillMissing đỏ để xoá mục ở đây.
var pendingLOIRows = map[Code]codes.Code{
	DocumentDestroyed: codes.FailedPrecondition,
}

func TestPendingLOIRowsStillMissing(t *testing.T) {
	byHTTP, exceptions, _, _ := loiTables(t)
	for c := range pendingLOIRows {
		if !c.Known() {
			t.Errorf("%s trong pendingLOIRows không phải mã chương 04", c)
		}
		if _, ok := byHTTP[c.HTTPStatus()]; ok {
			t.Errorf("LOI.md đã có dòng HTTP %d cho %s: xoá khỏi pendingLOIRows", c.HTTPStatus(), c)
		}
		if _, ok := exceptions[c]; ok {
			t.Errorf("LOI.md đã có ngoại lệ cho %s: xoá khỏi pendingLOIRows", c)
		}
	}
}

func TestForeignStatusMatchesLOI(t *testing.T) {
	_, _, reverse, fallback := loiTables(t)
	for c := codes.OK + 1; c <= codes.Unauthenticated; c++ {
		want, ok := reverse[c]
		if !ok {
			want = fallback
		}
		if got := FromStatus(status.Error(c, "x")).Code; got != want {
			t.Errorf("gRPC %s không kèm ErrorInfo: được %s, LOI.md mục 4 ghi %s", c, got, want)
		}
	}
}

func TestStatusCarriesErrorInfoAndBadRequest(t *testing.T) {
	st := ToStatus(New(ValidationFailed, WithDetails(FieldDetail{Field: "state", Issue: "current_state_not_allowed"})))
	var info *errdetails.ErrorInfo
	var br *errdetails.BadRequest
	for _, d := range st.Details() {
		switch v := d.(type) {
		case *errdetails.ErrorInfo:
			info = v
		case *errdetails.BadRequest:
			br = v
		}
	}
	if info == nil || info.GetReason() != string(ValidationFailed) || info.GetDomain() != ErrorDomain {
		t.Fatalf("ErrorInfo sai: %+v", info)
	}
	if br == nil || len(br.GetFieldViolations()) != 1 || br.GetFieldViolations()[0].GetDescription() != "current_state_not_allowed" {
		t.Fatalf("BadRequest sai: %+v", br)
	}
}

func TestDBConstraintCodeWithoutReasonIsNotTrusted(t *testing.T) {
	st, err := status.New(codes.FailedPrecondition, "x").WithDetails(&errdetails.ErrorInfo{
		Reason: string(CaseTypeIncompatible), Domain: ErrorDomain,
	})
	if err != nil {
		t.Fatal(err)
	}
	if got := FromStatus(st.Err()).Code; got != InternalError {
		t.Fatalf("LOI.md mục 2: mã nhóm ràng buộc không kèm db_reason phải thành INTERNAL_ERROR, được %s", got)
	}
}
