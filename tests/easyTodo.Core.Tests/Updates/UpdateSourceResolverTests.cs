using easyTodo.Core.Updates;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests.Updates;

public class UpdateSourceResolverTests
{
    [Fact]
    public void Github_repository_is_normalized()
    {
        var resolved = UpdateSourceResolver.TryResolveGitHubRepository(
            "https://github.com/example/easyTodo.git/",
            out var sourceUrl,
            out var error);

        resolved.ShouldBeTrue();
        error.ShouldBeNull();
        sourceUrl.ShouldBe("https://github.com/example/easyTodo");
    }

    [Fact]
    public void Missing_repository_returns_error()
    {
        var resolved = UpdateSourceResolver.TryResolveGitHubRepository(null, out var sourceUrl, out var error);

        resolved.ShouldBeFalse();
        sourceUrl.ShouldBeNull();
        error.ShouldNotBeNull();
    }

    [Fact]
    public void Non_github_repository_is_rejected()
    {
        var resolved = UpdateSourceResolver.TryResolveGitHubRepository(
            "https://gitlab.com/example/easyTodo",
            out var sourceUrl,
            out var error);

        resolved.ShouldBeFalse();
        sourceUrl.ShouldBeNull();
        error.ShouldNotBeNull();
    }

    [Fact]
    public void Repository_with_query_is_rejected()
    {
        var resolved = UpdateSourceResolver.TryResolveGitHubRepository(
            "https://github.com/example/easyTodo?tab=readme",
            out var sourceUrl,
            out var error);

        resolved.ShouldBeFalse();
        sourceUrl.ShouldBeNull();
        error.ShouldNotBeNull();
    }
}
