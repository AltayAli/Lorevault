using System.Text;
using Lorevault.Infrastructure.Persistence.Model;

namespace Lorevault.Features.Chat.Conversations;

internal static class ConversationTitle
{
    /// <summary>
    /// First question on one line (whitespace runs collapsed), cut to <see cref="ConversationConfiguration.TitleMaxLength"/>
    /// without splitting a surrogate pair.
    /// </summary>
    public static string From(string question)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var builder = new StringBuilder(Math.Min(question.Length, ConversationConfiguration.TitleMaxLength));
        foreach (var word in question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(word);
            if (builder.Length >= ConversationConfiguration.TitleMaxLength)
            {
                break;
            }
        }

        if (builder.Length <= ConversationConfiguration.TitleMaxLength)
        {
            return builder.ToString();
        }

        var length = ConversationConfiguration.TitleMaxLength;
        if (char.IsHighSurrogate(builder[length - 1]))
        {
            length--;
        }

        return builder.ToString(0, length);
    }
}
