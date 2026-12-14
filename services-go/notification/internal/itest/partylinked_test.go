//go:build integration

package itest

// Task T3.8: case.party_linked trên Kafka thật → đúng một thông báo trong ứng dụng cho công dân vừa được gắn
// (QT-C19), chống trùng theo event_id và theo (case_party_id, citizen_id), không kênh ngoài, không số định danh.

import (
	"context"
	"encoding/json"
	"net/http"
	"testing"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
)

func partyLinkedEnv(caseID, partyID, citizenID string) kafka.Envelope {
	payload, _ := json.Marshal(map[string]any{"case_id": caseID, "case_code": "HS-2026-000888", "case_type": "inheritance",
		"case_party_id": partyID, "party_role": "heir", "citizen_id": citizenID, "linked_at": time.Now().UTC().Format(time.RFC3339),
		"admin_unit_code": "31117"})
	return kafka.Envelope{EventID: kafka.NewEventID(), EventName: "case.party_linked", EventVersion: 1, OccurredAt: time.Now().UTC(),
		AggregateType: "transaction_case", AggregateID: caseID, Actor: kafka.Actor{Kind: kafka.ActorSystem, Label: "Hệ thống"},
		Payload: payload}
}

func TestKafkaPartyLinkedToInAppInbox(t *testing.T) {
	resetMocks(t)
	prod := producer(t)
	caseID, partyID := uuid.NewString(), uuid.NewString()
	first := partyLinkedEnv(caseID, partyID, citizenA)
	// Cùng sự kiện giao hai lần, cộng một sự kiện khác event_id cho cùng lần gắn: chỉ một thông báo.
	for _, e := range []kafka.Envelope{first, first, partyLinkedEnv(caseID, partyID, citizenA)} {
		if err := prod.Publish(context.Background(), caseID, e); err != nil {
			t.Fatal(err)
		}
	}
	key := "case_party_linked:" + partyID + ":" + citizenA
	waitFor(t, "thông báo gắn bên giao dịch", 90*time.Second, func() bool {
		_, _, n := rowStatus(t, key)
		return n == 1
	})
	time.Sleep(2 * time.Second)
	var n int
	var channels string
	if err := adminPool.QueryRow(context.Background(), `SELECT count(*), string_agg(channel::text || ':' || recipient_citizen_id::text, ',')
		FROM notification.notification WHERE case_id = $1::uuid`, caseID).Scan(&n, &channels); err != nil {
		t.Fatal(err)
	}
	// A có chọn sms, email cho case_state, nhưng mẫu chỉ có kênh trong ứng dụng; B (bên khác) không được báo.
	if n != 1 || channels != "in_app:"+citizenA {
		t.Fatalf("đúng một thông báo trong ứng dụng cho công dân được gắn: %d %s", n, channels)
	}
	var list struct {
		Data []struct {
			Title  string `json:"title"`
			Body   string `json:"body"`
			CaseID string `json:"case_id"`
		} `json:"data"`
	}
	req, _ := http.NewRequest("GET", apiURL+"/api/v1/notifications", nil)
	req.Header.Set("Authorization", "Bearer "+citizenToken(t, "vneid-a"))
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = resp.Body.Close() }()
	_ = json.NewDecoder(resp.Body).Decode(&list)
	found := false
	for _, it := range list.Data {
		if it.CaseID == caseID {
			found = true
			if it.Title != "Ông/Bà được ghi nhận là một bên của hồ sơ HS-2026-000888" {
				t.Fatalf("tiêu đề: %q", it.Title)
			}
		}
	}
	if !found {
		t.Fatalf("A phải thấy thông báo: %+v", list)
	}
	assertNoPII(t)
}
