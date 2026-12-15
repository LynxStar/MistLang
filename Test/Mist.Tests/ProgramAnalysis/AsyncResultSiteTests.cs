using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AsyncResultSiteTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("method", "async method 'Make'")]
    [InlineData("abstract slot", "async method 'Make'")]
    [InlineData("local function", "async local function 'Make'")]
    public void AsyncResultDiagnosticPointsToItsDeclaration(string kind, string subject)
    {
        var task = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Engine]);
        var host = Declared("Host", default);
        MemberType owner = kind == "abstract slot" ? f.Reader : host;
        var make = new Method("Make", task, [], DeclarationFragments.Public with { IsAsync = true })
        {
            DeclarationNode = HandBuiltModel.Node(37),
            DeclaringType = owner,
        };
        Block? body = null;
        if(kind == "local function")
        {
            body = HandBuiltModel.Block(new LocalFunctionStatement(make, []));
        }
        else
        {
            owner.MethodsList.Add(make);
        }

        var diagnostic = Assert.Single(f.Model.Analyze(new AsyncResultAnalyzer(), body, types: [owner]));

        Assert.Equal("MIST0600", diagnostic.Number.Value);
        Assert.Contains(subject, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }
}