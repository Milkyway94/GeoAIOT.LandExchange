package grpcapi

import (
	"context"
	"log/slog"

	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	"gddd-cantho/services-go/blockchain/internal/ledgerstatus"
)

// LedgerStatusReader là nguồn trạng thái ba lớp, dùng chung với REST GET /admin/ledger/status
// (ledgerstatus.Reporter).
type LedgerStatusReader interface {
	Snapshot(ctx context.Context) (ledgerstatus.Snapshot, error)
}

// GetLedgerStatus trả trạng thái ba lớp sổ cái (QT-AL8, task T4.17): cùng nguồn, cùng quy tắc với
// GET /api/v1/admin/ledger/status; trường null ở REST là trường vắng ở proto. Lời gọi nội bộ, chỉ đọc, không kiểm
// mã quyền cán bộ (transaction-service kiểm config.automation). Đọc lỗi: UNAVAILABLE, bên gọi coi như điều kiện
// cutover không xác nhận được.
func (s *Server) GetLedgerStatus(ctx context.Context, _ *bcv1.GetLedgerStatusRequest) (*bcv1.GetLedgerStatusResponse, error) {
	snap, err := s.LedgerStatus.Snapshot(ctx)
	if err != nil {
		if ctx.Err() != nil {
			return nil, status.FromContextError(ctx.Err()).Err()
		}
		s.Logger.ErrorContext(ctx, "đọc trạng thái lớp sổ cái lỗi", slog.String("error", err.Error()))
		return nil, status.Error(codes.Unavailable, "chưa đọc được trạng thái lớp sổ cái")
	}
	return ledgerStatusProto(snap), nil
}

func ledgerStatusProto(snap ledgerstatus.Snapshot) *bcv1.GetLedgerStatusResponse {
	out := &bcv1.GetLedgerStatusResponse{
		PrimaryNetwork: networkProto(string(snap.Primary)),
		PhaseLabel:     snap.PhaseLabel,
	}
	if snap.Secondary != nil {
		n := networkProto(string(*snap.Secondary))
		out.SecondaryNetwork = &n
	}
	for _, l := range snap.Layers {
		ls := &bcv1.LedgerLayerStatus{
			Network:      networkProto(string(l.Network)),
			Status:       bcv1.IntegrationStatus(enumValue(bcv1.IntegrationStatus_value, "INTEGRATION_STATUS_", string(l.Status))),
			Consensus:    l.Consensus,
			PendingCount: l.PendingCount,
			ChainId:      l.ChainID,
		}
		if l.Role != nil {
			r := bcv1.AnchorRole(enumValue(bcv1.AnchorRole_value, "ANCHOR_ROLE_", string(*l.Role)))
			ls.Role = &r
		}
		ls.ValidatorCount = int32Ptr(l.ValidatorCount)
		ls.ValidatorsOnline = int32Ptr(l.ValidatorsOnline)
		if l.LastAnchoredAt != nil {
			ls.LastAnchoredAt = timestamppb.New(*l.LastAnchoredAt)
		}
		if l.OldestPendingAt != nil {
			ls.OldestPendingAt = timestamppb.New(*l.OldestPendingAt)
		}
		out.Layers = append(out.Layers, ls)
	}
	return out
}

func networkProto(n string) bcv1.AnchorNetwork {
	return bcv1.AnchorNetwork(enumValue(bcv1.AnchorNetwork_value, "ANCHOR_NETWORK_", n))
}

func int32Ptr(p *int) *int32 {
	if p == nil {
		return nil
	}
	v := int32(*p) //nolint:gosec // số validator nhỏ
	return &v
}
