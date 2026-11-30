namespace easyTodo.Core.Updates;

public static class UpdateSourceResolver
{
    public static bool TryResolveGitHubRepository(
        string? repositoryUrl,
        out string? sourceUrl,
        out string? error)
    {
        sourceUrl = null;
        error = null;

        var repository = repositoryUrl?.Trim();
        if (string.IsNullOrEmpty(repository))
        {
            error = "当前构建未配置 GitHub 仓库地址";
            return false;
        }

        if (!Uri.TryCreate(repository, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "GitHub 仓库地址无效";
            return false;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length != 2)
        {
            error = "GitHub 仓库地址无效";
            return false;
        }

        var owner = segments[0];
        var repo = segments[1];
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repo = repo[..^4];
        }

        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
        {
            error = "GitHub 仓库地址无效";
            return false;
        }

        sourceUrl = $"https://github.com/{owner}/{repo}";
        return true;
    }
}
