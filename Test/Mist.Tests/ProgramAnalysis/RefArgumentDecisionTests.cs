using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefArgumentDecisionTests
{
    private static readonly ParameterModifier BareRef = new(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);
    private static readonly ParameterModifier SlotBorrow = new(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);

    private readonly HandBuiltModel h = new();
    private readonly ClassType engine = HandBuiltModel.OwnedClass("Engine");

    [Theory]
    [InlineData(false, true, false, OwnershipKind.Unrestricted, ByRefDirection.Ref, "MIST0696")]
    [InlineData(false, true, false, OwnershipKind.Unrestricted, ByRefDirection.Out, "MIST0696")]
    [InlineData(false, true, false, OwnershipKind.Frozen, ByRefDirection.Ref, "MIST0696")]
    [InlineData(false, true, false, OwnershipKind.Borrowed, ByRefDirection.Ref, "MIST0578")]
    [InlineData(true, true, false, OwnershipKind.Unrestricted, ByRefDirection.Ref, null)]
    [InlineData(true, true, false, OwnershipKind.Borrowed, ByRefDirection.Ref, null)]
    [InlineData(false, true, true, OwnershipKind.Unrestricted, ByRefDirection.In, null)]
    [InlineData(false, false, false, OwnershipKind.Unrestricted, ByRefDirection.None, null)]
    [InlineData(false, false, false, OwnershipKind.Borrowed, ByRefDirection.None, null)]
    [InlineData(false, false, false, OwnershipKind.Owned, ByRefDirection.None, null)]
    public void OnlyAParameterTheCalleeMayWriteThroughNeedsTheWrittenRef(
        bool written, bool isRef, bool isReadonly, OwnershipKind ownership, ByRefDirection direction, string? expected)
    {
        Assert.Equal(expected, RefArguments.Judge(written, new ParameterModifier(isReadonly, isRef, ownership, direction))?.Number.Value);
    }

    [Fact]
    public void TheUnwrittenArgumentsOfACallAreItsWritablePositionsWrittenWithoutRef()
    {
        var call = Call(
            [new Parameter("s", engine, SlotBorrow), new Parameter("n", h.Type("Int32"), BareRef), new Parameter("b", engine, new ParameterModifier(false, false, OwnershipKind.Borrowed)),
                new Parameter("m", h.Type("Int32"), BareRef)],
            [false, true, false, false]);

        Assert.Equal(
            [("s", ProgramAnalysisDiagnostics.SlotBorrowWithoutRef), ("m", ProgramAnalysisDiagnostics.RefArgumentWithoutRef)],
            RefArguments.Unwritten(call).Select(site => (site.Parameter.Name, site.Descriptor)));
    }

    [Fact]
    public void APositionTheArgumentListDidNotWriteIsNotJudged()
    {
        Assert.Empty(RefArguments.Unwritten(Call([new Parameter("n", h.Type("Int32"), BareRef)], [])));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void AConstructionIsJudgedAsACallIs(bool written, int expected)
    {
        var counter = HandBuiltModel.Class("Counter");
        var constructor = new Constructor("Counter", counter, [new Parameter("seed", h.Type("Int32"), BareRef)], default) { DeclaringType = counter };
        var creation = new NewExpression(HandBuiltModel.Node(), counter, [Local("n", h.Type("Int32"))], constructor, [], [h.Type("Int32")]) { WrittenRef = [written] };

        Assert.Equal(expected, RefArguments.Unwritten(creation).Count());
    }

    [Theory]
    [InlineData(false, "MIST0696")]
    [InlineData(true, null)]
    public void AConstructorChainIsJudgedAtTheArgumentThatIsItsRoot(bool written, string? expected)
    {
        var counter = HandBuiltModel.Class("Counter");
        var chained = new Constructor("Counter", counter, [new Parameter("seed", h.Type("Int32"), BareRef)], default) { DeclaringType = counter };
        var argument = Local("seed", h.Type("Int32"));
        var constructor = new Constructor("Counter", counter, [], default) { DeclaringType = counter, ChainedConstructor = chained, ChainWrittenRef = [written] };
        constructor.ChainArgumentsList.Add(argument);

        var found = RefArguments.UnwrittenInChain(new SourceRoot(argument, counter, MistAssembly.Synthetic, constructor));

        Assert.Equal(expected, found?.Descriptor.Number.Value);
        Assert.Null(RefArguments.UnwrittenInChain(new SourceRoot(HandBuiltModel.Block(), counter, MistAssembly.Synthetic, constructor)));
    }

    private InvocationExpression Call(List<Parameter> parameters, IReadOnlyList<bool> written)
    {
        var method = new Method("Rotate", h.Type("Int32"), parameters, new MemberModifiers { IsStatic = true });

        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [.. parameters.Select(parameter => Local(parameter.Name, parameter.Type))],
            h.Type("Int32"), method, [.. parameters.Select(parameter => parameter.Type)])
        {
            WrittenRef = written,
        };
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }
}