using System.Security.Claims;
using Lorevault.Features.Chat;
using Lorevault.Features.Chat.Ask;
using Lorevault.Features.Chat.Conversations;
using Lorevault.Features.Chat.Prompting;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Unit;

public sealed class AskEndpointUnitTests
{
    [Fact]
    public async Task Token_without_sub_is_a_server_error()
    {
        var result = await AskEndpoint.HandleAsync(
            new AskRequest(null, "Hi?"),
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("preferred_username", "alice")], "test")),
            store: null!,
            retriever: null!,
            promptBuilder: null!,
            streamer: null!,
            Options.Create(new ChatRagOptions()),
            TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public void First_question_is_embedded_alone()
    {
        AskEndpoint.RetrievalText(ConversationState.New(), "What is it?").Should().Be("What is it?");
    }

    [Fact]
    public void Follow_up_is_embedded_with_the_previous_question()
    {
        var state = new ConversationState(Guid.CreateVersion7(), false, [new HistoryMessage(MessageRole.User, "Plan A?")], "Plan A?");

        AskEndpoint.RetrievalText(state, "Its price?").Should().Be("Plan A?\nIts price?");
    }

    [Fact]
    public void Title_collapses_whitespace()
    {
        ConversationTitle.From("  Where\n\tare   documents?  ").Should().Be("Where are documents?");
    }

    [Fact]
    public void Title_at_the_limit_is_kept_whole()
    {
        var question = new string('a', ConversationConfiguration.TitleMaxLength);

        ConversationTitle.From(question).Should().Be(question);
    }

    [Fact]
    public void Title_over_the_limit_is_cut()
    {
        var title = ConversationTitle.From(new string('a', ConversationConfiguration.TitleMaxLength + 1));

        title.Should().HaveLength(ConversationConfiguration.TitleMaxLength);
    }

    [Fact]
    public void Title_cut_never_splits_a_surrogate_pair()
    {
        var question = new string('a', ConversationConfiguration.TitleMaxLength - 1) + "😀tail";

        var title = ConversationTitle.From(question);

        title.Should().HaveLength(ConversationConfiguration.TitleMaxLength - 1);
        char.IsHighSurrogate(title[^1]).Should().BeFalse();
    }
}
