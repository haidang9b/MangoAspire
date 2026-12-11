using ChatAgent.App.Data.Enums;
using ChatAgent.App.Guards;
using System.Text.Json.Serialization;

namespace ChatAgent.App.Dtos;

public class ChatMessageDto
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
    public ChatMessageRole Role { get; set; }
    public required string Content { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Lets a cold history load keep a blocked question out of the prompt. Not serialised: guard
    /// verdicts are internal, and the history endpoint's payload stays as it was.
    /// </summary>
    [JsonIgnore]
    public ReviewVerdictKind? ReviewVerdict { get; set; }
}
