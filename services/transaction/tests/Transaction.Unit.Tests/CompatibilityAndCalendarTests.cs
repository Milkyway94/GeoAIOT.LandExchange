using System.Text.RegularExpressions;
using Gddd.Errors;
using Gddd.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Transaction.Domain;
using Transaction.Infrastructure.Persistence;

namespace Transaction.Unit.Tests;

/// <summary>Ma trận tương thích 25 cặp (ADR-001) đọc từ đúng dữ liệu nạp trong db/shared.</summary>
public sealed partial class CompatibilityMatrixTests
{
    private static readonly IReadOnlyList<CompatibilityRule> Rules = LoadFromMigration();

    private static List<CompatibilityRule> LoadFromMigration()
    {
        var sql = File.ReadAllText(Path.Combine(RepoPaths.Db, "shared", "migrations", "V001__init.sql"));
        return [.. Row().Matches(sql).Select(m => new CompatibilityRule(
            EnumText.TryParse<CaseType>(m.Groups[1].Value, out var a) ? a : throw new InvalidOperationException(m.Value),
            EnumText.TryParse<CaseType>(m.Groups[2].Value, out var b) ? b : throw new InvalidOperationException(m.Value),
            m.Groups[3].Value == "true",
            m.Groups[4].Value == "true",
            "giả lập"))];
    }

    [GeneratedRegex(@"\('(transfer|gift|inheritance|mortgage|lease)', '(transfer|gift|inheritance|mortgage|lease)', (true|false), (true|false),")]
    private static partial Regex Row();

    [Fact]
    public void Migration_Has25SymmetricPairs()
    {
        var (loaded, symmetric) = CompatibilityMatrix.Inspect([.. Rules]);
        Assert.Equal(CompatibilityMatrix.PairCount, loaded);
        Assert.True(symmetric);
    }

    [Fact]
    public void OnlyMortgageLeaseAndLeaseLease_AreCompatible_WithDisjointArea()
    {
        var compatible = Rules.Where(r => r.IsCompatible).Select(r => (r.TypeA, r.TypeB)).ToHashSet();
        Assert.Equal(
            new HashSet<(CaseType, CaseType)> { (CaseType.Mortgage, CaseType.Lease), (CaseType.Lease, CaseType.Mortgage), (CaseType.Lease, CaseType.Lease) },
            compatible);
        Assert.All(Rules.Where(r => r.IsCompatible), r => Assert.True(r.RequiresDisjointArea));
    }

    [Fact]
    public void EmptyParcel_AllFiveAllowed()
    {
        var r = CompatibilityMatrix.Evaluate([.. Rules], [], 100m);
        Assert.Equal(5, r.Count);
        Assert.All(r, a => Assert.True(a.Allowed));
    }

    [Fact]
    public void OpenTransfer_BlocksEverything()
    {
        var r = CompatibilityMatrix.Evaluate([.. Rules], [new OpenCaseRef("CT-TA-012-001", CaseType.Transfer, CaseState.Verifying, false, null)], 100m);
        Assert.All(r, a =>
        {
            Assert.False(a.Allowed);
            Assert.Equal("CT-TA-012-001", a.BlockingCaseCode);
        });
    }

    [Fact]
    public void PartialMortgage_AllowsPartialLease_WithinRemainingArea()
    {
        var open = new OpenCaseRef("CT-TA-012-002", CaseType.Mortgage, CaseState.Published, true, 60m);
        var r = CompatibilityMatrix.Evaluate([.. Rules], [open], 100m);
        var lease = r.Single(a => a.CaseType == CaseType.Lease);
        Assert.True(lease.Allowed);
        Assert.True(lease.RequiresPartial);
        Assert.Equal(40m, lease.MaxPartialAreaM2);
        Assert.False(r.Single(a => a.CaseType == CaseType.Transfer).Allowed);
        Assert.False(r.Single(a => a.CaseType == CaseType.Mortgage).Allowed);
    }

    [Fact]
    public void WholeParcelMortgage_BlocksLease()
    {
        var open = new OpenCaseRef("CT-TA-012-003", CaseType.Mortgage, CaseState.Published, false, null);
        Assert.False(CompatibilityMatrix.Evaluate([.. Rules], [open], 100m).Single(a => a.CaseType == CaseType.Lease).Allowed);
    }

    [Fact]
    public void MissingPair_ReportsNotLoaded()
    {
        var partial = Rules.Where(r => r.TypeA != CaseType.Lease).ToList();
        var open = new OpenCaseRef("CT-TA-012-004", CaseType.Mortgage, CaseState.Published, true, 10m);
        var lease = CompatibilityMatrix.Evaluate(partial, [open], 100m).Single(a => a.CaseType == CaseType.Lease);
        Assert.False(lease.Allowed);
    }
}

/// <summary>Lịch làm việc và hạn xử lý.</summary>
public sealed class WorkingCalendarTests
{
    private static readonly TimeZoneInfo Zone = Gddd.Time.VietnamTime.Zone;

    [Fact]
    public void Parse_SystemSettingShape()
    {
        var c = WorkingCalendar.Parse("{\"weekend\":[6,7],\"holidays\":[\"2027-01-01\"]}");
        Assert.False(c.IsWorkingDay(new DateOnly(2027, 1, 1)));
        Assert.False(c.IsWorkingDay(new DateOnly(2026, 12, 12)));
        Assert.True(c.IsWorkingDay(new DateOnly(2026, 12, 14)));
    }

