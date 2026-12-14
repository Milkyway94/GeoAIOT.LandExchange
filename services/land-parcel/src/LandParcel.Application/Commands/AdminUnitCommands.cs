using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application.Commands;

/// <summary>Thêm một dòng ánh xạ (POST /admin/admin-units/mappings).</summary>
public sealed record CreateMappingCommand(
    string OldUnitCode,
    string NewUnitCode,
    DateOnly EffectiveDate,
    bool IsAmbiguous,
    string? ResolutionHint,
    string? LegalBasis);

/// <summary>Một đơn vị trong tệp danh mục.</summary>
public sealed record CatalogUnitEntry
{
    /// <summary>admin_unit.code.</summary>
    [JsonPropertyName("code")]
    public required string Code { get; init; }

    /// <summary>admin_unit.name.</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>admin_unit.level: city, ward, commune. Không có cấp huyện.</summary>
    [JsonPropertyName("level")]
    public required string Level { get; init; }

    /// <summary>admin_unit.status; mặc định active.</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    /// <summary>admin_unit.parent_code.</summary>
    [JsonPropertyName("parent_code")]
    public string? ParentCode { get; init; }

    /// <summary>admin_unit.short_code.</summary>
    [JsonPropertyName("short_code")]
    public string? ShortCode { get; init; }

    /// <summary>admin_unit.valid_from.</summary>
    [JsonPropertyName("valid_from")]
    public required DateOnly ValidFrom { get; init; }

    /// <summary>admin_unit.valid_to.</summary>
    [JsonPropertyName("valid_to")]
    public DateOnly? ValidTo { get; init; }

    /// <summary>admin_unit.previous_code.</summary>
    [JsonPropertyName("previous_code")]
    public string? PreviousCode { get; init; }

    /// <summary>admin_unit.legal_basis.</summary>
    [JsonPropertyName("legal_basis")]
    public string? LegalBasis { get; init; }

    /// <summary>admin_unit.legacy_province_code.</summary>
    [JsonPropertyName("legacy_province_code")]
    public string? LegacyProvinceCode { get; init; }

    /// <summary>Tâm (kinh độ, vĩ độ theo SRID lưu trữ), tuỳ chọn.</summary>
    [JsonPropertyName("centroid")]
    public double[]? Centroid { get; init; }
}

/// <summary>Một dòng ánh xạ trong tệp danh mục.</summary>
public sealed record CatalogMappingEntry
{
    /// <summary>old_unit_code.</summary>
    [JsonPropertyName("old_unit_code")]
    public required string OldUnitCode { get; init; }

    /// <summary>new_unit_code.</summary>
    [JsonPropertyName("new_unit_code")]
    public required string NewUnitCode { get; init; }

    /// <summary>is_ambiguous.</summary>
    [JsonPropertyName("is_ambiguous")]
    public bool IsAmbiguous { get; init; }

    /// <summary>resolution_hint.</summary>
    [JsonPropertyName("resolution_hint")]
    public string? ResolutionHint { get; init; }

    /// <summary>effective_date.</summary>
    [JsonPropertyName("effective_date")]
    public required DateOnly EffectiveDate { get; init; }

    /// <summary>legal_basis.</summary>
    [JsonPropertyName("legal_basis")]
    public string? LegalBasis { get; init; }
}

/// <summary>Tệp danh mục hành chính (đơn vị hiện hành, đơn vị cũ, ánh xạ).</summary>
public sealed record CatalogFile
{
    /// <summary>Ghi chú nguồn dữ liệu; dữ liệu giả lập phải ghi rõ.</summary>
    [JsonPropertyName("_note")]
    public string? Note { get; init; }

    /// <summary>Đơn vị (cả hiện hành và lịch sử).</summary>
    [JsonPropertyName("units")]
    public IReadOnlyList<CatalogUnitEntry> Units { get; init; } = [];

    /// <summary>Dòng ánh xạ.</summary>
    [JsonPropertyName("mappings")]
    public IReadOnlyList<CatalogMappingEntry> Mappings { get; init; } = [];
}

/// <summary>Kết quả nhập danh mục.</summary>
/// <param name="UnitsInserted">Số đơn vị thêm mới.</param>
/// <param name="UnitsUnchanged">Số đơn vị đã có và giống hệt.</param>
/// <param name="MappingsInserted">Số dòng ánh xạ thêm mới.</param>
/// <param name="MappingsUnchanged">Số dòng ánh xạ đã có.</param>
public sealed record CatalogImportResult(int UnitsInserted, int UnitsUnchanged, int MappingsInserted, int MappingsUnchanged);

