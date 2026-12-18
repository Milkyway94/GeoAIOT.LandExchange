// Package ledgerpublic phục vụ API công khai của màn C-23 "Sổ cái minh bạch"
// (contracts/openapi/blockchain-service.openapi.yaml; docs/04 mục 3.13b):
//
//	GET /api/v1/ledger/anchors            danh sách lô Besu đã xác nhận (chỉ bảy trường công khai)
//	GET /api/v1/ledger/anchors/{tx_hash}  chi tiết một lô Besu đã xác nhận
//
// Không cần đăng nhập, chỉ GET, chỉ đọc bảng blockchain.blockchain_anchor với điều kiện
// network = 'besu' AND status = 'confirmed' (store thực thi). Không trả lô pending, submitted hay
// failed; không có id, anchor_group_id, anchor_mode, anchor_role, record_hash, người thực hiện,
// target, mã hồ sơ hay PII. Không gọi Besu đồng bộ trên mỗi yêu cầu.
package ledgerpublic

import (
	"context"
	"encoding/hex"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"regexp"
	"strconv"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Phân trang theo PublicLedgerPageMeta: mặc định 20, tối đa 50.
const (
	defaultPageSize = 20
	maxPageSize     = 50
)

// txHashPattern là mẫu tx_hash của hợp đồng (hex, tiền tố 0x, đúng 64 chữ số hex).
var txHashPattern = regexp.MustCompile(`^0x[0-9a-fA-F]{64}$`)

// PublicLedgerStore là phần lưu trữ API công khai dùng.
type PublicLedgerStore interface {
	ListPublicBesuAnchors(ctx context.Context, f store.PublicAnchorFilter, page, size int) ([]store.PublicAnchor, int, error)
	GetPublicBesuAnchor(ctx context.Context, txHash string) (store.PublicAnchor, error)
}

// Handler phục vụ hai đường dẫn công khai của sổ cái.
type Handler struct {
	Store  PublicLedgerStore
	Logger *slog.Logger
}

// Register gắn các tuyến công khai vào mux.
func (h *Handler) Register(mux *http.ServeMux) {
	mux.HandleFunc("GET /api/v1/ledger/anchors", h.listAnchors)
	mux.HandleFunc("GET /api/v1/ledger/anchors/{tx_hash}", h.getAnchor)
}

// publicAnchorDTO là lược đồ đóng PublicLedgerAnchor: đúng bảy trường công khai, không có trường
// nội bộ nào. json tag cố định từng tên để không vô tình lộ thêm cột.
type publicAnchorDTO struct {
	Network     string `json:"network"`
	BlockNumber int64  `json:"block_number"`
	TxHash      string `json:"tx_hash"`
	MerkleRoot  string `json:"merkle_root"`
	EventCount  int    `json:"event_count"`
	ChainID     string `json:"chain_id"`
	ConfirmedAt string `json:"confirmed_at"`
}

// pageMeta là lược đồ đóng PublicLedgerPageMeta.
type pageMeta struct {
	Page       int `json:"page"`
	PageSize   int `json:"page_size"`
	TotalItems int `json:"total_items"`
	TotalPages int `json:"total_pages"`
}

func toDTO(a store.PublicAnchor) publicAnchorDTO {
	chainID := ""
	if a.ChainID != nil {
		chainID = *a.ChainID
	}
	return publicAnchorDTO{
		Network:     a.Network,
		BlockNumber: a.BlockNumber,
		TxHash:      a.TxHash,
		MerkleRoot:  "0x" + hex.EncodeToString(a.MerkleRoot),
		EventCount:  a.EventCount,
		ChainID:     chainID,
		ConfirmedAt: a.ConfirmedAt.UTC().Format(time.RFC3339Nano),
	}
}

func validation(field, issue string) error {
	return apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: field, Issue: issue}))
}

// ensureRequestID lấy mã truy vết trong context, không có thì sinh mới như adminapi.
func ensureRequestID(r *http.Request) (string, context.Context) {
	ctx := r.Context()
	id := requestid.From(ctx)
	if id == "" {
		id = requestid.New()
		ctx = requestid.With(ctx, id)
	}
	return id, ctx
}

