package tax

import (
	"context"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/connector/connectortest"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
)

var decl = DeclarationRequest{DeclarationRef: "TK-1", CaseCode: "CT-1", CaseType: "transfer", ParcelRef: "GL-1", DeclaredPriceVND: 1000,
	ReferencePriceVND: 900, Parties: []PartyRef{{Role: "transferor", Ref: "P1"}}}

const determined = `{"data":{"declaration_id":"TK-GL-000001","declaration_ref":"TK-1","case_code":"CT-1","status":"determined",
"received_at":"2026-12-14T10:00:00+07:00","reject_reason":null,"notice":{"tax_notice_no":"TB-1","determined_at":"2026-12-14T10:00:00+07:00",
"due_at":"2026-12-24T10:00:00+07:00","total_vnd":25,"exemption":null,"items":[
{"fee_type":"personal_income_tax","payer_role":"transferor","amount_vnd":20,"budget_sub_item":"1012"},
{"fee_type":"registration_fee","payer_role":"transferee","amount_vnd":5,"budget_sub_item":"2801"}]}}}`

func TestDeclaration(t *testing.T) {
	cl := New(connectortest.New(t, EndpointCode, connectortest.JSON(200, determined)))
	d, err := cl.SubmitDeclaration(context.Background(), decl)
	if err != nil || d.Notice == nil || d.Notice.TotalVND != 25 {
		t.Fatalf("%v", err)
	}
	if _, err := cl.GetDeclaration(context.Background(), "TK-GL-000001"); err != nil {
		t.Fatal(err)
	}
	zero := decl
	zero.CaseType, zero.DeclaredPriceVND = "gift", 0
	if _, err := cl.SubmitDeclaration(context.Background(), zero); err != nil {
		t.Fatalf("tặng cho giá khai 0 phải gửi được: %v", err)
	}
	zero.CaseType = "transfer"
	if _, err := cl.SubmitDeclaration(context.Background(), zero); err == nil {
		t.Fatal("chuyển nhượng giá khai 0 phải bị chặn")
	}
	bad := decl
	bad.CaseType = "sale"
	if _, err := cl.SubmitDeclaration(context.Background(), bad); err == nil {
		t.Fatal("case_type lạ")
	}
	wrongTotal := connectortest.JSON(200, `{"data":{"declaration_id":"x","declaration_ref":"TK-1","case_code":"CT-1","status":"determined",
"received_at":"2026-12-14T10:00:00+07:00","notice":{"tax_notice_no":"TB-1","determined_at":"2026-12-14T10:00:00+07:00","due_at":"2026-12-24T10:00:00+07:00",
"total_vnd":26,"items":[{"fee_type":"personal_income_tax","payer_role":"transferor","amount_vnd":25}]}}}`)
	cl = New(connectortest.New(t, EndpointCode, wrongTotal))
	if _, err := cl.GetDeclaration(context.Background(), "x"); connector.ClassOf(err) != ilis.ClassContract {
		t.Fatal("tổng lệch phải là contract")
	}
}

func TestNoticeNewPayerRoles(t *testing.T) {
	body := `{"data":{"declaration_id":"TK-GL-000002","declaration_ref":"TK-1","case_code":"CT-1","status":"determined",
"received_at":"2026-12-14T10:00:00+07:00","reject_reason":null,"notice":{"tax_notice_no":"TB-2","determined_at":"2026-12-14T10:00:00+07:00",
"due_at":"2026-12-24T10:00:00+07:00","total_vnd":5,"exemption":null,"items":[
{"fee_type":"registration_fee","payer_role":"donee","amount_vnd":5,"budget_sub_item":"2801"}]}}}`
	cl := New(connectortest.New(t, EndpointCode, connectortest.JSON(200, body)))
	if d, err := cl.GetDeclaration(context.Background(), "TK-GL-000002"); err != nil || d.Notice.Items[0].PayerRole != "donee" {
		t.Fatalf("vai donee (V009) phải nhận: %v", err)
	}
}

func TestConfirm(t *testing.T) {
	in := ConfirmRequest{ConfirmationRef: "XN-1", AmountVND: 25, TreasuryRef: "KB1", PaidAt: time.Now()}
	cl := New(connectortest.New(t, EndpointCode, connectortest.JSON(201, `{"data":{"confirmation_ref":"XN-1","tax_notice_no":"TB-1","amount_vnd":25,
"treasury_ref":"KB1","paid_at":"2026-12-14T10:00:00+07:00","status":"confirmed","confirmed_at":"2026-12-14T10:00:00+07:00"}}`)))
	if c, err := cl.ConfirmPayment(context.Background(), "TB-1", in); err != nil || c.Status != "confirmed" {
		t.Fatal(err)
	}
	cl = New(connectortest.New(t, EndpointCode, connectortest.JSON(422, `{"error":{"code":"amount_mismatch"}}`)))
	_, err := cl.ConfirmPayment(context.Background(), "TB-1", in)
	if be, ok := connector.AsBusiness(err); !ok || be.Code != "amount_mismatch" {
		t.Fatalf("lệch số tiền: %v", err)
	}
}
