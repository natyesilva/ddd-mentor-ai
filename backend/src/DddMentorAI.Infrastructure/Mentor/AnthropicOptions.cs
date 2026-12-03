namespace DddMentorAI.Infrastructure.Mentor;

/// <summary>
/// Configuração do provedor (seção "Anthropic"). A chave nunca fica no repositório:
/// use user-secrets em dev ("Anthropic:ApiKey") ou a variável Anthropic__ApiKey.
/// </summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>Tempo máximo por tentativa. A requisição HTTP do usuário espera a resposta (design síncrono).</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>Novas tentativas do SDK em 429/5xx/rede. Cada uma pode custar tokens e tempo.</summary>
    public int MaxRetries { get; set; } = 1;
}
