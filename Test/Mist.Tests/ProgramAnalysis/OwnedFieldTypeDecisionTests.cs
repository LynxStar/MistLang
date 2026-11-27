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
public sealed class OwnedFieldTypeDecisionTests
{
    private const string Ordinary = "which is an ordinary type, neither owned nor unchangeable";
    private const string Unconstrained = "which is a type parameter not constrained 'owned', 'linear' or 'affine'";
    private const string Rule = "Every field of an owned type must be an owned type, an unchangeable type, or a type parameter constrained 'owned', 'linear' or 'affine', so that the owned type owns its whole graph.";

    private static readonly CloneDerivation Clones = new([]);

    private readonly HandBuiltModel model = new();
    private readonly DeclarationFragments fragment = new();
    private readonly StructType int32 = new("Int32", "Standard", new Scope(null), null, null)
    {
        Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
    };
    private readonly AbstractType clonable = new("IClonable<>", "Standard", new Scope(null), null, null);
    private readonly ClassType stringBuilder = new("StringBuilder", "System.Text", new Scope(null), null, null);
    private readonly StructType nothing = new("Void", "Standard", new Scope(null), null, null);
    private readonly ClassType engine = Owned("Engine");

    [Theory]
    [InlineData("owned-class")]
    [InlineData("linear-class")]
    [InlineData("affine-struct")]
    [InlineData("unmodified-subclass")]
    [InlineData("optional-owned")]
    [InlineData("tuple-of-int-and-owned")]
    [InlineData("owned-union-with-an-ordinary-member")]
    [InlineData("newtype-of-owned")]
    [InlineData("alias-of-owned")]
    [InlineData("refinement-of-owned")]
    [InlineData("primitive")]
    [InlineData("enum")]
    [InlineData("optional-int")]
    [InlineData("readonly-class-of-ints")]
    [InlineData("struct-of-ints")]
    [InlineData("relevant-struct-of-ints")]
    [InlineData("owned-parameter")]
    [InlineData("linear-parameter")]
    [InlineData("affine-parameter")]
    [InlineData("optional-owned-parameter")]
    [InlineData("unresolved")]
    public void AnOwnedUnchangeableOrOwnedConstrainedFieldTypeIsAdmitted(string shape)
    {
        Assert.Null(OwnedFieldTypes.WhyRefused(Admitted(shape), Clones));
    }

    [Theory]
    [InlineData("changeable-class")]
    [InlineData("class-declaring-clone")]
    [InlineData("class-implementing-iclonable")]
    [InlineData("class-whose-fields-are-all-unchangeable")]
    [InlineData("clr-class")]
    [InlineData("struct-holding-a-changeable-class")]
    [InlineData("interface")]
    [InlineData("function")]
    [InlineData("relevant-task")]
    [InlineData("ordinary-generic-class")]
    public void AnOrdinaryFieldTypeIsRefused(string shape)
    {
        Assert.Equal(Ordinary, OwnedFieldTypes.WhyRefused(RefusedOrdinary(shape), Clones));
    }

    [Fact]
    public void AnArrayIsRefusedAsAnOrdinaryType()
    {
        var array = new ClassType("Array<,>", "Standard", new Scope(null), null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true },
        };

