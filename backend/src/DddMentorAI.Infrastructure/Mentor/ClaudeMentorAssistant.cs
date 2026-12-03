using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using DddMentorAI.Application.Interfaces.Services;
using DddMentorAI.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace DddMentorAI.Infrastructure.Mentor;

/// <summary>
/// Adaptador do <see cref="IMentorAssistant"/> para a Claude API (SDK oficial da Anthropic).
/// Traduz falhas do provedor em <see cref="MentorUnavailableException"/>; quem decide o que fazer é a Application.
/// </summary>
public sealed class ClaudeMentorAssistant : IMentorAssistant
{
    private readonly AnthropicOptions _options;
    private readonly ILogger<ClaudeMentorAssistant> _logger;
    private readonly AnthropicClient? _client;

    public ClaudeMentorAssistant(AnthropicOptions options, ILogger<ClaudeMentorAssistant> logger)
    {
        _options = options;
        _logger = logger;

        // Sem chave a API sobe normalmente; só o mentor fica indisponível.
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            _client = new AnthropicClient
            {
                ApiKey = options.ApiKey,
                MaxRetries = options.MaxRetries,
                Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds)
            };
        }
    }

    public async Task<MentorReply> ReplyAsync(MentorRequest request, CancellationToken cancellationToken = default)
    {
        if (_client is null)
        {
            throw new MentorUnavailableException("Anthropic:ApiKey is not configured");
        }

        Message response;
        try
        {
            response = await _client.Messages.Create(new MessageCreateParams
            {
                Model = _options.Model,
                MaxTokens = request.MaxOutputTokens,
                System = request.SystemPrompt,
                // Conversa de estudo não precisa de raciocínio longo. No Opus 5.5 o thinking não pode ser
                // desligado e conta dentro de max_tokens, então esforço baixo protege o teto de saída.
                OutputConfig = new OutputConfig { Effort = Effort.Low },
                Messages = request.History.Select(ToParam).ToList()
            }, cancellationToken);
        }
        catch (AnthropicException ex)
        {
            throw new MentorUnavailableException("The AI provider failed to answer", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new MentorUnavailableException("The AI provider did not answer in time", ex);
        }

        var inputTokens = (int)response.Usage.InputTokens;
        var outputTokens = (int)response.Usage.OutputTokens;

        if (response.StopReason == "refusal")
        {
            _logger.LogWarning("Mentor request refused by the provider ({Category})", response.StopDetails?.Category);
            throw new MentorUnavailableException("The AI provider declined to answer");
        }

        var text = string.Join("\n\n", response.Content
            .Select(block => block.Value)
            .OfType<TextBlock>()
            .Select(block => block.Text)
            .Where(t => !string.IsNullOrWhiteSpace(t)))
            .Trim();

        if (text.Length == 0)
        {
            // Acontece quando o raciocínio consome todo o max_tokens. Os tokens já foram cobrados.
            _logger.LogWarning("Mentor returned no text (stop reason {StopReason}, {OutputTokens} output tokens)",
                response.StopReason, outputTokens);
            throw new MentorUnavailableException("The AI provider returned an empty answer");
        }

        if (response.StopReason == "max_tokens")
        {
            _logger.LogWarning("Mentor reply truncated at {MaxTokens} tokens", request.MaxOutputTokens);
        }

        return new MentorReply(text, inputTokens, outputTokens);
    }

    private static MessageParam ToParam(MentorTurn turn) => turn.Role switch
    {
        MessageRole.User => new UserMessageParam { Content = turn.Content },
        MessageRole.Assistant => new AssistantMessageParam { Content = turn.Content },
        _ => throw new ArgumentOutOfRangeException(nameof(turn), turn.Role, "Only user and assistant turns go to the provider")
    };
}
