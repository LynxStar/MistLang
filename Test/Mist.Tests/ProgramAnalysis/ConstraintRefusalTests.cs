using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ConstraintRefusalTests
{
    [Theory]
    [InlineData("class-constraint", "MIST0178")]
    [InlineData("constructor-constraint", "MIST0179")]
    [InlineData("constructor-constraint-naming-a-sibling-parameter", "MIST0179")]
    [InlineData("extension-method-constraint-naming-the-blocks-parameter", "MIST0178")]
    [InlineData("f-bounded-constraint-closed-over-the-wrong-type", "MIST0178")]
    [InlineData("f-bounded-constraint-in-a-base-clause", "MIST0178")]
    [InlineData("generic-method-constraint-naming-the-receivers-parameter", "MIST0178")]
    [InlineData("generic-method-explicit-against-a-sibling-constraint", "MIST0178")]
    [InlineData("generic-method-group-against-a-self-referencing-constraint", "MIST0178")]
    [InlineData("generic-method-group-inferred-against-its-constraint", "MIST0178")]
    [InlineData("generic-method-inferred-against-a-self-referencing-constraint", "MIST0178")]
    [InlineData("generic-method-inferred-against-a-sibling-constraint", "MIST0178")]
    [InlineData("linear-constraint", "MIST0178")]
    [InlineData("pack-element-against-a-constraint-naming-its-pack", "MIST0178")]
    [InlineData("readonly-constraint", "MIST0178")]
    [InlineData("sibling-constraint-closed-by-a-supertype", "MIST0178")]
    [InlineData("sibling-constraint-inside-a-constructed-constraint", "MIST0178")]
    [InlineData("stampable-constraint-with-a-reference-argument", "MIST0178")]
    [InlineData("stampable-constraint-with-unproven-forwarding", "MIST0178")]
    [InlineData("type-constraint-reached-only-through-a-declared-implicit-operator", "MIST0178")]
    [InlineData("type-constraint-reached-only-through-a-newtypes-copy", "MIST0178")]
    [InlineData("type-constraint-an-abstract-only-the-newtypes-source-conforms-to", "MIST0178")]
    public void RefusesNamedCase(string name, string expected)
    {
        var built = new HandBuiltModel();
        var (closing, constraint) = Build(built, name);
        var decision = ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones);
        Assert.NotNull(decision);
        Assert.Equal(expected, decision.Number.Value);
    }

    [Theory]
    [InlineData(false, "MIST0178")]
    [InlineData(true, null)]
    public void AbstractMethodConstraintRequiresTheNominalBase(bool exact, string? expected)
    {
        var built = new HandBuiltModel();
        var contract = new AbstractType("IReader<>", "Probe", new Scope(null), null, null);
        var element = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        var method = new Method("Read", built.Type("Int32"), [], default) { DeclaringType = contract };
        var parameter = new TypeParameter("T", 0, contract.Scope, contract) { DeclaringMethod = method };
        method.TypeParametersList.Add(parameter);
        var required = new TypeConstraint(element);
        parameter.ConstraintsList.Add(required);
        var box = HandBuiltModel.Class("Box<>");
        var bound = new ConstructedType(box, [UnknownType.Instance]);
        var given = exact ? bound : new ConstructedType(box, [built.Type("Int32")]);
        var closing = new TypeArgumentClosing(parameter, given, HandBuiltModel.Node(), TypeSubstitution.Empty.With(element, bound).With(parameter, given));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, required, built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(true, false, "MIST0179")]
    [InlineData(true, true, "MIST0179")]
    [InlineData(false, false, null)]
    public void UnknownHasNoConstructorForAMethodToCall(bool declaredByMethod, bool optional, string? expected)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var method = new Method("Make", built.Type("Int32"), [], default) { DeclaringType = box };
        var parameter = new TypeParameter("T", 0, box.Scope, box) { DeclaringMethod = declaredByMethod ? method : null };
        IMistType argument = optional ? new UnionType([UnknownType.Instance, built.Type("Void")]) : UnknownType.Instance;
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, new ConstructorConstraint([]), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData("defaultable", null)]
    [InlineData("nondefaultable-storage", "MIST0179")]
    [InlineData("initialized-storage", null)]
    [InlineData("native-base", null)]
    [InlineData("native-base-nondefaultable-storage", "MIST0179")]
    [InlineData("intrinsic-base", null)]
    public void ConstructorlessGenericArgument_HasItsImplicitConstructorOnlyWhenItsDefaultCanBeBuilt(string argument, string? expected)
    {
        var built = new HandBuiltModel();
        var shapes = new GenericDefaultShapes();
        var holder = shapes.Box();
        IMistType filled = argument.Contains("nondefaultable-storage", StringComparison.Ordinal) ? shapes.Connection() : shapes.Inner();

        if(argument == "initialized-storage")
        {
            holder.FieldsList[0].Initializer = HandBuiltModel.Literal(holder.TypeParametersList[0]);
            filled = shapes.Connection();
        }
        else if(argument.StartsWith("native-base", StringComparison.Ordinal) || argument == "intrinsic-base")
        {
            var native = shapes.Type("Native", isIntrinsic: argument == "intrinsic-base");
            if(argument.StartsWith("native-base", StringComparison.Ordinal))
            {
                native.Assembly = MistAssembly.Ambient;
                _ = GenericDefaultShapes.Constructor(native);
            }

            holder.BaseType = native;
        }

        var product = GenericDefaultShapes.Construct(holder, filled);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var constraint = new ConstructorConstraint([]);
        var closing = new TypeArgumentClosing(parameter, product, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, product));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(false, "MIST0178")]
    [InlineData(true, "MIST0179")]
    public void AnInterfaceSatisfiesNeitherTheStructNorTheConstructorConstraint(bool constructor, string expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var argument = new AbstractType("IFoo", "Probe", new Scope(null), null, null);
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        TypeParameterConstraint constraint = constructor ? new ConstructorConstraint([]) : new KeywordConstraint(TypeParameterConstraintKind.Struct);
        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(false, false, "MIST0178")]
    [InlineData(true, false, "MIST0178")]
    [InlineData(false, true, null)]
    [InlineData(true, true, null)]
    public void TupleClosingsSatisfyStructAndReportClassOnlyWhenResolved(bool named, bool unresolvedElement, string? expectedClass)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var element = built.Type("Int32");
        var tuple = new TupleType([unresolvedElement ? ErrorType.Instance : element, element]);
        IMistType argument = named ? new NamedTupleType(tuple, ["left", "right"]) : tuple;
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        var reference = new KeywordConstraint(TypeParameterConstraintKind.Class);
        var value = new KeywordConstraint(TypeParameterConstraintKind.Struct);
        Assert.Equal(expectedClass, ConstraintAnalyzer.Decide(closing, reference, built.Interner, built.Model.Clones)?.Number.Value);
        Assert.Null(ConstraintAnalyzer.Decide(closing, value, built.Interner, built.Model.Clones));
    }

    [Fact]
    public void AUnionWithAnUnresolvedConstituentDoesNotReportAConstraintFailure()
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var argument = new UnionType([ErrorType.Instance, HandBuiltModel.Struct("Count")]);
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Null(ConstraintAnalyzer.Decide(closing, new KeywordConstraint(TypeParameterConstraintKind.Class), built.Interner, built.Model.Clones));
    }

    [Theory]
    [InlineData("union", "MIST0178", null)]
    [InlineData("refined value", "MIST0178", null)]
    [InlineData("refined reference", null, "MIST0178")]
    [InlineData("optional value", "MIST0178", "MIST0178")]
    [InlineData("optional reference", null, "MIST0178")]
    [InlineData("Mist enum", null, "MIST0178")]
    [InlineData("optional Mist enum", null, "MIST0178")]
    [InlineData("ambient enum", "MIST0178", null)]
    public void KeywordUsesTheShapeOfTheClosedArgument(string shape, string? expectedClass, string? expectedStruct)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var count = HandBuiltModel.Struct("Count");
        var text = built.Type("String");
        var absent = new StructType("Void", "Standard", new Scope(null), null, null);
        var token = HandBuiltModel.Enum("Token", count);
        var day = HandBuiltModel.Enum("Day", count);
        day.Assembly = MistAssembly.Ambient;
        IMistType argument = shape switch
        {
            "union" => new UnionType([count, text]),
            "refined value" => HandBuiltModel.Refined(HandBuiltModel.Refined(count)),
            "refined reference" => HandBuiltModel.Refined(text),
            "optional value" => new UnionType([count, absent]),
            "optional reference" => new UnionType([text, absent]),
            "Mist enum" => token,
            "optional Mist enum" => new UnionType([token, absent]),
            "ambient enum" => day,
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expectedClass, ConstraintAnalyzer.Decide(closing, new KeywordConstraint(TypeParameterConstraintKind.Class), built.Interner, built.Model.Clones)?.Number.Value);
        Assert.Equal(expectedStruct, ConstraintAnalyzer.Decide(closing, new KeywordConstraint(TypeParameterConstraintKind.Struct), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData("union with a mutable class", "MIST0178")]
    [InlineData("optional mutable class", "MIST0178")]
    [InlineData("tuple with a mutable class", "MIST0178")]
    [InlineData("named tuple with a mutable class", "MIST0178")]
    [InlineData("tuple of an optional mutable class", "MIST0178")]
    [InlineData("refined mutable class", "MIST0178")]
    [InlineData("optional unconstrained parameter", "MIST0178")]
    [InlineData("function", "MIST0178")]
    [InlineData("union of readonly types", null)]
    [InlineData("optional readonly class", null)]
    [InlineData("tuple of readonly types", null)]
    [InlineData("refined readonly class", null)]
    [InlineData("optional readonly parameter", null)]
    [InlineData("optional parameter with an invalid clause", null)]
    [InlineData("optional parameter with an unresolved bound", null)]
    [InlineData("pure function", null)]
    [InlineData("unknown", null)]
    public void AReadonlyConstraintHoldsEveryPartOfTheArgument(string shape, string? expected)
    {
        var built = new HandBuiltModel();
        var mutable = HandBuiltModel.Class("Mutable");
        var still = HandBuiltModel.Class("Still");
        still.Modifiers = new MemberModifiers { IsReadonly = true };
        var absent = built.Type("Void");
        var forwarded = new TypeParameter("U", 0, new Scope(null), null) { HasInvalidConstraints = shape == "optional parameter with an invalid clause" };
        if(shape == "optional readonly parameter")
        {
            forwarded.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Readonly));
        }
        else if(shape == "optional parameter with an unresolved bound")
        {
            forwarded.ConstraintsList.Add(new TypeConstraint(ErrorType.Instance));
        }

        IMistType argument = shape switch
        {
            "union with a mutable class" => new UnionType([mutable, still]),
            "optional mutable class" => new UnionType([mutable, absent]),
            "tuple with a mutable class" => new TupleType([still, mutable]),
            "named tuple with a mutable class" => new NamedTupleType(new TupleType([still, mutable]), ["left", "right"]),
            "tuple of an optional mutable class" => new TupleType([still, new UnionType([mutable, absent])]),
            "refined mutable class" => HandBuiltModel.Refined(mutable),
            "function" => new FunctionType([], still),
            "union of readonly types" => new UnionType([still, HandBuiltModel.Enum("Tone", still)]),
            "optional readonly class" => new UnionType([still, absent]),
            "tuple of readonly types" => new TupleType([still, new TupleType([still, still])]),
            "refined readonly class" => HandBuiltModel.Refined(still),
            "pure function" => new FunctionType([], still, isPure: true),
            "unknown" => UnknownType.Instance,
            _ => new UnionType([forwarded, absent]),
        };
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(
            closing, new KeywordConstraint(TypeParameterConstraintKind.Readonly), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData("unconstrained", "MIST0178")]
    [InlineData("interface", "MIST0178")]
    [InlineData("struct", "MIST0178")]
    [InlineData("class", null)]
    [InlineData("base class", null)]
    [InlineData("unresolved bound", null)]
    [InlineData("invalid clause", null)]
    public void AnOptionalOfATypeParameterNeedsAReferenceGuarantee(string bound, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var payload = new TypeParameter("U", 0, new Scope(null), null);
        switch(bound)
        {
            case "interface":
                payload.ConstraintsList.Add(new TypeConstraint(new AbstractType("IMarker", "Probe", null, null, null)));
                break;
            case "struct":
                payload.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
                break;
            case "class":
                payload.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
                break;
            case "base class":
                payload.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Base")));
                break;
            case "unresolved bound":
                payload.ConstraintsList.Add(new TypeConstraint(ErrorType.Instance));
                break;
            case "invalid clause":
                payload.HasInvalidConstraints = true;
                break;
        }

        var argument = new UnionType([payload, built.Type("Void")]);
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));
        var constraint = new KeywordConstraint(TypeParameterConstraintKind.Class);

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(false, false, false, null)]
    [InlineData(true, false, false, "MIST0179")]
    [InlineData(false, true, false, null)]
    [InlineData(true, true, false, "MIST0179")]
    [InlineData(false, false, true, null)]
    [InlineData(true, false, true, "MIST0179")]
    public void AConstructorConstraintRequiresAnInstantiableClass(bool isAbstract, bool optional, bool parameterized, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var native = new ClassType("Widget", "Probe", null, null, null) { Assembly = MistAssembly.Ambient, IsAbstract = isAbstract };
        IMistType[] signature = parameterized ? [built.Type("Int32")] : [];
        _ = GenericDefaultShapes.Constructor(native, signature);
        IMistType argument = optional ? new UnionType([native, built.Type("Void")]) : native;
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, new ConstructorConstraint(signature), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData("string", "MIST0179")]
    [InlineData("refined string", "MIST0179")]
    [InlineData("optional string", "MIST0179")]
    [InlineData("Mist enum", "MIST0179")]
    [InlineData("optional Mist enum", "MIST0179")]
    [InlineData("ambient enum", null)]
    [InlineData("optional ambient enum", null)]
    [InlineData("ambient class without a public constructor", "MIST0179")]
    [InlineData("ambient struct with a parameterized constructor", null)]
    [InlineData("Mist struct with a parameterized constructor", null)]
    [InlineData("int", null)]
    [InlineData("refined int", null)]
    [InlineData("optional int", null)]
    [InlineData("optional Mist struct with a parameterized constructor", null)]
    [InlineData("optional reference with a public constructor", null)]
    [InlineData("optional reference without a public constructor", "MIST0179")]
    [InlineData("union carrier", null)]
    [InlineData("unresolved optional payload", null)]
    public void ParameterlessConstructorChecksTheClosedArgumentShape(string shape, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var text = built.Type("String");
        text.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var number = new StructType("Int32", "Standard", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = true },
        };
        var absent = new StructType("Void", "Standard", new Scope(null), null, null);
        var token = HandBuiltModel.Enum("Token", number);
        var day = HandBuiltModel.Enum("Day", number);
        day.Assembly = MistAssembly.Ambient;
        var native = HandBuiltModel.Class("Native");
        native.Assembly = MistAssembly.Ambient;
        var date = HandBuiltModel.Struct("Date");
        date.Assembly = MistAssembly.Ambient;
        _ = GenericDefaultShapes.Constructor(date, number);
        var point = HandBuiltModel.Struct("Point");
        _ = GenericDefaultShapes.Constructor(point, number);
        var widget = HandBuiltModel.Class("Widget");
        _ = GenericDefaultShapes.Constructor(widget);
        var noDefault = HandBuiltModel.Class("NoDefault");
        _ = GenericDefaultShapes.Constructor(noDefault, number);

        IMistType argument = shape switch
        {
            "string" => text,
            "refined string" => HandBuiltModel.Refined(text),
            "optional string" => new UnionType([text, absent]),
            "Mist enum" => token,
            "optional Mist enum" => new UnionType([token, absent]),
            "ambient enum" => day,
            "optional ambient enum" => new UnionType([day, absent]),
            "ambient class without a public constructor" => native,
            "ambient struct with a parameterized constructor" => date,
            "Mist struct with a parameterized constructor" => point,
            "int" => number,
            "refined int" => HandBuiltModel.Refined(number),
            "optional int" => new UnionType([number, absent]),
            "optional Mist struct with a parameterized constructor" => new UnionType([point, absent]),
            "optional reference with a public constructor" => new UnionType([widget, absent]),
            "optional reference without a public constructor" => new UnionType([noDefault, absent]),
            "union carrier" => new UnionType([number, text]),
            "unresolved optional payload" => new UnionType([ErrorType.Instance, absent]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, new ConstructorConstraint([]), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(false, false, "MIST0179")]
    [InlineData(false, true, null)]
    [InlineData(true, false, "MIST0179")]
    [InlineData(true, true, null)]
    public void AConstructorOnATypeWithRequiredMembersMustSetThoseMembers(bool parameterized, bool setsRequiredMembers, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var native = new ClassType("Widget", "Probe", null, null, null) { Assembly = MistAssembly.Ambient, HasRequiredMembers = true };
        var number = built.Type("Int32");
        IMistType[] signature = parameterized ? [number] : [];
        var constructor = new Constructor(native.Name, native, parameterized ? [new("Number", number)] : [],
            new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = native,
            SetsRequiredMembers = setsRequiredMembers,
        };
        native.ConstructorsList.Add(constructor);
        var closing = new TypeArgumentClosing(parameter, native, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, native));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, new ConstructorConstraint(signature), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(false, "MIST0179")]
    [InlineData(true, null)]
    public void ARequiredMemberBlocksAnImplicitStructConstructorButAllowsTheOptionalWrapper(bool optional, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var native = new StructType("Widget", "Probe", null, null, null) { Assembly = MistAssembly.Ambient, HasRequiredMembers = true };
        IMistType argument = optional ? new UnionType([native, built.Type("Void")]) : native;
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, new ConstructorConstraint([]), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(Accessibility.Public, null)]
    [InlineData(Accessibility.Private, "MIST0179")]
    public void AnExplicitParameterlessStructConstructorMustBePublic(Accessibility accessibility, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var argument = HandBuiltModel.Struct("Value");
        argument.ConstructorsList.Add(new Constructor(argument.Name, argument, [], new MemberModifiers { Accessibility = accessibility }));
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, new ConstructorConstraint([]), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "MIST0179")]
    [InlineData(2, null)]
    public void AConstructorConstraintOnATupleChecksTheWholeSignature(int arity, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var element = HandBuiltModel.Struct("Count");
        var tuple = new TupleType([element, element]);
        var closing = new TypeArgumentClosing(parameter, tuple, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, tuple));
        var constraint = new ConstructorConstraint(Enumerable.Repeat<IMistType>(element, arity).ToList());

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Fact]
    public void FailedSiblingConstraintIsSilent()
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var sibling = new TypeParameter("U", 1, new Scope(null), null);
        var closing = new TypeArgumentClosing(parameter, built.Type("Int32"), HandBuiltModel.Node(),
            TypeSubstitution.Empty.With(sibling, ErrorType.Instance));
        Assert.Null(ConstraintAnalyzer.Decide(closing, new TypeConstraint(sibling), built.Interner, built.Model.Clones));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SatisfiedSiblingAndSelfConstraintsAreSilent(bool self)
    {
        var built = new HandBuiltModel();
        var (closing, constraint) = Build(built, self
            ? "f-bounded-constraint-closed-over-the-wrong-type"
            : "sibling-constraint-closed-by-a-supertype");

        if(self)
        {
            var argument = Assert.IsType<ClassType>(closing.Argument);
            var implemented = Assert.IsType<ConstructedType>(Assert.Single(argument.BaseAbstractTypes));
            argument.BaseAbstractTypes.Clear();
            argument.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(implemented.Definition, [argument]));
        }
        else
        {
            var required = Assert.IsType<TypeConstraint>(constraint);
            var dog = HandBuiltModel.Class("Puppy", Assert.IsType<ClassType>(closing.Closing.Apply(required.ConstraintType, built.Interner)));
            closing = closing with { Argument = dog };
        }

        Assert.Null(ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones));
    }

    [Theory]
    [InlineData("Score", null)]
    [InlineData("Grade", "MIST0178")]
    public void AWholePackConstraintSpreadingItsPack_IsJudgedPerElementAgainstTheWholeClosing(string element, string? expected)
    {
        var built = new HandBuiltModel();
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var all = new AbstractType("IAll", "Refusal", new Scope(null), null, null);
        _ = DeclarationFragments.Parameter(all, all.Scope, "Item");
        var score = HandBuiltModel.Class("Score");
        var grade = HandBuiltModel.Class("Grade");
        score.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(all, [built.Interner.GetOrCreateTupleType([score, grade])]));
        grade.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(all, [built.Interner.GetOrCreateTupleType([score, score])]));
        var argument = element == "Score" ? score : grade;
        var closed = TypeSubstitution.ForParameters([pack], [built.Interner.LiftPack(built.Type("Type"), new TypePackValue([score, grade]))]);
        var closing = new TypeArgumentClosing(pack, argument, HandBuiltModel.Node(25), closed.With(pack, argument));
        var constraint = new TypeConstraint(built.Interner.GetOrCreateConstructedType(all, [new TupleType([new SpreadType(pack)])]));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones)?.Number.Value);
    }

    // A type constraint asks what the argument is (generic-constraints spec): a Dog is an Animal, and a
    // newtype is whatever abstract its own declaration names, while a conversion only makes another value.
    [Fact]
    public void ATypeConstraintTheArgumentIsWithoutAConversion_IsSatisfied()
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var striped = new AbstractType("IStriped", "Refusal", new Scope(null), null, null);
        var (money, cash) = Copyable(HandBuiltModel.Class("Money"), HandBuiltModel.Class("Cash"));
        money.BaseAbstractTypes.Add(striped);
        cash.BaseAbstractTypes.Add(striped);

        foreach(var (argument, required) in new (IMistType, IMistType)[] { (dog, animal), (cash, striped), (money, striped) })
        {
            var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(25), TypeSubstitution.Empty.With(parameter, argument));
            Assert.Null(ConstraintAnalyzer.Decide(closing, new TypeConstraint(required), built.Interner, built.Model.Clones));
        }
    }

    [Theory]
    [InlineData(true, "Enum", null)]
    [InlineData(true, "Delegate", "MIST0178")]
    [InlineData(false, "Enum", "MIST0178")]
    public void OnlyAClrEnumSatisfiesASystemEnumConstraint(bool ambient, string required, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("TEnum", 0, new Scope(null), null);
        var day = HandBuiltModel.Enum("Day", built.Type("Int32"));
        day.Assembly = ambient ? MistAssembly.Ambient : day.Assembly;
        var bound = new ClassType(required, "System", null, null, null) { Assembly = MistAssembly.Ambient, IsAbstract = true };
        var closing = new TypeArgumentClosing(parameter, day, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, day));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, new TypeConstraint(bound), built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(false, true, null, null)]
    [InlineData(true, true, null, null)]
    [InlineData(false, true, "it is computed", "MIST0178")]
    [InlineData(true, true, "it is computed", "MIST0178")]
    [InlineData(false, false, null, "MIST0178")]
    public void AMistEnumSatisfiesASystemEnumConstraintWhereTheProviderSeesNoObstacle(bool nested, bool judged, string? obstacle, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("TEnum", 0, new Scope(null), null);
        var (argument, constraint) = EnumArgument(built, nested, judged, obstacle);
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Equal(expected, ConstraintAnalyzer.Decide(closing, constraint, built.Interner, built.Model.Clones)?.Number.Value);
    }

    [Theory]
    [InlineData(false, true, null)]
    [InlineData(true, true, null)]
    [InlineData(false, true, "it is computed")]
    [InlineData(true, true, "it is computed")]
    [InlineData(false, false, null)]
    public void EnumRefusalUsesTheProviderReason(bool nested, bool judged, string? obstacle)
    {
        var (argument, constraint) = EnumArgument(new HandBuiltModel(), nested, judged, obstacle);

        Assert.Equal(obstacle, ConstraintAnalyzer.WhyNot(argument, constraint));
    }

    [Theory]
    [InlineData(false, true, null)]
    [InlineData(true, true, null)]
    [InlineData(false, true, "it is computed")]
    [InlineData(true, true, "it is computed")]
    [InlineData(false, false, null)]
    public void RefinementPreservesTheEnumRefusalReason(bool nested, bool judged, string? obstacle)
    {
        var (argument, constraint) = EnumArgument(new HandBuiltModel(), nested, judged, obstacle);

        Assert.Equal(obstacle, ConstraintAnalyzer.WhyNot(HandBuiltModel.Refined(argument), constraint));
    }

    private static (IMistType Argument, TypeConstraint Constraint) EnumArgument(HandBuiltModel built, bool nested, bool judged, string? obstacle)
    {
        var mode = HandBuiltModel.Enum("Mode", built.Type("Int32"));
        mode.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        mode.WhyNotAmbient = judged ? () => obstacle : null;
        IMistType argument = nested ? new ConstructedType(mode, [built.Type("Int32")]) : mode;
        var constraint = new TypeConstraint(new ClassType("Enum", "System", null, null, null) { Assembly = MistAssembly.Ambient, IsAbstract = true });
        return (argument, constraint);
    }

    private static (ClassType Source, ClassType Clone) Copyable(ClassType source, ClassType clone)
    {
        source.Modifiers = new MemberModifiers { IsReadonly = true };
        clone.CloneSource = source;
        clone.CloneSourceType = source;
        clone.CastOperatorsList.Add(new CastOperator(source, new Parameter("value", clone), true, default) { CopiesClone = true, DeclaringType = clone });
        clone.CastOperatorsList.Add(new CastOperator(clone, new Parameter("value", source), false, default) { CopiesClone = true, DeclaringType = clone });
        return (source, clone);
    }

    private static (TypeArgumentClosing Closing, TypeParameterConstraint Constraint) Build(HandBuiltModel built, string name)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null)
        {
            PackKind = name == "pack-element-against-a-constraint-naming-its-pack" ? TypePackKind.Unbracketed : TypePackKind.None
        };
        IMistType argument;
        TypeParameterConstraint constraint;
        var substitution = TypeSubstitution.Empty;

        switch(name)
        {
            case "class-constraint":
                argument = HandBuiltModel.Struct("SomeStruct");
                constraint = new KeywordConstraint(TypeParameterConstraintKind.Class);
                break;

            case "linear-constraint":
                argument = built.Type("Int32");
                constraint = new KeywordConstraint(TypeParameterConstraintKind.Linear);
                break;

            case "readonly-constraint":
                argument = HandBuiltModel.Class("Mutable");
                constraint = new KeywordConstraint(TypeParameterConstraintKind.Readonly);
                break;

            case "stampable-constraint-with-a-reference-argument":
            case "stampable-constraint-with-unproven-forwarding":
                argument = name == "stampable-constraint-with-a-reference-argument"
                    ? built.Type("String")
                    : new TypeParameter("U", 1, new Scope(null), null);

                if(argument is TypeParameter forwarding)
                {
                    forwarding.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
                }

                constraint = new KeywordConstraint(TypeParameterConstraintKind.Stampable);
                break;

            case "constructor-constraint":
            case "constructor-constraint-naming-a-sibling-parameter":
                var constructed = HandBuiltModel.Class("Widget");
                constructed.ConstructorsList.Add(new Constructor("Widget", constructed,
                    name == "constructor-constraint" ? [] : [new Parameter("size", built.Type("Int32"))], DeclarationFragments.Public));
                argument = constructed;

                if(name == "constructor-constraint")
                {
                    constraint = new ConstructorConstraint([built.Type("Int32")]);
                }
                else
                {
                    var sibling = new TypeParameter("A", 1, new Scope(null), null);
                    substitution = substitution.With(sibling, built.Type("String"));
                    constraint = new ConstructorConstraint([sibling]);
                }

                break;

            case "generic-method-group-inferred-against-its-constraint":
                argument = built.Type("String");
                constraint = new TypeConstraint(new AbstractType("IShow", "Refusal", new Scope(null), null, null));
                break;

            case "generic-method-explicit-against-a-sibling-constraint":
            case "generic-method-inferred-against-a-sibling-constraint":
            case "sibling-constraint-inside-a-constructed-constraint":
                var keyed = new AbstractType("IKeyed", "Refusal", new Scope(null), null, null);
                var key = DeclarationFragments.Parameter(keyed, keyed.Scope, "K");
                var supplied = new TypeParameter("K", 1, new Scope(null), null);
                var badge = HandBuiltModel.Class("Badge");
                badge.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(keyed, [built.Type("String")]));
                argument = badge;
                substitution = substitution.With(supplied, built.Type("Int32"));
                constraint = new TypeConstraint(built.Interner.GetOrCreateConstructedType(keyed, [supplied]));
                _ = key;
                break;

            case "extension-method-constraint-naming-the-blocks-parameter":
            case "generic-method-constraint-naming-the-receivers-parameter":
            case "sibling-constraint-closed-by-a-supertype":
                var animal = HandBuiltModel.Class("Animal");
                var dog = HandBuiltModel.Class("Dog", animal);
                var receiver = new TypeParameter("U", 1, new Scope(null), null);
                argument = animal;
                substitution = substitution.With(receiver, dog);
                constraint = new TypeConstraint(receiver);
                break;

            case "type-constraint-reached-only-through-a-declared-implicit-operator":
                var reading = HandBuiltModel.Class("Reading");
                var meters = HandBuiltModel.Class("Meters");
                _ = HandBuiltModel.Conversion(reading, reading, meters);
                argument = reading;
                constraint = new TypeConstraint(meters);
                break;

            case "type-constraint-reached-only-through-a-newtypes-copy":
            case "type-constraint-an-abstract-only-the-newtypes-source-conforms-to":
                var (money, cash) = Copyable(HandBuiltModel.Class("Money"), HandBuiltModel.Class("Cash"));
                var priced = new AbstractType("IPriced", "Refusal", new Scope(null), null, null);
                money.ConformancesList.Add(new ConformanceDeclaration(money, priced, "Refusal", [], [], HandBuiltModel.Node()));
                argument = cash;
                constraint = new TypeConstraint(name == "type-constraint-reached-only-through-a-newtypes-copy" ? money : priced);
                break;

            default:
                var ranked = new AbstractType("IRank", "Refusal", new Scope(null), null, null);
                _ = DeclarationFragments.Parameter(ranked, ranked.Scope, "Item");
                var score = HandBuiltModel.Class("Score");
                var grade = HandBuiltModel.Class("Grade");
                grade.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(ranked, [score]));
                argument = grade;
                constraint = new TypeConstraint(built.Interner.GetOrCreateConstructedType(ranked, [parameter]));
                break;
        }

        substitution = substitution.With(parameter, argument);
        return (new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(25), substitution), constraint);
    }
}