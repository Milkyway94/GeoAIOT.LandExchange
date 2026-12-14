package treasury

import (
	"context"
	"net/http"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/connector/connectortest"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
)

func TestAccountAndStatement(t *testing.T) {
	mux := http.NewServeMux()
	mux.Handle("POST /treasury/v1/holding-accounts", connectortest.JSON(201, `{"data":{"account_no":"KBGL1","account_masked":"KBGL••1","case_code":"CT-1",
"expected_amount_vnd":100,"balance_vnd":0,"status":"open","client_ref":"r1","created_at":"2026-12-14T10:00:00Z","closed_at":null}}`))
	mux.Handle("GET /treasury/v1/holding-accounts/{no}", connectortest.JSON(200, `{"data":{"account_no":"KBGL1","case_code":"CT-1","balance_vnd":100,
"status":"open","created_at":"2026-12-14T10:00:00Z"},"entries":[]}`))
	mux.Handle("GET /treasury/v1/statements", connectortest.JSON(200, `{"items":[{"treasury_ref":"KB1","account_no":"KBGL1","direction":"credit",
"amount_vnd":100,"memo":"GDDD CT-1","value_date":"2026-12-14","occurred_at":"2026-12-14T10:00:00Z"}],"generated_at":"2026-12-14T10:00:00Z"}`))
	cl := New(connectortest.New(t, EndpointCode, mux))
	ctx := context.Background()
	if a, err := cl.OpenHoldingAccount(ctx, "CT-1", 100, "r1"); err != nil || a.Status != AccountOpen {
		t.Fatalf("mở: %v", err)
	}
	if _, err := cl.OpenHoldingAccount(ctx, "CT-1", 0, "r1"); err == nil {
		t.Fatal("số tiền 0 phải lỗi")
	}
	if a, err := cl.GetHoldingAccount(ctx, "KBGL1"); err != nil || a.BalanceVND != 100 {
		t.Fatalf("đọc: %v", err)
	}
	items, err := cl.Statement(ctx, time.Now(), time.Now())
	if err != nil || len(items) != 1 || items[0].AmountVND != 100 {
		t.Fatalf("sao kê: %v", err)
	}
}

func TestDisbursement(t *testing.T) {
	in := DisbursementRequest{RequestRef: "DN-1", AccountNo: "KBGL1", Kind: KindRefund, AmountVND: 100, BeneficiaryRef: "B1", LegalBasis: "QĐ 1"}
	rejected := connectortest.JSON(422, `{"data":{"request_id":"DC1","request_ref":"DN-1","account_no":"KBGL1","kind":"refund","amount_vnd":100,
"beneficiary_ref":"B1","legal_basis":"QĐ 1","status":"rejected","reject_reason":"Hồ sơ chứng từ chưa đủ","treasury_ref":null,"created_at":"2026-12-14T10:00:00Z"}}`)
	cl := New(connectortest.New(t, EndpointCode, rejected))
	d, err := cl.RequestDisbursement(context.Background(), in)
	if err != nil || d.Status != DisbursementRejected {
		t.Fatalf("bị từ chối là kết quả, không phải lỗi: %v", err)
	}
	bad := in
	bad.Kind = "withdraw"
	if _, err := cl.RequestDisbursement(context.Background(), bad); err == nil {
		t.Fatal("kind lạ phải lỗi")
	}
	cl = New(connectortest.New(t, EndpointCode, connectortest.JSON(409, `{"error":{"code":"insufficient_balance"}}`)))
	if _, err := cl.RequestDisbursement(context.Background(), in); err == nil {
		t.Fatal("409")
	} else if be, ok := connector.AsBusiness(err); !ok || be.Code != "insufficient_balance" {
		t.Fatal(err)
	}
	cl = New(connectortest.New(t, EndpointCode, connectortest.JSON(200, `{"data":{"request_id":"DC1","request_ref":"DN-1","status":"executed","amount_vnd":100}}`)))
	if _, err := cl.GetDisbursement(context.Background(), "DC1"); connector.ClassOf(err) != ilis.ClassContract {
		t.Fatal("executed thiếu treasury_ref phải là contract")
	}
}
