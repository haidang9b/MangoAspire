using ChatAgent.App.Data.Entities;
using ChatAgent.App.Services;
using Shouldly;

namespace ChatAgent.App.Tests.Services;

public class ChatAvailabilityTests
{
    private static async Task<bool> IsEnabledAsync(string? value, bool isDeleted = false)
    {
        await using var dbContext = TestChatAgentDbContext.Create();
        if (value is not null)
        {
            dbContext.StoreSettings.Add(new StoreSetting
            {
                Id = "chat.enabled",
                Value = value,
                ValueType = "Boolean",
                IsDeleted = isDeleted
            });
            await dbContext.SaveChangesAsync();
        }

        return await new ChatAvailability(dbContext).IsEnabledAsync(CancellationToken.None);
    }

    [Fact]
    public async Task IsEnabledAsync_When_RowMissing_Then_True() =>
        (await IsEnabledAsync(null)).ShouldBeTrue();

    [Fact]
    public async Task IsEnabledAsync_When_False_Then_False() =>
        (await IsEnabledAsync("false")).ShouldBeFalse();

    [Fact]
    public async Task IsEnabledAsync_When_True_Then_True() =>
        (await IsEnabledAsync("true")).ShouldBeTrue();

    [Fact]
    public async Task IsEnabledAsync_When_ValueIsUppercaseFalse_Then_False() =>
        (await IsEnabledAsync("FALSE")).ShouldBeFalse();

    [Fact]
    public async Task IsEnabledAsync_When_ValueUnparsable_Then_True() =>
        (await IsEnabledAsync("maybe")).ShouldBeTrue();

    [Fact]
    public async Task IsEnabledAsync_When_RowTombstoned_Then_True() =>
        (await IsEnabledAsync("false", isDeleted: true)).ShouldBeTrue();
}
