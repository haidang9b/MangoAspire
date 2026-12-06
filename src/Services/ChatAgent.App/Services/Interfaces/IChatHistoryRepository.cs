using ChatAgent.App.Data.Entities;
using ChatAgent.App.Dtos;
using Mango.Core.Pagination;

namespace ChatAgent.App.Services.Interfaces;

public interface IChatHistoryRepository
{
    Task<PaginatedItems<ChatMessageDto>> GetRecentMessagesAsync(string userId, int pageSize, int pageIndex, CancellationToken cancellationToken);
    Task AddMessageAsync(ChatMessage message, CancellationToken cancellationToken);
    Task ClearHistoryAsync(string userId, CancellationToken cancellationToken);
}
