using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Transaction.Domain;

/// <summary>Một lỗi kiểm giá trị cấu hình: trường và mã vấn đề (details[] của VALIDATION_FAILED).</summary>
/// <param name="Field">Tên trường, ví dụ value hoặc value[2].</param>
/// <param name="Issue">Mã vấn đề snake_case.</param>
public sealed record SettingIssue(string Field, string Issue);

/// <summary>
/// Kiểm giá trị một khoá system_setting trước khi ghi (docs/04 QT-S1, QT-S2, QT-S2a, QT-S2b). Thuần, không đọc CSDL: kiểm
/// theo value_type, min_value, max_value và miền giá trị của khoá biết trước. Tầng cơ sở dữ liệu vẫn chặn lần nữa
/// (chk_setting_value_matches_type, chk_setting_ledger_*, trigger guard_system_setting).
/// Không có khoá nào tắt được việc ghi mốc (ràng buộc 6): anchor_immediate chỉ thêm được loại.
/// </summary>
public static class SettingRules
{
    /// <summary>
    /// Thời điểm ghi (created_at) của dòng system_setting_history mới (task T4.23). Thứ tự của lịch sử và "đề nghị đang chờ"
    /// (transaction V012: dòng proposed mới nhất theo created_at) phải là thứ tự ghi của khoá, nhưng đồng hồ treo tường có thể
    /// lùi giữa hai lần ghi (đồng bộ NTP bước lùi). Lấy giờ hiện tại làm tròn xuống micro giây (độ chính xác timestamptz),
    /// và nếu không sau dòng mới nhất của khoá thì lấy dòng đó cộng một micro giây: created_at tăng ngặt theo khoá, không
    /// trùng nhau nên không phụ thuộc khoá phụ id.
    /// </summary>
    /// <param name="now">Giờ hiện tại của TimeProvider.</param>
    /// <param name="latestOfKey">created_at của dòng mới nhất cùng khoá; null nếu khoá chưa có lịch sử.</param>
    public static DateTimeOffset NextHistoryTime(DateTimeOffset now, DateTimeOffset? latestOfKey)
    {
        var at = TruncateToMicroseconds(now.ToUniversalTime());
        if (latestOfKey is not { } latest)
        {
            return at;
        }

        var floor = TruncateToMicroseconds(latest.ToUniversalTime()).AddTicks(TicksPerMicrosecond);
        return at >= floor ? at : floor;
    }

    private const long TicksPerMicrosecond = TimeSpan.TicksPerMillisecond / 1000;

    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        value.AddTicks(-(value.Ticks % TicksPerMicrosecond));

    /// <summary>Khoá chọn lớp sổ cái primary.</summary>
    public const string LedgerPrimaryKey = "ledger_primary_network";

    /// <summary>Khoá chọn lớp ghi kép.</summary>
    public const string LedgerSecondaryKey = "ledger_secondary_network";

    /// <summary>Khoá loại bản ghi ghi mốc ngay.</summary>
    public const string AnchorImmediateKey = "anchor_immediate";

    /// <summary>Giá trị "không ghi kép" của ledger_secondary_network.</summary>
    public const string NoSecondary = "none";

    /// <summary>Lớp sổ cái chưa kết nối ở Pha 1–2 (QT-S2c).</summary>
    public const string NdaChain = "ndachain";

    /// <summary>Ba giá trị enum anchor_network (db/blockchain V001).</summary>
    public static readonly IReadOnlyList<string> AnchorNetworks = ["local_hash_chain", "besu", NdaChain];