    [Fact]
    public void AddWorkingDays_SkipsWeekend()
    {
        // Thứ Sáu 11/12/2026 + 1 ngày làm việc = Thứ Hai 14/12/2026.
        Assert.Equal(new DateOnly(2026, 12, 14), WorkingCalendar.Default.AddWorkingDays(new DateOnly(2026, 12, 11), 1));
        Assert.Equal(3, WorkingCalendar.Default.WorkingDaysBetween(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 16)));
    }

    [Fact]
    public void DueAt_EndOfWorkingDay_VietnamTime()
    {
        var entered = new DateTimeOffset(2026, 12, 11, 2, 0, 0, TimeSpan.Zero); // 09:00 giờ Việt Nam, thứ Sáu
        var due = WorkingCalendar.Default.DueAt(entered, 3, new TimeOnly(17, 0), Zone);
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 17, 0, 0, TimeSpan.FromHours(7)), due);
    }
}

/// <summary>Mã hồ sơ đúng chk_case_code_format.</summary>
public sealed class CaseCodeTests
{
    [Theory]
    [InlineData("CT", "NK", "25", 148, "CT-NK-025-148")]
    [InlineData("CT", "TA", "7", 1, "CT-TA-007-001")]
    [InlineData("CT", "TA", "7", 1000, "CT-TA-007-1000")]
    public void Format(string prefix, string unit, string sheet, int seq, string expected)
    {
        var code = CaseCode.Format(prefix, unit, sheet, seq);
        Assert.Equal(expected, code);
        Assert.True(CaseCode.IsValid(code));
    }

    [Theory]
    [InlineData("ct", "NK", "25")]
    [InlineData("CT", "N", "25")]
    [InlineData("CT", "NK", "1000")]
    [InlineData("CT", "NK", "12a")]
    public void Format_RejectsBadParts(string prefix, string unit, string sheet) =>
        Assert.ThrowsAny<ArgumentException>(() => CaseCode.Format(prefix, unit, sheet, 1));
}

/// <summary>
/// Lỗi trigger và ràng buộc của db/ đi qua bộ ánh xạ dùng chung Gddd.Errors.DatabaseConstraintErrors (docs/04 mục 1.5,
/// QT-ER1, QT-ER3); các test giữ các thông điệp nguyên văn của migration transaction.
/// </summary>
public sealed class DatabaseConstraintErrorsTests
{
    private static GdddException Translate(string sqlState, string message, string? constraint = null)
    {
        var pg = new PostgresException(message, "ERROR", "ERROR", sqlState, constraintName: constraint);
        Assert.True(DatabaseConstraintErrors.TryTranslate(new DbUpdateException("save", pg), out var error));
        return error;
    }

    [Theory]
    [InlineData("Chua nap ma tran tuong thich cho cap hinh thuc transfer va lease", ErrorCodes.CompatibilityMatrixNotLoaded)]
    [InlineData("Thua dat dang co ho so CT-TA-012-001 hinh thuc transfer, khong mo duoc ho so hinh thuc gift: x", ErrorCodes.CaseTypeIncompatible)]
    [InlineData("Hai ho so cung ton tai tren thua dat nay phai la ho so mot phan: a va b", ErrorCodes.CasePartialScopeRequired)]
    [InlineData("Tong dien tich cac phan dang bi rang buoc (120) vuot dien tich thua (100)", ErrorCodes.CasePartialAreaExceeded)]
    [InlineData("Ho so hinh thuc transfer thieu ben tham gia vai transferee", ErrorCodes.CasePartyRoleMissing)]
    [InlineData("Ho so the chap thieu dieu khoan the chap (case_mortgage_detail)", ErrorCodes.CaseTypeDetailMissing)]
    [InlineData("Thoi han thue den 2090-01-01 vuot thoi han su dung dat den 2060-01-01", ErrorCodes.CaseLeaseTermExceedsLandTerm)]
    public void Trigger23000_MapsToCode_WithReason(string message, string code)
    {
        var e = Translate(PostgresErrorCodes.IntegrityConstraintViolation, message);
        Assert.Equal(code, e.Code);
        Assert.Equal(message, e.Reason);
    }

    [Fact]
    public void UniqueExclusiveOpen_IsIncompatible() =>
        Assert.Equal(ErrorCodes.CaseTypeIncompatible, Translate(PostgresErrorCodes.UniqueViolation, "dup", "uq_case_exclusive_open").Code);

    [Fact]
    public void UniqueListingCase_IsDuplicate() =>
        Assert.Equal(ErrorCodes.ConflictDuplicate, Translate(PostgresErrorCodes.UniqueViolation, "dup", "uq_listing_case").Code);

    [Fact]
    public void ChkCasePartial_IsScopeUndefined() =>
        Assert.Equal(ErrorCodes.CasePartialScopeUndefined, Translate(PostgresErrorCodes.CheckViolation, "chk", "chk_case_partial").Code);

    [Fact]
    public void ChkRejectNoFreeText_IsValidationFailed() =>
        Assert.Equal(ErrorCodes.ValidationFailed, Translate(PostgresErrorCodes.CheckViolation, "chk", "chk_csh_reject_no_free_text").Code);

    [Fact]
    public void UnknownTrigger_IsInternalErrorWithReason()
    {
        var e = Translate(PostgresErrorCodes.IntegrityConstraintViolation, "Thong diep khac");
        Assert.Equal(ErrorCodes.InternalError, e.Code);
        Assert.Equal("Thong diep khac", e.Reason);
    }
}
