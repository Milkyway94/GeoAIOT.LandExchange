using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Time;
using Transaction.Domain;
using Transaction.Application.Files;

namespace Transaction.Application;

/// <summary>Hằng số và cột của kết xuất case_list (CaseExportService.ExportCaseList, docs/04 QT-RP9).</summary>
public static class CaseListExportRules
{
    /// <summary>Định dạng duy nhất của tệp case_list.</summary>
    public const string XlsxFormat = "xlsx";

    /// <summary>Số bản ghi tối đa một yêu cầu.</summary>
    public const int MaxRows = 5000;

    /// <summary>Tên tệp trả về.</summary>
    public const string FileName = "danh-sach-ho-so.xlsx";

    /// <summary>Kiểu nội dung XLSX.</summary>
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Tên trang tính.</summary>
    public const string SheetName = "DanhSachHoSo";

    /// <summary>Tên cột của tệp XLSX theo docs/04 QT-RP9.</summary>
    public static IReadOnlyList<string> Columns { get; } =
    [
        "Mã hồ sơ", "Hình thức", "Trạng thái", "Bước", "Mã thửa", "Phường/xã", "Giá khai (đồng)", "Lệch giá (%)",
        "Cờ rủi ro", "Cán bộ xử lý", "Các bên", "Gửi lúc", "Hạn bước hiện tại", "Quá hạn", "Số ngày quá hạn", "Phiên bản",
    ];
}

/// <summary>Một dòng dữ liệu của kết xuất case_list.</summary>
public sealed record CaseListExportRow(
    string CaseCode,
    string CaseType,
    string State,
    int StepNo,
    string ParcelCode,
    string AdminUnitCode,
    long? DeclaredPriceVnd,
    decimal? PriceDeviationPct,
    string RiskFlags,
    string AssignedOfficer,
    string Parties,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? CurrentStepDueAt,
    bool SlaBreached,
    int? SlaBreachDays,
    int Version);

/// <summary>Kết quả một lời gọi ExportCaseList (tệp rỗng khi count_only).</summary>
public sealed record CaseListExportOutcome(byte[] File, string FileName, string ContentType, int RowCount);

/// <summary>Đọc và kiểm bộ lọc case_list (cùng khoá của GET /admin/cases, docs/04 QT-RP9).</summary>
public static class CaseListExportFilters
{
    /// <summary>Các khoá bộ lọc được phép.</summary>
    public static IReadOnlySet<string> AllowedKeys { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "case_code", "state", "step_no", "case_type", "admin_unit_code", "officer_id", "sla_breached",
        "has_risk_flag", "submitted_from", "submitted_to", "value_min", "value_max", "q", "sort",
    };

