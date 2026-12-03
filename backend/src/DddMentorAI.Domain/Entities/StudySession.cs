using DddMentorAI.Domain.Common;
using DddMentorAI.Domain.Enums;
using DddMentorAI.Domain.ValueObjects;

namespace DddMentorAI.Domain.Entities;

/// <summary>
/// Agregado raiz: uma sessão de estudo de DDD de um usuário.
/// Toda alteração na sessão ou nas suas mensagens passa por aqui.
/// </summary>
public class StudySession
{
    private readonly List<Message> _messages = new();

    // Construtor exigido pelo EF Core.
    private StudySession()
    {
    }

    private StudySession(string userId, SessionTitle title, StudyTopic topic, StudyLevel level, DateTime utcNow)
    {
        Id = Guid.NewGuid();
        UserId = userId;
        Title = title;
        Topic = topic;
        Level = level;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public string UserId { get; private set; } = string.Empty;
    public SessionTitle Title { get; private set; } = null!;
    public StudyTopic Topic { get; private set; } = null!;
    public StudyLevel Level { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public IReadOnlyCollection<Message> Messages => _messages.AsReadOnly();

    /// <summary>
    /// Tokens gastos pelo mentor nesta sessão (base do teto de custo por sessão).
    /// </summary>
    public int TokensUsed => _messages.Sum(m => m.TokensUsed);

    /// <summary>
    /// Verdadeiro quando a mensagem mais recente é do usuário, ou seja, há pergunta sem resposta do mentor.
    /// </summary>
    public bool AwaitsMentorReply => LastMessage()?.Role == MessageRole.User;

    public static StudySession Start(string userId, SessionTitle title, StudyTopic topic, StudyLevel level, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainException("A study session must belong to a user");
        }

        if (!Enum.IsDefined(level))
        {
            throw new DomainException("Invalid study level");
        }

        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(topic);

        return new StudySession(userId, title, topic, level, Guard.Utc(utcNow, "Creation time"));
    }

    public bool IsOwnedBy(string userId) => UserId == userId;

    /// <summary>
    /// Registra uma pergunta/mensagem do usuário e marca a sessão como atualizada.
    /// </summary>
    public Message AddUserMessage(MessageContent content, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(content);
        Guard.Utc(utcNow, "Message time");

        var message = new Message(Id, MessageRole.User, content, utcNow);
        _messages.Add(message);
        UpdatedAt = utcNow;

        return message;
    }

    /// <summary>
    /// Registra a resposta do mentor de IA.
    /// Invariante: o mentor só responde a uma pergunta pendente, isto é, a mensagem mais recente
    /// precisa ser do usuário. Isso impede resposta em sessão vazia e duas respostas seguidas.
    /// O usuário, por outro lado, pode mandar várias mensagens antes de uma resposta.
    /// </summary>
    public Message AddMentorReply(MessageContent content, TokenUsage usage, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(usage);
        Guard.Utc(utcNow, "Message time");

        if (!AwaitsMentorReply)
        {
            throw new DomainException("The mentor can only reply to a pending user message");
        }

        var message = new Message(Id, MessageRole.Assistant, content, utcNow, usage);
        _messages.Add(message);
        UpdatedAt = utcNow;

        return message;
    }

    // A coleção carregada pelo EF não tem ordem garantida, então a ordem vem de CreatedAt.
    private Message? LastMessage() => _messages.MaxBy(m => m.CreatedAt);
}
