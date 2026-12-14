package grpcapi

import (
	"context"
	"strings"

	"github.com/google/uuid"
	"google.golang.org/protobuf/types/known/timestamppb"

	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	"gddd-cantho/services-go/integration-gateway/internal/payment"
)

// PaymentAPI là bộ chuyển đổi Cổng thanh toán (payment.Client).
type PaymentAPI interface {
	Create(ctx context.Context, in payment.CreateRequest) (payment.PaymentRequest, error)
	Get(ctx context.Context, id string) (payment.PaymentRequest, error)
}

// PaymentServer hiện thực PaymentGatewayService. Trạng thái trả về chỉ là tạm tin (QT-F8): integration-gateway không
// quyết khoản đã thu hay chưa.
type PaymentServer struct {
	igv1.UnimplementedPaymentGatewayServiceServer
	PartnerBase
	Payment PaymentAPI
}

// CreatePaymentRequest tạo yêu cầu thanh toán. Idempotent theo payment_transaction_id qua khoá order_code gửi cổng
// (CẦN CHỐT: CC-16): cổng trả yêu cầu cũ khi cùng nội dung, 409 conflicting_request khi khác.
func (s *PaymentServer) CreatePaymentRequest(ctx context.Context, req *igv1.CreatePaymentRequestRequest) (*igv1.CreatePaymentRequestResponse, error) {
	if uuid.Validate(strings.TrimSpace(req.GetPaymentTransactionId())) != nil {
		return nil, invalid("payment_transaction_id", "phải là UUID")
	}
	if err := requireAll("order_code", req.GetOrderCode(), "case_code", req.GetCaseCode(),
		"transfer_memo", req.GetTransferMemo()); err != nil {
		return nil, err
	}
	if req.GetAmountVnd() <= 0 {
		return nil, invalid("amount_vnd", "phải > 0")
	}
	if req.GetExpiresAt() == nil || !req.GetExpiresAt().IsValid() {
		return nil, invalid("expires_at", "bắt buộc")
	}
	ctx, cancel, err := s.begin(ctx, payment.EndpointCode, req.GetCaseCode())
	defer cancel()
	if err != nil {
		return nil, err
	}
	// CẦN CHỐT: CC-16 — channel_name chưa gửi sang cổng: giả lập T3.1 không nhận trường này (cổng cho công dân chọn).
	in := payment.CreateRequest{OrderCode: req.GetOrderCode(), AmountVND: req.GetAmountVnd(), TransferMemo: req.GetTransferMemo(),
		ExpiresAt: req.GetExpiresAt().AsTime(), ReturnURL: req.GetReturnUrl()}
	p, err := s.Payment.Create(ctx, in)
	if err != nil {
		return nil, s.mapPartnerErr(ctx, payment.EndpointCode, "create_payment_request", err)
	}
	if p.OrderCode != in.OrderCode || p.AmountVND != in.AmountVND {
		return nil, contractMismatch()
	}
	return &igv1.CreatePaymentRequestResponse{PaymentRequest: paymentView(p)}, nil
}

// GetPaymentRequest tra trạng thái một yêu cầu thanh toán (tạm tin).
func (s *PaymentServer) GetPaymentRequest(ctx context.Context, req *igv1.GetPaymentRequestRequest) (*igv1.GetPaymentRequestResponse, error) {
	if err := required("payment_request_id", req.GetPaymentRequestId()); err != nil {
		return nil, err
	}
	ctx, cancel, err := s.begin(ctx, payment.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	p, err := s.Payment.Get(ctx, strings.TrimSpace(req.GetPaymentRequestId()))
	if err != nil {
		return nil, s.mapPartnerErr(ctx, payment.EndpointCode, "get_payment_request", err)
	}
	return &igv1.GetPaymentRequestResponse{PaymentRequest: paymentView(p)}, nil
}

func paymentView(p payment.PaymentRequest) *igv1.PaymentRequest {
	return &igv1.PaymentRequest{PaymentRequestId: p.ID, OrderCode: p.OrderCode, AmountVnd: p.AmountVND,
		TransferMemo: p.TransferMemo, Status: p.Status, RedirectUrl: p.RedirectURL, ExpiresAt: timestamppb.New(p.ExpiresAt),
		CreatedAt: tsOrNil(&p.CreatedAt), ProviderTxnRef: optProto(p.ProviderTxnRef), PaidAt: tsOrNil(p.PaidAt),
		Channel: optProto(p.Channel), ReceiptNo: optProto(p.ReceiptNo)}
}
