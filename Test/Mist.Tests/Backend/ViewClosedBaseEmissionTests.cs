using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A base or abstract closed over a view, a <c>Bag</c> of <c>unknown</c>, which C# spells <c>dynamic</c> as a value and as a <c>Bag</c> of <c>object</c> in an interface.
/// </summary>
[Trait("Tier", "2")]
public sealed class ViewClosedBaseEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();
    private readonly ClassType bag = HandBuiltModel.Class("Bag<>");
    private readonly ClassType parent = HandBuiltModel.Class("Base<>");
    private readonly AbstractType contract = new("ISlot<>", "Probe", new Scope(null), null, null);

    public ViewClosedBaseEmissionTests()
    {
        foreach(var type in new MemberType[] { bag, parent, contract })
        {
            type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        }
    }

    [Theory]
    [InlineData(MistAssemblyKind.Ambient, true, false, "int Probe.ISlot<Probe.Bag<object>>.Take(Probe.Bag<object> k) => this.Take((object)k);")]
    [InlineData(MistAssemblyKind.Ambient, false, false, "")]
    [InlineData(MistAssemblyKind.Self, true, false, "")]
    [InlineData(MistAssemblyKind.Self, true, true, "int Probe.ISlot<Probe.Bag<object>>.Take(Probe.Bag<object> k) => this.Take((object)k);")]
    [InlineData(MistAssemblyKind.Self, false, true, "")]
    public void AMethodTakingAViewAnswersAnInterfaceNoCopyIsMadeOfAndADefaultItWouldLoseTo(MistAssemblyKind declaredIn, bool unknown, bool hasBody, string expected)
    {
        contract.Assembly = new("Contracts", declaredIn);
        contract.MethodsList.Add(Take(contract, hasBody));
        parent.MethodsList.Add(Take(parent, hasBody: true));
        var writer = new CSharpWriter();
        var any = false;

        ConstraintSlotBridgeEmitter.Emit(Conformer(unknown), writer, new DiagnosticBag(), ref any);

        Assert.Equal(expected, writer.ToString().Trim());
    }

    [Theory]
    [InlineData("returned")]
    [InlineData("lent")]
    [InlineData("tuple")]
    public void ADefaultIsKeptWhereItsForwarderCouldNotConvertTheView(string position)
    {
        contract.Assembly = new("Contracts", MistAssemblyKind.Self);
        foreach(var type in new MemberType[] { contract, parent })
        {
            var element = type.TypeParametersList[0];
            var taken = position switch
            {
                "lent" => new Parameter("a", element, new ParameterModifier(true, true, default, ByRefDirection.Ref)),
                "tuple" => new Parameter("a", new TupleType([element, built.Type("Int32")])),
                _ => new Parameter("a", element),
            };
            type.MethodsList.Add(new Method("Give", position == "returned" ? element : built.Type("Int32"), [taken], Public) { DeclaringType = type, Body = HandBuiltModel.Block() });
        }

        var writer = new CSharpWriter();
        var any = false;

        ConstraintSlotBridgeEmitter.Emit(Conformer(unknown: true), writer, new DiagnosticBag(), ref any);

        Assert.Equal("", writer.ToString());
    }

    [Theory]
    [InlineData(MistAssemblyKind.Ambient, true, true)]
    [InlineData(MistAssemblyKind.Ambient, false, false)]
    [InlineData(MistAssemblyKind.Self, true, false)]
    public void APropertyAndAnIndexerOfAViewAnswerAnInterfaceNoCopyIsMadeOf(MistAssemblyKind declaredIn, bool unknown, bool bridged)
    {
        contract.Assembly = new("Contracts", declaredIn);
        foreach(var type in new MemberType[] { contract, parent })
        {
            type.PropertiesList.Add(new Property("Held", type.TypeParametersList[0], Public) { DeclaringType = type, Getter = new PropertyAccessor { IsAuto = true } });
            type.IndexersList.Add(new Indexer(type.TypeParametersList[0], [new Parameter("at", built.Type("Int32"))], Public)
            {
                DeclaringType = type,
                Getter = new PropertyAccessor { IsAuto = true },
            });
        }

        var writer = new CSharpWriter();
        var any = false;

        TupleNameBridgeEmitter.Emit(Conformer(unknown), writer, new DiagnosticBag(), ref any);

        string[] expected = bridged
            ? [
                "Probe.Bag<object> Probe.ISlot<Probe.Bag<object>>.Held { get => this.Held; }",
                "Probe.Bag<object> Probe.ISlot<Probe.Bag<object>>.this[int at] { get => this[at]; }",
            ]
            : [];
        Assert.Equal(expected, writer.ToString().Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }

    [Theory]
    [InlineData(true, "Probe.Bag<object>?")]
    [InlineData(false, "dynamic?")]
    public void AnOptionalParameterOfAnInterfacesSlotIsSpelledWithTheInterfacesClosing(bool inSlot, string expected)
    {
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(contract.TypeParametersList[0], View()), abstractSignature: inSlot);

        Assert.Equal(expected, ParameterEmitter.SpelledType(new Parameter("other", contract.TypeParametersList[0]), slotDeclaresNullable: true));
    }

    [Fact]
    public void TheEnumeratorASequenceOfViewsOwesIsSpelledWithTheInterfacesClosing()
    {
        var sequence = new AbstractType("IEnumerable<>", "Standard", new Scope(null), null, null);
        sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
        parent.BaseAbstractTypes.Add(new ConstructedType(sequence, [View()]));
        var writer = new CSharpWriter();
        var any = false;

        IteratorBoilerplateEmitter.Emit(parent, [], writer, ref any);

        Assert.Contains("IEnumerable<Probe.Bag<object>>.GetEnumerator()", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("dynamic", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("array", "int Probe.ISlot<Probe.Bag<object>>.Take(Probe.Bag<object>[] k) => this.Take((dynamic[])k);")]
    [InlineData("tuple", "int Probe.ISlot<Probe.Bag<object>>.Take((Probe.Bag<object>, int) k) => this.Take(((dynamic, int))k);")]
    public void AForwardedArrayOrTupleOfAViewIsCastSoNoGenericOverloadTakesItFirst(string position, string expected)
    {
        contract.Assembly = new("Contracts", MistAssemblyKind.Ambient);
        foreach(var type in new MemberType[] { contract, parent })
        {
            type.MethodsList.Add(new Method("Take", built.Type("Int32"), [new Parameter("k", Holding(position, type.TypeParametersList[0]))], Public) { DeclaringType = type, Body = type is AbstractType ? null : HandBuiltModel.Block() });
        }

        var writer = new CSharpWriter();
        var any = false;

        ConstraintSlotBridgeEmitter.Emit(Conformer(unknown: true), writer, new DiagnosticBag(), ref any);

        Assert.Equal(expected, writer.ToString().Trim());
    }

    [Theory]
    [InlineData("view", "Probe.Root<dynamic>", "value.Kept", "Probe.Root<Probe.Bag<object>>", "value.Kept")]
    [InlineData("array", "Probe.Root<dynamic[]>", "value.Kept", "Probe.Root<Probe.Bag<object>[]>", "(Probe.Bag<object>[])(object)value.Kept!")]
    [InlineData("tuple", "Probe.Root<(dynamic, int)>", "value.Kept", "Probe.Root<(Probe.Bag<object>, int)>", "(value.Kept.Item1, value.Kept.Item2)")]
    [InlineData("known", "Probe.Root<int>", "value.Kept")]
    public void AStructConvertsToEachNameItsBaseIsSpelledWithAndNeverToDynamic(string closing, params string[] conversions)
    {
        var root = HandBuiltModel.Struct("Root<>");
        root.TypeParametersList.Add(new TypeParameter("T", 0, root.Scope, root));
        root.FieldsList.Add(new Field("Kept", root.TypeParametersList[0], default, Public) { DeclaringType = root });
        var low = HandBuiltModel.Struct("Low");
        low.BaseType = new ConstructedType(root, [closing == "known" ? built.Type("Int32") : Holding(closing, View())]);
        var writer = new CSharpWriter();

        StructConversionEmitter.Emit(low, Assert.Single(StructFlattener.CollectAncestors(low)), writer, new DiagnosticBag());

        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();
        var marker = closing == "view" ? $"default({StructAncestorFactory.MarkerType})" : "default";
        Assert.Equal(conversions.Chunk(2).Select(each => $"public static implicit operator {each[0]}(Low value)"), lines.Where(line => line.StartsWith("public", StringComparison.Ordinal)));
        Assert.Equal(conversions.Chunk(2).Select(each => $"({each[1]}, {marker});"),
            lines.Where(line => line.StartsWith("return", StringComparison.Ordinal)).Select(line => line[(line.IndexOf("__FromParts", StringComparison.Ordinal) + "__FromParts".Length)..]));
    }

    private IMistType Holding(string position, IMistType element)
    {
        return position switch
        {
            "array" => new ConstructedType(built.Type("Array<,>"), [element, new UnknownValueType(built.Type("Int32"))]),
            "tuple" => new TupleType([element, built.Type("Int32")]),
            _ => element,
        };
    }

    private Method Take(MemberType owner, bool hasBody)
    {
        return new Method("Take", built.Type("Int32"), [new Parameter("k", owner.TypeParametersList[0])], Public) { DeclaringType = owner, Body = hasBody ? HandBuiltModel.Block() : null };
    }

    private ConstructedType View()
    {
        return new ConstructedType(bag, [UnknownType.Instance]);
    }

    private ClassType Conformer(bool unknown)
    {
        var closing = unknown ? View() : (IMistType)built.Type("Int32");
        var conformer = HandBuiltModel.Class("Pair", new ConstructedType(parent, [closing]));
        conformer.BaseAbstractTypes.Add(new ConstructedType(contract, [closing]));
        return conformer;
    }
}