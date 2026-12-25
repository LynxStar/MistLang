using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// The factory a parameterized constructor constraint appends to a GENERIC closing definition.
public sealed class ConstructorFactoryClosingTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("closed", "Int32", "X", "(X)(object)arg0")]
    [InlineData("open", "X", "X", "arg0")]
    [InlineData("closed", "Int32", "Int32", "arg0")]
    public void AClosedPositionConvertsToTheConstructorsOwnType_AnOpenOneTakesIt(string position, string factory, string declared, string argument)
    {
        var x = new TypeParameter("X", 0, new Scope(null), null);
        var open = new TypeParameter("A", 1, new Scope(null), null);
        IMistType named(string name)
        {
            return name == "X" ? x : built.Type(name);
        }


        var witness = new ConstructorWitness(
            [position == "open" ? open : built.Type("Int32")], [built.Type("Int32")], [named(declared)]);

        Assert.Equal(factory, Assert.Single(witness.Factory).Name);
        Assert.Equal(argument, ConstructorConstraintInterfaces.Arguments(witness));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, "X", "__IConstruct_Probe_dIHeld", "Probe.IHeld arg0")]
    [InlineData(true, false, "X", "__IConstruct_Probe_dIHeld_lint_g", "Probe.IHeld<int> arg0")]
    [InlineData(true, false, "Box<X>", "__IConstruct_Probe_dIHeld_lint_g", "Probe.IHeld<int> arg0")]
    [InlineData(true, true, "X", "__IConstruct_0b", "Probe.IHeld<int> arg0")]
    [InlineData(true, true, "Box<X>", "__IConstruct_0b", "Probe.IHeld<X> arg0")]
    public void AFactoryTakesASlotWithTypeParametersAsTheInterfaceSpellsIt(bool isBoundGeneric, bool isOpen, string declared, string name, string parameters)
    {
        var integer = built.Type("Int32");
        var (_, slot, box, bound) = Slotted(isBoundGeneric);
        var x = new TypeParameter("X", 0, new Scope(null), null);
        IMistType applied = isOpen ? new TypeParameter("Z", 0, new Scope(null), null) : integer;
        IMistType taken = declared == "X" ? x : new ConstructedType(box, [x]);
        IMistType filled = new ConstructedType(box, [integer]);

        var witness = new ConstructorWitness(
            [new ConstructedType(slot, [applied])], [filled], [taken], Bounds: [isBoundGeneric ? new ConstructedType(bound, [integer]) : bound],
            Closing: TypeSubstitution.ForParameters([x], [declared == "X" ? filled : integer]));

        Assert.Equal(name, ConstructorConstraintInterfaces.InterfaceName(witness.Signature));
        Assert.Equal(parameters, ConstructorConstraintInterfaces.Parameters(witness.Factory));
        Assert.Equal($"({TypeNameEmitter.Emit(taken)})(object)arg0", ConstructorConstraintInterfaces.Arguments(witness));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AGenericClosingImplementsTheInterfaceInItsOwnTerms()
    {
        var crate = Generic("Crate", "X");
        var factory = Constrained("Factory", [built.Type("Int32")]);
        Close(factory, Construct(crate, built.Type("Int32")));

        var lines = Emit(crate);

        Assert.Contains("public class Crate<X> : Mist.Emission.CSharp.__IConstruct_int<Crate<X>>", lines);
        Assert.Contains("public static Crate<X> __New(int arg0)", lines);
        Assert.Contains("return new Crate<X>((X)(object)arg0);", lines);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TwoInstantiationsOfAnOpenSignatureShareOneFactory_TwoClosedSignaturesHaveTheirOwn()
    {
        var crate = Generic("Crate", "X");
        var argument = new TypeParameter("A", 1, new Scope(null), null);
        var open = Constrained("Open", [argument], argument);
        Close(open, Construct(crate, built.Type("Int32")), built.Type("Int32"));
        Close(open, Construct(crate, built.Type("String")), built.Type("String"));
        Close(Constrained("Ints", [built.Type("Int32")]), Construct(crate, built.Type("Int32")));
        Close(Constrained("Texts", [built.Type("String")]), Construct(crate, built.Type("String")));

        var lines = Emit(crate);

        _ = Assert.Single(lines, line => line.StartsWith("public class Crate<X>", StringComparison.Ordinal)
            && line.Contains("__IConstruct_0<Crate<X>, X>", StringComparison.Ordinal)
            && line.Split("__IConstruct_0<").Length == 2);
        _ = Assert.Single(lines, line => line == "public static Crate<X> __New(X arg0)");
        _ = Assert.Single(lines, line => line == "public static Crate<X> __New(int arg0)");
        _ = Assert.Single(lines, line => line == "public static Crate<X> __New(string arg0)");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMixedSignatureConvertsOnlyItsClosedPosition()
    {
        var pair = Generic("Pair", "X", "Y");
        var argument = new TypeParameter("A", 1, new Scope(null), null);
        var mixed = Constrained("Mixed", [built.Type("Int32"), argument], argument);
        Close(mixed, Construct(pair, built.Type("Int32"), built.Type("String")), built.Type("String"));

        var lines = Emit(pair);

        Assert.Contains("public class Pair<X, Y> : Mist.Emission.CSharp.__IConstruct_int_1<Pair<X, Y>, Y>", lines);
        Assert.Contains("public static Pair<X, Y> __New(int arg0, Y arg1)", lines);
        Assert.Contains("return new Pair<X, Y>((X)(object)arg0, arg1);", lines);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "(X)(object)arg0")]
    [InlineData(true, "arg0")]
    public void AReadonlyRefOverTheTypesOwnParameterIsLentTheFactorysArgument(bool open, string argument)
    {
        var crate = Lending();
        var integer = built.Type("Int32");
        var sibling = open ? new TypeParameter("A", 1, new Scope(null), null) : null;
        var constrained = Constrained("Factory", [open ? sibling! : integer], sibling);
        var product = Construct(crate, integer);
        Close(constrained, product, open ? integer : null);

        var lines = Emit(crate);
        var factory = Assert.Single(ConstructorWitnesses.Arguments(constrained.TypeParametersList, open ? [product, integer] : [product]));

        Assert.Contains($"return new Crate<X>(new MistGenericReadonlyLoan<X>({argument}));", lines);
        Assert.Equal("(__arg0_0) => new Probe.Crate<int>(new MistGenericReadonlyLoan<int>(__arg0_0))", factory);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARestatedDefaultLendsItsArgumentToAReadonlyRefOverTheBuiltTypesOwnParameter()
    {
        var integer = built.Type("Int32");
        var owner = new AbstractType("IMake<>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var item = new TypeParameter("A", 0, owner.Scope, owner);
        item.ConstraintsList.Add(new ConstructorConstraint([integer]));
        owner.TypeParametersList.Add(item);
        var creation = new NewExpression(HandBuiltModel.Node(), item, [HandBuiltModel.Literal(integer, 7L)], null, [], [integer]);
        owner.MethodsList.Add(new Method("Make", item, [], new MemberModifiers())
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(creation, item)),
        });
        var conformer = new ClassType("Conformer", "Probe", new Scope(null), null, null) { Assembly = Source, Modifiers = DeclarationFragments.Public };
        conformer.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(owner, [Construct(Lending(), integer)]));

        Assert.Contains(Emit(conformer), line => line.StartsWith("return new Probe.Crate<int>(new MistGenericReadonlyLoan<int>(", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARestatedDefaultCastsAValueHeldAsItsSlotsBoundToWhatTheClosedConstructorTakes()
    {
        var integer = built.Type("Int32");
        var (owner, slot, box, _) = Slotted(isBoundGeneric: false);
        var held = new ConstructedType(slot, [integer]);
        var item = new TypeParameter("A", 0, owner.Scope, owner);
        item.ConstraintsList.Add(new ConstructorConstraint([held]));
        owner.TypeParametersList.Add(item);
        var given = new Parameter("given", held);
        var creation = new NewExpression(HandBuiltModel.Node(), item, [new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("given", held))], null, [], [held]);
        owner.MethodsList.Add(new Method("Make", item, [given], new MemberModifiers())
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(creation, item)),
        });
        var conformer = new ClassType("Conformer", "Probe", new Scope(null), null, null) { Assembly = Source, Modifiers = DeclarationFragments.Public };
        conformer.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(owner, [Construct(Generic("Crate", "X"), new ConstructedType(box, [integer]))]));

        Assert.Contains("return new Probe.Crate<Probe.Box<int>>(((Probe.Box<int>)(given)));", Emit(conformer));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "X", false, "new Probe.Crate<Probe.Box<int>>((Probe.Box<int>)__arg0_0)")]
    [InlineData(true, "X", false, "new Probe.Crate<Probe.Box<int>>((Probe.Box<int>)__arg0_0)")]
    [InlineData(true, "Box<X>", false, "new Probe.Crate<int>((Probe.Box<int>)__arg0_0)")]
    [InlineData(false, "X", true, "new Probe.Crate<Probe.Box<int>>(new MistGenericReadonlyLoan<Probe.Box<int>>((Probe.Box<int>)__arg0_0))")]
    public void AFactoryPassedToAGenericCastsAValueHeldAsItsSlotsBoundToWhatTheClosedConstructorTakes(bool isBoundGeneric, string declared, bool isLent, string created)
    {
        var integer = built.Type("Int32");
        var (_, slot, box, _) = Slotted(isBoundGeneric);
        var crate = isLent ? Lending() : Generic("Crate", "X");
        if(declared != "X")
        {
            crate.ConstructorsList[0].ParametersList[0] = new Parameter("x", new ConstructedType(box, [crate.TypeParametersList[0]]));
        }

        var sibling = new TypeParameter("A", 1, new Scope(null), null);
        var constrained = Constrained("Factory", [sibling], sibling);
        var product = Construct(crate, declared == "X" ? new ConstructedType(box, [integer]) : integer);

        var factory = Assert.Single(ConstructorWitnesses.Arguments(constrained.TypeParametersList, [product, new ConstructedType(slot, [integer])]));

        Assert.Equal($"(__arg0_0) => {created}", factory);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("the abstract's parameter", false, false)]
    [InlineData("the abstract's parameter", false, true)]
    [InlineData("the abstract's parameter", true, false)]
    [InlineData("the abstract's parameter", true, true)]
    [InlineData("a plain slot", false, false)]
    [InlineData("a plain slot", false, true)]
    public void ADefaultsFactoryIsClosedOnWhatTheCallsReceiverFillsItsAbstractWith(string second, bool hasTwoClosings, bool isGroup)
    {
        var integer = built.Type("Int32");
        var (owner, slot, box, _) = Slotted(isBoundGeneric: false);
        var key = DeclarationFragments.Parameter(owner, owner.Scope, "K");
        var plain = new TypeSlot("Plain", 1, owner.Scope, owner);
        owner.TypeSlotsList.Add(plain);
        var method = new Method("Make", integer, [], DeclarationFragments.Public) { DeclaringType = owner, Scope = new MethodScope(owner.Scope), Body = HandBuiltModel.Block() };
        DeclarationFragments.Parameter(method, owner.Scope, "U").ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(slot, [integer]), second == "a plain slot" ? plain : key]));
        var made = new ClassType("Made", "Probe", new Scope(null), null, null) { Assembly = Source, Modifiers = DeclarationFragments.Public };
        made.ConstructorsList.Add(new Constructor("Made", made, [new Parameter("held", new ConstructedType(box, [integer])), new Parameter("second", integer)], DeclarationFragments.Public) { DeclaringType = made });
        var conformer = new ClassType("Conformer", "Probe", new Scope(null), null, null) { Assembly = Source, Modifiers = DeclarationFragments.Public };
        var closing = new ConstructedType(owner, [integer]);
        conformer.BaseAbstractTypes.AddRange(hasTwoClosings ? [new ConstructedType(owner, [built.Type("String")]), closing] : [closing]);
        conformer.NestedTypes.Add(new TypeAlias("Plain", "Probe", conformer.Scope, conformer, DeclarationFragments.At<TypeAliasDeclarationNode>()) { AliasedType = integer });
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("made", conformer));
        var selected = hasTwoClosings ? closing : null;

        var arguments = isGroup
            ? RespelledGroups.Arguments(
                new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, new FunctionType([], made)) { TypeArguments = [made], DefaultClosing = selected }, [], "made", conformer)
            : [BodyEmitter.Render(
                new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Make", made, [made]), [], made, method, []) { DefaultClosing = selected }, new DiagnosticBag())];

        Assert.Contains("(__arg0_0, __arg0_1) => new Probe.Made((Probe.Box<int>)__arg0_0, __arg0_1)", Assert.Single(arguments));
    }

    private static (AbstractType Owner, TypeSlot Slot, ClassType Filler, AbstractType Bound) Slotted(bool isBoundGeneric)
    {
        var bound = new AbstractType(isBoundGeneric ? "IHeld<>" : "IHeld", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Assembly = Source, Modifiers = DeclarationFragments.Public };
        var box = Generic("Box", "V");
        var owner = new AbstractType("ISlotted<>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var slot = new TypeSlot("Held<>", 0, owner.Scope, owner);
        var applied = DeclarationFragments.Parameter(slot, owner.Scope, "Y");

        if(isBoundGeneric)
        {
            _ = DeclarationFragments.Parameter(bound, bound.Scope, "T");
        }

        box.BaseAbstractTypes.Add(isBoundGeneric ? new ConstructedType(bound, [box.TypeParametersList[0]]) : bound);
        slot.ConstraintsList.Add(new TypeConstraint(isBoundGeneric ? new ConstructedType(bound, [applied]) : bound));
        owner.TypeSlotsList.Add(slot);
        return (owner, slot, box, bound);
    }

    private static ClassType Lending()
    {
        var crate = Generic("Crate", "X");
        var lent = new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In);
        crate.ConstructorsList.Clear();
        crate.ConstructorsList.Add(new Constructor(crate.Name, crate, [new Parameter("x", crate.TypeParametersList[0], lent)], DeclarationFragments.Public) { DeclaringType = crate });
        return crate;
    }

    private static ClassType Generic(string name, params string[] parameters)
    {
        var type = new ClassType($"{name}<{new string(',', parameters.Length - 1)}>", "Probe", new Scope(null), null, null)
        {
            Assembly = Source,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };

        foreach(var parameter in parameters)
        {
            type.TypeParametersList.Add(new TypeParameter(parameter, type.TypeParametersList.Count, type.Scope, type));
        }

        type.ConstructorsList.Add(new Constructor(
            type.Name, type, [.. type.TypeParametersList.Select(parameter => new Parameter(parameter.Name.ToLowerInvariant(), parameter))],
            new MemberModifiers { Accessibility = Accessibility.Public })
        { DeclaringType = type });
        return type;
    }

    private static ClassType Constrained(string name, IReadOnlyList<IMistType> signature, TypeParameter? sibling = null)
    {
        var type = new ClassType(sibling is null ? $"{name}<>" : $"{name}<,>", "Probe", new Scope(null), null, null) { Assembly = Source };
        var product = new TypeParameter("T", 0, type.Scope, type);
        product.ConstraintsList.Add(new ConstructorConstraint(signature));
        type.TypeParametersList.Add(product);

        if(sibling is not null)
        {
            type.TypeParametersList.Add(sibling);
        }

        return type;
    }

    private ConstructedType Construct(ClassType definition, params IMistType[] arguments)
    {
        return built.Interner.GetOrCreateConstructedType(definition, arguments);
    }

    private void Close(ClassType constrained, IMistType product, IMistType? sibling = null)
    {
        built.Model.ConstructorConstraintClosures.RecordType(constrained, sibling is null ? [product] : [product, sibling], HandBuiltModel.Node());
    }

    private List<string> Emit(ClassType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}