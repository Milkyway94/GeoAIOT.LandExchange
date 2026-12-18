package ledgerpublic

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/store"
)

// fakePublicStore trả dữ liệu cố định và ghi lại tham số handler chuyển xuống kho.
type fakePublicStore struct {
	anchors  []store.PublicAnchor
	total    int
	filter   store.PublicAnchorFilter
	page     int
	size     int
	listErr  error
	anchor   store.PublicAnchor
	getTx    string
	getErr   error
	gotCalls int
}

func (f *fakePublicStore) ListPublicBesuAnchors(_ context.Context, fl store.PublicAnchorFilter, page, size int) ([]store.PublicAnchor, int, error) {
	f.gotCalls++
	f.filter, f.page, f.size = fl, page, size
	return f.anchors, f.total, f.listErr
}

func (f *fakePublicStore) GetPublicBesuAnchor(_ context.Context, txHash string) (store.PublicAnchor, error) {
	f.gotCalls++
	f.getTx = txHash
	return f.anchor, f.getErr
}

func newTestHandler(st PublicLedgerStore) *Handler {
	return &Handler{Store: st, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
}

func call(t *testing.T, h *Handler, path string) *httptest.ResponseRecorder {
	t.Helper()
	mux := http.NewServeMux()
	h.Register(mux)
	rec := httptest.NewRecorder()
	mux.ServeHTTP(rec, httptest.NewRequest(http.MethodGet, path, nil))
	return rec
}

func decode(t *testing.T, rec *httptest.ResponseRecorder) map[string]any {
	t.Helper()
	var m map[string]any
	if err := json.Unmarshal(rec.Body.Bytes(), &m); err != nil {
		t.Fatalf("thân không phải JSON: %s", rec.Body.String())
	}
	return m
}

func errorCode(t *testing.T, rec *httptest.ResponseRecorder) string {
	t.Helper()
	e, _ := decode(t, rec)["error"].(map[string]any)
	code, _ := e["code"].(string)
	return code
}

func testAnchor() store.PublicAnchor {
	root := make([]byte, 32)
	root[0] = 0xab
	root[31] = 0xcd
	chain := "92612"
	return store.PublicAnchor{
		Network:     "besu",
		BlockNumber: 12345,
		TxHash:      "0x" + strings.Repeat("ab", 32),
		MerkleRoot:  root,
		EventCount:  7,
		ChainID:     &chain,
		ConfirmedAt: time.Date(2026, 12, 18, 3, 4, 5, 0, time.UTC),
	}
}

// TestListAnchorsHidesInternalAndOnlyConfirmedBesu: lược đồ đóng đúng bảy trường công khai, không có
// id/anchor_group_id/anchor_mode/anchor_role/record_hash hay trường nội bộ; meta phân trang đúng.
func TestListAnchorsHidesInternalAndOnlyConfirmedBesu(t *testing.T) {
	st := &fakePublicStore{anchors: []store.PublicAnchor{testAnchor()}, total: 41}
	h := newTestHandler(st)
	rec := call(t, h, "/api/v1/ledger/anchors?page=2&page_size=20")
	if rec.Code != http.StatusOK {
		t.Fatalf("HTTP %d: %s", rec.Code, rec.Body)
	}
	m := decode(t, rec)
	rows, ok := m["data"].([]any)
	if !ok || len(rows) != 1 {
		t.Fatalf("data phải có đúng 1 phần tử: %v", m["data"])
	}
	row := rows[0].(map[string]any)
	want := map[string]bool{
		"network": true, "block_number": true, "tx_hash": true, "merkle_root": true,
		"event_count": true, "chain_id": true, "confirmed_at": true,
	}
	if len(row) != len(want) {
		t.Fatalf("PublicLedgerAnchor phải đúng 7 trường, được %d: %v", len(row), row)
	}
	for k := range want {
		if _, exists := row[k]; !exists {
			t.Errorf("thiếu trường công khai %q: %v", k, row)
		}
	}
	for _, banned := range []string{"id", "anchor_group_id", "anchor_mode", "anchor_role", "record_hash",
		"status", "merkle_proof", "cross_check_status", "last_error", "target_id", "target_label"} {
		if _, exists := row[banned]; exists {
			t.Errorf("phản hồi công khai không được có trường %q: %v", banned, row)
		}
	}
	if row["network"] != "besu" || row["block_number"] != float64(12345) ||
		row["tx_hash"] != "0x"+strings.Repeat("ab", 32) ||
		row["merkle_root"] != "0xab"+strings.Repeat("00", 30)+"cd" ||
		row["event_count"] != float64(7) || row["chain_id"] != "92612" ||
		row["confirmed_at"] != "2026-12-18T03:04:05Z" {
		t.Fatalf("giá trị bảy trường công khai sai: %v", row)
	}
	meta, ok := m["meta"].(map[string]any)
	if !ok {
		t.Fatalf("thiếu meta: %v", m)
	}
	if len(meta) != 4 || meta["page"] != float64(2) || meta["page_size"] != float64(20) ||
		meta["total_items"] != float64(41) || meta["total_pages"] != float64(3) {
		t.Fatalf("meta phân trang sai: %v", meta)
	}
	if st.page != 2 || st.size != 20 {
		t.Fatalf("handler phải truyền page=2, size=20: %d %d", st.page, st.size)
	}
}

func TestListAnchorsValidatesParams(t *testing.T) {
	h := newTestHandler(&fakePublicStore{})
	bad := []string{
		"page_size=51", "page_size=0", "page_size=abc", "page=0", "page=abc",
		"block_number=-1", "block_number=abc", "block_number=",
		"tx_hash=abc", "tx_hash=0x" + strings.Repeat("a", 63), "tx_hash=0x" + strings.Repeat("g", 64),
		"tx_hash=", "khac=1",
	}
	for _, q := range bad {
		rec := call(t, h, "/api/v1/ledger/anchors?"+q)
		if rec.Code != http.StatusBadRequest || errorCode(t, rec) != "VALIDATION_FAILED" {
			t.Errorf("%s: muốn 400 VALIDATION_FAILED, được %d %s", q, rec.Code, rec.Body)
		}
	}
	// Tham số hợp lệ được nhận: tx_hash chuẩn hoá chữ thường để khớp giá trị lưu.
	rec := call(t, h, "/api/v1/ledger/anchors?block_number=123&tx_hash=0x"+strings.Repeat("AB", 32))
	if rec.Code != http.StatusOK {
		t.Fatalf("tham số hợp lệ: %d %s", rec.Code, rec.Body)
	}
}

func TestListAnchorsPassesFiltersAndDefaults(t *testing.T) {
	st := &fakePublicStore{}
	h := newTestHandler(st)
	rec := call(t, h, "/api/v1/ledger/anchors?block_number=123&tx_hash=0x"+strings.Repeat("AB", 32))
	if rec.Code != http.StatusOK {
		t.Fatalf("HTTP %d: %s", rec.Code, rec.Body)
	}
	if st.page != 1 || st.size != 20 {
		t.Fatalf("mặc định page=1, page_size=20: %d %d", st.page, st.size)
	}
	if st.filter.BlockNumber == nil || *st.filter.BlockNumber != 123 {
		t.Fatalf("lọc block_number sai: %+v", st.filter)
	}
	if st.filter.TxHash != "0x"+strings.Repeat("ab", 32) {
		t.Fatalf("lọc tx_hash phải chuẩn hoá chữ thường: %q", st.filter.TxHash)
	}
	// Danh sách rỗng phải là mảng [] chứ không phải null.
	d, ok := decode(t, rec)["data"].([]any)
	if !ok || len(d) != 0 {
		t.Fatalf("data rỗng phải là mảng: %v", decode(t, rec)["data"])
	}
	meta := decode(t, rec)["meta"].(map[string]any)
	if meta["total_items"] != float64(0) || meta["total_pages"] != float64(0) {
		t.Fatalf("meta rỗng sai: %v", meta)
	}
}

func TestGetAnchorInvalidHash(t *testing.T) {
	h := newTestHandler(&fakePublicStore{})
	bad := []string{"abc", "0x123", "0x" + strings.Repeat("a", 63), "0x" + strings.Repeat("z", 64),
		strings.Repeat("a", 64)}
	for _, hash := range bad {
		rec := call(t, h, "/api/v1/ledger/anchors/"+hash)
		if rec.Code != http.StatusBadRequest || errorCode(t, rec) != "VALIDATION_FAILED" {
			t.Errorf("%s: muốn 400 VALIDATION_FAILED, được %d %s", hash, rec.Code, rec.Body)
		}
	}
}

func TestGetAnchorNotFound(t *testing.T) {
	st := &fakePublicStore{getErr: pgx.ErrNoRows}
	h := newTestHandler(st)
	hash := "0x" + strings.Repeat("ab", 32)
	rec := call(t, h, "/api/v1/ledger/anchors/"+hash)
	if rec.Code != http.StatusNotFound || errorCode(t, rec) != "NOT_FOUND" {
		t.Fatalf("muốn 404 NOT_FOUND, được %d %s", rec.Code, rec.Body)
	}
	body := decode(t, rec)
	e := body["error"].(map[string]any)
	if e["request_id"] == nil || e["request_id"] == "" {
		t.Fatalf("phản hồi lỗi phải có request_id: %v", body)
	}
	if _, hasData := body["data"]; hasData {
		t.Fatalf("phản hồi lỗi không được có data: %v", body)
	}
}

func TestGetAnchorReturnsPublicFields(t *testing.T) {
	st := &fakePublicStore{anchor: testAnchor()}
	h := newTestHandler(st)
	upper := "0x" + strings.Repeat("AB", 32)
	rec := call(t, h, "/api/v1/ledger/anchors/"+upper)
	if rec.Code != http.StatusOK {
		t.Fatalf("HTTP %d: %s", rec.Code, rec.Body)
	}
	if st.getTx != "0x"+strings.Repeat("ab", 32) {
		t.Fatalf("tx_hash tra cứu phải chuẩn hoá chữ thường: %q", st.getTx)
	}
	m := decode(t, rec)
	if len(m) != 1 {
		t.Fatalf("chi tiết chỉ có data: %v", m)
	}
	row := m["data"].(map[string]any)
	if len(row) != 7 || row["network"] != "besu" || row["merkle_root"] != "0xab"+strings.Repeat("00", 30)+"cd" {
		t.Fatalf("chi tiết phải đủ bảy trường công khai: %v", row)
	}
}

func TestStoreErrorIsInternalWithoutLeaking(t *testing.T) {
	st := &fakePublicStore{listErr: errors.New("pq: relation blockchain_anchor does not exist")}
	h := newTestHandler(st)
	rec := call(t, h, "/api/v1/ledger/anchors")
	if rec.Code != http.StatusInternalServerError || errorCode(t, rec) != "INTERNAL_ERROR" {
		t.Fatalf("muốn 500 INTERNAL_ERROR, được %d %s", rec.Code, rec.Body)
	}
	if strings.Contains(rec.Body.String(), "blockchain_anchor") {
		t.Fatalf("lộ chuỗi kỹ thuật: %s", rec.Body)
	}
}
