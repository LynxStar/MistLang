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
/// A base or abstract closed over <c>Bag&lt;unknown&gt;</c>, which C# spells <c>dynamic</c> as a value and <c>Bag&lt;object&gt;</c> in an interface.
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
    [InlineData(MistAssemblyKind.Ambient, true, false, "int Probe.ISlot<Probe.Bag<object>>.Take(Probe.Bag<object> k) => this.Take(k);")]
    [InlineData(MistAssemblyKind.Ambient, false, false, "")]
    [InlineData(MistAssemblyKind.Self, true, false, "")]
    [InlineData(MistAssemblyKind.Self, true, true, "int Probe.ISlot<Probe.Bag<object>>.Take(Probe.Bag<object> k) => this.Take(k);")]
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
    [InlineData(true, "Probe.Root<dynamic>", "Probe.Root<Probe.Bag<object>>")]
    [InlineData(false, "Probe.Root<int>")]
    public void AStructConvertsToEachNameItsBaseIsSpelledWithAndNeverToDynamic(bool unknown, params string[] targets)
    {
        var root = HandBuiltModel.Struct("Root<>");
        root.TypeParametersList.Add(new TypeParameter("T", 0, root.Scope, root));
        root.FieldsList.Add(new Field("Kept", root.TypeParametersList[0], default, Public) { DeclaringType = root });
        var low = HandBuiltModel.Struct("Low");
        var closed = new ConstructedType(root, [unknown ? View() : built.Type("Int32")]);
        low.BaseType = closed;
        var writer = new CSharpWriter();

        StructConversionEmitter.Emit(low, Assert.Single(StructFlattener.CollectAncestors(low)), writer, new DiagnosticBag());

        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();
        Assert.Equal(targets.Select(target => $"public static implicit operator {target}(Low value)"), lines.Where(line => line.StartsWith("public", StringComparison.Ordinal)));
        Assert.All(lines.Where(line => line.StartsWith("return", StringComparison.Ordinal)),
            line => Assert.EndsWith(unknown ? $"(value.Kept, default({StructAncestorFactory.MarkerType}));" : "(value.Kept, default);", line, StringComparison.Ordinal));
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