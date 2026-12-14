//go:build integration

package itest

import (
	"context"
	"sync"
	"testing"
	"time"

	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// closeSyncError đóng một dòng như cán bộ đã quyết (tài khoản postgres; chỉ các cột phán quyết).
func closeSyncError(t *testing.T, id, status, action string) {
	t.Helper()
	if _, err := adminPool.Exec(context.Background(), `UPDATE land_parcel.sync_error_queue
		SET status = $2::land_parcel.sync_error_status, resolution_action = $3, resolution_note = 'Quyết định giả lập',
		    resolved_by = gen_random_uuid(), resolved_at = clock_timestamp(), resolution_audit_log_id = gen_random_uuid()
		WHERE id = $1::uuid`, id, status, action); err != nil {
		t.Fatal(err)
	}
}

func queuedEvents(t *testing.T) int {
	t.Helper()
	return queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event
		WHERE event_name IN ('sync.error_queued', 'audit.entry_recorded')`)
}

func openRows(t *testing.T, ilisID string) int {
	t.Helper()
	return queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue
		WHERE ilis_parcel_id = $1 AND status IN ('open', 'investigating')`, ilisID)
}

const recurParcel = "0193b8a4-7c1e-7d2a-9f3b-0000000000e1"

func ownerInput(ilisID, extName string) store.ErrorInput {
	return store.ErrorInput{Endpoint: "ilis", Code: "e_mismatch_owner", Message: "Lệch chủ sử dụng",
		ParcelID: recurParcel, IlisParcelID: ilisID, AdminUnitCode: "92TA", TargetLabel: ilisID,
		PlatformValue: map[string]any{"owners": []any{map[string]any{"full_name": "Người giả lập A"}}},
		ExternalValue: map[string]any{"land_users": []any{map[string]any{"full_name": extName}}},
		At:            time.Now()}
}

// T2.10e, docs/03 mục 10.5 "Lệch tái phát", docs/04 QT-I10 (CẦN CHỐT: CC-186).
func TestSyncErrorRecurrence(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx := context.Background()
	queue := func(in store.ErrorInput) store.QueuedError {
		t.Helper()
		q, err := e.store.QueueError(ctx, in)
		if err != nil {
			t.Fatal(err)
		}
		return q
	}
	const target = "ILIS-GL-RECUR-1"

	// Lần đầu: dòng mở mới, phát sự kiện; gặp lại khi còn mở thì gom.
	first := queue(ownerInput(target, "Người giả lập B"))
	if !first.New || first.Skipped {
		t.Fatalf("%+v", first)
	}
	if again := queue(ownerInput(target, "Người giả lập B")); again.New || again.ID != first.ID || again.Occurrences != 2 {
		t.Fatalf("còn mở phải gom: %+v", again)
	}

	// confirm_platform, cùng giá trị: không mở dòng mới, chỉ tăng occurrence_count trên dòng đóng.
	closeSyncError(t, first.ID, "resolved", "confirm_platform")
	before := queuedEvents(t)
	kept := queue(ownerInput(target, "Người giả lập B"))
	if !kept.Skipped || kept.New || kept.ID != first.ID || kept.Occurrences != 3 {
		t.Fatalf("cùng giá trị sau confirm_platform: %+v", kept)
	}
	if got := queryStrings(t, `SELECT status::text || '|' || resolution_action || '|' || occurrence_count::text || '|' ||
		(last_seen_at > first_seen_at)::text FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, first.ID); joined(got) != "resolved|confirm_platform|3|true" {
		t.Fatalf("phán quyết bị sửa: %v", got)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = $1`, target); n != 1 {
		t.Fatalf("không được mở dòng mới, có %d dòng", n)
	}
	if n := queuedEvents(t); n != before {
		t.Fatalf("không được phát sự kiện: %d → %d", before, n)
	}

	// Khác giá trị: mở dòng mới, phát sự kiện, dòng cũ giữ nguyên phán quyết.
	changed := queue(ownerInput(target, "Người giả lập C"))
	if !changed.New || changed.Skipped || changed.ID == first.ID || changed.Occurrences != 1 {
		t.Fatalf("khác giá trị phải mở dòng mới: %+v", changed)
	}
	if n := queuedEvents(t); n != before+2 {
		t.Fatalf("cần sync.error_queued và audit.entry_recorded: %d → %d", before, n)
	}
	if openRows(t, target) != 1 {
		t.Fatal("cần đúng một dòng mở")
	}

	// confirm_external rồi gặp lại cùng giá trị: mở dòng mới (quyết định gần nhất không thuộc ngoại lệ).
	closeSyncError(t, changed.ID, "resolved", "confirm_external")
	reopened := queue(ownerInput(target, "Người giả lập C"))
	if !reopened.New || reopened.ID == changed.ID {
		t.Fatalf("sau confirm_external phải mở dòng mới: %+v", reopened)
	}

	// resolved với hành động khác (manual_assign), cùng giá trị: mở dòng mới.
	closeSyncError(t, reopened.ID, "resolved", "manual_assign")
	if r := queue(ownerInput(target, "Người giả lập C")); !r.New || r.ID == reopened.ID {
		t.Fatalf("sau manual_assign phải mở dòng mới: %+v", r)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = $1`, target); n != 4 {
		t.Fatalf("cần bốn dòng (ba đóng, một mở), có %d", n)
	}

	// ignored cùng giá trị: không mở dòng mới; ignored khác giá trị: mở dòng mới.
	const ign = "ILIS-GL-RECUR-2"
	g := queue(ownerInput(ign, "Người giả lập B"))
	closeSyncError(t, g.ID, "ignored", "no_action")
	if r := queue(ownerInput(ign, "Người giả lập B")); !r.Skipped || r.ID != g.ID || r.Occurrences != 2 {
		t.Fatalf("cùng giá trị sau ignored: %+v", r)
	}
	if r := queue(ownerInput(ign, "Người giả lập D")); !r.New || r.ID == g.ID {
		t.Fatalf("khác giá trị sau ignored phải mở dòng mới: %+v", r)
	}
	if openRows(t, ign) != 1 {
		t.Fatal("cần đúng một dòng mở")
	}
}

// T2.10e: hai lượt đồng bộ cùng lúc không tạo hai dòng mở, kể cả khi đối tượng đã có dòng đóng.
func TestSyncErrorRecurrenceConcurrent(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx := context.Background()
	const workers = 8
	run := func(ilisID, ext string) (created int, ids map[string]bool) {
		var (
			wg sync.WaitGroup
			mu sync.Mutex
		)
		ids = map[string]bool{}
		for range workers {
			wg.Add(1)
			go func() {
				defer wg.Done()
				q, err := e.store.QueueError(ctx, ownerInput(ilisID, ext))
				if err != nil {
					t.Error(err)
					return
				}
				mu.Lock()
				defer mu.Unlock()
				ids[q.ID] = true
				if q.New {
					created++
				}
			}()
		}
		wg.Wait()
		return created, ids
	}

	const fresh = "ILIS-GL-RECUR-3"
	if created, ids := run(fresh, "Người giả lập B"); created != 1 || len(ids) != 1 {
		t.Fatalf("đối tượng mới: created=%d ids=%d", created, len(ids))
	}
	if n := queryInt(t, `SELECT occurrence_count FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = $1`, fresh); n != workers {
		t.Fatalf("occurrence_count=%d", n)
	}

	// Sau confirm_external, cùng lúc gặp lại: đúng một dòng mở mới.
	id := queryStrings(t, `SELECT id::text FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = $1`, fresh)[0]
	closeSyncError(t, id, "resolved", "confirm_external")
	if created, ids := run(fresh, "Người giả lập B"); created != 1 || len(ids) != 1 || ids[id] {
		t.Fatalf("sau confirm_external: created=%d ids=%v", created, ids)
	}
	if openRows(t, fresh) != 1 {
		t.Fatal("cần đúng một dòng mở")
	}

	// Sau confirm_platform, cùng lúc gặp lại cùng giá trị: không dòng mới, đủ số lần gặp.
	id = queryStrings(t, `SELECT id::text FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = $1
		AND status = 'open'`, fresh)[0]
	closeSyncError(t, id, "resolved", "confirm_platform")
	if created, ids := run(fresh, "Người giả lập B"); created != 0 || len(ids) != 1 || !ids[id] {
		t.Fatalf("sau confirm_platform: created=%d ids=%v", created, ids)
	}
	if n := queryInt(t, `SELECT occurrence_count FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, id); n != 2*workers {
		t.Fatalf("occurrence_count=%d", n)
	}
}

