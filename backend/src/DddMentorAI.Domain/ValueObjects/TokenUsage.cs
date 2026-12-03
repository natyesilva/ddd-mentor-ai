using DddMentorAI.Domain.Common;

namespace DddMentorAI.Domain.ValueObjects;

/// <summary>
/// Tokens cobrados pelo provedor de IA para gerar uma resposta do mentor.
/// </summary>
public sealed record TokenUsage
{
    public int InputTokens { get; }
    public int OutputTokens { get; }

    public int Total => InputTokens + OutputTokens;

    private TokenUsage(int inputTokens, int outputTokens)
    {
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
    }

    public static TokenUsage Of(int inputTokens, int outputTokens)
    {
        if (inputTokens < 0 || outputTokens < 0)
        {
            throw new DomainException("Token usage cannot be negative");
        }

        return new TokenUsage(inputTokens, outputTokens);
    }
}
