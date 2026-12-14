using Gddd.Time;
using Identity.Application;
using Identity.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace Identity.Unit.Tests;

/// <summary>
/// Thời hạn 72 giờ liên tục của yêu cầu của chủ thể dữ liệu (QT-PR1–QT-PR6) và máy trạng thái của
/// data_subject_request (task T4.2). Mọi mốc thời gian là dữ liệu giả lập.
/// </summary>
public sealed class PrivacyTests
{
    private static readonly Guid Citizen = Guid.Parse("0193b7c2-0000-7000-8000-00000000c001");
    private static readonly Guid Officer = Guid.Parse("0193b7c2-0000-7000-8000-00000000a001");
    private static readonly Guid Leader = Guid.Parse("0193b7c2-0000-7000-8000-00000000a002");

    [Fact]
    public void Deadline_Is72CalendarHours_FridayAfternoonDueMondayAfternoon()
    {
        // QT-PR3: nhận 16 giờ thứ Sáu (giờ Việt Nam) thì hạn 16 giờ thứ Hai, không trừ ngày nghỉ.
        var friday = new DateTimeOffset(2026, 12, 11, 16, 0, 0, TimeSpan.FromHours(7));
        Assert.Equal(DayOfWeek.Friday, friday.DayOfWeek);
        var request = DataSubjectRequest.Receive(Citizen, DataSubjectRequestType.Deletion, "all", "Đề nghị xoá dữ liệu giả lập", null, friday);

        var due = VietnamTime.ToDisplay(request.DueAt);
        Assert.Equal(DayOfWeek.Monday, due.DayOfWeek);
        Assert.Equal(16, due.Hour);
        Assert.Equal(TimeSpan.FromHours(72), request.DueAt - request.ReceivedAt);
        Assert.Equal(72, PrivacyDeadline.StatutoryHours);
        Assert.Equal((short)72, request.DeadlineHours);
        Assert.True(request.DeadlineCountsCalendarHours);
    }

    [Fact]
    public void ReceivedAt_TruncatedToMicroseconds_SoDueAtMatchesDatabaseTrigger()
    {
        var precise = new DateTimeOffset(2026, 12, 14, 1, 2, 3, TimeSpan.Zero).AddTicks(1_234_567);
        var request = DataSubjectRequest.Receive(Citizen, DataSubjectRequestType.Access, "all", "Xem dữ liệu", null, precise);
        Assert.Equal(0, request.ReceivedAt.UtcTicks % 10);
        Assert.Equal(request.ReceivedAt.AddHours(72), request.DueAt);
    }

    [Theory]
    [InlineData(DataSubjectRequestType.Deletion, DataSubjectRequestDueBasis.Khoan5Dieu16Nd132023)]
    [InlineData(DataSubjectRequestType.Restriction, DataSubjectRequestDueBasis.Khoan6Dieu9Nd132023)]
    [InlineData(DataSubjectRequestType.Export, DataSubjectRequestDueBasis.Khoan6Dieu9Nd132023)]
    public void DueBasis_ByRequestType(DataSubjectRequestType type, DataSubjectRequestDueBasis expected) =>
        Assert.Equal(expected, PrivacyDeadline.BasisFor(type));

    [Theory]
    [InlineData(DataSubjectRequestDueBasis.Khoan5Dieu16Nd132023, "khoan_5_dieu_16_nd_13_2023")]
    [InlineData(DataSubjectRequestDueBasis.Khoan6Dieu9Nd132023, "khoan_6_dieu_9_nd_13_2023")]
    public void DueBasis_DatabaseNames(DataSubjectRequestDueBasis value, string expected) => Assert.Equal(expected, EnumText.Of(value));

    [Theory]
    [InlineData(DataSubjectRequestType.ConsentWithdrawal, "consent_withdrawal")]
    [InlineData(DataSubjectRequestStatus.Overdue, "overdue")]
    [InlineData(DataSubjectRequestActionCode.PersonalDataViewed, "personal_data_viewed")]
    [InlineData(DataSubjectRequestActionCode.OverdueFlagged, "overdue_flagged")]
    public void OtherEnums_DatabaseNames(object value, string expected) => Assert.Equal(expected, EnumText.ToSnake(value.ToString()!));

