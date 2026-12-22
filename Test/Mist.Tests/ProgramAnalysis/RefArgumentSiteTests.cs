using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefArgumentSiteTests
{
    private readonly HandBuiltModel input = new();

    [Theory]
    [InlineData(OwnershipKind.Borrowed, false, "MIST0578", "'borrowed ref' parameter 'slot'")]
    [InlineData(OwnershipKind.Unrestricted, false, "MIST0691", "'ref' parameter 'slot'")]
    [InlineData(OwnershipKind.Borrowed, true, null, null)]
    [InlineData(OwnershipKind.Unrestricted, true, null, null)]
    public void ACallReportsAWritableByRefArgumentWrittenWithoutRefAtTheArgument(OwnershipKind ownership, bool written, string? expected, string? names)
    {
        var findings = input.Analyze(new AssignabilityAnalyzer(), Call(ownership, [written]));

        Assert.Equal(expected is null ? [] : [(expected, 21)], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
        Assert.All(findings, finding => Assert.Contains($"{names}", finding.Message, StringComparison.Ordinal));
        Assert.All(findings, finding => Assert.EndsWith("as in 'ref value'.", finding.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void AnArgumentTheBinderSuppliedIsNotReported()
    {
        Assert.Empty(input.Analyze(new AssignabilityAnalyzer(), Call(OwnershipKind.Unrestricted, [])));
    }

    [Fact]
    public void AConstructorChainReportsItsUnwrittenArgument()
    {
        var integer = input.Type("Int32");
        var counter = HandBuiltModel.Class("Counter");
        var chained = new Constructor("Counter", counter, [new Parameter("seed", integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))], default)
        {
            DeclaringType = counter,
        };
        var argument = new LocalReferenceExpression(HandBuiltModel.Node(20), new LocalVariable("seed", integer));
        var constructor = new Constructor("Counter", counter, [], default) { DeclaringType = counter, ChainedConstructor = chained, ChainParameterTypes = [integer], ChainWrittenRef = [false] };
        constructor.ChainArgumentsList.Add(argument);

        var findings = input.Analyze(new AssignabilityAnalyzer(), [new SourceRoot(argument, counter, MistAssembly.Synthetic, constructor)]);

        Assert.Equal([("MIST0691", 21)], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    private InvocationExpression Call(OwnershipKind ownership, IReadOnlyList<bool> written)
    {
        var type = ownership == OwnershipKind.Borrowed ? HandBuiltModel.OwnedClass("Engine") : input.Type("Int32");
        var location = new LocalReferenceExpression(HandBuiltModel.Node(20), new LocalVariable("value", type));
        var method = new Method("Lend", type, [new Parameter("slot", type, new ParameterModifier(false, true, ownership, ByRefDirection.Ref))], new MemberModifiers { IsStatic = true });

        return new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(type), [location], type, method, [type]) { WrittenRef = written };
    }
}