    /// <summary>Enum ledger_record_type (db/blockchain V006–V008, mười ba giá trị): phần tử hợp lệ của anchor_immediate.</summary>
    public static readonly IReadOnlySet<string> LedgerRecordTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "case_approval", "case_rejection", "case_step_change", "legal_data_change", "restriction_add", "restriction_remove",
        "sync_error_resolution", "retention_destruction", "periodic_report_finalize", "privacy_request_decision",
        "retention_legal_hold", "setting_change", "complaint_response",
    };

    /// <summary>Bảy value_type (chk_setting_value_type).</summary>
    public static readonly IReadOnlySet<string> ValueTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "integer", "decimal", "boolean", "string", "array", "object", "enum",
    };

    /// <summary>
    /// Mã quyền sửa theo group_code (docs/06 mục 2.5, QT-S2d). sla, control_threshold: config.business_rule; automation:
    /// config.automation (gồm hai khoá lớp sổ cái); admin_catalog: config.admin_unit; land_price: config.land_price;
    /// template: config.template.
    /// CẦN CHỐT: T4.5-SETTING-GROUP-PERMISSION — docs/06 chưa gán mã cho nhóm notification và security; đề xuất của
    /// hiện thực: notification theo config.template (mẫu thông báo là văn bản), security theo config.business_rule.
    /// </summary>
    public static string? PermissionFor(string groupCode) => groupCode switch
    {
        "sla" or "control_threshold" => "config.business_rule",
        "automation" => "config.automation",
        "admin_catalog" => "config.admin_unit",
        "land_price" => "config.land_price",
        "template" or "notification" => "config.template",
        "security" => "config.business_rule",
        _ => null,
    };

    /// <summary>Mọi mã quyền config.* có thể sửa một nhóm (dùng cho quyền đọc).</summary>
    public static readonly IReadOnlyList<string> ConfigPermissions =
        ["config.business_rule", "config.automation", "config.admin_unit", "config.land_price", "config.template", "config.integration"];

    /// <summary>Miền giá trị của khoá value_type = enum; khoá enum không biết trước thì null (không nhận giá trị nào).</summary>
    public static IReadOnlyList<string>? EnumDomain(string key) => key switch
    {
        LedgerPrimaryKey => AnchorNetworks,
        LedgerSecondaryKey => [NoSecondary, .. AnchorNetworks],
        _ => null,
    };

    /// <summary>
    /// Kiểm giá trị mới của <paramref name="setting"/>. <paramref name="mandatoryImmediate"/> là tập bắt buộc ghi mốc tức
    /// thời (Gddd.Outbox.AuditRecorder.MandatoryImmediateTypes) mà anchor_immediate phải chứa đủ. Trả danh sách lỗi; rỗng
    /// là hợp lệ.
    /// </summary>
    public static IReadOnlyList<SettingIssue> Validate(SystemSetting setting, JsonNode? value, IReadOnlySet<string> mandatoryImmediate)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(mandatoryImmediate);
        if (value is null)
        {
            return [new SettingIssue("value", "required")];
        }

        var kind = value.GetValueKind();
        var issues = new List<SettingIssue>();
        switch (setting.ValueType)
        {
            case "integer":
                if (kind != JsonValueKind.Number || !value.AsValue().TryGetValue<decimal>(out var i) || i != decimal.Truncate(i))
                {
                    issues.Add(new SettingIssue("value", "must_be_integer"));
                }
                else
                {
                    CheckRange(setting, i, issues);
                }

                break;
            case "decimal":
                if (kind != JsonValueKind.Number || !value.AsValue().TryGetValue<decimal>(out var d))
                {
                    issues.Add(new SettingIssue("value", "must_be_number"));
                }
                else
                {
                    CheckRange(setting, d, issues);
                }

                break;
            case "boolean":
                if (kind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    issues.Add(new SettingIssue("value", "must_be_boolean"));
                }

                break;
            case "string":
                if (kind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetValue<string>()))
                {
                    issues.Add(new SettingIssue("value", "must_be_string"));
                }

                break;
            case "enum":
                if (kind != JsonValueKind.String)
                {
                    issues.Add(new SettingIssue("value", "must_be_string"));
                }
                else if (EnumDomain(setting.Key) is not { } domain || !domain.Contains(value.GetValue<string>(), StringComparer.Ordinal))
                {
                    issues.Add(new SettingIssue("value", "not_in_domain"));
                }

                break;
            case "array":
                if (kind != JsonValueKind.Array)
                {
                    issues.Add(new SettingIssue("value", "must_be_array"));
                }
                else
                {
                    ValidateArray(setting.Key, value.AsArray(), mandatoryImmediate, issues);
                }

                break;
            case "object":
                if (kind != JsonValueKind.Object)
                {
                    issues.Add(new SettingIssue("value", "must_be_object"));
                }
                else
                {
                    ValidateObject(setting.Key, value.AsObject(), issues);
                }

                break;
            default:
                issues.Add(new SettingIssue("value_type", "unsupported"));
                break;
        }

        return issues;
    }

    /// <summary>So hai giá trị JSON theo nghĩa (bỏ qua khoảng trắng và thứ tự khoá).</summary>
    public static bool SameValue(string storedJson, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(storedJson);
        try
        {
            return JsonNode.DeepEquals(JsonNode.Parse(storedJson), value);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void CheckRange(SystemSetting setting, decimal value, List<SettingIssue> issues)
    {
        if (setting.MinValue is { } min && value < min)
        {
            issues.Add(new SettingIssue("value", "below_min"));
        }

        if (setting.MaxValue is { } max && value > max)
        {
            issues.Add(new SettingIssue("value", "above_max"));
        }
    }

    private static void ValidateArray(string key, JsonArray array, IReadOnlySet<string> mandatoryImmediate, List<SettingIssue> issues)
    {
        switch (key)
        {
            case AnchorImmediateKey:
                {
                    var items = Strings(array, issues);
                    if (items is null)
                    {
                        return;
                    }

                    for (var n = 0; n < items.Count; n++)
                    {
                        if (!LedgerRecordTypes.Contains(items[n]))
                        {
                            issues.Add(new SettingIssue(Index(n), "not_in_domain"));
                        }
                    }

                    // QT-S2: chỉ thêm loại, không bớt tập bắt buộc ghi mốc tức thời.
                    if (!mandatoryImmediate.All(items.Contains))
                    {
                        issues.Add(new SettingIssue("value", "mandatory_immediate_removed"));
                    }

                    break;
                }

            case "article55_enabled_conditions":
                {
                    var items = Strings(array, issues);
                    for (var n = 0; n < (items?.Count ?? 0); n++)
                    {
                        if (!EnumText.TryParse<VerificationConditionCode>(items![n], out _))
                        {
                            issues.Add(new SettingIssue(Index(n), "not_in_domain"));
                        }
                    }

                    break;
                }

            case "officer_ip_allowlist":
                {
                    var items = Strings(array, issues);
                    for (var n = 0; n < (items?.Count ?? 0); n++)
                    {
                        if (!IPNetwork.TryParse(items![n], out _))
                        {
                            issues.Add(new SettingIssue(Index(n), "invalid_cidr"));
                        }
                    }

                    break;
                }

            default:
                break;
        }
    }

    private static void ValidateObject(string key, JsonObject value, List<SettingIssue> issues)
    {
        switch (key)
        {
            case "working_calendar":
                if (value["weekend"] is not JsonArray weekend
                    || weekend.Any(n => n is not JsonValue v || !v.TryGetValue<int>(out var day) || day is < 1 or > 7))
                {
                    issues.Add(new SettingIssue("value.weekend", "invalid"));
                }

                if (value["holidays"] is not JsonArray holidays
                    || holidays.Any(n => n is not JsonValue v || !v.TryGetValue<string>(out var s)
                        || !DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                {
                    issues.Add(new SettingIssue("value.holidays", "invalid"));
                }

                break;
            case "fee_schedule_hdnd":
                // Mức phí null là chưa có nghị quyết (CC-51), không tự đặt số; có thì là số nguyên đồng không âm.
                foreach (var (name, node) in value)
                {
                    if (!name.EndsWith("_vnd", StringComparison.Ordinal) || node is null)
                    {
                        continue;
                    }

                    if (node is not JsonValue v || !v.TryGetValue<decimal>(out var amount) || amount < 0 || amount != decimal.Truncate(amount))
                    {
                        issues.Add(new SettingIssue("value." + name, "invalid_amount"));
                    }
                }

                break;
            default:
                break;
        }
    }

    private static List<string>? Strings(JsonArray array, List<SettingIssue> issues)
    {
        var result = new List<string>(array.Count);
        for (var n = 0; n < array.Count; n++)
        {
            if (array[n] is not JsonValue v || !v.TryGetValue<string>(out var s))
            {
                issues.Add(new SettingIssue(Index(n), "must_be_string"));
                return null;
            }

            result.Add(s);
        }

        return result;
    }

    private static string Index(int n) => string.Create(CultureInfo.InvariantCulture, $"value[{n}]");
}
