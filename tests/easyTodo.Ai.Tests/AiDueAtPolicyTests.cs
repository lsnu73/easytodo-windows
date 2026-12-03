using easyTodo.App.Ai;
using easyTodo.Core.TimeParsing;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

public sealed class AiDueAtPolicyTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    [Fact]
    public void Date_without_time_defaults_to_nine()
    {
        var modelDueAt = new DateTimeOffset(2026, 7, 1, 0, 0, 0, Offset);
        var parse = Parse(time: null, explicitTime: false);

        AiDueAtPolicy.Normalize(modelDueAt, parse)
            .ShouldBe(new DateTimeOffset(2026, 7, 1, 9, 0, 0, Offset));
    }

    [Fact]
    public void Falls_back_to_local_date_only_at_nine_when_model_returns_null()
    {
        var localDate = new DateTimeOffset(2026, 7, 1, 9, 0, 0, Offset);
        var parse = Parse(time: localDate, explicitTime: false);

        AiDueAtPolicy.Normalize(null, parse).ShouldBe(localDate);
    }

    [Fact]
    public void Keeps_null_when_neither_source_has_a_date()
    {
        AiDueAtPolicy.Normalize(null, Parse(time: null, explicitTime: false)).ShouldBeNull();
    }

    [Fact]
    public void Keeps_explicit_time_from_the_model()
    {
        var modelDueAt = new DateTimeOffset(2026, 7, 1, 15, 30, 0, Offset);
        var parse = Parse(time: modelDueAt, explicitTime: true);

        AiDueAtPolicy.Normalize(modelDueAt, parse).ShouldBe(modelDueAt);
    }

    private static NaturalTimeResult Parse(DateTimeOffset? time, bool explicitTime) =>
        new(time, null, NaturalTimeStatus.Parsed, null) { HasExplicitTime = explicitTime };
}