// T2.10e, QT-P5: gọi lại sau khi mục yêu cầu đối chiếu đã đóng vẫn trả mục đó (đích xung đột
// uq_sync_error_reconcile_request); mục mới đúng dạng chk_seq_reconcile_value.
func TestQueueReconcileRequestAfterClosed(t *testing.T) {
	e := newEnv(t, "normal", "")
	c := reconcileClient(t, e, nil)
	ctx := context.Background()
	r, err := c.QueueReconcileRequest(ctx, reconcileReq(reqA, citizenA, `{"a":1}`))
	if err != nil {
		t.Fatal(err)
	}
	if got := queryStrings(t, `SELECT (platform_value->>'source') || '|' || (platform_value->>'certificate_no') || '|' ||
		(external_value IS NULL)::text FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, r.GetSyncErrorId()); joined(got) != "citizen_reconcile_request|GL 000101|true" {
		t.Fatalf("%v", got)
	}
	closeSyncError(t, r.GetSyncErrorId(), "resolved", "manual_assign")
	before := queuedEvents(t)
	again, err := c.QueueReconcileRequest(ctx, reconcileReq(reqA, citizenA, `{"a":1}`))
	if err != nil {
		t.Fatal(err)
	}
	if again.GetCreated() || again.GetSyncErrorId() != r.GetSyncErrorId() ||
		again.GetStatus() != lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_RESOLVED {
		t.Fatalf("%+v", again)
	}
	if n := queuedEvents(t); n != before {
		t.Fatalf("không được ghi hộp thư ra: %d → %d", before, n)
	}
	// Mục đóng của công dân không ảnh hưởng lỗi e_cert_not_found của bộ đồng bộ cùng khoá rỗng.
	q, err := e.store.QueueError(ctx, store.ErrorInput{Endpoint: "ilis", Code: "e_cert_not_found",
		Message: "giả lập", At: time.Now()})
	if err != nil || !q.New || q.ID == r.GetSyncErrorId() {
		t.Fatalf("%+v %v", q, err)
	}
}