    /// <summary>Đọc filters_json thành bộ lọc; khoá lạ VALIDATION_UNKNOWN_FILTER, giá trị sai VALIDATION_FAILED.</summary>
    public static OfficerCaseFilter Parse(string? filtersJson)
    {
        if (string.IsNullOrWhiteSpace(filtersJson))
        {
            return new OfficerCaseFilter();
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(filtersJson);
        }
        catch (JsonException)
        {
            throw Errors.Validation("filters", "invalid_value");
        }

        if (root is null)
        {
            return new OfficerCaseFilter();
        }

        if (root is not JsonObject obj)
        {
            throw Errors.Validation("filters", "invalid_value");
        }

        foreach (var (key, _) in obj)
        {
            if (!AllowedKeys.Contains(key))
            {
                throw new GdddException(ErrorCodes.ValidationUnknownFilter, details: [Errors.Detail("filters." + key, "unknown_filter")]);
            }
        }

        var (officerId, unassigned) = OfficerId(obj);
        var sort = StringValue(obj, "sort");
        if (sort is { Length: > 0 } && !CaseQueries.IsAllowedSort(sort))
        {
            throw Invalid("sort");
        }

        return new OfficerCaseFilter
        {
            States = EnumList<CaseState>(obj, "state"),
            Steps = [.. StringList(obj, "step_no").Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v is >= 1 and <= 8
                ? v
                : throw Invalid("step_no"))],
            CaseTypes = EnumList<CaseType>(obj, "case_type"),
            AdminUnitCodes = StringList(obj, "admin_unit_code"),
            OfficerId = officerId,
            Unassigned = unassigned,
            SlaBreached = BoolValue(obj, "sla_breached"),
            RiskFlags = EnumList<RiskFlagCode>(obj, "has_risk_flag"),
            SubmittedFrom = DateValue(obj, "submitted_from") is { } from ? StartOfDay(from) : null,
            SubmittedTo = DateValue(obj, "submitted_to") is { } to ? StartOfDay(to.AddDays(1)) : null,
            ValueMin = LongValue(obj, "value_min"),
            ValueMax = LongValue(obj, "value_max"),
            Q = StringValue(obj, "q") is { Length: > 0 } q ? q : null,
            CaseCode = StringValue(obj, "case_code") is { Length: > 0 } caseCode ? caseCode : null,
            Sort = sort is { Length: > 0 } ? sort : null,
        };
    }

    private static (Guid? OfficerId, bool Unassigned) OfficerId(JsonObject obj)
    {
        var text = StringValue(obj, "officer_id");
        if (string.IsNullOrEmpty(text))
        {
            return (null, false);
        }

        if (string.Equals(text, "unassigned", StringComparison.Ordinal))
        {
            return (null, true);
        }

        return Guid.TryParse(text, out var id) ? (id, false) : throw Invalid("officer_id");
    }

    private static List<TEnum> EnumList<TEnum>(JsonObject obj, string key)
        where TEnum : struct, Enum =>
        [.. StringList(obj, key).Select(s => EnumText.TryParse<TEnum>(s, out var value) ? value : throw Invalid(key))];

    private static List<string> StringList(JsonObject obj, string key)
    {
        var node = obj[key];
        if (node is null)
        {
            return [];
        }

        if (node is JsonArray array)
        {
            var result = new List<string>();
            foreach (var item in array)
            {
                if (item is not JsonValue value || ValueText(value) is not { } text)
                {
                    throw Invalid(key);
                }

                AddParts(result, text);
            }

            return result;
        }

        if (node is JsonValue scalar && ValueText(scalar) is { } single)
        {
            var result = new List<string>();
            AddParts(result, single);
            return result;
        }

        throw Invalid(key);
    }

    private static void AddParts(List<string> result, string text)
    {
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result.Add(part);
        }
    }

    private static string? ValueText(JsonValue value)
    {
        if (value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return value.TryGetValue<long>(out var number) ? number.ToString(CultureInfo.InvariantCulture) : null;
    }

    private static string? StringValue(JsonObject obj, string key)
    {
        var node = obj[key];
        if (node is null)
        {
            return null;
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : throw Invalid(key);
    }

    private static bool? BoolValue(JsonObject obj, string key)
    {
        var node = obj[key];
        if (node is null)
        {
            return null;
        }

        if (node is not JsonValue value)
        {
            throw Invalid(key);
        }

        if (value.TryGetValue<bool>(out var flag))
        {
            return flag;
        }

        return value.TryGetValue<string>(out var text) && bool.TryParse(text, out flag) ? flag : throw Invalid(key);
    }

    private static long? LongValue(JsonObject obj, string key)
    {
        var node = obj[key];
        if (node is null)
        {
            return null;
        }

        if (node is not JsonValue value)
        {
            throw Invalid(key);
        }

        if (value.TryGetValue<long>(out var number))
        {
            return number >= 0 ? number : throw Invalid(key);
        }

        return value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number >= 0
            ? number
            : throw Invalid(key);
    }

    private static DateOnly? DateValue(JsonObject obj, string key)
    {
        var text = StringValue(obj, key);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : throw Invalid(key);
    }

    private static DateTimeOffset StartOfDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, VietnamTime.Zone.GetUtcOffset(local));
    }

    private static GdddException Invalid(string key) => Errors.Validation("filters." + key, "invalid_value");
}