        Assert.Equal(
            "which is an array, an ordinary type",
            OwnedFieldTypes.WhyRefused(model.Interner.GetOrCreateConstructedType(array, [int32, new LiftedType(int32, 3L)]), Clones));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("relevant")]
    [InlineData("clonable")]
    [InlineData("owned-class-bound")]
    public void ATypeParameterNotConstrainedOwnedLinearOrAffineIsRefused(string constraint)
    {
        var box = Declared("Box");
        var t = DeclarationFragments.Parameter(box, box.Scope, "T");
        switch(constraint)
        {
            case "class":
                t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
                break;
            case "struct":
                t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
                break;
            case "relevant":
                t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
                break;
            case "clonable":
                t.ConstraintsList.Add(new TypeConstraint(model.Interner.GetOrCreateConstructedType(clonable, [t])));
                break;
            case "owned-class-bound":
                t.ConstraintsList.Add(new TypeConstraint(Owned("Engine")));
                break;
        }

        Assert.Equal(Unconstrained, OwnedFieldTypes.WhyRefused(t, Clones));
    }

    [Fact]
    public void AnOrdinaryUnionOrTupleIsRefusedNamingItsFirstRefusedMember()
    {
        var box = Declared("Box");
        var t = DeclarationFragments.Parameter(box, box.Scope, "T");

        Assert.Equal(
            "whose member 'StringBuilder' is an ordinary type, neither owned nor unchangeable",
            OwnedFieldTypes.WhyRefused(new UnionType([int32, stringBuilder]), Clones));
        Assert.Equal(
            "whose member 'StringBuilder' is an ordinary type, neither owned nor unchangeable",
            OwnedFieldTypes.WhyRefused(new TupleType([int32, stringBuilder]), Clones));
        Assert.Equal(
            "whose member 'T' is a type parameter not constrained 'owned', 'linear' or 'affine'",
            OwnedFieldTypes.WhyRefused(new UnionType([t, nothing]), Clones));
    }

    [Fact]
    public void AnAutoPropertyOfTheOwnedTypeIsJudgedLikeAField()
    {
        var holder = Owned("Holder");
        var text = AutoProperty(holder, "Text", stringBuilder);
        _ = AutoProperty(holder, "Count", int32);

        var violation = Assert.Single(OwnedFieldTypes.Of(holder, Clones));

        Assert.Same(text, violation.Slot.Property);
        Assert.Null(violation.InheritedFrom);
    }

    [Fact]
    public void AStaticFieldOfTheOwnedTypeIsNotThisRulesToJudge()
    {
        var holder = Owned("Holder");
        holder.FieldsList.Add(new Field("Cache", stringBuilder, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = holder });

        Assert.Empty(OwnedFieldTypes.Of(holder, Clones));
    }

    [Fact]
    public void AFieldInheritedFromANonOwnedBaseIsJudged()
    {
        var root = Declared("Root");
        Hold(root, "Text", stringBuilder);
        var middle = Declared("Middle");
        middle.BaseType = root;
        Hold(middle, "Count", int32);
        var holder = Owned("Holder");
        holder.BaseType = middle;

        var violation = Assert.Single(OwnedFieldTypes.Of(holder, Clones));

        Assert.Equal("Text", violation.Slot.Name);
        Assert.Same(root, violation.InheritedFrom);
    }

    [Fact]
    public void AnOwnedBaseJudgesItsOwnFields()
    {
        var root = Owned("Root");
        Hold(root, "Text", stringBuilder);
        var holder = Owned("Holder");
        holder.BaseType = root;

        Assert.Empty(OwnedFieldTypes.Of(holder, Clones));
    }

    [Fact]
    public void AnUnmodifiedSubclassOfAnOwnedTypeIsAnOwnedBaseThatJudgesItsOwnFields()
    {
        var root = Owned("Root");
        var middle = Declared("Middle");
        middle.BaseType = root;
        Hold(middle, "Text", stringBuilder);
        var holder = Owned("Holder");
        holder.BaseType = middle;

        Assert.Empty(OwnedFieldTypes.Of(holder, Clones));
        Assert.Equal("Text", Assert.Single(OwnedFieldTypes.Of(middle, Clones)).Slot.Name);
    }

    [Fact]
    public void AFieldInheritedFromAGenericBaseIsJudgedAtTheBaseArguments()
    {
        var box = Declared("Box");
        Hold(box, "Value", DeclarationFragments.Parameter(box, box.Scope, "T"));
        var admitted = Owned("Admitted");
        admitted.BaseType = model.Interner.GetOrCreateConstructedType(box, [int32]);
        var refused = Owned("Refused");
        refused.BaseType = model.Interner.GetOrCreateConstructedType(box, [stringBuilder]);

        Assert.Empty(OwnedFieldTypes.Of(admitted, Clones));
        var violation = Assert.Single(OwnedFieldTypes.Of(refused, Clones));
        Assert.Same(stringBuilder, violation.Type);
        Assert.Equal(Ordinary, violation.Reason);
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("affine")]
    [InlineData("unmodified-subclass")]
    public void ALinearOrAffineTypeAndAnUnmodifiedSubclassOfAnOwnedTypeAreJudged(string shape)
    {
        var holder = fragment.Class("Holder");
        if(shape is "linear" or "affine")
        {
            holder.Modifiers = DeclarationFragments.Public with { Discipline = shape == "linear" ? SubstructuralDiscipline.Linear : SubstructuralDiscipline.Affine };
        }
        else
        {
            var root = fragment.Class("Root");
            root.Modifiers = DeclarationFragments.Public with { IsOwned = true };
            holder.BaseType = root;
        }

        holder.FieldsList.Add(new Field("Text", stringBuilder, OwnershipKind.Unrestricted, default) { DeclaringType = holder, DeclarationNode = HandBuiltModel.Node(37) });

        var diagnostic = Assert.Single(fragment.Run(new OwnedFieldTypeAnalyzer()));

        Assert.Equal("MIST0237", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AStructHoldingAChangeableObjectIsRefusedAtTheOwnedField()
    {
        var style = Declared("Style");
        Hold(style, "Size", int32);
        var pair = new StructType("Pair", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        Hold(pair, "S", style);
        var doc = fragment.Class("Doc");
        doc.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        doc.FieldsList.Add(new Field("P", pair, OwnershipKind.Unrestricted, default) { DeclaringType = doc, DeclarationNode = HandBuiltModel.Node(37) });

        var diagnostic = Assert.Single(fragment.Run(new OwnedFieldTypeAnalyzer()));

        Assert.Equal("MIST0237", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Equal($"Field 'P' of owned type 'Doc' has type 'Pair', {Ordinary}. {Rule}", diagnostic.Message);
    }

    [Fact]
    public void AnInheritedRefusalIsReportedAtTheOwnedTypeNamingTheBase()
    {
        var root = fragment.Class("Root");
        root.FieldsList.Add(new Field("Text", stringBuilder, OwnershipKind.Unrestricted, default) { DeclaringType = root, DeclarationNode = HandBuiltModel.Node(37) });
        var holder = fragment.Class("Holder");
        holder.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        holder.BaseType = root;

        var diagnostic = Assert.Single(fragment.Run(new OwnedFieldTypeAnalyzer()));

        Assert.Equal(11, diagnostic.Position().Start.Column);
        Assert.Equal($"Field 'Root.Text' of owned type 'Holder' has type 'StringBuilder', {Ordinary}. {Rule}", diagnostic.Message);
    }

    [Fact]
    public void TheRefusalIsReportedAtTheFieldNamingItsTypeAndTheRestriction()
    {
        var holder = fragment.Class("Holder");
        holder.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        holder.FieldsList.Add(new Field("Count", int32, OwnershipKind.Unrestricted, default) { DeclaringType = holder, DeclarationNode = HandBuiltModel.Node(20) });
        holder.FieldsList.Add(new Field("Text", stringBuilder, OwnershipKind.Unrestricted, default) { DeclaringType = holder, DeclarationNode = HandBuiltModel.Node(37) });

        var diagnostic = Assert.Single(fragment.Run(new OwnedFieldTypeAnalyzer()));

        Assert.Equal("MIST0237", diagnostic.Number.Value);
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(1, diagnostic.Position().Start.Line);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Equal($"Field 'Text' of owned type 'Holder' has type 'StringBuilder', {Ordinary}. {Rule}", diagnostic.Message);
    }

    private IMistType Admitted(string shape)
    {
        switch(shape)
        {
            case "owned-class":
                Hold(engine, "Text", stringBuilder);
                return engine;
            case "linear-class":
                return WithModifiers(Declared("Ticket"), new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
            case "affine-struct":
                return WithModifiers(DeclaredStruct("Ticket"), new MemberModifiers { Discipline = SubstructuralDiscipline.Affine });
            case "unmodified-subclass":
                var turbo = Declared("Turbo");
                turbo.BaseType = engine;
                return turbo;
            case "optional-owned":
                return new UnionType([engine, nothing]);
            case "tuple-of-int-and-owned":
                return new TupleType([int32, engine]);
            case "owned-union-with-an-ordinary-member":
                return new UnionType([engine, stringBuilder]);
            case "newtype-of-owned":
                return new Newtype("Motor", "Probe", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>()) { SourceType = engine };
            case "alias-of-owned":
                return new TypeAlias("Motor", "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>()) { AliasedType = engine };
            case "refinement-of-owned":
                return new RefinedType(engine, HandBuiltModel.Node());
            case "primitive":
                return int32;
            case "enum":
                return HandBuiltModel.Enum("Color", int32);
            case "optional-int":
                return new UnionType([int32, nothing]);
            case "readonly-class-of-ints":
                var point = WithModifiers(Declared("Point"), new MemberModifiers { IsReadonly = true });
                Hold(point, "X", int32);
                return point;
            case "struct-of-ints":
                var vector = DeclaredStruct("Vector");
                Hold(vector, "X", int32);
                return vector;
            case "relevant-struct-of-ints":
                var lease = WithModifiers(DeclaredStruct("Lease"), new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
                Hold(lease, "Id", int32);
                return lease;
            case "owned-parameter":
                return Constrained(TypeParameterConstraintKind.Owned);
            case "linear-parameter":
                return Constrained(TypeParameterConstraintKind.Linear);
            case "affine-parameter":
                return Constrained(TypeParameterConstraintKind.Affine);
            case "optional-owned-parameter":
                return new UnionType([Constrained(TypeParameterConstraintKind.Owned), nothing]);
            default:
                return ErrorType.Instance;
        }
    }

    private IMistType RefusedOrdinary(string shape)
    {
        switch(shape)
        {
            case "changeable-class":
                var log = Declared("Log");
                Hold(log, "Text", stringBuilder);
                return log;
            case "class-declaring-clone":
                var config = Declared("Config");
                Hold(config, "Text", stringBuilder);
                _ = DeclarationFragments.Method(config, "Clone", config);
                return config;
            case "class-implementing-iclonable":
                var shell = new ClassType("Shell", "System", new Scope(null), null, null);
                shell.BaseAbstractTypes.Add(model.Interner.GetOrCreateConstructedType(clonable, [shell]));
                return shell;
            case "class-whose-fields-are-all-unchangeable":
                var widget = Declared("Widget");
                Hold(widget, "Value", int32);
                return widget;
            case "clr-class":
                return stringBuilder;
            case "struct-holding-a-changeable-class":
                var pair = DeclaredStruct("Pair");
                Hold(pair, "S", Declared("Style"));
                return pair;
            case "interface":
                return new AbstractType("IEngine", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
            case "function":
                return new FunctionType([int32], int32);
            case "relevant-task":
                var task = new ClassType("Task<>", "Standard", new Scope(null), null, null)
                {
                    Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, Discipline = SubstructuralDiscipline.Relevant },
                };
                _ = DeclarationFragments.Parameter(task, task.Scope, "TResult");
                return model.Interner.GetOrCreateConstructedType(task, [int32]);
            default:
                var box = Declared("Box");
                Hold(box, "Value", DeclarationFragments.Parameter(box, box.Scope, "T"));
                return model.Interner.GetOrCreateConstructedType(box, [int32]);
        }
    }

    private static TypeParameter Constrained(TypeParameterConstraintKind kind)
    {
        var box = Declared("Box");
        var t = DeclarationFragments.Parameter(box, box.Scope, "T");
        t.ConstraintsList.Add(new KeywordConstraint(kind));
        return t;
    }

    private static T WithModifiers<T>(T type, MemberModifiers modifiers) where T : ConcreteType
    {
        type.Modifiers = modifiers with { Accessibility = Accessibility.Public };
        return type;
    }

    private static ClassType Declared(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
    }

    private static StructType DeclaredStruct(string name)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
    }

    private static ClassType Owned(string name)
    {
        return WithModifiers(Declared(name), new MemberModifiers { IsOwned = true });
    }

    private static Property AutoProperty(ConcreteType holder, string name, IMistType type)
    {
        var property = new Property(name, type, DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = holder,
        };
        holder.PropertiesList.Add(property);
        return property;
    }

    private static void Hold(ConcreteType holder, string name, IMistType type)
    {
        holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
    }
}