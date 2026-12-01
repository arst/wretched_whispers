using Xunit;

namespace WretchedWhispers.Evals.Harness;

public class AreaAttributeTests
{
    /// <summary>An eval with no area is in no area run, and only a full run would show it missing.</summary>
    [Fact]
    public void EveryLiveEval_HasAnArea()
    {
        var evals = typeof(AreaAttribute).Assembly.GetTypes()
            .Where(type => type.Name.EndsWith("Evals", StringComparison.Ordinal))
            .SelectMany(type => type.GetMethods())
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .ToList();

        Assert.NotEmpty(evals);
        Assert.Empty(evals.Where(method => !method.IsDefined(typeof(AreaAttribute), inherit: false))
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}"));
    }
}