/// <summary>Bộ tuần tự hoá sinh sẵn cho tệp danh mục.</summary>
[JsonSourceGenerationOptions(ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(CatalogFile))]
public sealed partial class CatalogJsonContext : JsonSerializerContext;

/// <summary>
/// Phía ghi của danh mục hành chính. Danh mục có phiên bản (ràng buộc 2): chỉ thêm bản ghi mới và đóng
/// hiệu lực bản ghi cũ; không bao giờ sửa tên, mã, cấp, ranh giới của một bản ghi đã có (trigger
/// trg_admin_unit_versioned chặn thêm ở cơ sở dữ liệu).
/// </summary>
public sealed class AdminUnitCommands(ILandParcelDb db, ActorContext actor, ICatalogProvider catalogProvider, TimeProvider timeProvider)
{
    /// <summary>Thêm một dòng ánh xạ; ghi kiểm toán data_edit (QT-AM5).</summary>
    public async Task<AdminUnitMapping> CreateMappingAsync(CreateMappingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        actor.Require(Permissions.AdminUnitMappingUpdate);
        var units = await db.AdminUnits.AsNoTracking()
            .Where(u => u.Code == command.OldUnitCode || u.Code == command.NewUnitCode)
            .ToListAsync(cancellationToken);
        var newUnit = units.FirstOrDefault(u => u.Code == command.NewUnitCode);
        if (units.All(u => u.Code != command.OldUnitCode) || newUnit is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("old_unit_code", "unknown_admin_unit")]);
        }

        if (!newUnit.IsCurrent)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("new_unit_code", "not_a_current_admin_unit")]);
        }

        if (await db.AdminUnitMappings.AnyAsync(m => m.OldUnitCode == command.OldUnitCode && m.NewUnitCode == command.NewUnitCode, cancellationToken))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate);
        }

        var mapping = AdminUnitMapping.Create(command.OldUnitCode, command.NewUnitCode, command.EffectiveDate,
            command.IsAmbiguous, command.ResolutionHint, command.LegalBasis);
        db.AdminUnitMappings.Add(mapping);
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            SourceService = ServiceIdentity.Name,
            ActionCode = "admin_unit_mapping.create",
            ActionLabel = "Thêm dòng ánh xạ địa chỉ cũ sang đơn vị hành chính hiện hành",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "admin_unit_mapping",
            TargetId = mapping.Id,
            TargetLabel = mapping.OldUnitCode + "->" + mapping.NewUnitCode,
            AdminUnitCode = mapping.NewUnitCode,
            Details = new JsonObject
            {
                ["old_unit_code"] = mapping.OldUnitCode,
                ["new_unit_code"] = mapping.NewUnitCode,
                ["is_ambiguous"] = mapping.IsAmbiguous,
                ["effective_date"] = mapping.EffectiveDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            },
        }, actor.ToEventActor(), actor.RequestId, timeProvider.GetUtcNow());
        await db.Context.SaveChangesAsync(cancellationToken);
        catalogProvider.Invalidate();
        return mapping;
    }

    /// <summary>
    /// Tạo phiên bản mới của danh mục: thêm đơn vị mới, đóng hiệu lực các đơn vị tiền nhiệm và thêm dòng
    /// ánh xạ cũ sang mới. Không sửa bản ghi nào ngoài hai cột vòng đời của đơn vị tiền nhiệm.
    /// </summary>
    /// <param name="newUnit">Đơn vị mới.</param>
    /// <param name="predecessorCodes">Đơn vị tiền nhiệm (đang hiệu lực).</param>
    /// <param name="predecessorStatus">merged hoặc dissolved.</param>
    /// <param name="ambiguousPredecessors">Tiền nhiệm tách vào nhiều đơn vị mới (is_ambiguous).</param>
    /// <param name="cancellationToken">Huỷ.</param>
    public async Task<AdminUnit> CreateVersionAsync(
        CatalogUnitEntry newUnit,
        IReadOnlyList<string> predecessorCodes,
        AdminUnitStatus predecessorStatus,
        IReadOnlySet<string> ambiguousPredecessors,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(newUnit);
        ArgumentNullException.ThrowIfNull(predecessorCodes);
        ArgumentNullException.ThrowIfNull(ambiguousPredecessors);
        actor.Require(Permissions.ConfigAdminUnit);
        if (await db.AdminUnits.AnyAsync(u => u.Code == newUnit.Code, cancellationToken))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, "Mã đơn vị đã có; danh mục có phiên bản, tạo mã mới thay vì sửa.");
        }

        var predecessors = await db.AdminUnits.Where(u => predecessorCodes.Contains(u.Code)).ToListAsync(cancellationToken);
        if (predecessors.Count != predecessorCodes.Distinct(StringComparer.Ordinal).Count())
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("predecessor_codes", "unknown_admin_unit")]);
        }

        var unit = ToUnit(newUnit with { PreviousCode = predecessors.Count == 1 ? predecessors[0].Code : newUnit.PreviousCode });
        db.AdminUnits.Add(unit);
        foreach (var old in predecessors)
        {
            if (!ambiguousPredecessors.Contains(old.Code) && old.IsCurrent)
            {
                old.Close(unit.ValidFrom, predecessorStatus);
            }

            db.AdminUnitMappings.Add(AdminUnitMapping.Create(old.Code, unit.Code, unit.ValidFrom,
                ambiguousPredecessors.Contains(old.Code), legalBasis: unit.LegalBasis));
        }

        var record = new JsonObject
        {
            ["code"] = unit.Code,
            ["name"] = unit.Name,
            ["level"] = EnumText.Of(unit.Level),
            ["valid_from"] = unit.ValidFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["predecessor_codes"] = new JsonArray([.. predecessors.Select(p => (JsonNode)JsonValue.Create(p.Code))]),
            ["legal_basis"] = unit.LegalBasis,
        };
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            SourceService = ServiceIdentity.Name,
            ActionCode = "admin_unit.create_version",
            ActionLabel = "Tạo phiên bản mới của danh mục đơn vị hành chính",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "admin_unit",
            TargetLabel = unit.Code,
            AdminUnitCode = unit.Code,
            Details = record,
            // CẦN CHỐT: T1.6-ADMIN-UNIT-LEDGER — thay đổi danh mục hành chính có thuộc "sửa dữ liệu pháp lý"
            // phải ghi mốc ngay không. Mặc định ghi mốc (không bỏ được ghi mốc, ràng buộc 6).
            LedgerRecord = new LedgerRecord(LedgerRecordType.LegalDataChange, Guid.CreateVersion7(), "admin_unit", RecordHash.Of(record)),
        }, actor.ToEventActor(), actor.RequestId, timeProvider.GetUtcNow());

        await db.Context.SaveChangesAsync(cancellationToken);
        catalogProvider.Invalidate();
        return unit;
    }

    /// <summary>
    /// Nạp tệp danh mục: chỉ thêm đơn vị và dòng ánh xạ chưa có; đơn vị đã có mà khác nội dung thì từ chối
    /// cả tệp (không sửa, ràng buộc 2). Một bản ghi kiểm toán cho cả lô (QT-AM5).
    /// </summary>
    public async Task<CatalogImportResult> ImportAsync(CatalogFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (actor.Kind != ActorKind.System)
        {
            // Đơn vị hành chính là cấu hình hệ thống (config.admin_unit); bản đồ chuyển đổi nhập theo lô
            // cần admin_unit_mapping.import (docs/06).
            actor.Require(file.Units.Count > 0 ? Permissions.ConfigAdminUnit : Permissions.AdminUnitMappingImport);
            if (file.Units.Count > 0 && file.Mappings.Count > 0)
            {
                actor.Require(Permissions.AdminUnitMappingImport);
            }
        }

        var existing = await db.AdminUnits.AsNoTracking().ToDictionaryAsync(u => u.Code, StringComparer.Ordinal, cancellationToken);
        var inserted = 0;
        var unchanged = 0;
        // Thứ tự: đơn vị cha và tiền nhiệm trước (khoá ngoại parent_code, previous_code).
        foreach (var entry in OrderForInsert(file.Units))
        {
            var candidate = ToUnit(entry);
            if (existing.TryGetValue(entry.Code, out var current))
            {
                if (!SameContent(current, candidate))
                {
                    throw new GdddException(ErrorCodes.ConflictDuplicate,
                        $"Đơn vị {entry.Code} đã có với nội dung khác; danh mục có phiên bản, không sửa bản ghi đã có.");
                }

                unchanged++;
                continue;
            }

            db.AdminUnits.Add(candidate);
            existing[candidate.Code] = candidate;
            inserted++;
        }

        var mappingKeys = (await db.AdminUnitMappings.AsNoTracking().Select(m => new { m.OldUnitCode, m.NewUnitCode }).ToListAsync(cancellationToken))
            .Select(m => m.OldUnitCode + "\u001f" + m.NewUnitCode)
            .ToHashSet(StringComparer.Ordinal);
        var mappingsInserted = 0;
        var mappingsUnchanged = 0;
        foreach (var m in file.Mappings)
        {
            if (!mappingKeys.Add(m.OldUnitCode + "\u001f" + m.NewUnitCode))
            {
                mappingsUnchanged++;
                continue;
            }

            db.AdminUnitMappings.Add(AdminUnitMapping.Create(m.OldUnitCode, m.NewUnitCode, m.EffectiveDate, m.IsAmbiguous, m.ResolutionHint, m.LegalBasis));
            mappingsInserted++;
        }

        if (inserted + mappingsInserted > 0)
        {
            AuditRecorder.Record(db.Context, new AuditEntry
            {
                Category = AuditCategory.ConfigChange,
                SourceService = ServiceIdentity.Name,
                ActionCode = "admin_unit.import_catalog",
                ActionLabel = "Nạp danh mục đơn vị hành chính và bản đồ chuyển đổi địa chỉ",
                ActorRoleCode = actor.PrimaryRole,
                TargetType = "admin_unit",
                Details = new JsonObject
                {
                    ["units_inserted"] = inserted,
                    ["units_unchanged"] = unchanged,
                    ["mappings_inserted"] = mappingsInserted,
                    ["mappings_unchanged"] = mappingsUnchanged,
                    ["source_note"] = file.Note,
                },
            }, actor.ToEventActor(), actor.RequestId, timeProvider.GetUtcNow());
            await db.Context.SaveChangesAsync(cancellationToken);
            catalogProvider.Invalidate();
        }

        return new CatalogImportResult(inserted, unchanged, mappingsInserted, mappingsUnchanged);
    }

    /// <summary>Dựng thực thể từ dòng của tệp; cấp ngoài city, ward, commune bị từ chối (không có cấp huyện).</summary>
    public static AdminUnit ToUnit(CatalogUnitEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!EnumText.TryParse<AdminUnitLevel>(entry.Level, out var level))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, $"Cấp đơn vị '{entry.Level}' không hợp lệ: chỉ city, ward, commune.",
                details: [new ErrorDetail("level", "unknown_value")]);
        }

        var status = AdminUnitStatus.Active;
        if (entry.Status is not null && !EnumText.TryParse(entry.Status, out status))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("status", "unknown_value")]);
        }

        NetTopologySuite.Geometries.Point? centroid = null;
        if (entry.Centroid is { Length: 2 } c)
        {
            centroid = new NetTopologySuite.Geometries.Point(c[0], c[1]) { SRID = 4326 };
        }

        return AdminUnit.Create(entry.Code, entry.Name, level, entry.ValidFrom, entry.ParentCode, entry.ShortCode,
            entry.PreviousCode, entry.LegalBasis, entry.LegacyProvinceCode, status, entry.ValidTo, centroid);
    }

    private static bool SameContent(AdminUnit a, AdminUnit b) =>
        a.Name == b.Name && a.Level == b.Level && a.ParentCode == b.ParentCode && a.ShortCode == b.ShortCode
        && a.ValidFrom == b.ValidFrom && a.ValidTo == b.ValidTo && a.Status == b.Status && a.PreviousCode == b.PreviousCode;

    private static List<CatalogUnitEntry> OrderForInsert(IReadOnlyList<CatalogUnitEntry> units)
    {
        var byCode = units.ToDictionary(u => u.Code, StringComparer.Ordinal);
        var ordered = new List<CatalogUnitEntry>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        void Visit(CatalogUnitEntry u, int depth)
        {
            if (depth > LegacyAddressResolver.MaxDepth || !done.Add(u.Code))
            {
                return;
            }

            foreach (var dep in new[] { u.ParentCode, u.PreviousCode })
            {
                if (dep is not null && byCode.TryGetValue(dep, out var d))
                {
                    Visit(d, depth + 1);
                }
            }

            ordered.Add(u);
        }

        foreach (var u in units)
        {
            Visit(u, 0);
        }

        return ordered;
    }
}
