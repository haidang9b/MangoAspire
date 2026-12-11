using EventBus.Events;
using Mango.Core.Exceptions;
using Mango.Events.Settings;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Products.API.Tests.Data;

namespace Products.API.Tests.Features.Settings;

/// <summary>
/// CHAT-SWITCH-001: store settings are a sync source, and the chat switch is seeded on.
/// </summary>
public class SettingSyncTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private readonly SyncEpochCache _epochCache = new();

    [Fact]
    public async Task UpdateSetting_When_ChatEnabledSetFalse_Then_SyncEventCarriesFalse()
    {
        // Arrange: the seeded row, revision 0
        await using (var seed = CreateReaderContext())
        {
            await seed.Database.EnsureCreatedAsync();
        }

        await using (var epochContext = CreateReaderContext())
        {
            await _epochCache.EnsureAsync(epochContext);
        }

        await using var context = CreateSyncContext();
        var handler = new UpdateSetting.Command.Handler(context);

        // Act
        await handler.HandleAsync(
            new UpdateSetting.Command { Key = SettingKeys.ChatEnabled, Value = "false" }, CancellationToken.None);

        // Assert
        await using var reader = CreateReaderContext();
        var rows = await reader.Set<OutboxMessage>().ToListAsync();
        var @event = rows.Select(r => r.Deserialize()).OfType<SyncEvent<SettingData>>().ShouldHaveSingleItem();
        @event.Data.Key.ShouldBe("chat.enabled");
        @event.Data.Value.ShouldBe("false");
        @event.Data.ValueType.ShouldBe("Boolean");
        @event.Revision.ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_SettingChangedConcurrently_Then_ThrowsDataVerificationException()
    {
        // Arrange: another admin saves the row after this handler read it
        await using (var seed = CreateReaderContext())
        {
            await seed.Database.EnsureCreatedAsync();
        }

        await using (var epochContext = CreateReaderContext())
        {
            await _epochCache.EnsureAsync(epochContext);
        }

        await using var context = CreateSyncContext(new ConflictingWriteInterceptor(conflicts: 1));
        var handler = new UpdateSetting.Command.Handler(context);

        // Act
        await Should.ThrowAsync<DataVerificationException>(() => handler.HandleAsync(
            new UpdateSetting.Command { Key = SettingKeys.ChatEnabled, Value = "false" }, CancellationToken.None));

        // Assert: no sync event is left behind, and the row is untouched
        await using var reader = CreateReaderContext();
        (await reader.Set<OutboxMessage>().ToListAsync()).ShouldBeEmpty();
        var stored = await reader.Settings.SingleAsync(s => s.Key == SettingKeys.ChatEnabled);
        stored.Value.ShouldBe("true");
        stored.Revision.ShouldBe(0);
    }

    [Fact]
    public void Seed_When_ModelBuilt_Then_ChatEnabledIsTrue()
    {
        // Arrange
        using var context = CreateReaderContext();

        // Act
        var seed = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Setting))!.GetSeedData()
            .Single(s => (string)s["Key"]! == "chat.enabled");

        // Assert
        seed["Value"].ShouldBe("true");
        seed["ValueType"].ShouldBe(SettingValueType.Boolean);
    }

    [Fact]
    public async Task GetSettings_When_Seeded_Then_ListsChatEnabled()
    {
        // Arrange
        await using var context = CreateReaderContext();
        await context.Database.EnsureCreatedAsync();
        var handler = new GetSettings.Query.Handler(context);

        // Act
        var result = await handler.HandleAsync(new GetSettings.Query(), CancellationToken.None);

        // Assert
        var chat = result.Data!.Single(s => s.Key == "chat.enabled");
        chat.Value.ShouldBe("true");
        chat.ValueType.ShouldBe("Boolean");
    }

    private ProductDbContext CreateSyncContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .AddInterceptors([new SyncInterceptor(_epochCache, TimeProvider.System), new OutboxInterceptor(new OutboxSignal()), .. interceptors])
            .Options;
        return new ProductDbContext(options);
    }

    private ProductDbContext CreateReaderContext()
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .Options;
        return new ProductDbContext(options);
    }
}
