using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class ChatModelTests(LorevaultApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Conversation_with_messages_round_trips_in_ordinal_order()
    {
        var conversation = NewConversation();
        conversation.Messages.Add(NewMessage(conversation, 1, MessageRole.Assistant, chunkIds: [42, 7]));
        conversation.Messages.Add(NewMessage(conversation, 0, MessageRole.User));
        await SaveAsync(conversation);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        var loaded = await db.Conversations.Include(c => c.Messages).SingleAsync(c => c.Id == conversation.Id, Ct);
        var rawRoles = await db.Database
            .SqlQuery<string>($"SELECT role AS \"Value\" FROM app.messages WHERE conversation_id = {conversation.Id} ORDER BY ordinal")
            .ToListAsync(Ct);

        loaded.OwnerSub.Should().Be(conversation.OwnerSub);
        loaded.CreatedAt.Should().BeAfter(DateTimeOffset.UnixEpoch);
        var ordered = loaded.Messages.OrderBy(m => m.Ordinal).ToList();
        ordered.Select(m => m.Role).Should().Equal(MessageRole.User, MessageRole.Assistant);
        ordered[0].RetrievedChunkIds.Should().BeEmpty();
        ordered[1].RetrievedChunkIds.Should().Equal(42, 7);
        rawRoles.Should().Equal("user", "assistant");
    }

    [Fact]
    public async Task Deleting_a_conversation_deletes_its_messages()
    {
        var conversation = NewConversation();
        conversation.Messages.Add(NewMessage(conversation, 0, MessageRole.User));
        conversation.Messages.Add(NewMessage(conversation, 1, MessageRole.Assistant));
        await SaveAsync(conversation);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        await db.Conversations.Where(c => c.Id == conversation.Id).ExecuteDeleteAsync(Ct);

        (await db.Messages.CountAsync(m => m.ConversationId == conversation.Id, Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Two_messages_at_the_same_position_are_rejected()
    {
        var conversation = NewConversation();
        conversation.Messages.Add(NewMessage(conversation, 0, MessageRole.User));
        await SaveAsync(conversation);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Messages.Add(NewMessage(conversation, 0, MessageRole.User));
        var act = () => db.SaveChangesAsync(Ct);

        (await act.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }

    [Theory]
    [InlineData("INSERT INTO app.messages (id, conversation_id, ordinal, role, content) VALUES (gen_random_uuid(), @c, 5, 'system', 'x')")]
    [InlineData("INSERT INTO app.messages (id, conversation_id, ordinal, role, content) VALUES (gen_random_uuid(), @c, -1, 'user', 'x')")]
    [InlineData("INSERT INTO app.messages (id, conversation_id, ordinal, role, content) VALUES (gen_random_uuid(), @c, 6, 'user', '')")]
    public async Task Check_constraints_reject_invalid_messages(string sql)
    {
        var conversation = NewConversation();
        await SaveAsync(conversation);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        var act = () => db.Database.ExecuteSqlRawAsync(sql, [new NpgsqlParameter("c", conversation.Id)], Ct);

        (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }

    [Theory]
    [InlineData("INSERT INTO app.conversations (id, owner_sub, title) VALUES (gen_random_uuid(), '', 'title')")]
    [InlineData("INSERT INTO app.conversations (id, owner_sub, title) VALUES (gen_random_uuid(), 'sub', '')")]
    public async Task Check_constraints_reject_invalid_conversations(string sql)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var act = () => Db(scope).Database.ExecuteSqlRawAsync(sql, Ct);

        (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task Model_has_no_changes_missing_from_migrations()
    {
        await using var scope = factory.Services.CreateAsyncScope();

        Db(scope).Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public async Task Conversation_list_index_sorts_newest_first_per_owner()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var indexDef = await Db(scope).Database
            .SqlQuery<string>($"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE schemaname = 'app' AND indexname = 'ix_conversations_owner_sub_updated_at_id'")
            .SingleAsync(Ct);

        indexDef.Should().Contain("(owner_sub, updated_at DESC, id DESC)");
    }

    private async Task SaveAsync(Conversation conversation)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync(Ct);
    }

    private static LorevaultDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();

    private static Conversation NewConversation() => new()
    {
        OwnerSub = $"user-{Guid.NewGuid():N}",
        Title = "What is pgvector?",
    };

    private static Message NewMessage(Conversation conversation, int ordinal, MessageRole role, long[]? chunkIds = null) => new()
    {
        ConversationId = conversation.Id,
        Ordinal = ordinal,
        Role = role,
        Content = $"{role} message {ordinal}",
        RetrievedChunkIds = chunkIds ?? [],
    };
}
