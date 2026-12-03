using DddMentorAI.Application.DTOs.Requests.StudySession;
using DddMentorAI.Application.DTOs.Responses.StudySession;
using DddMentorAI.Application.Interfaces.Persistence;
using DddMentorAI.Application.Interfaces.Queries;
using DddMentorAI.Application.Interfaces.Services;
using DddMentorAI.Application.Mentor;
using DddMentorAI.Application.Services;
using DddMentorAI.Domain.Entities;
using DddMentorAI.Domain.Enums;
using DddMentorAI.Domain.Repositories;
using DddMentorAI.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;

namespace DddMentorAI.UnitTests.Application;

public class StudySessionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeRepository _repository = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FixedClock _clock = new(Now);
    private readonly FakeMentor _mentor = new();
    private readonly FakeQueries _queries = new();
    private readonly MentorOptions _options = new()
    {
        MaxOutputTokens = 1024,
        HistoryWindow = 20,
        MaxTokensPerSession = 50_000,
        MaxRepliesPerUserPerDay = 30
    };

    private StudySessionService CreateService() =>
        new(_repository, _queries, _unitOfWork, _mentor, _options, _clock, NullLogger<StudySessionService>.Instance);

    [Fact]
    public async Task CreateAsync_persists_session_using_clock()
    {
        var result = await CreateService().CreateAsync("user-1",
            new CreateStudySessionRequest { Title = "Agregados", Topic = "Fronteiras", Level = StudyLevel.Intermediate });

        Assert.True(result.Success);
        Assert.Equal(1, _unitOfWork.Saves);
        var saved = Assert.Single(_repository.Sessions);
        Assert.Equal(Now.UtcDateTime, saved.CreatedAt);
        Assert.Equal(saved.Id, result.Data!.Id);
    }

    [Fact]
    public async Task CreateAsync_returns_domain_error_without_saving()
    {
        var result = await CreateService().CreateAsync("user-1",
            new CreateStudySessionRequest { Title = "   ", Topic = "Fronteiras", Level = StudyLevel.Beginner });

        Assert.False(result.Success);
        Assert.Equal("Title is required", result.Message);
        Assert.Equal(0, _unitOfWork.Saves);
        Assert.Empty(_repository.Sessions);
    }

    [Fact]
    public async Task CreateMessageAsync_saves_user_message_then_mentor_reply()
    {
        var session = _repository.Seed("user-1", Now.UtcDateTime.AddHours(-1));

        var result = await CreateService().CreateMessageAsync("user-1", session.Id,
            new CreateMessageRequest { Content = "O que é um agregado?" });

        Assert.True(result.Success);
        Assert.Equal(2, _unitOfWork.Saves);
        Assert.Equal(2, session.Messages.Count);
        Assert.Equal(Now.UtcDateTime, session.UpdatedAt);
        Assert.Equal(MessageRole.User, result.Data!.UserMessage!.Role);
        Assert.Equal(MessageRole.Assistant, result.Data.MentorReply!.Role);
        Assert.Equal(FakeMentor.Answer, result.Data.MentorReply.Content);
        Assert.Null(result.Data.MentorError);
        Assert.Equal(FakeMentor.InputTokens + FakeMentor.OutputTokens, session.TokensUsed);
    }

    [Fact]
    public async Task CreateMessageAsync_sends_level_prompt_history_and_output_ceiling()
    {
        var session = _repository.Seed("user-1", Now.UtcDateTime.AddHours(-1));

        await CreateService().CreateMessageAsync("user-1", session.Id, new CreateMessageRequest { Content = "O que é um agregado?" });

        var request = Assert.Single(_mentor.Requests);
        Assert.Contains("beginner", request.SystemPrompt);
        Assert.Contains("Fronteiras", request.SystemPrompt);
        Assert.Equal(1024, request.MaxOutputTokens);
        var turn = Assert.Single(request.History);
        Assert.Equal(new MentorTurn(MessageRole.User, "O que é um agregado?"), turn);
    }

    [Fact]
    public async Task CreateMessageAsync_keeps_user_message_when_mentor_fails()
    {
        var session = _repository.Seed("user-1", Now.UtcDateTime.AddHours(-1));
        _mentor.FailWith = new MentorUnavailableException("provider down");

        var result = await CreateService().CreateMessageAsync("user-1", session.Id,
            new CreateMessageRequest { Content = "O que é um agregado?" });

        Assert.True(result.Success);
        Assert.Equal(1, _unitOfWork.Saves);
        var saved = Assert.Single(session.Messages);
        Assert.Equal(MessageRole.User, saved.Role);
        Assert.Null(result.Data!.MentorReply);
        Assert.NotNull(result.Data.MentorError);
        Assert.True(session.AwaitsMentorReply);
    }

    [Fact]
    public async Task CreateMessageAsync_skips_mentor_when_daily_limit_is_reached()
    {
        var session = _repository.Seed("user-1", Now.UtcDateTime.AddHours(-1));
        _queries.RepliesToday = 30;

        var result = await CreateService().CreateMessageAsync("user-1", session.Id, new CreateMessageRequest { Content = "oi" });

        Assert.True(result.Success);
        Assert.Empty(_mentor.Requests);
        Assert.Equal("Daily mentor reply limit reached", result.Data!.MentorError);
        Assert.Equal(Now.UtcDateTime.Date, _queries.LastSince);
        Assert.Single(session.Messages);
    }

    [Fact]
    public async Task CreateMessageAsync_skips_mentor_when_session_token_ceiling_is_reached()
    {
        var session = _repository.Seed("user-1", Now.UtcDateTime.AddHours(-1));
        session.AddUserMessage(MessageContent.From("pergunta"), Now.UtcDateTime.AddMinutes(-30));
        session.AddMentorReply(MessageContent.From("resposta"), TokenUsage.Of(40_000, 10_000), Now.UtcDateTime.AddMinutes(-29));

        var result = await CreateService().CreateMessageAsync("user-1", session.Id, new CreateMessageRequest { Content = "mais uma" });

        Assert.True(result.Success);
        Assert.Empty(_mentor.Requests);
        Assert.Equal("This session reached its token limit for mentor replies", result.Data!.MentorError);
    }

    [Fact]
    public async Task RequestMentorReplyAsync_answers_pending_message()
    {
        var session = _repository.Seed("user-1", Now.UtcDateTime.AddHours(-1));
        session.AddUserMessage(MessageContent.From("pergunta sem resposta"), Now.UtcDateTime.AddMinutes(-5));

        var result = await CreateService().RequestMentorReplyAsync("user-1", session.Id);

        Assert.True(result.Success);
        Assert.Equal(MessageRole.Assistant, result.Data!.Role);
        Assert.Equal(1, _unitOfWork.Saves);
        Assert.False(session.AwaitsMentorReply);
    }

    [Fact]
    public async Task RequestMentorReplyAsync_rejects_when_nothing_is_pending()
    {
        var session = _repository.Seed("user-1", Now.UtcDateTime.AddHours(-1));

        var result = await CreateService().RequestMentorReplyAsync("user-1", session.Id);

        Assert.False(result.Success);
        Assert.Equal("There is no user message waiting for a mentor reply", result.Message);
        Assert.Empty(_mentor.Requests);
        Assert.Equal(0, _unitOfWork.Saves);
    }

    [Fact]
    public async Task RequestMentorReplyAsync_hides_sessions_of_other_users()
    {
        var session = _repository.Seed("owner", Now.UtcDateTime.AddHours(-1));
        session.AddUserMessage(MessageContent.From("pergunta"), Now.UtcDateTime.AddMinutes(-5));

        var result = await CreateService().RequestMentorReplyAsync("intruder", session.Id);

        Assert.False(result.Success);
        Assert.Equal("Study session not found", result.Message);
        Assert.Empty(_mentor.Requests);
    }

    [Fact]
    public async Task CreateMessageAsync_hides_sessions_of_other_users()
    {
        var session = _repository.Seed("owner", Now.UtcDateTime);

        var result = await CreateService().CreateMessageAsync("intruder", session.Id,
            new CreateMessageRequest { Content = "oi" });

        Assert.False(result.Success);
        Assert.Equal("Study session not found", result.Message);
        Assert.Empty(session.Messages);
        Assert.Equal(0, _unitOfWork.Saves);
    }

    private sealed class FakeRepository : IStudySessionRepository
    {
        public List<StudySession> Sessions { get; } = new();

        public StudySession Seed(string userId, DateTime createdAt)
        {
            var session = StudySession.Start(userId, SessionTitle.From("Agregados"), StudyTopic.From("Fronteiras"), StudyLevel.Beginner, createdAt);
            Sessions.Add(session);
            return session;
        }

        public Task<StudySession?> GetOwnedAsync(Guid sessionId, string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Sessions.FirstOrDefault(s => s.Id == sessionId && s.IsOwnedBy(userId)));

        public void Add(StudySession session) => Sessions.Add(session);
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Saves { get; private set; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            Saves++;
            return Task.FromResult(1);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedClock(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class FakeMentor : IMentorAssistant
    {
        public const string Answer = "Um agregado é uma fronteira de consistência.";
        public const int InputTokens = 300;
        public const int OutputTokens = 120;

        public List<MentorRequest> Requests { get; } = new();
        public Exception? FailWith { get; set; }

        public Task<MentorReply> ReplyAsync(MentorRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return FailWith is null
                ? Task.FromResult(new MentorReply(Answer, InputTokens, OutputTokens))
                : Task.FromException<MentorReply>(FailWith);
        }
    }

    private sealed class FakeQueries : IStudySessionQueries
    {
        public int RepliesToday { get; set; }
        public DateTime? LastSince { get; private set; }

        public Task<int> CountMentorRepliesSinceAsync(string userId, DateTime sinceUtc, CancellationToken cancellationToken = default)
        {
            LastSince = sinceUtc;
            return Task.FromResult(RepliesToday);
        }

        public Task<List<StudySessionResponse>> ListByUserAsync(string userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<StudySessionDetailsResponse?> GetDetailsAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<List<MessageResponse>?> GetMessagesAsync(string userId, Guid sessionId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
