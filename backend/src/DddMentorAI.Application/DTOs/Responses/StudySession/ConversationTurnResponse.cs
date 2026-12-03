namespace DddMentorAI.Application.DTOs.Responses.StudySession;

/// <summary>
/// Resultado do envio de uma mensagem: a mensagem do usuário (sempre gravada) e a resposta do mentor,
/// que pode faltar quando o provedor falha ou um limite de custo é atingido.
/// Nesse caso <see cref="MentorError"/> explica o motivo e a resposta pode ser pedida de novo
/// em POST /api/studysessions/{id}/mentor-reply.
/// </summary>
public class ConversationTurnResponse
{
    public MessageResponse? UserMessage { get; set; }
    public MessageResponse? MentorReply { get; set; }
    public string? MentorError { get; set; }
}
