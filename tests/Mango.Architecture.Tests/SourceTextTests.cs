using System.Text.RegularExpressions;

namespace Mango.Architecture.Tests;

public partial class SourceTextTests
{
    private const int ProgramLineLimit = 15;

    [Fact]
    public void ProgramFiles_When_InAServiceOrGateway_Then_StayThin()
    {
        // Arrange
        var programs = SourceTree.Files.Where(file => file.Key.EndsWith("/Program.cs", StringComparison.Ordinal)).ToList();

        // Act
        var tooLong = programs
            .Where(file => file.Value.TrimEnd().Split('\n').Length >= ProgramLineLimit)
            .Select(file => file.Key);

        // Assert
        programs.ShouldNotBeEmpty();
        tooLong.ShouldBeEmpty($"Program.cs stays under {ProgramLineLimit} lines. Move the wiring to Extensions/.");
    }

    [Fact]
    public void Routes_When_TheySendRequests_Then_NeverAnswerWithResultsOk()
    {
        // Arrange
        var routes = SourceTree.Files
            .Where(file => file.Key.Contains("/Routes/", StringComparison.Ordinal)
                && file.Key.StartsWith("src/", StringComparison.Ordinal)
                && file.Value.Contains("ISender", StringComparison.Ordinal))
            .ToList();

        // Act
        var offenders = routes
            .Where(file => file.Value.Contains("Results.Ok(", StringComparison.Ordinal))
            .Select(file => file.Key);

        // Assert
        routes.ShouldNotBeEmpty();
        offenders.ShouldBeEmpty("Results.Ok answers 200 for a failed result. Return result.ToHttpResult().");
    }

    [Fact]
    public void Tests_When_TheyAssert_Then_UseShouldly()
    {
        // Arrange
        var tests = SourceTree.Files.Where(file => file.Key.StartsWith("tests/", StringComparison.Ordinal)).ToList();

        // Act
        var offenders = tests.Where(file => XunitAssert().IsMatch(file.Value)).Select(file => file.Key);

        // Assert
        tests.ShouldNotBeEmpty();
        offenders.ShouldBeEmpty("Use Shouldly instead of the xUnit assertion class.");
    }

    [GeneratedRegex(@"\bAssert\.")]
    private static partial Regex XunitAssert();
}
