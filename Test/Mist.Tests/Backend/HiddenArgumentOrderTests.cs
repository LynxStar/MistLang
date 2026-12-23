using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// Runtime-dependent-values Requirement 1.2: the value a type is written with is evaluated once, where the type is
/// written. A closing witness and a default witness that both read it stand in one argument list, the default witness in a lambda.
/// </summary>
[Trait("Tier", "2")]
public sealed class HiddenArgumentOrderTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false, "new Probe.Keeper<Probe.Ring>(")]
    [InlineData(true, "Probe.Keeper<Probe.Ring>.Make(")]
    public void TheFirstHiddenArgumentAssignsTheCaptureALaterLambdaReads(bool calls, string expected)
    {
        var ring = Ring(slots, out var capacity);
        var keeper = Generic("Keeper<>");
        var kept = keeper.TypeParametersList[0];
        kept.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        kept.ConstraintsList.Add(new ConstructorConstraint([]));
        var make = new Method("Make", slots.Int, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = keeper,
            Scope = keeper.Scope,
        };
        keeper.MethodsList.Add(make);
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var closing = slots.Closed(keeper, slots.Closed(ring, capture.Value));
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([kept], [kept]);
        using var locals = Kept((capture, 11, 29));

        Expression value = calls
            ? Through(new TypeReferenceExpression(HandBuiltModel.Node(), closing), make, [], [], [], [capture])
            : new NewExpression(HandBuiltModel.Node(), closing, [], null, [], null) { Captures = [capture] };
        var line = Statements(new LocalDeclarationStatement(new LocalVariable("made", value.Type), value))[^1];

        var assigned = line.IndexOf("(__c1 = n)", StringComparison.Ordinal);
        Assert.Contains(expected, line, StringComparison.Ordinal);
        Assert.True(assigned >= 0 && assigned < line.IndexOf("() =>", StringComparison.Ordinal), line);
        Assert.Equal(assigned + 1, line.IndexOf("__c1", StringComparison.Ordinal));
        Assert.Contains("() => Probe.Ring.__CreateDefault(__c1)", line, StringComparison.Ordinal);
    }
}