using DddMentorAI.Application.DTOs.Requests.StudySession;
using DddMentorAI.Application.DTOs.Responses;
using DddMentorAI.Application.DTOs.Responses.StudySession;
using DddMentorAI.Application.Interfaces.Persistence;
using DddMentorAI.Application.Interfaces.Queries;
using DddMentorAI.Application.Interfaces.Services;
using DddMentorAI.Application.Mentor;
using DddMentorAI.Domain.Common;
using DddMentorAI.Domain.Entities;
using DddMentorAI.Domain.Repositories;
using DddMentorAI.Domain.ValueObjects;
using Microsoft.Extensions.Logging;

namespace DddMentorAI.Application.Services;

/// <summary>
/// Casos de uso de sessão de estudo. Escritas passam pelo agregado; leituras usam projeções.
/// </summary>
public class StudySessionService : IStudySessionService
{
    private const string NotFound = "Study session not found";

    private const string NoPendingMessage = "There is no user message waiting for a mentor reply";
    private const string MentorUnavailable = "The mentor is unavailable right now. Your message was saved; try again later.";
    private const string SessionTokenLimit = "This session reached its token limit for mentor replies";
    private const string DailyReplyLimit = "Daily mentor reply limit reached";

    private readonly IStudySessionRepository _sessions;
    private readonly IStudySessionQueries _queries;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMentorAssistant _mentor;
    private readonly MentorOptions _mentorOptions;
    private readonly TimeProvider _clock;
    private readonly ILogger<StudySessionService> _logger;

    public StudySessionService(
        IStudySessionRepository sessions,
        IStudySessionQueries queries,
        IUnitOfWork unitOfWork,
        IMentorAssistant mentor,
        MentorOptions mentorOptions,
        TimeProvider clock,
        ILogger<StudySessionService> logger)
    {
        _sessions = sessions;
        _queries = queries;
        _unitOfWork = unitOfWork;
        _mentor = mentor;
        _mentorOptions = mentorOptions;
        _clock = clock;
        _logger = logger;
    }

    public async Task<ApiResponse<StudySessionResponse>> CreateAsync(string userId, CreateStudySessionRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = StudySession.Start(
                userId,
                SessionTitle.From(request.Title),
                StudyTopic.From(request.Topic),
                request.Level,
                Now());

            _sessions.Add(session);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<StudySessionResponse>.SuccessResponse(ToResponse(session), "Study session created successfully");
        }
        catch (DomainException ex)
        {
            return ApiResponse<StudySessionResponse>.ErrorResponse(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error creating study session");
            return ApiResponse<StudySessionResponse>.ErrorResponse("An error occurred while creating the study session");
        }
    }

