using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTablePatternRouteTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;
    private readonly AbstractType poke = new("IPoke", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
    private readonly ClassType motor = OwnedSlotFragments.Class("Motor", new MemberModifiers { IsOwned = true });
    private readonly ClassType top = new("Object", "System", new Scope(null), null, null);

    public UsesTablePatternRouteTests()
    {
        u = p.U;
        motor.BaseAbstractTypes.Add(poke);
    }

    [Theory]
    [InlineData("a switch of that tuple", "the same positions", true)]
    [InlineData("a switch of that tuple", "a type parameter at the owned position", true)]
    [InlineData("a switch of that tuple", "an ordinary position the value cannot be", false)]
    [InlineData("a switch of that tuple", "another length", false)]
    [InlineData("a switch of a union that holds that tuple", "the same positions", true)]
    [InlineData("a switch of that tuple inside a switch of Object", "the same positions", true)]
    [InlineData("a switch of that tuple inside a switch of Object", "System.Object at the owned position", false)]
    [InlineData("a switch of Object", "the same positions", false)]
    [InlineData("a switch of Object", "a type parameter at the owned position", false)]
    [InlineData("a switch of Object", "System.Object at the owned position", false)]
    public void ATupleNameIsRefusedOnlyOverATupleThatWasConvertedToThatTuple(string through, string named, bool refused)
    {
        var converted = OwnedSlotFragments.Tuple(poke, u.F.Int32);
        var name = named switch
        {
            "the same positions" => converted,
            "a type parameter at the owned position" => OwnedSlotFragments.Tuple(new TypeParameter("U", 0, new Scope(null), null), u.F.Int32),
            "System.Object at the owned position" => OwnedSlotFragments.Tuple(top, u.F.Int32),
            "an ordinary position the value cannot be" => OwnedSlotFragments.Tuple(poke, HandBuiltModel.Struct("Meter")),
            _ => OwnedSlotFragments.Tuple(poke, u.F.Int32, u.F.Int32),
        };
        var pattern = Test(name, u.Local("w", name));

        Assert.Equal(refused ? [RowReason.Shared] : [], Refused(pattern, Through(through, converted)));
    }

    [Theory]
    [InlineData("an ordinary position the union cannot be", "a switch of Object", false)]
    [InlineData("System.Object at the union's position", "a switch of that tuple", true)]
    public void AUnionElementOfATupleIsRefusedUnderATupleNameOnlyWhereTheTupleWasConvertedToIt(string named, string through, bool refused)
    {
        var name = OwnedSlotFragments.Tuple(named.StartsWith("System.Object", StringComparison.Ordinal) ? top : u.F.Int32, u.F.Int32);
        var value = UsesFragments.Ref(u.Local("t", OwnedSlotFragments.Tuple(new UnionType([motor, u.Text]), u.F.Int32)));
        var pattern = Test(name, u.Local("w", name));

        Assert.Equal(refused ? [RowReason.Shared] : [], Refused(pattern, p.Mixed(through == "a switch of Object" ? top : name, value)));
    }

    [Theory]
    [InlineData("unconstrained", true, true, true, true)]
    [InlineData("class", true, true, true, true)]
    [InlineData("struct", false, false, false, true)]
    [InlineData("a type parameter constrained struct", false, false, false, true)]
    [InlineData("a type parameter constrained by the name", true, true, true, true)]
    [InlineData("a type parameter constrained by an ordinary class", false, false, false, false)]
    [InlineData("an abstract type the class lists", true, true, false, false)]
    [InlineData("an ordinary class", false, false, false, false)]
    [InlineData("struct, on an abstract type's own parameter", true, true, true, true)]
    public void ATypeParameterNameIsRefusedOnlyWhereATypeItsConstraintsAdmitCanHoldTheValue(
        string constraint, bool overParameter, bool overClass, bool overTuple, bool overConvertedTuple)
    {
        var holder = new AbstractType("IHolder<>", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var name = new TypeParameter("U", 0, new Scope(null), constraint.EndsWith("own parameter", StringComparison.Ordinal) ? holder : null);
        var other = new TypeParameter("V", 1, new Scope(null), null);
        var plain = new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        other.ConstraintsList.Add(constraint switch
        {
            "a type parameter constrained by the name" => new TypeConstraint(name),
            "a type parameter constrained by an ordinary class" => new TypeConstraint(plain),
            _ => new KeywordConstraint(TypeParameterConstraintKind.Struct),
        });
        name.ConstraintsList.AddRange(constraint switch
        {
            "unconstrained" => [],
            _ when constraint.StartsWith("a type parameter", StringComparison.Ordinal) => [new TypeConstraint(other)],
            "class" => [new KeywordConstraint(TypeParameterConstraintKind.Class)],
            "an abstract type the class lists" => [new TypeConstraint(poke)],
            "an ordinary class" => [new TypeConstraint(plain)],
            _ => (TypeParameterConstraint[])[new KeywordConstraint(TypeParameterConstraintKind.Struct)],
        });
        var pattern = Test(name, u.Local("n", name));
        var open = UsesFragments.Ref(u.Local("x", LendingConventionTests.Type("owned type parameter"), Holder.Borrowed));
        var converted = OwnedSlotFragments.Tuple(poke, u.F.Int32);

        Assert.Equal(overParameter ? [RowReason.Shared] : [], UsesFragments.Refused(u.At(pattern, p.Is(open, pattern), FlowStepKind.Bind)));
        Assert.Equal(overClass ? [RowReason.Shared] : [], Refused(pattern, p.Mixed(top, UsesFragments.Ref(u.Local("e", motor)))));
        Assert.Equal(overTuple ? [RowReason.Shared] : [], Refused(pattern, Through("a switch of Object", converted)));
        Assert.Equal(overConvertedTuple ? [RowReason.Shared] : [], Refused(pattern, Through("a switch of that tuple", converted)));
    }

    [Theory]
    [InlineData("an abstract type the value lists", false)]
    [InlineData("another union", false)]
    [InlineData("System.Object", true)]
    [InlineData("System.ValueType", true)]
    [InlineData("that union", true)]
    [InlineData("a type parameter constrained struct", true)]
    public void AValueAUnionHeldBeforeItWasConvertedOnIsRefusedOnlyUnderWhatThatUnionCanBe(string named, bool refused)
    {
        var union = new UnionType([poke, u.Text]);
        var free = new TypeParameter("U", 0, new Scope(null), null);
        free.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        IMistType name = named switch
        {
            "an abstract type the value lists" => poke,
            "another union" => new UnionType([poke, u.F.Int32]),
            "that union" => union,
            "a type parameter constrained struct" => free,
            _ => new ClassType(named["System.".Length..], "System", new Scope(null), null, null),
        };
        var pattern = Test(name, u.Local("n", name));

        Assert.Equal(refused ? [RowReason.Shared] : [], Refused(pattern, p.Mixed(top, p.Mixed(union, UsesFragments.Ref(u.Local("e", motor))))));
    }

    [Theory]
    [InlineData("System.Object", true)]
    [InlineData("an ordinary member of the union", false)]
    public void AnOwnedUnionConvertedToAnotherTypeIsRefusedUnderANameThatHoldsTheWholeUnion(string named, bool refused)
    {
        IMistType name = named == "System.Object" ? top : u.Text;
        var pattern = Test(name, u.Local("n", name));
        var owned = UsesFragments.Ref(u.Local("m", new UnionType([motor, u.Text])));

        Assert.Equal(refused ? [RowReason.Shared] : [], Refused(pattern, p.Mixed(top, owned)));
    }

    private RowReason[] Refused(TypeTestPattern pattern, Expression scrutinee)
    {
        return UsesFragments.Refused(u.At(pattern, p.Is(scrutinee, pattern), FlowStepKind.Bind));
    }

    private SwitchExpression Through(string route, TupleType converted)
    {
        var value = UsesFragments.Ref(u.Local("t", OwnedSlotFragments.Tuple(motor, u.F.Int32)));

        return route switch
        {
            "a switch of that tuple" => p.Mixed(converted, value),
            "a switch of a union that holds that tuple" => p.Mixed(new UnionType([converted, u.Text]), value),
            "a switch of that tuple inside a switch of Object" => p.Mixed(top, p.Mixed(converted, value)),
            _ => p.Mixed(top, value),
        };
    }
}