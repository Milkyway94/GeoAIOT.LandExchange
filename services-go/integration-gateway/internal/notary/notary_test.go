package notary

import (
	"context"
	"errors"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/connector/connectortest"
)

var dossier = DossierRequest{DossierRef: "HS-1", CaseCode: "CT-1", CaseType: "transfer", ParcelRef: "GL-1", PriceVND: 1,
	Article55:          Article55Result{Clause1: "pass", Clause2: "pass", Clause3: "pass", Clause4: "pass", NotRestricted: "pass"},
	RestrictionRecheck: RecheckClear, RestrictionCheckAt: time.Now(), PartyRefs: []string{"P1", "P2"}}

func TestSubmit(t *testing.T) {
	cl := New(connectortest.New(t, EndpointCode, connectortest.JSON(201, `{"data":{"dossier_id":"CC-GL-1","dossier_ref":"HS-1","case_code":"CT-1",
"status":"received","received_at":"2026-12-14T10:00:00+07:00"}}`)))
	if d, err := cl.SubmitDossier(context.Background(), dossier); err != nil || d.Status != StatusReceived {
		t.Fatal(err)
	}
	if _, err := cl.GetDossier(context.Background(), "CC-GL-1"); err != nil {
		t.Fatal(err)
	}
	blocked := dossier
	blocked.RestrictionRecheck = "blocked"
	if _, err := cl.SubmitDossier(context.Background(), blocked); !errors.Is(err, ErrNotClear) {
		t.Fatal("chưa clear phải chặn phía sàn")
	}
	noFifth := dossier
	noFifth.Article55.NotRestricted = ""
	if _, err := cl.SubmitDossier(context.Background(), noFifth); err == nil {
		t.Fatal("thiếu kiểm bổ sung thứ năm phải lỗi")
	}
	cl = New(connectortest.New(t, EndpointCode, connectortest.JSON(422, `{"error":{"code":"restriction_active"}}`)))
	if _, err := cl.SubmitDossier(context.Background(), dossier); err == nil {
		t.Fatal("422")
	} else if be, ok := connector.AsBusiness(err); !ok || be.Code != "restriction_active" {
		t.Fatal(err)
	}
}
