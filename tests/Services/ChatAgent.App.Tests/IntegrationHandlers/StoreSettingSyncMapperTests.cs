using ChatAgent.App.Data;
using ChatAgent.App.Data.Entities;
using ChatAgent.App.IntegrationHandlers;
using EventBus.Events;
using Mango.Events.Settings;
using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace ChatAgent.App.Tests.IntegrationHandlers;

public class StoreSettingSyncMapperTests
{
    [Fact]
    public async Task ApplyAsync_When_SettingArrives_Then_ReplicaHoldsValueAndType()
    {
        // Arrange
        await using var dbContext = TestChatAgentDbContext.Create();
        var handler = new SyncEventHandler<SettingData, StoreSetting, string, StoreSettingSyncMapper, ChatAgentDbContext>(
            dbContext,
            new StoreSettingSyncMapper(),
            NullLogger<SyncEventHandler<SettingData, StoreSetting, string, StoreSettingSyncMapper, ChatAgentDbContext>>.Instance);

        // Act
        await handler.HandleAsync(
            new SyncEvent<SettingData>(Guid.NewGuid(), 1, false, new SettingData("chat.enabled", "false", "Boolean")),
            CancellationToken.None);

        // Assert
        var replica = await dbContext.StoreSettings.SingleAsync();
        replica.Id.ShouldBe("chat.enabled");
        replica.Value.ShouldBe("false");
        replica.ValueType.ShouldBe("Boolean");
        replica.SourceRevision.ShouldBe(1);
    }
}
