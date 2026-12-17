using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T4.31 (transaction V014, docs/03 mục 2.8): "dòng mới nhất" của case_state_history xét theo seq do CSDL cấp, không
/// theo occurred_at; seq không do ứng dụng gửi; ghi lịch sử khoá dòng hồ sơ trước khi INSERT để thứ tự seq trùng thứ tự commit.
/// </summary>
public sealed class T431Tests(ServiceFixture fixture)
{
    private const string Hist = "\"transaction\".case_state_history";

    [Fact]
    public async Task CaseHistory_LaterRowWithEarlierOccurredAt_LatestIsBySeq()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var caseId = Guid.Parse(id);
        const string insert = $"""
            INSERT INTO {Hist} (id, case_id, from_state, to_state, action_code, actor_kind, occurred_at)
            VALUES (@id, @case, @from::common.case_state, 'suspended', 'suspend', 'system', @at)
            """;
        var now = DateTimeOffset.UtcNow;
        // Dòng ghi sau (seq lớn hơn) mang occurred_at sớm hơn một giờ: giả lập đồng hồ máy ghi bị lùi.
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        await fixture.ExecuteAsync(insert, ("id", first), ("case", caseId), ("from", "submitted"), ("at", now));
        await fixture.ExecuteAsync(insert, ("id", second), ("case", caseId), ("from", "received"), ("at", now.AddHours(-1)));
        Assert.True(await fixture.ScalarAsync<bool>(
            $"SELECT (SELECT seq FROM {Hist} WHERE id = @a) < (SELECT seq FROM {Hist} WHERE id = @b)", ("a", first), ("b", second)));

        await using var scope = SystemScopes.Create(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), "t431-test");
        var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
        var previous = await CitizenCaseCommands.PreviousStateAsync(db, caseId, CaseState.Suspended, CaseState.Draft, TestContext.Current.CancellationToken);
        Assert.Equal(CaseState.Received, previous);

        // Ánh xạ EF đọc được seq do CSDL cấp; sắp theo seq đúng thứ tự ghi dù occurred_at ngược.
        var ordered = await db.History.IgnoreQueryFilters().AsNoTracking().Where(h => h.CaseId == caseId)
            .OrderBy(h => h.Seq).Select(h => h.Id).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal([first, second], ordered.TakeLast(2));
    }

    [Fact]
    public async Task CaseHistory_InsertViaEf_SeqGeneratedByDatabase_ReturnedToEntity()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var caseId = Guid.Parse(id);
        var notes = new List<CaseStateHistory>();
        for (var i = 0; i < 2; i++)
        {
            await using var scope = SystemScopes.Create(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), "t431-test");
            var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
            var workflow = scope.ServiceProvider.GetRequiredService<CaseWorkflow>();
            var c = await db.Cases.FirstAsync(x => x.Id == caseId, TestContext.Current.CancellationToken);
            notes.Add(await workflow.AddHistoryAsync(c, "note", $"Ghi chú kiểm thử seq {i} (giả lập).", true, false, TestContext.Current.CancellationToken));
            await db.SaveAsync(TestContext.Current.CancellationToken);
        }

        Assert.All(notes, n => Assert.True(n.Seq > 0));
        Assert.True(notes[0].Seq < notes[1].Seq);
        Assert.Equal(notes[1].Seq, await fixture.ScalarAsync<long>($"SELECT max(seq) FROM {Hist} WHERE case_id = @id", ("id", caseId)));
    }

    /// <summary>
    /// Lệnh A giữ khoá dòng hồ sơ (chưa INSERT); lệnh B ghi lịch sử cùng hồ sơ phải chờ tới khi A commit, nên dòng của A (commit
    /// trước) có seq nhỏ hơn dòng của B dù B gọi lưu trước khi A INSERT. Không có khoá thì B INSERT trước, nhận seq nhỏ hơn mà
    /// commit sau.
    /// </summary>
    [Fact]
    public async Task CaseHistory_ConcurrentWriters_SerializedOnCaseRow_SeqFollowsCommitOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var caseId = Guid.Parse(id);
        var factory = fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>();

        await using var scopeA = SystemScopes.Create(factory, "t431-a");
        var dbA = scopeA.ServiceProvider.GetRequiredService<ITransactionDb>();
        await using var txA = await dbA.Context.Database.BeginTransactionAsync(ct);
        await dbA.LockCasesAsync([caseId], ct);

        await using var scopeB = SystemScopes.Create(factory, "t431-b");
        var dbB = scopeB.ServiceProvider.GetRequiredService<ITransactionDb>();
        var workflowB = scopeB.ServiceProvider.GetRequiredService<CaseWorkflow>();
        var caseB = await dbB.Cases.FirstAsync(x => x.Id == caseId, ct);
        var noteB = await workflowB.AddHistoryAsync(caseB, "note", "Ghi chú lệnh B (giả lập).", true, false, ct);
        var saveB = dbB.SaveAsync(ct);
        await Task.WhenAny(saveB, Task.Delay(TimeSpan.FromSeconds(1), ct));
        Assert.False(saveB.IsCompleted, "Lệnh B phải chờ khoá dòng hồ sơ của lệnh A");

        var workflowA = scopeA.ServiceProvider.GetRequiredService<CaseWorkflow>();
        var caseA = await dbA.Cases.FirstAsync(x => x.Id == caseId, ct);
        var noteA = await workflowA.AddHistoryAsync(caseA, "note", "Ghi chú lệnh A (giả lập).", true, false, ct);
        await dbA.SaveAsync(ct);
        await txA.CommitAsync(ct);
        await saveB;

        Assert.True(noteA.Seq < noteB.Seq, $"seq A {noteA.Seq}, seq B {noteB.Seq}");
        var order = await fixture.ScalarAsync<string>(
            $"SELECT string_agg(reason_text, '|' ORDER BY seq) FROM {Hist} WHERE case_id = @id AND action_code = 'note'", ("id", caseId));
        Assert.Equal("Ghi chú lệnh A (giả lập).|Ghi chú lệnh B (giả lập).", order);
    }
}
