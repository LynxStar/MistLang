using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class MixedSelectionEmissionTests
{
    [Fact]
    public void SelectedInstallationClearsOnlyTheChosenOwnersFlag()
    {
        var f = new LifetimeFragments();
        var r = f.Local("r");
        var s = f.Local("s");
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), Declare(s, f.New(2)),
            With(f.Selected("switch", Ref(r), Ref(s)), HandBuiltModel.Block()));
        var emitted = Emitted(body);
        Assert.Contains("MistOwnership.Handed(r, ref ", emitted, StringComparison.Ordinal);
        Assert.Contains("MistOwnership.Handed(s, ref ", emitted, StringComparison.Ordinal);
        Assert.Contains("r.Drop();", emitted, StringComparison.Ordinal);
        Assert.Contains("s.Drop();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("MistOwnership.Handed((flag switch", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void ABindingOfAStructSelectedFromATemporaryOrALocalIsLentTheSelectedLocation(string selection)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var body = Matching(f, type, selection);

        var emitted = Emitted(body);

        var held = emitted.IndexOf("MistOwnership.Taken(__e2 = ", StringComparison.Ordinal);
        var lent = emitted.IndexOf(selection == "switch" ? "Sink.Touch(ref (__e5 == 0 ? ref __e2 : ref source))" : " : ref source))", StringComparison.Ordinal);
        var released = emitted.IndexOf("Drop();", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < lent && lent < released, emitted);
        Assert.DoesNotContain("var bound", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ABindingOfAClassSelectedFromATemporaryOrALocalStaysAReference()
    {
        var f = new LifetimeFragments();

        var emitted = Emitted(Matching(f, f.Token, "switch"));

        Assert.Contains("Sink.Touch(bound)", emitted, StringComparison.Ordinal);
    }

    private static Block Matching(LifetimeFragments f, IMistType type, string selection)
    {
        var source = f.Local("source", type, OwnershipKind.Owned);
        var bound = f.Local("bound", type, OwnershipKind.Borrowed);
        var make = Static("Make", type);
        var maybe = Static("Maybe", f.Optional(type));
        var touch = Static("Touch", f.Int32, new Parameter("g", type, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed)));
        Expression scrutinee = selection == "switch"
            ? f.Selected("switch", f.Call(make), Ref(source))
            : new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), Ref(source), type);
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee,
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, bound), null, f.Call(touch, Ref(bound)))], f.Int32);
        return HandBuiltModel.Block(Declare(source, f.Call(make)), Declare(f.Local("picked", f.Int32), choice));

        Method Static(string name, IMistType returns, params Parameter[] parameters)
        {
            return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true, IsOwned = parameters.Length == 0 }) { DeclaringType = f.Sink };
        }
    }
}