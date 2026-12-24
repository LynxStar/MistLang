using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleNameBridgeEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();
    private readonly AbstractType contract = new("IPair", "Probe", new Scope(null), null, null) { Assembly = new("Probe", MistAssemblyKind.Self) };
    private readonly ClassType conformer = HandBuiltModel.Class("Pair");

    public TupleNameBridgeEmissionTests()
    {
        conformer.BaseAbstractTypes.Add(contract);
    }

    [Theory]
    [InlineData("x", "y", "(int a, int b) Probe.IPair.Read() => this.Read();")]
    [InlineData("a", null, "(int a, int b) Probe.IPair.Read() => this.Read();")]
    [InlineData("a", "b", "")]
    [InlineData(null, null, "")]
    public void AMethodNamingAReturnedTuplesElementsOtherwise_IsReachedThroughTheSlotsNames(string? first, string? second, string expected)
    {
        Method(contract, Tuple("a", "b"));
        Method(conformer, Tuple(first, second));

        Assert.Equal(expected, Methods());
    }

    [Fact]
    public void AMethodNamingAParametersElementsOtherwise_IsHandedTheSlotsArgument()
    {
        Method(contract, built.Type("Int32"), Tuple("a", "b"));
        Method(conformer, built.Type("Int32"), Tuple("x", "y"));

        Assert.Equal("int Probe.IPair.Read((int a, int b) pair) => this.Read(pair);", Methods());
    }

    [Theory]
    [InlineData(true, "(int a, int b) Probe.IPair.Read() => this.Read();")]
    [InlineData(false, "")]
    public void AnInterfaceListedAgainForCSharp_IsBridgedOnlyToTheClasssOwnMember(bool declares, string expected)
    {
        var parent = HandBuiltModel.Class("Beside");
        parent.BaseAbstractTypes.Add(contract);
        conformer.BaseAbstractTypes.Clear();
        conformer.BaseType = parent;
        Method(contract, Tuple("a", "b"));
        Method(declares ? conformer : parent, Tuple("x", "y"));

        Assert.Equal(expected, Methods(contract));
    }

    [Theory]
    [InlineData("x", true, "(int a, int b) Probe.IPair.Both { get => this.Both; set => this.Both = value; }")]
    [InlineData("x", false, "(int a, int b) Probe.IPair.Both { get => this.Both; }")]
    [InlineData("a", true, "")]
    public void APropertyNamingItsTuplesElementsOtherwise_IsBridgedByTheAccessorsTheSlotDeclares(string first, bool sets, string expected)
    {
        contract.PropertiesList.Add(Property(contract, Tuple("a", "b"), sets));
        conformer.PropertiesList.Add(Property(conformer, Tuple(first, "b"), sets: true));

        Assert.Equal(expected, Members());
    }

    [Fact]
    public void AnIndexerNamingItsTuplesElementsOtherwise_IsBridgedWithTheSlotsParameters()
    {
        contract.IndexersList.Add(Indexer(contract, Tuple("a", "b"), "at"));
        conformer.IndexersList.Add(Indexer(conformer, Tuple("x", "y"), "index"));

        Assert.Equal("(int a, int b) Probe.IPair.this[int at] { get => this[at]; }", Members());
    }

    [Fact]
    public void AnOverloadBesideAMappedOneIsStillBridged()
    {
        Method(contract, Tuple("a", "b"));
        Method(contract, Tuple("a", "b"), built.Type("Int32"));
        Method(conformer, Tuple("x", "y"));
        Method(conformer, Tuple("x", "y"), built.Type("Int32"));
        conformer.BaseAbstractTypes.Clear();
        conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, contract, "Probe",
            [new MethodMapping(conformer.MethodsList[0], contract.MethodsList[0], contract)], [], HandBuiltModel.Node(40)));

        Assert.Equal("(int a, int b) Probe.IPair.Read(int pair) => this.Read(pair);", Methods());
    }

    [Fact]
    public void AnOverloadOfAsManyParametersAsAMappedOneIsStillBridged()
    {
        Method(contract, Tuple("a", "b"), built.Type("Int32"));
        Method(contract, Tuple("a", "b"), built.Type("String"));
        Method(conformer, Tuple("x", "y"), built.Type("Int32"));
        Method(conformer, Tuple("x", "y"), built.Type("String"));
        conformer.BaseAbstractTypes.Clear();
        Map(conformer, new MethodMapping(conformer.MethodsList[0], contract.MethodsList[0], contract));

        Assert.Equal("(int a, int b) Probe.IPair.Read(string pair) => this.Read(pair);", Methods());
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "(int a, int b) Probe.IPair.Read() => this.Read();")]
    public void AMethodMappedByABaseClassIsBridgedOnlyToTheConformersOwnMember(bool declares, string expected)
    {
        var parent = HandBuiltModel.Class("Beside");
        conformer.BaseType = parent;
        Method(contract, Tuple("a", "b"));
        Method(parent, Tuple("x", "y"));
        var swapped = new Method("Swapped", Tuple("u", "v"), [], Public) { DeclaringType = parent };
        parent.MethodsList.Add(swapped);
        Map(parent, new MethodMapping(swapped, contract.MethodsList[0], contract));
        if(declares)
        {
            Method(conformer, Tuple("x", "y"));
        }

        Assert.Equal(expected, Methods());
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "(int a, int b) Probe.IPair.Both { get => this.Both; }")]
    public void APropertyMappedByABaseClassIsBridgedOnlyToTheConformersOwnMember(bool declares, string expected)
    {
        var parent = HandBuiltModel.Class("Beside");
        conformer.BaseType = parent;
        var slot = Property(contract, Tuple("a", "b"), sets: false);
        contract.PropertiesList.Add(slot);
        parent.PropertiesList.Add(Property(parent, Tuple("x", "y"), sets: false));
        Map(parent, new PropertyMapping(new Property("Kept", Tuple("u", "v"), Public) { DeclaringType = parent }, slot, contract));
        if(declares)
        {
            conformer.PropertiesList.Add(Property(conformer, Tuple("x", "y"), sets: false));
        }

        Assert.Equal(expected, Members());
    }

    [Fact]
    public void AMappedPropertyLeavesNothingToBridge()
    {
        var slot = Property(contract, Tuple("a", "b"), sets: false);
        var answer = Property(conformer, Tuple("x", "y"), sets: false);
        contract.PropertiesList.Add(slot);
        conformer.PropertiesList.Add(answer);
        conformer.BaseAbstractTypes.Clear();
        conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, contract, "Probe", [new PropertyMapping(answer, slot, contract)], [], HandBuiltModel.Node(40)));

        Assert.Equal("", Members());
    }

    [Fact]
    public void AQualifiedPropertyTakesTheTypeItsSlotSpells()
    {
        contract.PropertiesList.Add(Property(contract, Tuple("a", "b"), sets: false));

        Assert.Equal("(int a, int b)", TupleNameBridgeEmitter.QualifiedType(Property(conformer, Tuple("x", "y"), sets: false), contract));
        Assert.Null(TupleNameBridgeEmitter.QualifiedType(Property(conformer, Tuple("a", "b"), sets: false), contract));
    }

    private void Map(ClassType type, MemberMapping mapping)
    {
        type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Probe", [mapping], [], HandBuiltModel.Node(40)));
    }

    private string Methods(params IMistType[] reimplemented)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        ConstraintSlotBridgeEmitter.Emit(conformer, writer, new DiagnosticBag(), ref anyEmitted, reimplemented: reimplemented);
        return writer.ToString().Trim();
    }

    private string Members()
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        TupleNameBridgeEmitter.Emit(conformer, writer, new DiagnosticBag(), ref anyEmitted);
        return writer.ToString().Trim();
    }

    private IMistType Tuple(string? first, string? second)
    {
        var tuple = built.Interner.GetOrCreateTupleType([built.Type("Int32"), built.Type("Int32")]);
        return first is null && second is null ? tuple : new NamedTupleType(tuple, [first, second]);
    }

    private static void Method(MemberType owner, IMistType returns, params IMistType[] parameters)
    {
        owner.MethodsList.Add(new Method("Read", returns, [.. parameters.Select(type => new Parameter("pair", type))], Public) { DeclaringType = owner });
    }

    private static Property Property(MemberType owner, IMistType type, bool sets)
    {
        return new Property("Both", type, Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = sets ? new PropertyAccessor { IsAuto = true } : null,
        };
    }

    private Indexer Indexer(MemberType owner, IMistType type, string parameter)
    {
        return new Indexer(type, [new Parameter(parameter, built.Type("Int32"))], Public) { DeclaringType = owner, Getter = new PropertyAccessor() };
    }
}