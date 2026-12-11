namespace ChatAgent.App.Configurations;

/// <summary>
/// Rules applied to a state-changing tool call before it is allowed to run.
/// </summary>
public class ToolAuthorizationOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Write tools enabled when <see cref="EnabledWriteTools"/> is not configured.</summary>
    public static readonly IReadOnlyList<string> DefaultEnabledWriteTools =
        ["AddProductAsync", "ApplyCouponAsync", "RemoveCouponAsync"];

    /// <summary>
    /// Write tools the agent may currently invoke. An operational kill-switch: configure the list
    /// of tools that stay on, and every other write tool is refused without a deploy; configure a
    /// single unknown name such as <c>none</c> to turn them all off. Unset, it means
    /// <see cref="DefaultEnabledWriteTools"/>.
    /// </summary>
    /// <remarks>
    /// Null by default on purpose (BUGHUNT-001): the configuration binder adds configured array items
    /// to an existing array instead of replacing it, so a default written here could never be
    /// narrowed from configuration. Read <see cref="EffectiveEnabledWriteTools"/>.
    /// </remarks>
    public string[]? EnabledWriteTools { get; set; }

    /// <summary>The configured <see cref="EnabledWriteTools"/>, or the defaults when unset.</summary>
    public IReadOnlyList<string> EffectiveEnabledWriteTools => EnabledWriteTools ?? DefaultEnabledWriteTools;

    /// <summary>Largest quantity a single add-to-cart call may request.</summary>
    public int MaxQuantityPerAdd { get; set; } = 20;

    /// <summary>Most state-changing calls one turn may make.</summary>
    public int MaxWritesPerTurn { get; set; } = 3;

    /// <summary>Shape a coupon code must have before it is forwarded anywhere.</summary>
    public string CouponCodePattern { get; set; } = "^[A-Za-z0-9_-]{3,32}$";

    /// <summary>
    /// Whether an add-to-cart is refused when the replicated stock is lower than the quantity.
    /// Has no effect while stock is unknown (null) for a product.
    /// </summary>
    public bool RequireStock { get; set; } = true;
}
