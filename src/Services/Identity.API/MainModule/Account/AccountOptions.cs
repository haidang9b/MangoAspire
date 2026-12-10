// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Identity.API.MainModule.Account;

public class AccountOptions
{
    public static bool AllowLocalLogin = true;
    public static bool AllowRememberLogin = true;
    public static TimeSpan RememberMeLoginDuration = TimeSpan.FromDays(30);

    public static bool ShowLogoutPrompt = true;
    public static bool AutomaticRedirectAfterSignOut = false;

    public static string InvalidCredentialsErrorMessage = "Invalid username or password";

    public static string LockedOutErrorMessage = "This account is locked after too many failed sign-in attempts. Try again later.";
}
