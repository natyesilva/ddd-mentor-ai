namespace DddMentorAI.Application.Mentor;

/// <summary>
/// Limites de custo do mentor. Vêm da seção "Mentor" da configuração.
/// </summary>
public sealed class MentorOptions
{
    public const string SectionName = "Mentor";

    /// <summary>Teto de tokens por resposta (max_tokens enviado ao provedor).</summary>
    public int MaxOutputTokens { get; set; } = 1024;

    /// <summary>Quantas mensagens mais recentes vão como contexto.</summary>
    public int HistoryWindow { get; set; } = 20;

    /// <summary>Teto de tokens somados (entrada + saída) por sessão.</summary>
    public int MaxTokensPerSession { get; set; } = 50_000;

    /// <summary>Respostas do mentor por usuário por dia (UTC).</summary>
    public int MaxRepliesPerUserPerDay { get; set; } = 30;
}