    public async Task<ApiResponse<List<StudySessionResponse>>> GetAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        try
        {
            var sessions = await _queries.ListByUserAsync(userId, cancellationToken);
            return ApiResponse<List<StudySessionResponse>>.SuccessResponse(sessions);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error retrieving study sessions");
            return ApiResponse<List<StudySessionResponse>>.ErrorResponse("An error occurred while retrieving study sessions");
        }
    }

    public async Task<ApiResponse<StudySessionDetailsResponse>> GetByIdAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = await _queries.GetDetailsAsync(userId, sessionId, cancellationToken);
            return session is null
                ? ApiResponse<StudySessionDetailsResponse>.ErrorResponse(NotFound)
                : ApiResponse<StudySessionDetailsResponse>.SuccessResponse(session);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error retrieving study session details");
            return ApiResponse<StudySessionDetailsResponse>.ErrorResponse("An error occurred while retrieving study session details");
        }
    }

    public async Task<ApiResponse<List<MessageResponse>>> GetMessagesAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var messages = await _queries.GetMessagesAsync(userId, sessionId, cancellationToken);
            return messages is null
                ? ApiResponse<List<MessageResponse>>.ErrorResponse(NotFound)
                : ApiResponse<List<MessageResponse>>.SuccessResponse(messages);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error retrieving messages");
            return ApiResponse<List<MessageResponse>>.ErrorResponse("An error occurred while retrieving messages");
        }
    }

    public async Task<ApiResponse<ConversationTurnResponse>> CreateMessageAsync(string userId, Guid sessionId, CreateMessageRequest request, CancellationToken cancellationToken = default)
    {
        StudySession? session;
        Message userMessage;
        try
        {
            session = await _sessions.GetOwnedAsync(sessionId, userId, cancellationToken);
            if (session is null)
            {
                return ApiResponse<ConversationTurnResponse>.ErrorResponse(NotFound);
            }

            // Primeiro commit: a pergunta do usuário fica salva mesmo que o mentor falhe depois.
            userMessage = session.AddUserMessage(MessageContent.From(request.Content), Now());
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DomainException ex)
        {
            return ApiResponse<ConversationTurnResponse>.ErrorResponse(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error creating message");
            return ApiResponse<ConversationTurnResponse>.ErrorResponse("An error occurred while creating the message");
        }

        var (reply, error) = await TryMentorReplyAsync(session, userId, cancellationToken);

        var turn = new ConversationTurnResponse
        {
            UserMessage = ToResponse(userMessage),
            MentorReply = reply is null ? null : ToResponse(reply),
            MentorError = error
        };

        return ApiResponse<ConversationTurnResponse>.SuccessResponse(turn,
            reply is null ? "Message saved; mentor reply pending" : "Message created successfully");
    }

    public async Task<ApiResponse<MessageResponse>> RequestMentorReplyAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        StudySession? session;
        try
        {
            session = await _sessions.GetOwnedAsync(sessionId, userId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error loading study session for mentor reply");
            return ApiResponse<MessageResponse>.ErrorResponse("An error occurred while requesting the mentor reply");
        }

        if (session is null)
        {
            return ApiResponse<MessageResponse>.ErrorResponse(NotFound);
        }

        if (!session.AwaitsMentorReply)
        {
            return ApiResponse<MessageResponse>.ErrorResponse(NoPendingMessage);
        }

        var (reply, error) = await TryMentorReplyAsync(session, userId, cancellationToken);

        return reply is null
            ? ApiResponse<MessageResponse>.ErrorResponse(error!)
            : ApiResponse<MessageResponse>.SuccessResponse(ToResponse(reply), "Mentor reply created successfully");
    }

    /// <summary>
    /// Aplica os limites de custo, chama o mentor e grava a resposta (segundo commit).
    /// Nunca lança por falha do provedor: devolve o motivo para o chamador.
    /// </summary>
    private async Task<(Message? Reply, string? Error)> TryMentorReplyAsync(StudySession session, string userId, CancellationToken cancellationToken)
    {
        // O teto é checado antes da chamada: a última resposta pode passar dele em até MaxOutputTokens + contexto.
        if (session.TokensUsed >= _mentorOptions.MaxTokensPerSession)
        {
            return (null, SessionTokenLimit);
        }

        try
        {
            var startOfDay = Now().Date;
            var repliesToday = await _queries.CountMentorRepliesSinceAsync(userId, startOfDay, cancellationToken);
            if (repliesToday >= _mentorOptions.MaxRepliesPerUserPerDay)
            {
                return (null, DailyReplyLimit);
            }

            MentorReply answer;
            try
            {
                answer = await _mentor.ReplyAsync(MentorConversation.BuildRequest(session, _mentorOptions), cancellationToken);
            }
            catch (MentorUnavailableException ex)
            {
                _logger.LogWarning(ex, "Mentor unavailable for session {SessionId}", session.Id);
                return (null, MentorUnavailable);
            }

            var reply = session.AddMentorReply(
                MessageContent.From(answer.Content),
                TokenUsage.Of(answer.InputTokens, answer.OutputTokens),
                Now());
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return (reply, null);
        }
        catch (DomainException ex)
        {
            _logger.LogWarning(ex, "Mentor reply rejected by the domain for session {SessionId}", session.Id);
            return (null, MentorUnavailable);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error creating mentor reply for session {SessionId}", session.Id);
            return (null, MentorUnavailable);
        }
    }

    private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

    private static StudySessionResponse ToResponse(StudySession session) => new()
    {
        Id = session.Id,
        Title = session.Title.Value,
        Topic = session.Topic.Value,
        Level = session.Level,
        CreatedAt = session.CreatedAt,
        UpdatedAt = session.UpdatedAt,
        MessageCount = session.Messages.Count
    };

    private static MessageResponse ToResponse(Message message) => new()
    {
        Id = message.Id,
        StudySessionId = message.StudySessionId,
        Role = message.Role,
        Content = message.Content.Value,
        CreatedAt = message.CreatedAt
    };
}
