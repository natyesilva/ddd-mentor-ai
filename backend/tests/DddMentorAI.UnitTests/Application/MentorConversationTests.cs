using DddMentorAI.Application.Interfaces.Services;
using DddMentorAI.Application.Mentor;
using DddMentorAI.Domain.Entities;
using DddMentorAI.Domain.Enums;
using DddMentorAI.Domain.ValueObjects;

namespace DddMentorAI.UnitTests.Application;

public class MentorConversationTests
{
    private static readonly DateTime Now = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);

    private static StudySession NewSession(StudyLevel level = StudyLevel.Beginner) =>
        StudySession.Start("user-1", SessionTitle.From("Agregados"), StudyTopic.From("Invariantes"), level, Now);

    [Theory]
    [InlineData(StudyLevel.Beginner, "beginner")]
    [InlineData(StudyLevel.Intermediate, "intermediate")]
    [InlineData(StudyLevel.Advanced, "advanced")]
    public void System_prompt_depends_on_level_and_includes_topic(StudyLevel level, string expected)
    {
        var prompt = MentorConversation.SystemPromptFor(NewSession(level));

        Assert.Contains(expected, prompt);
        Assert.Contains("Invariantes", prompt);
        Assert.Contains("Agregados", prompt);
    }

    [Fact]
    public void Window_keeps_last_messages_in_order_and_starts_with_user()
    {
        var session = NewSession();
        session.AddUserMessage(MessageContent.From("p1"), Now.AddMinutes(1));
        session.AddMentorReply(MessageContent.From("r1"), TokenUsage.Of(1, 1), Now.AddMinutes(2));
        session.AddUserMessage(MessageContent.From("p2"), Now.AddMinutes(3));
        session.AddMentorReply(MessageContent.From("r2"), TokenUsage.Of(1, 1), Now.AddMinutes(4));
        session.AddUserMessage(MessageContent.From("p3"), Now.AddMinutes(5));

        // Janela de 4 pegaria r1, p2, r2, p3; a resposta solta no início sai.
        var turns = MentorConversation.Window(session.Messages, 4);

        Assert.Equal(new[] { "p2", "r2", "p3" }, turns.Select(t => t.Content));
        Assert.Equal(MessageRole.User, turns[0].Role);
    }

    [Fact]
    public void Window_merges_consecutive_user_messages()
    {
        var session = NewSession();
        session.AddUserMessage(MessageContent.From("primeira"), Now.AddMinutes(1));
        session.AddUserMessage(MessageContent.From("segunda"), Now.AddMinutes(2));

        var turn = Assert.Single(MentorConversation.Window(session.Messages, 20));

        Assert.Equal(new MentorTurn(MessageRole.User, "primeira\n\nsegunda"), turn);
    }

    [Fact]
    public void BuildRequest_uses_configured_ceiling()
    {
        var session = NewSession();
        session.AddUserMessage(MessageContent.From("p1"), Now.AddMinutes(1));

        var request = MentorConversation.BuildRequest(session, new MentorOptions { MaxOutputTokens = 512, HistoryWindow = 20 });

        Assert.Equal(512, request.MaxOutputTokens);
        Assert.Single(request.History);
    }
}
