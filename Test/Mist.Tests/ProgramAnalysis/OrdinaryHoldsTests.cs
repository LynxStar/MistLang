using Mist.Generated;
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
public sealed class OrdinaryHoldsTests
{
    private readonly StructType int32 = new("Int32", "Standard", new Scope(null), null, null)
    {
        Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
    };
    private readonly ClassType text = new("String", "Standard", new Scope(null), null, null)
    {
        Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
    };
    private readonly StructType nothing = new("Void", "Standard", new Scope(null), null, null);
    private readonly ClassType engine = Declared("Engine", new MemberModifiers { IsOwned = true });

    [Theory]
    [InlineData("owned-class")]
    [InlineData("optional-owned")]
    [InlineData("tuple-of-int-and-owned")]
    [InlineData("linear-struct-of-ints")]
    [InlineData("unchangeable-owned-struct-declaring-drop")]
    [InlineData("owned-parameter")]
    [InlineData("linear-parameter")]
    public void AnInstanceFieldOfAnOwnedValueTypeIsRefused(string shape)
    {
        var garage = Declared("Garage", default);
        var field = Hold(garage, Type(shape), default);

        Assert.Same(field, Assert.Single(OwnedFieldTypes.OrdinaryHolds(garage, new CloneDerivation([]))));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("unchangeable-owned-struct")]
    [InlineData("unconstrained-parameter")]
    [InlineData("relevant-class")]
    [InlineData("ordinary-class-marked-owned")]
    [InlineData("static-owned-class")]
    [InlineData("auto-property-of-owned-class")]
    public void AFieldThatHoldsNoOwnedValueOrIsAnotherRulesIsAdmitted(string shape)
    {
        var garage = Declared("Garage", default);
        if(shape == "auto-property-of-owned-class")
        {
            garage.PropertiesList.Add(new Property("Main", engine, default)
            {
                DeclaringType = garage,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            });
        }
        else
        {
            _ = Hold(garage, Type(shape), new MemberModifiers { IsOwned = shape == "ordinary-class-marked-owned", IsStatic = shape == "static-owned-class" });
        }

        Assert.Empty(OwnedFieldTypes.OrdinaryHolds(garage, new CloneDerivation([])));
    }

    [Theory]
    [InlineData("instance-in-ordinary", true)]
    [InlineData("static-in-ordinary", true)]
    [InlineData("static-in-owned", true)]
    [InlineData("instance-in-owned", false)]
    [InlineData("instance-of-int-in-ordinary", false)]
    public void AFieldIsRefusedAtItsDeclarationWhenAnOrdinaryTypeOrAStaticHoldsAnOwnedValue(string shape, bool refused)
    {
        var holder = Declared("Holder", new MemberModifiers { IsOwned = shape.EndsWith("in-owned", StringComparison.Ordinal) });
        var field = Hold(holder, shape.Contains("of-int", StringComparison.Ordinal) ? int32 : engine, new MemberModifiers { IsStatic = shape.StartsWith("static", StringComparison.Ordinal) });

        Assert.Equal(refused, OwnedFieldTypes.RefusedAtDeclaration(field, new CloneDerivation([])));
    }

    [Fact]
    public void TheRefusalIsReportedAtTheFieldNamingTheOrdinaryType()
    {
        var fragment = new DeclarationFragments();
        var owned = fragment.Class("Engine");
        owned.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        var garage = fragment.Class("Garage");
        garage.FieldsList.Add(new Field("Main", owned, OwnershipKind.Unrestricted, default) { DeclaringType = garage, DeclarationNode = HandBuiltModel.Node(37) });

        var diagnostic = Assert.Single(fragment.Run(new OwnedFieldTypeAnalyzer()));

        Assert.Equal("MIST0531", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Equal(
            "Field 'Main' of 'Garage' has owned value type 'Engine', but 'Garage' is not an owned type, and an ordinary type holds no owned value. Declare 'Garage' 'owned', or change the field's type.",
            diagnostic.Message);
    }

    [Fact]
    public void AnOwnedTypeHoldingAnOwnedValueIsNotThisRulesToReport()
    {
        var fragment = new DeclarationFragments();
        var owned = fragment.Class("Engine");
        owned.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        var car = fragment.Class("Car");
        car.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        car.FieldsList.Add(new Field("Main", owned, OwnershipKind.Unrestricted, default) { DeclaringType = car, DeclarationNode = HandBuiltModel.Node(37) });

        Assert.Empty(fragment.Run(new OwnedFieldTypeAnalyzer()));
    }

    private IMistType Type(string shape)
    {
        return shape switch
        {
            "owned-class" or "static-owned-class" => engine,
            "optional-owned" => new UnionType([engine, nothing]),
            "tuple-of-int-and-owned" => new TupleType([int32, engine]),
            "linear-struct-of-ints" => Holding(DeclaredStruct("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear }), int32),
            "unchangeable-owned-struct-declaring-drop" => Dropping(Holding(DeclaredStruct("Seal", new MemberModifiers { IsOwned = true, IsReadonly = true }), int32)),
            "owned-parameter" => Parameter(TypeParameterConstraintKind.Owned),
            "linear-parameter" => Parameter(TypeParameterConstraintKind.Linear),
            "int" => int32,
            "string" => text,
            "unchangeable-owned-struct" => Holding(DeclaredStruct("Point", new MemberModifiers { IsOwned = true, IsReadonly = true }), int32),
            "unconstrained-parameter" => Parameter(null),
            "relevant-class" => Declared("Guard", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant }),
            _ => Declared("Box", default),
        };
    }

    private static TypeParameter Parameter(TypeParameterConstraintKind? kind)
    {
        var holder = Declared("Holder", default);
        var t = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        if(kind is { } constraint)
        {
            t.ConstraintsList.Add(new KeywordConstraint(constraint));
        }

        return t;
    }

    private static ClassType Declared(string name, MemberModifiers modifiers)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
    }

    private static StructType DeclaredStruct(string name, MemberModifiers modifiers)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
    }

    private static ConcreteType Holding(ConcreteType type, IMistType held)
    {
        _ = Hold(type, held, default);
        return type;
    }

    private ConcreteType Dropping(ConcreteType type)
    {
        _ = DeclarationFragments.Method(type, "Drop", nothing);
        return type;
    }

    private static Field Hold(ConcreteType holder, IMistType type, MemberModifiers modifiers)
    {
        var field = new Field("Held", type, OwnershipKind.Unrestricted, modifiers) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }
}