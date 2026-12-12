package events

import (
	"context"
	"fmt"
	"slices"
	"strings"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"

	txv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
)

// GRPCCases hiện thực CaseRecipients bằng CaseAccessService của transaction-service.
type GRPCCases struct {
	client txv1.CaseAccessServiceClient
}

// NewGRPCCases dựng trên kết nối gRPC đã mở.
func NewGRPCCases(cc grpc.ClientConnInterface) *GRPCCases {
	return &GRPCCases{client: txv1.NewCaseAccessServiceClient(cc)}
}

// Resolve gọi GetCaseAccessContext. Người nhận là mọi bên có citizen_id cùng người tạo hồ sơ,
// mỗi người một lần. Bên là tổ chức chưa nhận thông báo trong ứng dụng ở task này (CẦN CHỐT:
// T2.4-ORG-RECIPIENT: notification chỉ có recipient_citizen_id, recipient_officer_id).
func (g *GRPCCases) Resolve(ctx context.Context, caseID string) (string, []string, error) {
	resp, err := g.client.GetCaseAccessContext(ctx, &txv1.GetCaseAccessContextRequest{CaseId: caseID})
	if err != nil {
		switch status.Code(err) {
		case codes.NotFound, codes.InvalidArgument:
			return "", nil, fmt.Errorf("%w: %s", ErrCaseNotFound, caseID)
		}
		return "", nil, fmt.Errorf("gọi CaseAccessService: %s", status.Convert(err).Message())
	}
	var ids []string
	add := func(id string) {
		id = strings.ToLower(id)
		if id != "" && !slices.Contains(ids, id) {
			ids = append(ids, id)
		}
	}
	add(resp.GetCreatedByCitizenId())
	for _, p := range resp.GetParties() {
		add(p.GetCitizenId())
	}
	return resp.GetCaseCode(), ids, nil
}
