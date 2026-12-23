using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// Reading a parameter of an alias evaluates the values written in the alias once each and in order (runtime-dependent-values
/// Requirement 1).
/// </summary>
[Trait("Tier", "2")]
public sealed class ValueRouteAliasReadEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType pair = HandBuiltModel.Class("Pair<,>");
    private readonly SlotCapture first;
    private readonly SlotCapture last;

    public ValueRouteAliasReadEmissionTests()
    {
        pair.TypeParametersList.Add(new TypeParameter("N", 0, pair.Scope, pair));
        pair.TypeParametersList.Add(new TypeParameter("M", 1, pair.Scope, pair));
        first = Capture(slots, Count(slots, "a"), "a.Count");
        last = Capture(slots, Count(slots, "b"), "b.Count");
        BodyEmitter.ResetTemporaries();
    }

    [Fact]
    public void TheOnlyValueIsReadWhereTheAliasIs()
    {
        Assert.Equal("a.Count", Emit(Read(0, [first.Value, slots.Literal(2)], first)));
    }

    [Fact]
    public void AValueReadLastIsReadAfterTheOthers()
    {
        Assert.Equal("(a.Count switch { _ => b.Count })", Emit(Read(1, [first.Value, last.Value], first, last)));
    }

    [Fact]
    public void AValueReadBeforeAnotherIsKeptUntilItIsUsed()
    {
        var read = Read(0, [first.Value, last.Value], first, last);

        Assert.Equal("(a.Count switch { var __e1 => (b.Count switch { _ => __e1 }) })", Emit(read));
        Assert.Equal(["int __c1;", "__c1 = a.Count;", "_ = b.Count;", "return __c1;"], Statements(new ReturnStatement(read, slots.Int)));
    }

    private MemberAccessExpression Read(int position, IReadOnlyList<IMistType> arguments, params SlotCapture[] captures)
    {
        var parameter = pair.TypeParametersList[position];
        var projected = new Property(parameter.Name, slots.Int, new MemberModifiers { IsStatic = true }) { ProjectedParameter = parameter };
        var closing = slots.Closed(pair, [.. arguments]);
        return new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closing), parameter.Name, slots.Int,
            member: new PropertyResult(projected, pair, [closing]))
        { Captures = captures };
    }
}