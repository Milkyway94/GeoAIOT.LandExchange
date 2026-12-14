using System.Text.Json.Nodes;

namespace Transaction.Application;

/// <summary>
/// Dựng AnchorRef (contracts/openapi/common.yaml) cho blockchain_anchor của OfficerCaseDetail (task T3.14 — V3 G-09).
/// Có lô trên lớp primary thì trả đủ trường của lô (id, anchor_group_id, network, anchor_role, merkle_root...) đúng như
/// blockchain-service báo; chưa có lô, hoặc không đọc được blockchain-service, thì trả dạng chờ status = pending (không id,
/// không merkle_root, chain_id, tx_hash, block_number). Không bao giờ dựng mã giả (CLAUDE.md ràng buộc 6).
/// </summary>
public static class AnchorViews
{
    /// <summary>
    /// Quyết định duyệt, từ chối luôn ghi mốc tức thời (Gddd.Outbox.AuditRecorder.MandatoryImmediateTypes), nên dạng chờ biết
    /// chắc anchor_mode = immediate (common.yaml: anchor_mode chỉ có khi bên trả biết chắc).
    /// </summary>
    public const string DecisionAnchorMode = "immediate";

    /// <summary>AnchorRef của một quyết định; info null là chưa có bản ghi hoặc không gọi được blockchain-service.</summary>
    public static JsonObject AnchorRef(AnchorStatusInfo? info)
    {
        var primary = Primary(info);
        if (primary is null)
        {
            return new JsonObject
            {
                ["status"] = "pending",
                ["anchor_mode"] = DecisionAnchorMode,
            };
        }

        return new JsonObject
        {
            ["id"] = primary.Id.ToString("D"),
            ["anchor_group_id"] = primary.AnchorGroupId.ToString("D"),
            ["anchor_mode"] = primary.AnchorMode,
            ["network"] = primary.Network,
            ["anchor_role"] = primary.AnchorRole,
            ["merkle_root"] = primary.MerkleRootHex,
            ["chain_id"] = primary.ChainId,
            ["tx_hash"] = primary.TxHash,
            ["block_number"] = primary.BlockNumber,
            ["event_count"] = primary.EventCount,
            ["status"] = primary.Status,
            ["cross_check_status"] = primary.CrossCheckStatus,
            ["submitted_at"] = Json.Time(primary.SubmittedAt),
            ["confirmed_at"] = Json.Time(primary.ConfirmedAt),
            ["retry_count"] = primary.RetryCount,
        };
    }

    /// <summary>
    /// Lô của lớp primary: bản ghi chỉ có vai primary trên một lớp tại một thời điểm; sau chuyển pha bản ghi cũ giữ vai cũ
    /// (QT-LG4a) nên khi có nhiều lô primary thì ưu tiên lô đã xác nhận, rồi lô gửi muộn nhất. Thiếu trường bắt buộc của
    /// nhánh có id (network, anchor_role, cross_check_status, anchor_mode; merkle_root khi confirmed, docs/04 QT-AP7) thì coi như
    /// chưa có lô, trả dạng chờ.
    /// </summary>
    public static AnchorLayerInfo? Primary(AnchorStatusInfo? info) =>
        info?.Anchors
            .Where(a => a.AnchorRole == "primary" && a.Id != Guid.Empty && a.AnchorGroupId != Guid.Empty
                && a.Network.Length > 0 && a.Status.Length > 0 && a.CrossCheckStatus.Length > 0 && a.AnchorMode.Length > 0
                && (a.Status != "confirmed" || !string.IsNullOrEmpty(a.MerkleRootHex)))
            .OrderByDescending(a => a.Status == "confirmed")
            .ThenByDescending(a => a.ConfirmedAt ?? a.SubmittedAt ?? DateTimeOffset.MinValue)
            .FirstOrDefault();
}