func parseListQuery(r *http.Request) (int, int, store.PublicAnchorFilter, error) {
	var filter store.PublicAnchorFilter
	q := r.URL.Query()
	for k := range q {
		switch k {
		case "page", "page_size", "block_number", "tx_hash":
		default:
			return 0, 0, filter, validation(k, "tham số không được hỗ trợ")
		}
	}
	page, size := 1, defaultPageSize
	if q.Has("page") {
		v, err := strconv.Atoi(q.Get("page"))
		if err != nil || v < 1 {
			return 0, 0, filter, validation("page", "số nguyên từ 1")
		}
		page = v
	}
	if q.Has("page_size") {
		v, err := strconv.Atoi(q.Get("page_size"))
		if err != nil || v < 1 || v > maxPageSize {
			return 0, 0, filter, validation("page_size", "số nguyên từ 1 đến 50")
		}
		size = v
	}
	if q.Has("block_number") {
		v, err := strconv.ParseInt(q.Get("block_number"), 10, 64)
		if err != nil || v < 0 {
			return 0, 0, filter, validation("block_number", "số nguyên không âm")
		}
		filter.BlockNumber = &v
	}
	if q.Has("tx_hash") {
		v := q.Get("tx_hash")
		if !txHashPattern.MatchString(v) {
			return 0, 0, filter, validation("tx_hash", "phải là hex có tiền tố 0x và đúng 64 chữ số hex")
		}
		// Hex không phân biệt hoa thường; giá trị lưu trên Besu ở dạng chữ thường.
		filter.TxHash = strings.ToLower(v)
	}
	return page, size, filter, nil
}

func (h *Handler) listAnchors(w http.ResponseWriter, r *http.Request) {
	reqID, ctx := ensureRequestID(r)
	page, size, filter, err := parseListQuery(r)
	if err != nil {
		apperr.WriteHTTP(w, err, reqID)
		return
	}
	anchors, total, err := h.Store.ListPublicBesuAnchors(ctx, filter, page, size)
	if err != nil {
		h.fail(ctx, w, reqID, "đọc danh sách lô Besu công khai", err)
		return
	}
	data := make([]publicAnchorDTO, 0, len(anchors))
	for _, a := range anchors {
		if a.ConfirmedAt.IsZero() {
			// Lược đồ công khai bắt buộc confirmed_at; thiếu thì không công bố dòng đó.
			continue
		}
		data = append(data, toDTO(a))
	}
	totalPages := (total + size - 1) / size
	writeJSON(w, http.StatusOK, map[string]any{
		"data": data,
		"meta": pageMeta{Page: page, PageSize: size, TotalItems: total, TotalPages: totalPages},
	})
}

func (h *Handler) getAnchor(w http.ResponseWriter, r *http.Request) {
	reqID, ctx := ensureRequestID(r)
	txHash := r.PathValue("tx_hash")
	if !txHashPattern.MatchString(txHash) {
		apperr.WriteHTTP(w, validation("tx_hash", "phải là hex có tiền tố 0x và đúng 64 chữ số hex"), reqID)
		return
	}
	a, err := h.Store.GetPublicBesuAnchor(ctx, strings.ToLower(txHash))
	if errors.Is(err, pgx.ErrNoRows) || errors.Is(err, store.ErrNotFound) {
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), reqID)
		return
	}
	if err != nil {
		h.fail(ctx, w, reqID, "đọc lô Besu công khai", err)
		return
	}
	if a.ConfirmedAt.IsZero() {
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), reqID)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": toDTO(a)})
}

// fail ghi lỗi kỹ thuật (không ghi nội dung lô/PII) và trả INTERNAL_ERROR không lộ chuỗi kỹ thuật.
func (h *Handler) fail(ctx context.Context, w http.ResponseWriter, reqID, what string, err error) {
	if e, ok := apperr.As(err); ok && e.Code != apperr.InternalError {
		apperr.WriteHTTP(w, e, reqID)
		return
	}
	logger := h.Logger
	if logger == nil {
		logger = slog.Default()
	}
	logger.ErrorContext(ctx, what, slog.Any("err", err))
	apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(err)), reqID)
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}
