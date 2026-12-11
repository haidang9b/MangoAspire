using Mango.Web.Models;
using Mango.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mango.Web.Controllers;

[Authorize]
public class ChatController : Controller
{
    private readonly ChatService _chatService;

    public ChatController(ChatService chatService)
    {
        _chatService = chatService;
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> SendMessage([FromBody] PromptRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Content))
        {
            return BadRequest("Message cannot be empty.");
        }

        await using var enumerator = _chatService.SendPromptAsync(request).GetAsyncEnumerator(HttpContext.RequestAborted);

        // A refusal surfaces on the first read, so peek before committing to an event stream.
        bool hasItem;
        try
        {
            hasItem = await enumerator.MoveNextAsync();
        }
        catch (ChatDisabledException)
        {
            return StatusCode(503, new { code = "chat_disabled" });
        }

        Response.Headers.Append("Content-Type", "text/event-stream");

        while (hasItem)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(enumerator.Current);
            await Response.WriteAsync($"data: {json}\n\n");
            await Response.Body.FlushAsync();
            hasItem = await enumerator.MoveNextAsync();
        }

        return new EmptyResult();
    }

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> GetHistory(int pageSize = 10, int pageIndex = 1)
    {
        var history = await _chatService.GetChatHistoryAsync(pageSize, pageIndex);
        return Ok(history);
    }
}