/// <summary>Nhãn hiển thị tiếng Việt cho tệp case_list (đồng bộ với giao diện quản trị).</summary>
internal static class CaseListExportText
{
    public static string CaseTypeLabel(CaseType type) => type switch
    {
        CaseType.Transfer => "Chuyển nhượng",
        CaseType.Gift => "Tặng cho",
        CaseType.Mortgage => "Thế chấp",
        CaseType.Inheritance => "Thừa kế",
        CaseType.Lease => "Cho thuê",
        _ => EnumText.Of(type),
    };

    public static string StateLabel(CaseState state, CaseType type)
    {
        if (state == CaseState.Published && type != CaseType.Transfer)
        {
            return "Đã duyệt, chờ công chứng";
        }

        return state switch
        {
            CaseState.Draft => "Nháp",
            CaseState.Submitted => "Đã gửi, chờ tiếp nhận",
            CaseState.Received => "Đã tiếp nhận",
            CaseState.Verifying => "Đang xác thực pháp lý",
            CaseState.PendingLeaderApproval => "Chờ lãnh đạo duyệt",
            CaseState.Published => "Đang công bố tin",
            CaseState.DepositHeld => "Đã đặt cọc",
            CaseState.ContractSigning => "Đang công chứng",
            CaseState.Registering => "Đang đăng bộ, sang tên",
            CaseState.Completed => "Hoàn tất",
            CaseState.AwaitingSupplement => "Chờ bổ sung",
            CaseState.Suspended => "Tạm dừng",
            CaseState.Rejected => "Bị từ chối",
            CaseState.Returned => "Bị trả lại",
            CaseState.Cancelled => "Đã thu hồi",
            _ => EnumText.Of(state),
        };
    }

    public static string Parties(IEnumerable<CaseParty> parties)
    {
        ArgumentNullException.ThrowIfNull(parties);
        return string.Join("; ", parties.Select(p => p.NationalIdMasked is { Length: > 0 } masked
            ? $"{p.FullName} ({EnumText.Of(p.Role)}: {masked})"
            : $"{p.FullName} ({EnumText.Of(p.Role)})"));
    }
}

/// <summary>Dựng kết quả CaseExportService.ExportCaseList từ CaseQueries trong phạm vi cán bộ yêu cầu.</summary>
public sealed class CaseListExportService(CaseQueries queries)
{
    /// <summary>Kiểm bộ lọc và trả số bản ghi hoặc dựng tệp XLSX.</summary>
    public async Task<CaseListExportOutcome> ExportAsync(
        OfficerCaseFilter filter, IReadOnlySet<string>? allowedUnits, bool countOnly, CancellationToken cancellationToken)
    {
        var (total, rows) = await queries.OfficerExportAsync(filter, allowedUnits, countOnly, cancellationToken);
        if (countOnly)
        {
            return new CaseListExportOutcome([], CaseListExportRules.FileName, CaseListExportRules.ContentType, total);
        }

        var table = new TabularData(CaseListExportRules.Columns);
        foreach (var row in rows)
        {
            table.Add(
            [
                row.CaseCode,
                row.CaseType,
                row.State,
                row.StepNo.ToString(CultureInfo.InvariantCulture),
                row.ParcelCode,
                row.AdminUnitCode,
                row.DeclaredPriceVnd?.ToString(CultureInfo.InvariantCulture),
                row.PriceDeviationPct?.ToString(CultureInfo.InvariantCulture),
                row.RiskFlags,
                row.AssignedOfficer,
                row.Parties,
                row.SubmittedAt is { } submitted ? VietnamTime.ToDisplayRfc3339(submitted) : string.Empty,
                row.CurrentStepDueAt is { } due ? VietnamTime.ToDisplayRfc3339(due) : string.Empty,
                row.SlaBreached ? "Có" : "Không",
                row.SlaBreachDays?.ToString(CultureInfo.InvariantCulture),
                row.Version.ToString(CultureInfo.InvariantCulture),
            ]);
        }

        var file = CaseListXlsx.Write(table, CaseListExportRules.SheetName);
        return new CaseListExportOutcome(file, CaseListExportRules.FileName, CaseListExportRules.ContentType, total);
    }
}
