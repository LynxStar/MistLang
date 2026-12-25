using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// ConformanceAnalyzer over a hand-built `abstract ISlotted { type Item : <constraint>; }` and a conformer
// whose nested alias `type Item = <filler>` fills it.
[Trait("Tier", "2")]
public sealed class ConformanceSlotConstraintTests
{
    private readonly DeclarationFragments fragment = new();

    [Theory]
    [InlineData("class with only a constructor taking a value", false)]
    [InlineData("class with a private constructor", false)]
    [InlineData("abstract", false)]
    [InlineData("unconstrained parameter", false)]
    [InlineData("class", true)]
    [InlineData("struct", true)]
    [InlineData("tuple", true)]
    [InlineData("optional struct", true)]
    [InlineData("parameter: new()", true)]
    [InlineData("parameter: struct", true)]
    [InlineData("unresolved", true)]
    public void AConstructorConstraintAdmitsOnlyAFillerWithAPublicParameterlessConstructor(string filler, bool admitted)
    {
        Judge(new ConstructorConstraint([]), filler, admitted, "new()");
    }

    [Theory]
    [InlineData("class with only a constructor taking a value", true)]
    [InlineData("class", false)]
    public void AConstructorConstraintWithParametersIsJudgedByItsSignature(string filler, bool admitted)
    {
        Judge(new ConstructorConstraint([Integer]), filler, admitted, "new(int)");
    }

    [Theory]
    [InlineData("abstract", false)]
    [InlineData("class", false)]
    [InlineData("optional struct", false)]
    [InlineData("unconstrained parameter", false)]
    [InlineData("struct", true)]
    [InlineData("tuple", true)]
    [InlineData("parameter: struct", true)]
    [InlineData("unresolved", true)]
    public void AStructConstraintAdmitsOnlyAValueType(string filler, bool admitted)
    {
        Judge(new KeywordConstraint(TypeParameterConstraintKind.Struct), filler, admitted, "struct");
    }

