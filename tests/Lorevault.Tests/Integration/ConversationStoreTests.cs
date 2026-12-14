using Lorevault.Features.Chat.Conversations;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class ConversationStoreTests(LorevaultApiFactory factory)
{
    private const string Owner = "sub-store-owner";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Load_returns_null_for_another_owner()
    {
        var state = await SaveNewAsync("Mine?");

        (await LoadAsync(state.Id, owner: "sub-someone-else")).Should().BeNull();
    }

    [Fact]
    public async Task Load_reads_only_the_newest_messages_in_order()
    {
        var state = await SaveNewAsync("q0");
        for (var i = 1; i < 4; i++)
        {
            state = (await LoadAsync(state.Id, historyMessages: 50))!;
            (await SaveAsync(state, $"q{i}", $"a{i}")).Should().Be(SaveOutcome.Saved);
        }

        var loaded = (await LoadAsync(state.Id, historyMessages: 3))!;

        loaded.IsNew.Should().BeFalse();
        loaded.History.Select(h => h.Content).Should().Equal("a2", "q3", "a3");
        loaded.PreviousQuestion.Should().Be("q3");
    }

    [Fact]
    public async Task Load_with_history_disabled_still_finds_the_previous_question()
    {
        var state = await SaveNewAsync("first question");

        var loaded = (await LoadAsync(state.Id, historyMessages: 0))!;

        loaded.History.Should().BeEmpty();
        loaded.PreviousQuestion.Should().Be("first question");
    }

    [Fact]
    public async Task Writer_with_stale_state_appends_after_the_latest_exchange()
    {
        var state = await SaveNewAsync("q0");
        var loaded = (await LoadAsync(state.Id))!;
        (await SaveAsync(loaded, "q1", "a1")).Should().Be(SaveOutcome.Saved);

        (await SaveAsync(loaded, "q1-late", "a1-late")).Should().Be(SaveOutcome.Saved);

        (await ContentsAsync(state.Id)).Should().Equal("q0", "a0", "q1", "a1", "q1-late", "a1-late");
    }

    [Fact]
    public async Task Concurrent_writers_on_one_conversation_are_serialized()
    {
        var state = await SaveNewAsync("q0");
        var loaded = (await LoadAsync(state.Id))!;

        var outcomes = await Task.WhenAll(Enumerable.Range(1, 5).Select(i => SaveAsync(loaded, $"q{i}", $"a{i}")));

        outcomes.Should().AllBeEquivalentTo(SaveOutcome.Saved);
        var contents = await ContentsAsync(state.Id);
        contents.Should().HaveCount(12);
        for (var i = 0; i < contents.Count; i += 2)
        {
            contents[i + 1].Should().Be("a" + contents[i][1..], "each answer directly follows its question");
        }
    }

    [Fact]
    public async Task Conversation_deleted_before_saving_is_reported_gone()
    {
        var state = await SaveNewAsync("q0");
        var loaded = (await LoadAsync(state.Id))!;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
            await db.Conversations.Where(c => c.Id == state.Id).ExecuteDeleteAsync(Ct);
        }

        (await SaveAsync(loaded, "q1", "a1")).Should().Be(SaveOutcome.ConversationGone);
    }

    [Fact]
    public async Task Long_first_question_is_truncated_into_the_title()
    {
        var question = new string('t', ConversationConfiguration.TitleMaxLength + 50);

        var state = await SaveNewAsync(question);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        var conversation = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == state.Id, Ct);
        conversation.Title.Should().HaveLength(ConversationConfiguration.TitleMaxLength);
    }

    [Fact]
    public async Task Get_returns_only_the_newest_messages_when_capped()
    {
        var state = await SaveNewAsync("q0");
        state = (await LoadAsync(state.Id))!;
        (await SaveAsync(state, "q1", "a1")).Should().Be(SaveOutcome.Saved);

        var capped = (await GetAsync(state.Id, maxMessages: 3))!;
        var whole = (await GetAsync(state.Id, maxMessages: 4))!;

        capped.Messages.Select(m => m.Content).Should().Equal("a0", "q1", "a1");
        capped.HasEarlierMessages.Should().BeTrue();
        whole.Messages.Select(m => m.Content).Should().Equal("q0", "a0", "q1", "a1");
        whole.HasEarlierMessages.Should().BeFalse();
        (await GetAsync(state.Id, maxMessages: 4, owner: "sub-someone-else")).Should().BeNull();
    }

    private async Task<ConversationDetail?> GetAsync(Guid id, int maxMessages, string owner = Owner)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ConversationStore>().GetAsync(owner, id, maxMessages, Ct);
    }

    private async Task<ConversationState> SaveNewAsync(string question)
    {
        var state = ConversationState.New();
        (await SaveAsync(state, question, "a0")).Should().Be(SaveOutcome.Saved);
        return state;
    }

    private async Task<SaveOutcome> SaveAsync(ConversationState state, string question, string answer)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ConversationStore>();
        return await store.SaveExchangeAsync(new Exchange(Owner, state, question, Guid.CreateVersion7(), answer, [1, 2]), Ct);
    }

    private async Task<ConversationState?> LoadAsync(Guid id, string owner = Owner, int historyMessages = 6)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ConversationStore>().LoadAsync(owner, id, historyMessages, Ct);
    }

    private async Task<List<string>> ContentsAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        return await db.Messages.Where(m => m.ConversationId == id).OrderBy(m => m.Ordinal).Select(m => m.Content).ToListAsync(Ct);
    }
}
