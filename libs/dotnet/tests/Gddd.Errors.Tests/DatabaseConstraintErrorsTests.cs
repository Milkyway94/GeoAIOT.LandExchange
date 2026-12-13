using System.Data.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gddd.Errors.Tests;

/// <summary>Lỗi giả có SQLSTATE và các trường Npgsql ghi vào Exception.Data (ConstraintName, MessageText).</summary>
internal sealed class FakePostgresException : DbException
{
    private readonly string _sqlState;

    public FakePostgresException(string sqlState, string messageText, string? constraintName = null)
        : base(sqlState + ": " + messageText)
    {
        _sqlState = sqlState;
        Data["MessageText"] = messageText;
        if (constraintName is not null)
        {
            Data["ConstraintName"] = constraintName;
        }
    }

    public override string SqlState => _sqlState;
}

public sealed class DatabaseConstraintErrorsTests
{
    [Theory]
    [InlineData("Chua nap ma tran tuong thich cho cap hinh thuc transfer va mortgage", ErrorCodes.CompatibilityMatrixNotLoaded)]
    [InlineData("Thua dat dang co ho so CT-1 hinh thuc transfer, khong mo duoc ho so hinh thuc lease: ly do", ErrorCodes.CaseTypeIncompatible)]
    [InlineData("Hai ho so cung ton tai tren thua dat nay phai la ho so mot phan: CT-1 va CT-2", ErrorCodes.CasePartialScopeRequired)]
    [InlineData("Tong dien tich cac phan dang bi rang buoc (120.00) vuot dien tich thua (100.00)", ErrorCodes.CasePartialAreaExceeded)]
    [InlineData("Ho so hinh thuc transfer thieu ben tham gia vai buyer", ErrorCodes.CasePartyRoleMissing)]
    [InlineData("Ho so the chap thieu dieu khoan the chap (case_mortgage_detail)", ErrorCodes.CaseTypeDetailMissing)]
    [InlineData("Ho so thua ke thieu can cu thua ke (case_inheritance_detail)", ErrorCodes.CaseTypeDetailMissing)]
    [InlineData("Ho so thua ke co 2 nguoi nhan, tong ty le phan nhan la 90, phai bang 100", ErrorCodes.CaseInheritanceShareInvalid)]
    [InlineData("Ho so thua ke CT-1: tong dien tich phan nhan la 90, phai bang dien tich thua 100", ErrorCodes.CaseInheritanceShareInvalid)]
    [InlineData("Thoi han thue den 2080-01-01 vuot thoi han su dung dat den 2070-01-01", ErrorCodes.CaseLeaseTermExceedsLandTerm)]
    public void Trigger_message_23000_maps_to_database_constraint_code_with_verbatim_reason(string text, string expected)
    {
        var wrapped = new InvalidOperationException("ef", new FakePostgresException("23000", text));

        Assert.True(DatabaseConstraintErrors.TryTranslate(wrapped, out var error));
        Assert.Equal(expected, error.Code);
        Assert.True(error.Definition.IsDatabaseConstraint);
        Assert.Equal(text, error.Reason);
        Assert.Equal(error.Definition.DefaultMessage, error.Message);
    }

