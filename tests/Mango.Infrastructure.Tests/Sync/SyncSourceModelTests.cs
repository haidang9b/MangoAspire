using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Mango.Infrastructure.Tests.Sync;

public class SyncSourceModelTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();

    [Fact]
    public void ApplySyncSourceConfiguration_When_EntityIsSyncSource_Then_MapsRevisionAndIsDeletedWithDefaults()
    {
        // Arrange
        using var context = new SyncTestDbContext(SyncTestDbContext.Options(_databaseName));

        // Act
        var entityType = DesignTimeModel(context).FindEntityType(typeof(TestItem))!;

        // Assert
        var revision = entityType.FindProperty(nameof(TestItem.Revision))!;
        revision.IsNullable.ShouldBeFalse();
        revision.GetDefaultValue().ShouldBe(0L);

        var isDeleted = entityType.FindProperty(nameof(TestItem.IsDeleted))!;
        isDeleted.IsNullable.ShouldBeFalse();
        isDeleted.GetDefaultValue().ShouldBe(false);

        entityType.FindDeclaredQueryFilter(SyncSourceModelExtensions.SoftDeleteFilter).ShouldNotBeNull();
    }

    [Fact]
    public void ApplySyncSourceConfiguration_When_Applied_Then_MapsSyncEpochTable()
    {
        // Arrange
        using var context = new SyncTestDbContext(SyncTestDbContext.Options(_databaseName));

        // Act
        var entityType = DesignTimeModel(context).FindEntityType(typeof(SyncEpoch))!;

        // Assert
        entityType.GetTableName().ShouldBe("sync_epoch");
        entityType.FindPrimaryKey()!.Properties.ShouldHaveSingleItem().Name.ShouldBe(nameof(SyncEpoch.Id));
        entityType.FindProperty(nameof(SyncEpoch.Id))!.ValueGenerated.ShouldBe(ValueGenerated.Never);
        entityType.FindProperty(nameof(SyncEpoch.Epoch))!.GetDefaultValueSql().ShouldBe("gen_random_uuid()");
    }

    [Fact]
    public async Task Query_When_ItemSoftDeleted_Then_HiddenUnlessFiltersIgnored()
    {
        // Arrange
        var deleted = new TestItem { Id = Guid.NewGuid(), Name = "deleted", IsDeleted = true };
        var live = new TestItem { Id = Guid.NewGuid(), Name = "live" };
        await using (var seed = new SyncTestDbContext(SyncTestDbContext.Options(_databaseName)))
        {
            seed.Items.AddRange(deleted, live);
            await seed.SaveChangesAsync();
        }

        await using var context = new SyncTestDbContext(SyncTestDbContext.Options(_databaseName));

        // Act
        var visible = await context.Items.Select(i => i.Id).ToListAsync();
        var found = await context.Items.FindAsync(deleted.Id);
        var all = await context.Items.IgnoreQueryFilters().Select(i => i.Id).ToListAsync();
        var withoutSoftDelete = await context.Items
            .IgnoreQueryFilters([SyncSourceModelExtensions.SoftDeleteFilter])
            .Select(i => i.Id)
            .ToListAsync();

        // Assert
        visible.ShouldBe([live.Id]);
        found.ShouldBeNull();
        all.ShouldBe([deleted.Id, live.Id], ignoreOrder: true);
        withoutSoftDelete.ShouldBe([deleted.Id, live.Id], ignoreOrder: true);
    }

    [Fact]
    public async Task ApplySyncSourceConfiguration_When_EntityHasOwnNamedFilter_Then_BothFiltersApply()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<OwnFilterDbContext>().UseInMemoryDatabase(_databaseName).Options;
        await using (var seed = new OwnFilterDbContext(options))
        {
            seed.Items.AddRange(
                new TestItem { Id = Guid.NewGuid(), Name = "live" },
                new TestItem { Id = Guid.NewGuid(), Name = "archived" },
                new TestItem { Id = Guid.NewGuid(), Name = "deleted", IsDeleted = true });
            await seed.SaveChangesAsync();
        }

        await using var context = new OwnFilterDbContext(options);

        // Act
        var visible = await context.Items.Select(i => i.Name).ToListAsync();

        // Assert
        visible.ShouldBe(["live"]);
        context.Model.FindEntityType(typeof(TestItem))!.GetDeclaredQueryFilters()
            .Select(f => f.Key)
            .ShouldBe([OwnFilterDbContext.ArchivedFilter, SyncSourceModelExtensions.SoftDeleteFilter], ignoreOrder: true);
    }

    private static IModel DesignTimeModel(DbContext context)
        => context.GetService<IDesignTimeModel>().Model;

    /// <summary>A source whose entity brings its own named filter before the sync configuration runs.</summary>
    private sealed class OwnFilterDbContext(DbContextOptions<OwnFilterDbContext> options) : DbContext(options)
    {
        public const string ArchivedFilter = "NotArchived";

        public DbSet<TestItem> Items => Set<TestItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TestItem>().HasQueryFilter(ArchivedFilter, i => i.Name != "archived");
            modelBuilder.ApplySyncSourceConfiguration();
        }
    }
}
