using DddMentorAI.Domain.Enums;

namespace DddMentorAI.Application.Interfaces.Services;

/// <summary>
/// Porta para o modelo de linguagem que faz o papel de mentor.
/// A Application monta o prompt e o histórico; o adaptador só conversa com o provedor.
/// </summary>
public interface IMentorAssistant
{
    /// <summary>
    /// Gera a resposta do mentor para a conversa. Lança <see cref="MentorUnavailableException"/>
    /// quando o provedor falha, recusa ou não devolve texto.
    /// </summary>
    Task<MentorReply> ReplyAsync(MentorRequest request, CancellationToken cancellationToken = default);
}

/// <param name="SystemPrompt">Instruções do mentor (persona, nível, tópico).</param>
/// <param name="History">Conversa em ordem cronológica. Começa com o usuário e alterna os papéis.</param>
/// <param name="MaxOutputTokens">Teto de tokens da resposta.</param>
public sealed record MentorRequest(string SystemPrompt, IReadOnlyList<MentorTurn> History, int MaxOutputTokens);

public sealed record MentorTurn(MessageRole Role, string Content);

public sealed record MentorReply(string Content, int InputTokens, int OutputTokens);

public sealed class MentorUnavailableException : Exception
{
    public MentorUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