    [Fact]
    public void Assign_ThenProcessing_ThenAnswer_ClosesRequest()
    {
        var now = DateTimeOffset.UtcNow;
        var request = DataSubjectRequest.Receive(Citizen, DataSubjectRequestType.Access, "all", "Xem dữ liệu", "99001", now);

        Assert.False(request.Assign(Officer, Leader, now));
        Assert.Equal(DataSubjectRequestStatus.Assigned, request.Status);
        Assert.False(request.StartProcessing(Leader));
        Assert.True(request.StartProcessing(Officer));
        Assert.Equal(DataSubjectRequestStatus.Processing, request.Status);
        Assert.True(request.Assign(Officer, Leader, now));
        Assert.Equal(DataSubjectRequestStatus.Assigned, request.Status);

        request.Answer(Officer, "Văn bản trả lời giả lập", null, now.AddHours(1));
        Assert.Equal(DataSubjectRequestStatus.Answered, request.Status);
        Assert.False(request.IsOpen);
        Assert.False(request.IsOverdueAt(now.AddHours(100)));
        Assert.Throws<InvalidOperationException>(() => request.Answer(Officer, "Lần hai", null, now));
        Assert.Throws<InvalidOperationException>(() => request.Assign(Officer, Leader, now));
    }

    [Fact]
    public void Refuse_OnlyDeletion_RequiresLegalBasis()
    {
        var now = DateTimeOffset.UtcNow;
        var access = DataSubjectRequest.Receive(Citizen, DataSubjectRequestType.Access, "all", "Xem", null, now);
        Assert.Throws<InvalidOperationException>(() => access.Refuse(Leader, "Căn cứ giả lập", "Trả lời", null, now));

        var deletion = DataSubjectRequest.Receive(Citizen, DataSubjectRequestType.Deletion, "all", "Xoá", null, now);
        Assert.ThrowsAny<ArgumentException>(() => deletion.Refuse(Leader, " ", "Trả lời", null, now));
        deletion.Refuse(Leader, "Căn cứ giả lập", "Văn bản trả lời giả lập", null, now);
        Assert.Equal(DataSubjectRequestStatus.Refused, deletion.Status);
        Assert.Equal(now, deletion.AnsweredAt);
    }

    [Fact]
    public void Reminder_And_Overdue_NeverChangeDueAt()
    {
        var received = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
        var request = DataSubjectRequest.Receive(Citizen, DataSubjectRequestType.Restriction, "all", "Hạn chế", null, received);
        var due = request.DueAt;

        Assert.False(request.NeedsReminder(received.AddHours(59), 12));
        Assert.True(request.NeedsReminder(received.AddHours(60), 12));
        request.MarkReminded(received.AddHours(60));
        Assert.False(request.NeedsReminder(received.AddHours(61), 12));

        Assert.False(request.FlagOverdue(received.AddHours(71)));
        Assert.True(request.FlagOverdue(received.AddHours(72)));
        Assert.False(request.FlagOverdue(received.AddHours(73)));
        Assert.Equal(DataSubjectRequestStatus.Overdue, request.Status);
        Assert.True(request.IsOpen);
        Assert.Equal(due, request.DueAt);

        // Quá hạn vẫn trả lời được (không tự đóng); vẫn tính là trả lời muộn.
        Assert.False(request.Assign(Officer, Leader, received.AddHours(74)));
        Assert.Equal(DataSubjectRequestStatus.Overdue, request.Status);
        request.Answer(Officer, "Trả lời muộn", null, received.AddHours(75));
        Assert.True(request.IsOverdueAt(received.AddHours(80)));
    }

    [Fact]
    public void RequestCode_Format()
    {
        Assert.Equal("YC-CTDL-2026-00418", PrivacyRequestIntakeService.FormatCode(2026, 418));
        Assert.Equal("YC-CTDL-2027-123456", PrivacyRequestIntakeService.FormatCode(2027, 123456));
    }

    [Theory]
    [InlineData(null, 12)]
    [InlineData("8", 8)]
    [InlineData("48", 48)]
    [InlineData("49", 12)]
    [InlineData("0", 12)]
    public async Task ReminderHours_FromSetting_OrDocumentedDefault(string? json, int expected)
    {
        var source = new Source(json);
        var settings = new CachedSystemSettings(source, new SettingCacheOptions(), TimeProvider.System, NullLogger<CachedSystemSettings>.Instance);
        Assert.Equal(expected, await settings.PrivacyRequestReminderHoursAsync(TestContext.Current.CancellationToken));
    }

    private sealed class Source(string? json) : ISettingSource
    {
        public Task<IReadOnlyList<SettingValue>> GetAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
        {
            IReadOnlyList<SettingValue> result = json is null
                ? []
                : [new SettingValue(SettingKeys.PrivacyRequestReminderHours, json, 1)];
            return Task.FromResult(result);
        }
    }
}
