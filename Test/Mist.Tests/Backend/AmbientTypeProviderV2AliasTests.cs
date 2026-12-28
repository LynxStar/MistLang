using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AmbientTypeProviderV2AliasTests : IDisposable
{
    private readonly ProgramModelClass programModel;
    private readonly AmbientTypeProviderV2 provider;

    // No assembly is loaded: the aliases are the provider's own substitution, not anything it projects.
    public AmbientTypeProviderV2AliasTests()
    {
        programModel = new ProgramModelClass();
        AmbientProviderTestHelper.RegisterStandardTypes(programModel);

        provider = new AmbientTypeProviderV2(
            ImmutableArray<Mist.Driver.LoadedAssemblyInfo>.Empty,
            null,
            new DiagnosticBag());
        provider.BuildAndRegister(programModel);
    }

    public void Dispose()
    {
        provider.Dispose();
    }

    [Fact]
    public void NonDelegateImportsRoundTripExceptForImportOnlyDeclarations()
    {
        var importOnly = new List<string>();
        foreach(var (clr, entry) in WellKnownTypeMap.Entries)
        {
            if(entry.IsDelegateFamily)
            {
                continue;
            }

            var metadataName = $"{clr.Namespace}.{clr.TypeName}";
            var projected = provider.ProjectionOf(RuntimeType(metadataName));
            Assert.Same(programModel.TypesByFQN[entry.Mist.FullyQualifiedName], projected);
            if(ClrSpelling.MetadataName(projected!) is { } spelling)
            {
                Assert.Equal(metadataName, spelling);
            }
            else
            {
                importOnly.Add(metadataName);
            }

            if(clr.TypeName == entry.Mist.Name)
            {
                Assert.Same(projected, programModel.FindQualifiedType(metadataName));
            }
        }

        Assert.Equal(["System.Threading.Tasks.Task", "System.Threading.Tasks.ValueTask", "System.Void"], importOnly.Order());
    }

    [Theory]
    [InlineData(typeof(int), "Standard.Int32")]
    [InlineData(typeof(Span<>), "Standard.Span<,>")]
    [InlineData(typeof(ReadOnlySpan<>), "Standard.ReadOnlySpan<,>")]
    [InlineData(typeof(Array), "Standard.Array<,>")]
    public void SharedIdentityUsesTheStandardDeclarationAndTheRuntimeArity(Type runtime, string mistName)
    {
        var standard = programModel.TypesByFQN[mistName];

        Assert.Same(standard, provider.ProjectionOf(runtime));
        Assert.Equal(runtime.FullName, ClrSpelling.MetadataName(standard));
    }

    [Theory]
    [InlineData(typeof(List<>), "Standard.List<>")]
    [InlineData(typeof(System.Text.RegularExpressions.Regex), "Standard.Regex")]
    public void AnEmissionOnlyNameDoesNotSubstituteForTheClrType(Type runtime, string mistName)
    {
        Assert.Equal(runtime.FullName, ClrSpelling.MetadataName(programModel.TypesByFQN[mistName]));
        Assert.Null(provider.ProjectionOf(runtime));
    }

    [Theory]
    [InlineData("System.Func`1", "Standard.Func<,>", "System.Func")]
    [InlineData("System.Func`8", "Standard.Func<,>", "System.Func")]
    [InlineData("System.Func`17", "Standard.Func<,>", "System.Func")]
    [InlineData("System.Action", "Standard.Action<>", null)]
    [InlineData("System.Action`8", "Standard.Action<>", null)]
    [InlineData("System.Action`16", "Standard.Action<>", null)]
    public void DelegateAritiesShareOneVariadicDeclaration(string clrName, string mistName, string? spelling)
    {
        var standard = programModel.TypesByFQN[mistName];

        Assert.Same(standard, provider.ProjectionOf(RuntimeType(clrName)));
        Assert.Equal(spelling, ClrSpelling.MetadataName(standard));
    }

    [Theory]
    [InlineData("Task")]
    [InlineData("ValueTask")]
    public void AnAliasWithAGenericSibling_ProjectsTheSiblingAsTheGenericStandardDeclaration(string typeName)
    {
        var projected = provider.ProjectionOf(RuntimeType($"System.Threading.Tasks.{typeName}`1"));

        Assert.Same(programModel.TypesByFQN[$"Standard.{typeName}<>"], projected);
        Assert.NotSame(programModel.TypesByFQN[$"Standard.{typeName}"], projected);
        Assert.Null(programModel.FindQualifiedType($"System.Threading.Tasks.{typeName}`1"));
    }

    private static Type RuntimeType(string fullName)
    {
        return typeof(object).Assembly.GetType(fullName, throwOnError: true)!;
    }
}