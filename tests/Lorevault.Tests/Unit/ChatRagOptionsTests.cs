using System.ComponentModel.DataAnnotations;
using Lorevault.Features.Chat;

namespace Lorevault.Tests.Unit;

public sealed class ChatRagOptionsTests
{
    [Fact]
    public void Answer_budget_larger_than_half_the_context_window_is_rejected()
    {
        var options = new ChatRagOptions { NumCtx = 4096, MaxAnswerTokens = 3000 };

        var errors = options.Validate(new ValidationContext(options)).ToList();

        errors.Should().ContainSingle().Which.MemberNames.Should().Equal(nameof(ChatRagOptions.MaxAnswerTokens));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1_001)]
    public void Questions_per_minute_out_of_range_is_rejected(int questionsPerMinute)
    {
        var options = new ChatRagOptions { QuestionsPerMinute = questionsPerMinute };
        var results = new List<ValidationResult>();

        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true).Should().BeFalse();

        results.Should().ContainSingle().Which.MemberNames.Should().Equal(nameof(ChatRagOptions.QuestionsPerMinute));
    }

    [Fact]
    public void Defaults_are_consistent()
    {
        var options = new ChatRagOptions();

        options.Validate(new ValidationContext(options)).Should().BeEmpty();
    }
}
