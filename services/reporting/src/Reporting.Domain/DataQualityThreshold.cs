using Gddd.Errors;

namespace Gddd.Reporting.Domain;

/// <summary>
/// Ngưỡng gắn cờ lệch dữ liệu giữa bản sao của sàn và VNPT iLIS (bảng <c>reporting.data_quality_threshold</c>,
/// docs/03 mục 10.23, docs/04 mục 3.23). Đổi ngưỡng không đánh giá lại bản ghi lệch đã mở: ngưỡng áp cho lần đối chiếu
/// sau, nên mỗi lần đổi đặt lại <see cref="EffectiveFrom"/> (QT-DQ5).
/// </summary>
public sealed class DataQualityThreshold
{
    private DataQualityThreshold()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    /// <summary>code (khoá chính).</summary>
    public string Code { get; private set; }

    /// <summary>name.</summary>
    public string Name { get; private set; }

    /// <summary>value_type.</summary>
    public DataQualityValueType ValueType { get; private set; }

    /// <summary>value (numeric(14,4)).</summary>
    public decimal Value { get; private set; }

    /// <summary>min_value.</summary>
    public decimal? MinValue { get; private set; }

    /// <summary>max_value.</summary>
    public decimal? MaxValue { get; private set; }

    /// <summary>severity.</summary>
    public DataQualitySeverity Severity { get; private set; }

    /// <summary>flag_error_code.</summary>
    public SyncErrorCode FlagErrorCode { get; private set; }

    /// <summary>blocks_transaction (QT-DQ4).</summary>
    public bool BlocksTransaction { get; private set; }

    /// <summary>is_active.</summary>
    public bool IsActive { get; private set; }

    /// <summary>basis_note.</summary>
    public string? BasisNote { get; private set; }

    /// <summary>effective_from.</summary>
    public DateTimeOffset EffectiveFrom { get; private set; }

    /// <summary>updated_by.</summary>
    public Guid? UpdatedBy { get; private set; }

    /// <summary>created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>updated_at.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>version.</summary>
    public int Version { get; private set; }

    /// <summary>Tạo ngưỡng (kiểm thử; dữ liệu thật nạp ở migration).</summary>
    public static DataQualityThreshold Create(string code, string name, DataQualityValueType type, decimal value, decimal? min, decimal? max, SyncErrorCode flag, DateTimeOffset now) => new()
    {
        Code = code,
        Name = name,
        ValueType = type,
        Value = value,
        MinValue = min,
        MaxValue = max,
        Severity = DataQualitySeverity.Medium,
        FlagErrorCode = flag,
        BlocksTransaction = true,
        IsActive = true,
        EffectiveFrom = now,
        CreatedAt = now,
        UpdatedAt = now,
        Version = 1,
    };

    /// <summary>
    /// Đặt giá trị ngưỡng mới. Kiểm theo <c>chk_dqt_bounds</c> (min_value, max_value là giới hạn cho phép đặt) và kiểu
    /// giá trị (integer không có phần lẻ, percent từ 0 đến 100). Không đổi được mã lỗi gắn cờ và giới hạn: hai thứ đó
    /// thuộc migration (đề xuất của service).
    /// </summary>
    public void Update(decimal value, DataQualitySeverity? severity, bool? blocksTransaction, bool? isActive, string? basisNote, Guid officerId, DateTimeOffset now)
    {
        var errors = new List<ErrorDetail>();
        if ((MinValue is { } min && value < min) || (MaxValue is { } max && value > max))
        {
            errors.Add(new ErrorDetail("value", "out_of_range"));
        }

        if (ValueType == DataQualityValueType.Integer && decimal.Truncate(value) != value)
        {
            errors.Add(new ErrorDetail("value", "must_be_integer"));
        }

        if (ValueType == DataQualityValueType.Percent && value is < 0 or > 100)
        {
            errors.Add(new ErrorDetail("value", "out_of_range"));
        }

        if (decimal.Round(value, 4) != value || Math.Abs(value) >= 10_000_000_000m)
        {
            errors.Add(new ErrorDetail("value", "invalid_precision"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        Value = value;
        Severity = severity ?? Severity;
        BlocksTransaction = blocksTransaction ?? BlocksTransaction;
        IsActive = isActive ?? IsActive;
        BasisNote = basisNote is null ? BasisNote : (string.IsNullOrWhiteSpace(basisNote) ? null : basisNote.Trim());
        UpdatedBy = officerId;
        EffectiveFrom = now;
        Version++;
    }
}
