package adminapi

import (
	"bytes"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"slices"
	"strings"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/idempotency"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// triggerRequest là SyncJobCreate (contracts/openapi/integration-gateway.openapi.yaml, task T2.C2):
// hai trường bắt buộc, additionalProperties: false nên trường lạ bị từ chối.
//
// CẦN CHỐT: T2.10-SYNC-JOB-BODY — lược đồ là đề xuất theo hiện thực T2.10. Chỉ đầu nối ilis có
// bộ đồng bộ ở service này, nên chỉ nhận ilis_full và ilis_delta; giá trị khác của SyncJobType
// trả 400.
type triggerRequest struct {
	EndpointCode string `json:"endpoint_code"`
	JobType      string `json:"job_type"`
}

// syncJobTypes là enum sync_job_type (db/land_parcel/migrations V001), cũng là SyncJobType.
var syncJobTypes = []string{"ilis_full", "ilis_delta", "treasury_reconcile", "planning_layer", "tax_obligation",
	"notary_contract", "population_check"}

var manualJobTypes = map[string][]string{"ilis": {"ilis_full", "ilis_delta"}}

// decodeTrigger đọc thân theo SyncJobCreate: đúng một đối tượng JSON, không trường lạ.
func decodeTrigger(raw []byte) (triggerRequest, error) {
	var req triggerRequest
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&req); err != nil {
		return req, validation("body", "phải là đối tượng JSON theo SyncJobCreate (endpoint_code, job_type), tối đa 4 KiB")
	}
	if dec.More() {
		return req, validation("body", "chỉ một đối tượng JSON")
	}
	req.EndpointCode, req.JobType = strings.TrimSpace(req.EndpointCode), strings.TrimSpace(req.JobType)
	if req.EndpointCode == "" {
		return req, validation("endpoint_code", "bắt buộc")
	}
	if !slices.Contains(syncJobTypes, req.JobType) {
		return req, validation("job_type", "giá trị ngoài danh mục SyncJobType")
	}
	types, ok := manualJobTypes[req.EndpointCode]
	if !ok {
		return req, validation("endpoint_code", "chỉ nhận ilis")
	}
	if !slices.Contains(types, req.JobType) {
		return req, validation("job_type", "chỉ nhận "+strings.Join(types, ", "))
	}
	return req, nil
}

const maxTriggerBody = 4 << 10

func (h *Handler) listSyncJobs(w http.ResponseWriter, r *http.Request, c caller) {
	for k := range r.URL.Query() {
		if k != "page" && k != "page_size" {
			apperr.WriteHTTP(w, apperr.New(apperr.ValidationUnknownFilter,
				apperr.WithDetails(apperr.FieldDetail{Field: k, Issue: "tham số không được hỗ trợ"})), c.requestID)
			return
		}
	}
	page, size, err := parsePage(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	jobs, total, err := h.Store.ListSyncJobs(r.Context(), c.scope(), page, size)
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "đọc phiên đồng bộ", err)
		return
	}
	data := make([]map[string]any, 0, len(jobs))
	for _, j := range jobs {
		data = append(data, toSyncJobDTO(j))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": pageMeta(page, size, total)})
}

// bodyHash băm thân yêu cầu ở dạng chuẩn (khoá sắp xếp) để so lần gọi lại cùng khoá.
func bodyHash(v any) (string, error) {
	b, err := json.Marshal(v)
	if err != nil {
		return "", err
	}
	sum := sha256.Sum256(b)
	return hex.EncodeToString(sum[:]), nil
}