    [Theory]
    [InlineData("tuple", false)]
    [InlineData("struct", false)]
    [InlineData("optional struct", false)]
    [InlineData("unconstrained parameter", false)]
    [InlineData("class", true)]
    [InlineData("abstract", true)]
    [InlineData("optional class", true)]
    [InlineData("parameter: class", true)]
    [InlineData("unresolved", true)]
    public void AClassConstraintAdmitsOnlyAReferenceType(string filler, bool admitted)
    {
        Judge(new KeywordConstraint(TypeParameterConstraintKind.Class), filler, admitted, "class");
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void AConstructorConstraintOverASlotWithTypeParametersIsClosedOnWhatFillsThatSlot(string taken, bool admitted)
    {
        var slotted = fragment.Abstract("ISlotted");
        var holding = new TypeSlot("Held<>", 0, slotted.Scope, slotted);
        _ = DeclarationFragments.Parameter(holding, slotted.Scope, "X");
        var slot = new TypeSlot("Item", 1, slotted.Scope, slotted);
        slot.ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(holding, [Integer])]));
        slotted.TypeSlotsList.AddRange([holding, slot]);
        var box = HandBuiltModel.Class("Box<>");
        _ = DeclarationFragments.Parameter(box, box.Scope, "V");
        var conformer = fragment.Class("Thing");
        conformer.BaseAbstractTypes.Add(slotted);
        var alias = fragment.Alias("Held<>", box, conformer);
        alias.AliasedType = new ConstructedType(box, [DeclarationFragments.Parameter(alias, alias.Scope, "Y")]);
        _ = fragment.Alias("Item", Constructed(Accessibility.Public, new Parameter("held", new ConstructedType(box, [fragment.Built.Type(taken)]))), conformer);

        var findings = fragment.Run(new ConformanceAnalyzer());

        Assert.Equal(admitted ? [] : ["MIST0192"], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("class", true)]
    [InlineData("class with a constructor outside the bound", true)]
    [InlineData("parameter over the bound that fills the slot", true)]
    [InlineData("parameter over the type that fills the slot", false)]
    [InlineData("internal bound", false)]
    [InlineData("private input beside the slot", false)]
    [InlineData("class with a second constructor under the bound", true)]
    [InlineData("class with a constructor taking the bound", true)]
    [InlineData("class whose two constructors under the bound take other types", false)]
    [InlineData("class taking a writable ref", false)]
    [InlineData("class with a second constructor taking a writable ref", true)]
    public void AConstructorConstraintOverASlotWithTypeParametersIsSatisfiedByTheConstructorThatTakesWhatFillsTheSlot(string filler, bool admitted)
    {
        var bound = fragment.Abstract("IHeld");
        bound.Modifiers = bound.Modifiers with { Accessibility = filler == "internal bound" ? Accessibility.Internal : Accessibility.Public };
        var box = HandBuiltModel.Class("Box<>");
        _ = DeclarationFragments.Parameter(box, box.Scope, "V");
        box.BaseAbstractTypes.Add(bound);
        IMistType held = filler == "parameter over the bound that fills the slot" ? bound : new ConstructedType(box, [Integer]);
        var hidden = fragment.Class("Hidden", access: Accessibility.Private);
        IMistType[] beside = filler == "private input beside the slot" ? [hidden] : [];

        var slotted = fragment.Abstract("ISlotted");
        var holding = new TypeSlot("Held<>", 0, slotted.Scope, slotted);
        _ = DeclarationFragments.Parameter(holding, slotted.Scope, "X");
        holding.ConstraintsList.Add(new TypeConstraint(bound));
        var slot = new TypeSlot("Item", 1, slotted.Scope, slotted);
        slot.ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(holding, [Integer]), .. beside]));
        slotted.TypeSlotsList.AddRange([holding, slot]);
        var conformer = fragment.Class("Thing");
        conformer.BaseAbstractTypes.Add(slotted);
        var alias = fragment.Alias("Held<>", box, conformer);
        var applied = DeclarationFragments.Parameter(alias, alias.Scope, "Y");
        alias.AliasedType = ReferenceEquals(held, bound) ? bound : new ConstructedType(box, [applied]);
        var second = filler switch
        {
            "class with a constructor outside the bound" => Integer,
            "class with a second constructor taking a writable ref" => held,
            "class with a second constructor under the bound" => new ConstructedType(box, [fragment.Built.Type("String")]),
            "class with a constructor taking the bound" or "class whose two constructors under the bound take other types" => bound,
            _ => null,
        };
        var writable = new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted);
        var made = Constructed(Accessibility.Public, [new Parameter("held", filler == "class whose two constructors under the bound take other types" ? new ConstructedType(box, [fragment.Built.Type("String")]) : held, filler == "class taking a writable ref" ? writable : default), .. beside.Select(type => new Parameter("beside", type))]);
        if(second is not null)
        {
            made.ConstructorsList.Add(new Constructor(made.Name, made, [new Parameter("other", second, ReferenceEquals(second, held) ? writable : default)], DeclarationFragments.Public) { DeclaringType = made });
        }

        _ = fragment.Alias("Item", filler.StartsWith("parameter", StringComparison.Ordinal) ? Parameter(new ConstructorConstraint([held])) : made, conformer);

        var findings = fragment.Run(new ConformanceAnalyzer());

        Assert.Equal(admitted ? [] : ["MIST0192"], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("X", "closed conformer", true)]
    [InlineData("X", "generic conformer", false)]
    [InlineData("Box<X>", "generic conformer", true)]
    [InlineData("X beside Y", "closed conformer", true)]
    public void AGenericFillerIsAdmittedOnlyWhereItsDefinitionNamesTheBoundOfTheSlotItsConstructorTakes(string taken, string conforming, bool admitted)
    {
        var bound = fragment.Abstract("IHeld<>");
        _ = DeclarationFragments.Parameter(bound, bound.Scope, "T");
        var box = HandBuiltModel.Class("Box<>");
        box.BaseAbstractTypes.Add(new ConstructedType(bound, [DeclarationFragments.Parameter(box, box.Scope, "V")]));
        var made = HandBuiltModel.Class("Made<,>");
        var x = DeclarationFragments.Parameter(made, made.Scope, "X");
        var y = DeclarationFragments.Parameter(made, made.Scope, "Y");
        IMistType[] inputs = taken == "Box<X>" ? [new ConstructedType(box, [x])] : taken == "X" ? [x] : [x, y];
        made.ConstructorsList.AddRange(inputs.Select(input => new Constructor(made.Name, made, [new Parameter("held", input)], DeclarationFragments.Public) { DeclaringType = made }));

        var slotted = fragment.Abstract("ISlotted<>");
        var z = DeclarationFragments.Parameter(slotted, slotted.Scope, "Z");
        var holding = new TypeSlot("Held<>", 0, slotted.Scope, slotted);
        holding.ConstraintsList.Add(new TypeConstraint(new ConstructedType(bound, [DeclarationFragments.Parameter(holding, slotted.Scope, "S")])));
        var slot = new TypeSlot("Item", 1, slotted.Scope, slotted);
        slot.ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(holding, [z])]));
        slotted.TypeSlotsList.AddRange([holding, slot]);

        var isGeneric = conforming == "generic conformer";
        var conformer = fragment.Class(isGeneric ? "Thing<>" : "Thing");
        var argument = isGeneric ? DeclarationFragments.Parameter(conformer, conformer.Scope, "Q") : Integer;
        conformer.BaseAbstractTypes.Add(new ConstructedType(slotted, [argument]));
        var alias = fragment.Alias("Held<>", box, conformer);
        alias.AliasedType = new ConstructedType(box, [DeclarationFragments.Parameter(alias, alias.Scope, "Y")]);
        _ = fragment.Alias("Item", new ConstructedType(made, [taken == "Box<X>" ? argument : new ConstructedType(box, [argument]), fragment.Built.Type("String")]), conformer);

        var findings = fragment.Run(new ConformanceAnalyzer());

        Assert.Equal(admitted ? [] : ["MIST0192"], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(false, 2, 1)]
    [InlineData(true, 1, 0)]
    [InlineData(true, 2, 1)]
    public void ASlotTwoConstraintOverloadsAnswerIsRefusedWithOrWithoutADefault(bool hasDefault, int overloads, int refusals)
    {
        var mapper = fragment.Abstract("IMapper");
        _ = Mapping(mapper, hasDefault);
        var conformer = fragment.Class("Mapper");
        conformer.BaseAbstractTypes.Add(mapper);
        for(var i = 0; i < overloads; i++)
        {
            Mapping(conformer).ConstraintOverloadName = $"Map{i}";
        }

        var findings = fragment.Run(new ConformanceAnalyzer());

        Assert.Equal(Enumerable.Repeat("MIST0184", refusals), findings.Select(finding => finding.Number.Value));
    }

    private Method Mapping(MemberType owner, bool hasBody = true)
    {
        var method = new Method("Map", fragment.Built.Type("Void"), [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = hasBody ? HandBuiltModel.Block() : null,
        };
        method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(owner.Scope), owner));
        owner.MethodsList.Add(method);
        return method;
    }

    private void Judge(TypeParameterConstraint constraint, string filler, bool admitted, string spelled)
    {
        var slotted = fragment.Abstract("ISlotted");
        var slot = new TypeSlot("Item", 0, slotted.Scope, slotted);
        slot.ConstraintsList.Add(constraint);
        slotted.TypeSlotsList.Add(slot);
        var conformer = fragment.Class("Thing");
        conformer.BaseAbstractTypes.Add(slotted);
        _ = fragment.Alias("Item", Filler(filler), conformer);

        var findings = fragment.Run(new ConformanceAnalyzer());

        Assert.Equal(admitted ? [] : ["MIST0192"], findings.Select(finding => finding.Number.Value));
        Assert.All(findings, finding => Assert.Contains($"does not satisfy constraint '{spelled}' of associated type slot 'ISlotted.Item'", finding.Message, StringComparison.Ordinal));
    }

    private IMistType Integer => fragment.Built.Type("Int32");

    private IMistType Filler(string kind)
    {
        return kind switch
        {
            "class" => HandBuiltModel.Class("Box"),
            "struct" => HandBuiltModel.Struct("Point"),
            "abstract" => fragment.Abstract("IShow"),
            "tuple" => new TupleType([Integer, Integer]),
            "optional struct" => Optional(HandBuiltModel.Struct("Point")),
            "optional class" => Optional(HandBuiltModel.Class("Box")),
            "unresolved" => ErrorType.Instance,
            "unconstrained parameter" => Parameter(constraint: null),
            "parameter: new()" => Parameter(new ConstructorConstraint([])),
            "parameter: struct" => Parameter(new KeywordConstraint(TypeParameterConstraintKind.Struct)),
            "parameter: class" => Parameter(new KeywordConstraint(TypeParameterConstraintKind.Class)),
            "class with only a constructor taking a value" => Constructed(Accessibility.Public, new Parameter("n", Integer)),
            _ => Constructed(Accessibility.Private),
        };
    }

    private UnionType Optional(IMistType inner)
    {
        return new UnionType([inner, fragment.Built.Type("Void")]);
    }

    private static TypeParameter Parameter(TypeParameterConstraint? constraint)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), declaringType: null);
        parameter.ConstraintsList.AddRange(constraint is null ? [] : [constraint]);
        return parameter;
    }

    private static ClassType Constructed(Accessibility accessibility, params Parameter[] parameters)
    {
        var type = HandBuiltModel.Class("Made");
        type.ConstructorsList.Add(new Constructor(type.Name, type, [.. parameters], new MemberModifiers { Accessibility = accessibility }) { DeclaringType = type });
        return type;
    }
}