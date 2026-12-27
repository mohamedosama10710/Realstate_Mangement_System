using System.Linq;
using System.Reflection;
using Xunit;
using NetArchTest.Rules;

namespace Architecture.Tests;

public class DependencyTests
{
    [Fact]
    public void CoreProjects_ShouldNotHaveForbiddenDependencies()
    {
        var coreAssemblies = Types.InCurrentDomain()
            .That().ResideInNamespace("Modules.*.Core")
            .GetTypes()
            .Select(t => t.Assembly)
            .Distinct()
            .ToArray();

        if (coreAssemblies.Length == 0) return;

        var result = Types.InAssemblies(coreAssemblies)
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, "Core project has forbidden dependencies.");
    }
}
