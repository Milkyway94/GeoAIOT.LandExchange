//go:build integration

package itest

// Task T4.11, T4.17: privacy_request.due_soon, privacy_request.overdue trên Kafka thật (topic
// gddd.domain.privacy_request) → thông báo trong ứng dụng cho cán bộ được giao và lãnh đạo đơn vị có phạm vi phủ phường,
// xã của yêu cầu, hoặc lãnh đạo toàn thành phố khi không có phường, xã (QT-PR5, QT-PR6). Chủ đề privacy_request. Chỉ mã
// yêu cầu và hạn, không dữ liệu cá nhân của chủ thể; chống trùng theo (mẫu, request_id, cán bộ). periodic_report.overdue
// trên gddd.domain.periodic_report (QT-PP7) → lãnh đạo đơn vị.

import (
	"context"
	"encoding/json"
	"strings"
	"testing"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
)

func privacyEnv(name, requestID string) kafka.Envelope {
	return privacyEnvWith(name, requestID, map[string]any{"admin_unit_code": privacyUnit})
}

func privacyEnvWith(name, requestID string, extra map[string]any) kafka.Envelope {
	pl := map[string]any{"request_id": requestID, "request_code": "YC-CTDL-2026-00418", "due_at": "2026-12-17T02:30:00Z"}
	for k, v := range extra {
		pl[k] = v
	}
	payload, _ := json.Marshal(pl)
	return kafka.Envelope{EventID: kafka.NewEventID(), EventName: name, EventVersion: 1, OccurredAt: time.Now().UTC(),
		AggregateType: "data_subject_request", AggregateID: requestID, Actor: kafka.Actor{Kind: kafka.ActorSystem, Label: "Hệ thống"},
		Payload: payload}
}

func TestKafkaPrivacyDeadlineToLeaderInbox(t *testing.T) {
	resetMocks(t)
	prod := producer(t)
	requestID := uuid.NewString()
	for _, name := range []string{"privacy_request.due_soon", "privacy_request.overdue"} {
		first := privacyEnv(name, requestID)
		// Giao lại cùng sự kiện và phát lại với event_id mới: mỗi mốc một thông báo.
		for _, e := range []kafka.Envelope{first, first, privacyEnv(name, requestID)} {
			if err := prod.Publish(context.Background(), requestID, e); err != nil {
				t.Fatal(err)
			}
		}
	}
	for _, tpl := range []string{"privacy_request_due_soon", "privacy_request_overdue"} {
		key := tpl + ":" + requestID + ":" + officerLeader
		waitFor(t, "thông báo "+tpl, 90*time.Second, func() bool {
			status, _, n := rowStatus(t, key)
			return n == 1 && status == "delivered"
		})
	}
	time.Sleep(2 * time.Second)
	rows, err := adminPool.Query(context.Background(), `SELECT template_code, channel::text, recipient_officer_id::text, topic, title, body,
		coalesce(deep_link, '') FROM notification.notification WHERE dedup_key LIKE 'privacy_request_%:' || $1 || ':%' ORDER BY template_code`, requestID)
	if err != nil {
		t.Fatal(err)
	}
	defer rows.Close()
	n := 0
	for rows.Next() {
		var code, ch, rcpt, topic, title, body, link string
		if err := rows.Scan(&code, &ch, &rcpt, &topic, &title, &body, &link); err != nil {
			t.Fatal(err)
		}
		n++
		if ch != "in_app" || rcpt != officerLeader || topic != "privacy_request" || link != "/admin/yeu-cau-du-lieu" ||
			!strings.Contains(title, "YC-CTDL-2026-00418") || !strings.Contains(body, "09:30 17/12/2026") {
			t.Fatalf("%s: %s %s %s %s %q %q", code, ch, rcpt, topic, link, title, body)
		}
	}
	if n != 2 {
		t.Fatalf("đúng hai thông báo (nhắc hạn, quá hạn) cho lãnh đạo đơn vị: %d", n)
	}
}

// Cán bộ được giao nhận cùng lãnh đạo; yêu cầu không gắn phường, xã báo lãnh đạo toàn thành phố, không dead letter.
func TestKafkaPrivacyAssignedOfficerAndCityWide(t *testing.T) {
	resetMocks(t)
	prod := producer(t)
	requestID := uuid.NewString()
	e := privacyEnvWith("privacy_request.due_soon", requestID, map[string]any{"admin_unit_code": nil, "assigned_officer_id": officerBoth})
	if err := prod.Publish(context.Background(), requestID, e); err != nil {
		t.Fatal(err)
	}
	for _, officer := range []string{officerBoth, cityWideLeader} {
		key := "privacy_request_due_soon:" + requestID + ":" + officer
		waitFor(t, "thông báo cho "+officer, 90*time.Second, func() bool {
			status, _, n := rowStatus(t, key)
			return n == 1 && status == "delivered"
		})
	}
}

func TestKafkaPeriodicReportOverdueToLeader(t *testing.T) {
	resetMocks(t)
	prod := producer(t)
	reportID := uuid.NewString()
	payload, _ := json.Marshal(map[string]any{"periodic_report_id": reportID, "schedule_code": "BC-QUY-GIA-LAP",
		"period_label": "Quý IV/2026 (giả lập)", "due_at": "2027-01-15T10:00:00Z", "admin_unit_code": privacyUnit})
	e := kafka.Envelope{EventID: kafka.NewEventID(), EventName: "periodic_report.overdue", EventVersion: 1, OccurredAt: time.Now().UTC(),
		AggregateType: "periodic_report", AggregateID: reportID, Actor: kafka.Actor{Kind: kafka.ActorSystem, Label: "Hệ thống"},
		Payload: payload}
	if err := prod.Publish(context.Background(), reportID, e); err != nil {
		t.Fatal(err)
	}
	key := "periodic_report_overdue:" + reportID + ":" + officerLeader
	waitFor(t, "thông báo kỳ báo cáo quá hạn", 90*time.Second, func() bool {
		status, _, n := rowStatus(t, key)
		return n == 1 && status == "delivered"
	})
	var topic, title, body, link string
	if err := adminPool.QueryRow(context.Background(), `SELECT topic, title, body, coalesce(deep_link, '')
		FROM notification.notification WHERE dedup_key LIKE $1 || '%'`, key).Scan(&topic, &title, &body, &link); err != nil {
		t.Fatal(err)
	}
	if topic != "periodic_report" || link != "/admin/bao-cao-dinh-ky" || !strings.Contains(title, "Quý IV/2026") ||
		!strings.Contains(body, "17:00 15/01/2027") || !strings.Contains(body, "BC-QUY-GIA-LAP") {
		t.Fatalf("thông báo kỳ quá hạn: %s %s %q %q", topic, link, title, body)
	}
}
