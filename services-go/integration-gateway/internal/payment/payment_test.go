package payment

import (
	"context"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/connector/connectortest"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
)

const okBody = `{"data":{"payment_request_id":"PG-GL-000001","order_code":"OC-1","amount_vnd":100000000,"transfer_memo":"GDDD CT-1",
"status":"pending","redirect_url":"https://thanh-toan.gia-lap.local/pay/PG-GL-000001","expires_at":"2026-12-15T10:00:00+07:00",
"created_at":"2026-12-14T10:00:00+07:00","provider_txn_ref":null,"paid_at":null,"channel":null,"receipt_no":null}}`

var req = CreateRequest{OrderCode: "OC-1", AmountVND: 100000000, TransferMemo: "GDDD CT-1", ExpiresAt: time.Now().Add(time.Hour)}

func TestCreate(t *testing.T) {
	cl := New(connectortest.New(t, EndpointCode, connectortest.JSON(201, okBody)))
	p, err := cl.Create(context.Background(), req)
	if err != nil || p.Status != StatusPending || p.AmountVND != 100000000 {
		t.Fatalf("%v %+v", err, p)
	}
	if _, err := cl.Create(context.Background(), CreateRequest{OrderCode: "OC-1"}); err == nil {
		t.Fatal("thiếu trường phải lỗi")
	}
	if _, err := cl.Get(context.Background(), "PG-GL-000001"); err != nil {
		t.Fatal(err)
	}
}

func TestCreateMismatchAndConflict(t *testing.T) {
	other := req
	other.AmountVND = 100050000
	cl := New(connectortest.New(t, EndpointCode, connectortest.JSON(201, okBody)))
	if _, err := cl.Create(context.Background(), other); connector.ClassOf(err) != ilis.ClassContract {
		t.Fatalf("lệch số tiền phải là contract: %v", err)
	}
	cl = New(connectortest.New(t, EndpointCode, connectortest.JSON(409, `{"error":{"code":"conflicting_request"}}`)))
	_, err := cl.Create(context.Background(), req)
	if be, ok := connector.AsBusiness(err); !ok || be.Code != "conflicting_request" {
		t.Fatalf("409: %v", err)
	}
	cl = New(connectortest.New(t, EndpointCode, connectortest.JSON(200, `{"data":{"payment_request_id":"x","order_code":"OC-1","amount_vnd":1.5}}`)))
	if _, err := cl.Get(context.Background(), "x"); connector.ClassOf(err) != ilis.ClassContract {
		t.Fatal("tiền số thực phải là contract")
	}
	cl = New(connectortest.New(t, EndpointCode, connectortest.JSON(200, `{"data":{"payment_request_id":"x","order_code":"OC-1","amount_vnd":1,"status":"succeeded","expires_at":"2026-12-15T10:00:00+07:00"}}`)))
	if _, err := cl.Get(context.Background(), "x"); connector.ClassOf(err) != ilis.ClassContract {
		t.Fatal("succeeded thiếu provider_txn_ref phải là contract")
	}
}
