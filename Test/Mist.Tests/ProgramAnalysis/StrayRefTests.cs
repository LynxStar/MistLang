using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class StrayRefTests
{
    private readonly HandBuiltModel built = new();

    private ClassType Int => built.Type("Int32");

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "None", true)]
    [InlineData(false, "None", false)]
    [InlineData(true, "Ref", false)]
    [InlineData(true, "Out", false)]
    [InlineData(true, "In", false)]
    [InlineData(false, "Ref", false)]
    public void OnlyAWrittenRefForAValueParameterIsStray(bool written, string direction, bool stray)
    {
        var argument = HandBuiltModel.Literal(Int);

        var found = StrayRefAnalyzer.Of([argument], [Parameter("n", direction)], [written]);

        Assert.Equal(stray ? [argument] : [], found.Select(each => each.Argument));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EachPositionIsJudgedAgainstTheParameterItFills()
    {
        Expression[] arguments = [HandBuiltModel.Literal(Int), HandBuiltModel.Literal(Int), HandBuiltModel.Literal(Int)];
        var collected = new Parameter("rest", Int) { IsFlattened = true };

        var found = StrayRefAnalyzer.Of(arguments, [Parameter("n", "Ref"), collected], [true, false, true]);

        var stray = Assert.Single(found);
        Assert.Same(arguments[2], stray.Argument);
        Assert.Same(collected, stray.Parameter);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AParameterWhoseTypeFailedIsNotJudged()
    {
        var failed = new Parameter("n", ErrorType.Instance) { IsFailed = true };

        Assert.Empty(StrayRefAnalyzer.Of([HandBuiltModel.Literal(Int)], [failed], [true]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("call", "parameter 'n'")]
    [InlineData("construction", "parameter 'n'")]
    [InlineData("function-value", "parameter 1 of the function value")]
    [InlineData("constraint", "parameter 1 of the 'new(...)' constraint")]
    public void ACallReportsAtItsArgument(string form, string parameter)
    {
        var argument = HandBuiltModel.Literal(Int, 3, offset: 40);
        var owner = HandBuiltModel.Class("Owner");
        var node = HandBuiltModel.Node();
        var twice = new Method("Twice", Int, [Parameter("n", "None")], new MemberModifiers { IsStatic = true });
        Expression root = form switch
        {
            "call" => new InvocationExpression(node, new MethodReferenceExpression(node, twice), [argument], Int, twice, [Int]) { WrittenRef = [true] },
            "construction" => new NewExpression(node, owner, [argument], Constructor(owner), [], [Int]) { WrittenRef = [true] },
            "constraint" => new NewExpression(node, new TypeParameter("T", 0, owner.Scope, owner), [argument], null, [], null) { WrittenRef = [true] },
            _ => new InvocationExpression(node, HandBuiltModel.Literal(built.Interner.GetOrCreateFunctionType([Int], Int)), [argument], Int, null, [Int]) { WrittenRef = [true] },
        };

        var finding = Assert.Single(built.Analyze(new StrayRefAnalyzer(), root));

        Assert.Equal("MIST0698", finding.Number.Value);
        Assert.Contains(parameter, finding.Message, StringComparison.Ordinal);
        Assert.Equal(DiagnosticHelper.ResolveLocation(argument.Node).Location, finding.Location);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefusedTypeParameterConstructionIsNotReportedAgain()
    {
        var owner = HandBuiltModel.Class("Owner");
        var node = HandBuiltModel.Node();
        var creation = new NewExpression(node, new TypeParameter("T", 0, owner.Scope, owner), [HandBuiltModel.Literal(Int)], null, [], null) { WrittenRef = [true] };

        Assert.Empty(built.Analyze(new StrayRefAnalyzer(), new ErrorExpression(node, [creation])));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConstructorChainReportsItsOwnArgumentOnce()
    {
        var parent = HandBuiltModel.Class("Parent");
        var leaf = HandBuiltModel.Class("Leaf", parent);
        Expression[] arguments = [HandBuiltModel.Literal(Int, 1, offset: 10), HandBuiltModel.Literal(Int, 2, offset: 20)];
        var chaining = new Constructor("Leaf", leaf, [], DeclarationFragments.Public)
        {
            DeclaringType = leaf,
            ChainedConstructor = new Constructor("Parent", parent, [Parameter("n", "None"), Parameter("m", "Ref")], DeclarationFragments.Public) { DeclaringType = parent },
            ChainWrittenRef = [true, true],
        };
        chaining.ChainArgumentsList.AddRange(arguments);

        var findings = built.Analyze(new StrayRefAnalyzer(), [.. arguments.Select(argument => new SourceRoot(argument, leaf, MistAssembly.Synthetic, chaining))]);

        Assert.Equal(DiagnosticHelper.ResolveLocation(arguments[0].Node).Location, Assert.Single(findings).Location);
    }

    private Constructor Constructor(ClassType owner)
    {
        return new Constructor(owner.Name, owner, [Parameter("n", "None")], DeclarationFragments.Public) { DeclaringType = owner };
    }

    private Parameter Parameter(string name, string direction)
    {
        return direction == "None"
            ? new Parameter(name, Int)
            : new Parameter(name, Int, new ParameterModifier(direction == "In", IsRef: true, OwnershipKind.Unrestricted, Enum.Parse<ByRefDirection>(direction)));
    }
}