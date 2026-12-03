using DddMentorAI.Application.DTOs.Requests.StudySession;
using DddMentorAI.Application.DTOs.Responses.StudySession;
using DddMentorAI.Application.DTOs.Responses;

namespace DddMentorAI.Application.Interfaces.Services;

/// <summary>
/// Casos de uso de sessão de estudo.
/// </summary>
public interface IStudySessionService
{
    /// <summary>
    /// Cria uma nova sessão de estudo para o usuário autenticado.
    /// </summary>
    Task<ApiResponse<StudySessionResponse>> CreateAsync(string userId, CreateStudySessionRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lista todas as sessões do usuário autenticado.
    /// </summary>
    Task<ApiResponse<List<StudySessionResponse>>> GetAllAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Obtém os detalhes de uma sessão específica do usuário autenticado.
    /// </summary>
    Task<ApiResponse<StudySessionDetailsResponse>> GetByIdAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lista todas as mensagens de uma sessão do usuário autenticado.
    /// </summary>
    Task<ApiResponse<List<MessageResponse>>> GetMessagesAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Grava a mensagem do usuário e, em seguida, tenta obter a resposta do mentor.
    /// A mensagem do usuário fica salva mesmo quando a resposta falha.
    /// </summary>
    Task<ApiResponse<ConversationTurnResponse>> CreateMessageAsync(string userId, Guid sessionId, CreateMessageRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pede de novo a resposta do mentor para a pergunta pendente (após falha ou limite).
    /// </summary>
    Task<ApiResponse<MessageResponse>> RequestMentorReplyAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default);
}