    [Fact]
    public void Unknown_23000_is_internal_error_with_verbatim_reason_not_a_guessed_constraint_code()
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("23000", "thong diep la"), out var error));
        Assert.Equal(ErrorCodes.InternalError, error.Code);
        Assert.Equal("thong diep la", error.Reason);
    }

    [Theory]
    [InlineData("23505", "uq_listing_case", ErrorCodes.ConflictDuplicate, 409)]
    [InlineData("23505", null, ErrorCodes.ConflictDuplicate, 409)]
    [InlineData("23505", "uq_case_exclusive_open", ErrorCodes.CaseTypeIncompatible, 422)]
    [InlineData("23514", "chk_case_partial", ErrorCodes.CasePartialScopeUndefined, 422)]
    [InlineData("23514", "chk_outbox_aggregate_id", ErrorCodes.ValidationFailed, 400)]
    [InlineData("23503", "fk_case_parcel", ErrorCodes.ValidationFailed, 400)]
    [InlineData("23502", null, ErrorCodes.ValidationFailed, 400)]
    [InlineData("40001", null, ErrorCodes.ConflictStaleVersion, 409)]
    [InlineData("40P01", null, ErrorCodes.ConflictStaleVersion, 409)]
    public void Sqlstate_maps_to_catalog_code(string sqlState, string? constraint, string expected, int status)
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException(sqlState, "chi tiet", constraint), out var error));
        Assert.Equal(expected, error.Code);
        Assert.Equal(status, error.Definition.HttpStatus);
        // docs/04 mục 1.5: reason nguyên văn với mã ràng buộc và với 23514 (tên ràng buộc); không lộ ở mã khác.
        Assert.Equal(error.Definition.IsDatabaseConstraint || sqlState == "23514", error.Reason is not null);
    }

    [Fact]
    public void V007_reject_not_return_group_is_validation_failed_on_is_active()
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(
            new FakePostgresException("23514", "new row for relation \"reject_reason\" violates check constraint \"chk_reject_not_return_group\"", "chk_reject_not_return_group"),
            out var error));
        Assert.Equal(ErrorCodes.ValidationFailed, error.Code);
        Assert.Equal(400, error.Definition.HttpStatus);
        Assert.Equal([new ErrorDetail("is_active", "return_group")], error.Details!);
        Assert.Equal("chk_reject_not_return_group", error.Reason);
    }

    [Fact]
    public void V007_inactive_reject_reason_trigger_is_reject_reason_required_inactive()
    {
        const string Text = "case_state_history: ly do tu choi supplement_expired khong con hieu luc hoac thuoc nhom tra lai (returned)";
        Assert.True(DatabaseConstraintErrors.TryTranslate(new InvalidOperationException("ef", new FakePostgresException("23514", Text)), out var error));
        Assert.Equal(ErrorCodes.CaseRejectReasonRequired, error.Code);
        Assert.Equal(422, error.Definition.HttpStatus);
        Assert.Equal([new ErrorDetail("reject_reason_code", "inactive")], error.Details!);
    }

    [Fact]
    public void Check_violation_without_constraint_and_other_text_stays_generic()
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("23514", "thong diep khac"), out var error));
        Assert.Equal(ErrorCodes.ValidationFailed, error.Code);
        Assert.Equal([new ErrorDetail("constraint", "check_violation")], error.Details!);
    }

    [Theory]
    [InlineData("chk_csh_reject_to_rejected")]
    [InlineData("chk_csh_return_to_returned")]
    [InlineData("chk_csh_returned_not_reject")]
    public void V007_case_history_shape_check_is_internal_error_with_constraint_reason(string constraint)
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("23514", "x", constraint), out var error));
        Assert.Equal(ErrorCodes.InternalError, error.Code);
        Assert.Equal(500, error.Definition.HttpStatus);
        Assert.Equal(constraint, error.Reason);
        Assert.Null(error.Details);
    }

    [Fact]
    public void Raise_exception_P0001_is_read_like_23000()
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("P0001", "Thua dat dang co ho so CT-9"), out var known));
        Assert.Equal(ErrorCodes.CaseTypeIncompatible, known.Code);
        Assert.Equal("Thua dat dang co ho so CT-9", known.Reason);
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("P0001", "bang chi them"), out var unknown));
        Assert.Equal(ErrorCodes.InternalError, unknown.Code);
        Assert.Equal("bang chi them", unknown.Reason);
    }

    [Fact]
    public void Unique_violation_does_not_leak_constraint_name()
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("23505", "x", "uq_bi_mat"), out var error));
        Assert.Null(error.Reason);
        Assert.Null(error.Details);
        Assert.DoesNotContain("uq_bi_mat", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_and_foreign_key_violations_name_the_constraint_in_details()
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("23514", "x", "chk_a"), out var check));
        Assert.Equal([new ErrorDetail("chk_a", "check_violation")], check.Details!);
        Assert.Equal("chk_a", check.Reason);
        var notNull = new FakePostgresException("23502", "x");
        notNull.Data["ColumnName"] = "parcel_id";
        Assert.True(DatabaseConstraintErrors.TryTranslate(notNull, out var nn));
        Assert.Equal([new ErrorDetail("parcel_id", "not_null_violation")], nn.Details!);
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakePostgresException("23503", "x"), out var fk));
        Assert.Equal([new ErrorDetail("reference", "foreign_key_violation")], fk.Details!);
    }

    [Theory]
    [InlineData("42501")]
    [InlineData("23001")]
    [InlineData("57014")]
    public void Other_sqlstate_is_not_translated(string sqlState)
    {
        Assert.False(DatabaseConstraintErrors.TryTranslate(new FakePostgresException(sqlState, "x"), out _));
        Assert.False(DatabaseConstraintErrors.TryTranslate(new InvalidOperationException("khong phai loi csdl"), out _));
    }

    [Fact]
    public void Message_without_data_falls_back_to_text_after_sqlstate_prefix()
    {
        Assert.True(DatabaseConstraintErrors.TryTranslate(new FakeDbException("23000", "23000: Thoi han thue den x vuot y"), out var error));
        Assert.Equal(ErrorCodes.CaseLeaseTermExceedsLandTerm, error.Code);
        Assert.Equal("Thoi han thue den x vuot y", error.Reason);
    }

    [Theory]
    [InlineData("23505", 409, "CONFLICT_DUPLICATE")]
    [InlineData("40001", 409, "CONFLICT_STALE_VERSION")]
    [InlineData("23503", 400, "VALIDATION_FAILED")]
    public async Task Handler_maps_unhandled_database_error_instead_of_500(string sqlState, int status, string code)
    {
        var handler = new GdddExceptionHandler(NullLogger<GdddExceptionHandler>.Instance, TimeProvider.System);
        var context = new DefaultHttpContext { TraceIdentifier = "req-db" };
        context.Response.Body = new MemoryStream();

        await handler.TryHandleAsync(context, new FakePostgresException(sqlState, "loi tu bang transaction_case", "c1"),
            TestContext.Current.CancellationToken);

        Assert.Equal(status, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains(code, body, StringComparison.Ordinal);
        Assert.DoesNotContain("transaction_case", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Handler_returns_constraint_code_with_reason_for_trigger_error()
    {
        var handler = new GdddExceptionHandler(NullLogger<GdddExceptionHandler>.Instance, TimeProvider.System);
        var context = new DefaultHttpContext { TraceIdentifier = "req-trigger" };
        context.Response.Body = new MemoryStream();

        await handler.TryHandleAsync(context, new FakePostgresException("23000", "Ho so hinh thuc transfer thieu ben tham gia vai buyer"),
            TestContext.Current.CancellationToken);

        Assert.Equal(422, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("CASE_PARTY_ROLE_MISSING", body, StringComparison.Ordinal);
        Assert.Contains("Ho so hinh thuc transfer thieu ben tham gia vai buyer", body, StringComparison.Ordinal);
    }
}
