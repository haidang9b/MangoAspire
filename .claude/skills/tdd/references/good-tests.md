# Good and bad tests

Setup is shortened. For complete files, see
`tests/Services/Coupons.API.Tests/Features/Coupons/RedeemCouponTests.cs` (rules and refusals) and
`tests/Services/ShoppingCart.API.Tests/Features/Carts/UpsertCartTests.cs` (a simulated race).

## Test the behaviour, not the steps

```csharp
// Good: the rule, seen through the handler's public result and the stored state.
[Fact]
public async Task HandleAsync_When_MaxUsesReached_Then_RefusesAsFullyRedeemed()
{
    // Arrange
    var coupon = await SeedCouponAsync(c => c.MaxUses = 2);
    await SeedUseAsync(coupon.Id, Shopper);
    await SeedUseAsync(coupon.Id, OtherShopper);

    // Act
    var exception = await Should.ThrowAsync<DataVerificationException>(
        () => _handler.HandleAsync(Redeem(userId: "shopper-3"), CancellationToken.None));

    // Assert
    exception.Message.ShouldBe(RedeemCoupon.FullyRedeemedMessage);
    (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(2);
}
```

```csharp
// Bad: mocks our own collaborator and counts calls. It breaks when the method is inlined,
// and passes when the rule is wrong.
_couponRules.Verify(r => r.CheckLimits(It.IsAny<Coupon>()), Times.Once);
```

## Take the expected value from outside the code

```csharp
// Bad: repeats the implementation, so it can never disagree with it.
result.Data.Total.ShouldBe(lines.Sum(l => l.Price * l.Count) - coupon.DiscountAmount);

// Good: worked out by hand from the spec's example. 2 x 10.00 + 1 x 5.50 - 3.00
result.Data.Total.ShouldBe(22.50m);
```

## Seed enough to be wrong

```csharp
// Bad: one cart in the database. A lookup that forgets the cart id still passes.

// Good: another shopper holds the same product, so a missing owner filter fails the test.
await SeedCartAsync(userId: "other-shopper", productId, count: 5);
await SeedCartAsync(userId: "shopper", productId, count: 1);
```

Assert both sides: the shopper's line changed, and the other shopper's line didn't.

## Mock at the edge, and mock what really happens

```csharp
// Good: Coupons.API is another service, and 400 is what it really answers for a refused coupon.
// Bad: the same mock returning null, which the real client never does.
```

Take a mock's behaviour from the real client, its contract or a recorded response. For a database error
that EF InMemory can't raise, throw the provider's real exception from an interceptor.
