using System.ComponentModel.DataAnnotations;
using RagChat.Api.Chat;

namespace RagChat.UnitTests;

public sealed class ChatRequestTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Null_history_or_entry_has_one_history_error(bool nullEntry)
    {
        var request = new ChatRequest { Question = "Hi", History = nullEntry ? [null!] : null! };

        var error = Assert.Single(request.Validate(new ValidationContext(request)));

        Assert.Equal([nameof(ChatRequest.History)], error.MemberNames);
    }

    [Fact]
    public void GetSearchText_returns_the_question_when_there_is_no_history()
    {
        var request = new ChatRequest { Question = "How long is a refund?" };

        Assert.Equal("How long is a refund?", request.GetSearchText());
    }

    [Fact]
    public void GetSearchText_adds_the_last_user_turn_for_a_follow_up_question()
    {
        var request = new ChatRequest
        {
            Question = "And for shoes?",
            History =
            [
                new ChatTurn { Role = ChatRole.User, Content = "Hello" },
                new ChatTurn { Role = ChatRole.Assistant, Content = "Hi" },
                new ChatTurn { Role = ChatRole.User, Content = "How long is a refund?" },
                new ChatTurn { Role = ChatRole.Assistant, Content = "14 days [1]." },
            ],
        };

        Assert.Equal("How long is a refund?\nAnd for shoes?", request.GetSearchText());
    }
}
