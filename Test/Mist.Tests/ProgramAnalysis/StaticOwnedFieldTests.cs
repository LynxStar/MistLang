using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class StaticOwnedFieldTests
{
    private static readonly CloneDerivation Clones = new([]);

    [Theory]
    [InlineData("static owned field", true)]
    [InlineData("static field with the owned modifier", true)]
    [InlineData("static field of an owned value type", true)]
    [InlineData("static optional of an owned value type", true)]
    [InlineData("static field of a linear unchangeable struct", true)]
    [InlineData("static field of an owned-constrained type parameter", true)]
    [InlineData("static field", false)]
    [InlineData("static int field", false)]
    [InlineData("static field of a copyable owned struct", false)]
    [InlineData("static field declared in an owned type", false)]
    [InlineData("instance field of an owned value type", false)]
    public void AStaticFieldMarkedOwnedOrHoldingAnOwnedValueIsRefused(string shape, bool refused)
    {
        var fragment = new DeclarationFragments();

        Assert.Equal(refused, DisciplineAnalyzer.StaticOwned(Declare(fragment, shape), Clones));
    }

    [Fact]
    public void AStaticFieldOfAnOwnedValueTypeIsRefusedAtItsDeclaration()
    {
        var fragment = new DeclarationFragments();
        _ = Declare(fragment, "static field of an owned value type");

        var diagnostic = Assert.Single(fragment.Run(new DisciplineAnalyzer()));

        Assert.Equal("MIST0510", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Equal(
            "Static field 'S' of 'C' cannot be marked 'owned' or hold an owned value: a static field is reachable from everywhere, so its value would be shared.",
            diagnostic.Message);
    }

    [Theory]
    [InlineData("static field")]
    [InlineData("static int field")]
    public void AStaticFieldHoldingNoOwnedValueIsAdmitted(string shape)
    {
        var fragment = new DeclarationFragments();
        _ = Declare(fragment, shape);

        Assert.Empty(fragment.Run(new DisciplineAnalyzer()));
    }

    private static Field Declare(DeclarationFragments fragment, string shape)
    {
        var declaring = fragment.Class("C");
        var instance = new MemberModifiers();
        var shared = new MemberModifiers { IsStatic = true };
        (IMistType Type, OwnershipKind Ownership, MemberModifiers Modifiers) declared = shape switch
        {
            "static owned field" => (fragment.Class("Box"), OwnershipKind.Owned, shared),
            "static field with the owned modifier" => (fragment.Class("Box"), OwnershipKind.Unrestricted, shared with { IsOwned = true }),
            "static field of an owned value type" => (Engine(fragment), OwnershipKind.Unrestricted, shared),
            "static optional of an owned value type" => (new UnionType([Engine(fragment), Void()]), OwnershipKind.Unrestricted, shared),
            "static field of a linear unchangeable struct" => (Struct(fragment, new MemberModifiers { Discipline = SubstructuralDiscipline.Linear }), OwnershipKind.Unrestricted, shared),
            "static field of an owned-constrained type parameter" => (OwnedParameter(declaring), OwnershipKind.Unrestricted, shared),
            "static int field" => (Int32(), OwnershipKind.Unrestricted, shared),
            "static field of a copyable owned struct" => (Struct(fragment, new MemberModifiers { IsOwned = true, IsReadonly = true }), OwnershipKind.Unrestricted, shared),
            "instance field of an owned value type" => (Engine(fragment), OwnershipKind.Unrestricted, instance),
            _ => (fragment.Class("Box"), OwnershipKind.Unrestricted, shared),
        };

        if(shape == "static field declared in an owned type")
        {
            declaring.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        }

        var field = new Field("S", declared.Type, declared.Ownership, declared.Modifiers) { DeclaringType = declaring, DeclarationNode = HandBuiltModel.Node(37) };
        declaring.FieldsList.Add(field);
        return field;
    }

    private static ClassType Engine(DeclarationFragments fragment)
    {
        var engine = fragment.Class("Engine");
        engine.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        return engine;
    }

    private static StructType Struct(DeclarationFragments fragment, MemberModifiers modifiers)
    {
        var ticket = new StructType("Ticket", "Refusal", new Scope(null), null, DeclarationFragments.At<Generated.BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
        ticket.FieldsList.Add(new Field("Id", Int32(), OwnershipKind.Unrestricted, default) { DeclaringType = ticket });
        fragment.Types.Add(ticket);
        return ticket;
    }

    private static TypeParameter OwnedParameter(ClassType declaring)
    {
        var t = DeclarationFragments.Parameter(declaring, declaring.Scope, "T");
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        return t;
    }

    private static StructType Int32()
    {
        return new StructType("Int32", "Standard", new Scope(null), null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
        };
    }

    private static StructType Void()
    {
        return new StructType("Void", "Standard", new Scope(null), null, null);
    }
}