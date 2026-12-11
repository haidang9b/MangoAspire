using EventBus.Events;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ShoppingCart.API.Tests.Features.Carts;

public class UpsertCartTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private readonly Mock<ICurrentUserContext> _currentUserContextMock;
    private readonly ShoppingCartDbContext _dbContext;

    public UpsertCartTests()
    {
        _currentUserContextMock = new Mock<ICurrentUserContext>();
        _dbContext = CreateDbContext();
    }

    /// <summary>A context on this test's in-memory store; contexts share the data.</summary>
    private ShoppingCartDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .AddInterceptors(interceptors)
            .Options;
        return new ShoppingCartDbContext(options);
    }

    /// <summary>
    /// Simulates a concurrent request creating the user's cart between the handler's read and its
    /// insert: on the first save it commits <c>competingWrite</c> through another context, then fails
    /// the save the way PostgreSQL does when the unique index on <c>cart_headers.user_id</c> rejects the
    /// second cart. EF InMemory does not enforce unique indexes, so it cannot raise this by itself.
    /// </summary>
    private sealed class ConcurrentCartCreationInterceptor(
        Func<Task> competingWrite,
        string constraintName = "ix_cart_headers_user_id") : SaveChangesInterceptor
    {
        public int ViolationsRaised { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (ViolationsRaised > 0)
            {
                return result;
            }

            ViolationsRaised++;
            await competingWrite();

            throw new DbUpdateException(
                "An error occurred while saving the entity changes.",
                new PostgresException(
                    $"duplicate key value violates unique constraint \"{constraintName}\"",
                    "ERROR",
                    "ERROR",
                    PostgresErrorCodes.UniqueViolation,
                    constraintName: constraintName));
        }
    }

    /// <summary>
    /// Adds a product to the locally replicated products table. The handler
    /// requires one to exist, mirroring the foreign key on cart_details.
    /// </summary>
    private async Task<Guid> SeedProductAsync(Guid? productId = null)
    {
        var id = productId ?? Guid.NewGuid();

        _dbContext.Products.Add(new Product
        {
            Id = id,
            Name = "Test Product",
            Price = 9.99m,
            Description = "Test Description",
            CategoryName = "Test Category",
            ImageUrl = "http://localhost/test.png"
        });
        await _dbContext.SaveChangesAsync();

        return id;
    }

    [Fact]
    public async Task HandleAsync_When_NewCart_Then_CreatesHeaderAndDetails()
    {
        // Arrange
        var userId = "test-user-id";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync();

        var handler = new UpsertCart.Handler(_dbContext, _currentUserContextMock.Object);

        var requestDto = new AddToCartRequestDto
        {
            ProductId = productId,
            Count = 2,
            CouponCode = "DISCOUNT10"
        };
        var command = new UpsertCart.Command { Cart = requestDto };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();

        var savedHeader = await _dbContext.CartHeaders.FirstOrDefaultAsync(h => h.UserId == userId);
        savedHeader.ShouldNotBeNull();
        // UpsertCart no longer honours a coupon code on the request. ApplyCoupon is the only
        // path that sets one, and it verifies the code exists first; accepting it here was a way
        // to store an unverified code by a side door.
        savedHeader.CouponCode.ShouldBe(string.Empty);

        var savedDetails = await _dbContext.CartDetails.FirstOrDefaultAsync(d => d.CartHeaderId == savedHeader.Id);
        savedDetails.ShouldNotBeNull();
        savedDetails.ProductId.ShouldBe(requestDto.ProductId);
        savedDetails.Count.ShouldBe(2);
    }

    [Fact]
    public async Task HandleAsync_When_ExistingCartOldProduct_Then_UpdatesExistingDetailsCount()
    {
        // Arrange
        var userId = "test-user-id";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync();

        var existingHeader = new CartHeader { Id = Guid.NewGuid(), UserId = userId, CouponCode = "OLDCODE" };
        var existingDetail = new CartDetails { Id = Guid.NewGuid(), CartHeaderId = existingHeader.Id, ProductId = productId, Count = 1 };

        _dbContext.CartHeaders.Add(existingHeader);
        _dbContext.CartDetails.Add(existingDetail);
        await _dbContext.SaveChangesAsync();

        var handler = new UpsertCart.Handler(_dbContext, _currentUserContextMock.Object);

        var requestDto = new AddToCartRequestDto
        {
            ProductId = productId,
            Count = 3,
            CouponCode = "NEWDISCOUNT"
        };
        var command = new UpsertCart.Command { Cart = requestDto };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();

        var updatedHeader = await _dbContext.CartHeaders.FirstOrDefaultAsync(h => h.UserId == userId);
        updatedHeader.ShouldNotBeNull();
        updatedHeader.CouponCode.ShouldBe("OLDCODE");

        var updatedDetail = await _dbContext.CartDetails.FirstOrDefaultAsync(d => d.CartHeaderId == updatedHeader.Id && d.ProductId == productId);
        updatedDetail.ShouldNotBeNull();
        updatedDetail.Count.ShouldBe(4); // 1 originally + 3 newly added
    }

    [Fact]
    public async Task HandleAsync_When_ExistingCartNewProduct_Then_CreatesNewDetails()
    {
        // Arrange
        var userId = "test-user-id";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var existingProductId = await SeedProductAsync();
        var newProductId = await SeedProductAsync();

        var existingHeader = new CartHeader { Id = Guid.NewGuid(), UserId = userId, CouponCode = "OLDCODE" };
        var existingDetail = new CartDetails { Id = Guid.NewGuid(), CartHeaderId = existingHeader.Id, ProductId = existingProductId, Count = 1 };

        _dbContext.CartHeaders.Add(existingHeader);
        _dbContext.CartDetails.Add(existingDetail);
        await _dbContext.SaveChangesAsync();

        var handler = new UpsertCart.Handler(_dbContext, _currentUserContextMock.Object);

        var requestDto = new AddToCartRequestDto
        {
            ProductId = newProductId,
            Count = 5,
            CouponCode = "FREESHIPPING"
        };
        var command = new UpsertCart.Command { Cart = requestDto };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();

        var totalDetailsCount = await _dbContext.CartDetails.CountAsync(d => d.CartHeaderId == existingHeader.Id);
        totalDetailsCount.ShouldBe(2);

        var newDetail = await _dbContext.CartDetails.FirstOrDefaultAsync(d => d.CartHeaderId == existingHeader.Id && d.ProductId == newProductId);
        newDetail.ShouldNotBeNull();
        newDetail.Count.ShouldBe(5);

        var updatedHeader = await _dbContext.CartHeaders.FirstOrDefaultAsync(h => h.UserId == userId);
        updatedHeader.CouponCode.ShouldBe("OLDCODE");
    }

    [Fact]
    public async Task HandleAsync_When_ProductNotReplicated_Then_ThrowsDataVerificationException()
    {
        // Arrange
        var userId = "test-user-id";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var handler = new UpsertCart.Handler(_dbContext, _currentUserContextMock.Object);

        // No product seeded, mirroring a product this service has not received
        // from CDC yet.
        var command = new UpsertCart.Command
        {
            Cart = new AddToCartRequestDto
            {
                ProductId = Guid.NewGuid(),
                Count = 1,
                CouponCode = null
            }
        };

        // Act / Assert
        await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(command, CancellationToken.None));

        (await _dbContext.CartHeaders.AnyAsync()).ShouldBeFalse();
        (await _dbContext.CartDetails.AnyAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_ProductTombstoned_Then_ThrowsDataVerificationException()
    {
        // Arrange
        _currentUserContextMock.Setup(c => c.UserId).Returns("test-user-id");
        var productId = await SeedProductAsync();
        var product = await _dbContext.Products.SingleAsync(p => p.Id == productId);
        product.IsDeleted = true;
        product.SourceEpoch = Guid.NewGuid();
        product.SourceRevision = 3;
        await _dbContext.SaveChangesAsync();

        var handler = new UpsertCart.Handler(_dbContext, _currentUserContextMock.Object);
        var command = new UpsertCart.Command
        {
            Cart = new AddToCartRequestDto { ProductId = productId, Count = 1, CouponCode = null }
        };

        // Act / Assert
        await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(command, CancellationToken.None));

        (await _dbContext.CartDetails.AnyAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_CartCreatedConcurrently_Then_AddsLineToThatCart()
    {
        // Arrange
        var userId = "test-user-id";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync();
        var winningCartId = Guid.NewGuid();

        // The user's other request creates the cart after this handler found none.
        var interceptor = new ConcurrentCartCreationInterceptor(async () =>
        {
            await using var otherRequest = CreateDbContext();
            otherRequest.CartHeaders.Add(new CartHeader { Id = winningCartId, UserId = userId, CouponCode = string.Empty });
            await otherRequest.SaveChangesAsync();
        });
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new UpsertCart.Handler(handlerContext, _currentUserContextMock.Object);

        var command = new UpsertCart.Command
        {
            Cart = new AddToCartRequestDto { ProductId = productId, Count = 2, CouponCode = null }
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();
        interceptor.ViolationsRaised.ShouldBe(1);

        await using var reader = CreateDbContext();
        var cart = (await reader.CartHeaders.Where(h => h.UserId == userId).ToListAsync()).ShouldHaveSingleItem();
        cart.Id.ShouldBe(winningCartId);

        var line = (await reader.CartDetails.Where(d => d.CartHeaderId == winningCartId).ToListAsync()).ShouldHaveSingleItem();
        line.ProductId.ShouldBe(productId);
        line.Count.ShouldBe(2);
    }

    [Fact]
    public async Task HandleAsync_When_CartCreatedConcurrently_Then_KeepsOtherPendingChanges()
    {
        // Arrange: something else on the same unit of work (here an outbox message) is pending when
        // the concurrent-cart recovery runs. Only the rejected cart entities may be dropped.
        var userId = "test-user-id";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync();
        var winningCartId = Guid.NewGuid();
        var interceptor = new ConcurrentCartCreationInterceptor(async () =>
        {
            await using var otherRequest = CreateDbContext();
            otherRequest.CartHeaders.Add(new CartHeader { Id = winningCartId, UserId = userId, CouponCode = string.Empty });
            await otherRequest.SaveChangesAsync();
        });
        await using var handlerContext = CreateDbContext(interceptor);
        var pendingEvent = new PendingTestEvent();
        new DbContextOutbox(handlerContext).Enqueue(pendingEvent);
        var handler = new UpsertCart.Handler(handlerContext, _currentUserContextMock.Object);

        var command = new UpsertCart.Command
        {
            Cart = new AddToCartRequestDto { ProductId = productId, Count = 1, CouponCode = null }
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        interceptor.ViolationsRaised.ShouldBe(1);

        await using var reader = CreateDbContext();
        (await reader.Set<OutboxMessage>().SingleAsync()).Id.ShouldBe(pendingEvent.Id);
        (await reader.CartDetails.Where(d => d.CartHeaderId == winningCartId).ToListAsync()).ShouldHaveSingleItem();
    }

    private sealed record PendingTestEvent : IntegrationEvent;

    [Fact]
    public async Task HandleAsync_When_OtherUniqueConstraintViolated_Then_RethrowsDbUpdateException()
    {
        // Arrange
        var userId = "test-user-id";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync();
        var interceptor = new ConcurrentCartCreationInterceptor(() => Task.CompletedTask, constraintName: "some_other_unique_index");
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new UpsertCart.Handler(handlerContext, _currentUserContextMock.Object);

        var command = new UpsertCart.Command
        {
            Cart = new AddToCartRequestDto { ProductId = productId, Count = 1, CouponCode = null }
        };

        // Act / Assert
        await Should.ThrowAsync<DbUpdateException>(() => handler.HandleAsync(command, CancellationToken.None));

        await using var reader = CreateDbContext();
        (await reader.CartHeaders.AnyAsync(h => h.UserId == userId)).ShouldBeFalse();
    }
}
