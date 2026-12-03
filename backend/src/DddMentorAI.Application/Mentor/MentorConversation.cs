using DddMentorAI.Application.Interfaces.Services;
using DddMentorAI.Domain.Entities;
using DddMentorAI.Domain.Enums;

namespace DddMentorAI.Application.Mentor;

/// <summary>
/// Monta o pedido ao mentor a partir da sessão: prompt de sistema por nível e janela do histórico.
/// Fica na Application porque é regra do produto, não do provedor.
/// </summary>
public static class MentorConversation
{
    public static MentorRequest BuildRequest(StudySession session, MentorOptions options) =>
        new(SystemPromptFor(session), Window(session.Messages, options.HistoryWindow), options.MaxOutputTokens);

    public static string SystemPromptFor(StudySession session) =>
        $"""
        You are a Domain-Driven Design mentor in a study session.
        Session title: {session.Title.Value}
        Study topic: {session.Topic.Value}

        {LevelGuidance(session.Level)}

        Rules:
        - Answer in the same language the student writes in.
        - Stay on DDD and software design. If the student drifts, briefly bring the conversation back to the topic.
        - Keep answers short (up to about 300 words). Prefer one focused idea per answer over a full lecture.
        - When it helps learning, end with one question that makes the student think about the next step.
        - If you are not sure about something, say so instead of inventing references.
        """;

    private static string LevelGuidance(StudyLevel level) => level switch
    {
        StudyLevel.Beginner =>
            "The student is a beginner. Use plain language, define every DDD term the first time you use it, " +
            "and ground explanations in a concrete everyday example (an online store, a library). Avoid jargon stacks.",
        StudyLevel.Intermediate =>
            "The student is intermediate: knows entities, value objects and aggregates. Focus on trade-offs and " +
            "on modeling decisions, show small C# snippets when useful, and point out common mistakes.",
        StudyLevel.Advanced =>
            "The student is advanced. Discuss strategic design (bounded contexts, context mapping), consistency " +
            "boundaries, eventual consistency and real trade-offs. Challenge the student's assumptions; skip the basics.",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown study level")
    };

    /// <summary>
    /// Últimas <paramref name="size"/> mensagens em ordem cronológica, começando pelo usuário,
    /// com mensagens seguidas do mesmo papel unidas (o usuário pode mandar várias antes da resposta).
    /// </summary>
    public static IReadOnlyList<MentorTurn> Window(IEnumerable<Message> messages, int size)
    {
        var recent = messages
            .Where(m => m.Role is MessageRole.User or MessageRole.Assistant)
            .OrderBy(m => m.CreatedAt)
            .TakeLast(size)
            .SkipWhile(m => m.Role != MessageRole.User);

        var turns = new List<MentorTurn>();
        foreach (var message in recent)
        {
            if (turns.Count > 0 && turns[^1].Role == message.Role)
            {
                turns[^1] = turns[^1] with { Content = turns[^1].Content + "\n\n" + message.Content.Value };
            }
            else
            {
                turns.Add(new MentorTurn(message.Role, message.Content.Value));
            }
        }

        return turns;
    }
}