func (h *Handler) triggerSyncJob(w http.ResponseWriter, r *http.Request, c caller) {
	ctx := r.Context()
	key := r.Header.Get("Idempotency-Key")
	if key == "" {
		apperr.WriteHTTP(w, apperr.New(apperr.IdempotencyKeyRequired), c.requestID)
		return
	}
	if !idempotency.ValidKey(key) {
		apperr.WriteHTTP(w, validation("Idempotency-Key", "UUID hoặc ULID, tối đa 64 ký tự"), c.requestID)
		return
	}
	raw, err := io.ReadAll(io.LimitReader(r.Body, maxTriggerBody+1))
	if err != nil || len(raw) > maxTriggerBody {
		apperr.WriteHTTP(w, validation("body", "phải là đối tượng JSON, tối đa 4 KiB"), c.requestID)
		return
	}
	req, err := decodeTrigger(raw)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	hash, err := bodyHash(req)
	if err != nil {
		h.fail(ctx, w, c.requestID, "băm thân yêu cầu", err)
		return
	}
	scope := "sync-jobs:" + c.access.OfficerID
	replay, err := h.Idempotency.Begin(ctx, scope, key, hash)
	switch {
	case errors.Is(err, idempotency.ErrReused):
		apperr.WriteHTTP(w, apperr.New(apperr.IdempotencyKeyReused), c.requestID)
		return
	case errors.Is(err, idempotency.ErrInProgress):
		w.Header().Set("Retry-After", "2")
		apperr.WriteHTTP(w, apperr.New(apperr.ConflictDuplicate), c.requestID)
		return
	case err != nil:
		h.fail(ctx, w, c.requestID, "giữ khoá chống trùng", err)
		return
	case replay != nil:
		w.Header().Set("Idempotent-Replay", "true")
		w.Header().Set("Content-Type", "application/json; charset=utf-8")
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write(replay.Body)
		return
	}
	res, err := h.Store.EnqueueManualJob(ctx, c.scope(), req.EndpointCode, req.JobType,
		func(res store.ManualJobResult) ([]events.Outbox, error) { return triggerAudit(ctx, c, res, h) })
	if err != nil {
		if aerr := h.Idempotency.Abort(context.WithoutCancel(ctx), scope, key); aerr != nil {
			h.Logger.ErrorContext(ctx, "nhả khoá chống trùng", "err", aerr)
		}
		h.fail(ctx, w, c.requestID, "xếp phiên đồng bộ thủ công", err)
		return
	}
	body, err := json.Marshal(map[string]any{"data": toSyncJobDTO(res.Job)})
	if err != nil {
		h.fail(ctx, w, c.requestID, "tuần tự hoá phản hồi", err)
		return
	}
	if err := h.Idempotency.Complete(context.WithoutCancel(ctx), scope, key, hash,
		idempotency.Stored{Status: http.StatusCreated, Body: body}); err != nil {
		// Phiên đã xếp; lần gọi lại cùng khoá sẽ trả phiên queued đang có (EnqueueManualJob không xếp trùng).
		h.Logger.ErrorContext(ctx, "lưu kết quả chống trùng", "err", err)
	}
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(http.StatusCreated)
	_, _ = w.Write(body)
}

func triggerAudit(ctx context.Context, c caller, res store.ManualJobResult, h *Handler) ([]events.Outbox, error) {
	ev, err := events.NewOfficerAuditEntry(ctx, c.actor(), events.OfficerAudit{Category: "integration",
		Audit: events.Audit{ActionCode: "sync_job.trigger", ActionLabel: "Chạy đồng bộ thủ công với hệ thống ngoài",
			TargetType: "sync_job", TargetID: res.Job.ID, Result: "success",
			Details: map[string]any{"endpoint_code": res.Job.EndpointCode, "job_type": res.Job.JobType,
				"created": res.Created}}}, h.now())
	if err != nil {
		return nil, err
	}
	return []events.Outbox{ev}, nil
}

// toSyncJobDTO dựng SyncJob (OpenAPI, task T2.C2) từ các cột của sync_job.
func toSyncJobDTO(j store.SyncJob) map[string]any {
	return map[string]any{
		"id": j.ID, "endpoint_code": j.EndpointCode, "job_type": j.JobType, "trigger_kind": j.TriggerKind,
		"triggered_by": strPtr(j.TriggeredBy), "status": j.Status, "started_at": tsPtr(j.StartedAt),
		"finished_at": tsPtr(j.FinishedAt), "records_read": j.RecordsRead, "records_matched": j.RecordsMatched,
		"records_updated": j.RecordsUpdated, "records_error": j.RecordsError, "cursor_from": strPtr(j.CursorFrom),
		"cursor_to": strPtr(j.CursorTo), "error_summary": strPtr(j.ErrorSummary), "created_at": ts(j.CreatedAt),
		"version": j.Version,
	}
}
