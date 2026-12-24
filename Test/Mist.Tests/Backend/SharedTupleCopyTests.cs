using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SharedTupleCopyTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private readonly HandBuiltModel built = new();
    private readonly CompilationUnit unit = new() { SourcePath = "probe.mist" };
    private readonly ClassType holder = HandBuiltModel.Class("Base<>");

    public SharedTupleCopyTests()
    {
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        Declare(holder);
        holder.FieldsList.Add(new Field("Slot", Optional(holder), default, Public) { DeclaringType = holder });
    }

    [Theory]
    [InlineData("itself")]
    [InlineData("in a tuple")]
    [InlineData("in a list")]
    [InlineData("in a union")]
    [InlineData("in a function")]
    public void ClosingsThatDifferOnlyInTupleElementNamesAreOneCopy(string nested)
    {
        var first = Close(holder, Nest(nested, Pair("a", "b")));
        var second = Close(holder, Nest(nested, Pair("x", "y")));
        var other = Close(holder, built.Type("Int32"));

        using var specialization = Enter();

        Assert.Equal(2, UnionSpecialization.InstancesOf(holder).Count);
        Assert.Equal(TypeNameEmitter.Emit(first), TypeNameEmitter.Emit(second));
        Assert.Equal(TypeNameEmitter.Emit(first), TypeNameEmitter.Emit(Close(holder, Nest(nested, Pair(null, null)))));
        Assert.NotEqual(TypeNameEmitter.Emit(first), TypeNameEmitter.Emit(other));
    }

    [Theory]
    [InlineData(null, "Item1", "{ Item1: 1 }")]
    [InlineData("a", "a", "{ a: 1 }")]
    [InlineData("x", "Item1", "{ Item1: 1 }")]
    public void AnElementIsReadByItsPositionWhereSpellingsShareACopy(string? spelled, string member, string pattern)
    {
        _ = Close(holder, Pair("a", "b"));
        _ = Close(holder, Pair(spelled, "b"));
        var pair = Pair("a", "b");
        var found = new FieldResult(((NamedTupleType)pair).Underlying.PositionalFields[0], null!, []);
        var read = HandBuiltRefinements.Local(pair, "k");
        var one = new ComparisonPattern(HandBuiltModel.Node(), built.Type("Int32"), ComparisonKind.Equal, HandBuiltModel.Literal(built.Type("Int32"), 1L));
        var test = new IsPatternExpression(HandBuiltModel.Node(), read,
            new PropertyPattern(HandBuiltModel.Node(), pair, [new PropertySubpattern(HandBuiltModel.Node(), "a", one, built.Type("Int32"), found)]), built.Type("Boolean"));

        using var specialization = Enter();

        Assert.Equal($"k.{member}", Emitted(new MemberAccessExpression(HandBuiltModel.Node(), read, "a", built.Type("Int32"), member: found)));
        Assert.Contains(pattern, Emitted(test), StringComparison.Ordinal);
    }

    [Fact]
    public void AClosingSpelledOneWayKeepsItsNamesWhenTheProgramIsPlannedAgain()
    {
        var closing = Close(holder, Pair("a", "b"));

        using(Enter())
        {
        }

        using var specialization = Enter();

        Assert.False(UnionSpecialization.SharesTupleSpellings());
        Assert.Same(closing, Assert.Single(UnionSpecialization.InstancesOf(holder)));
    }

    [Theory]
    [InlineData("x", "Probe.IHold___Int32__Int32_.Read() => this.Read();")]
    [InlineData("a", "")]
    public void AMemberNamingItsElementsAnswersTheSlotOfASharedCopy(string spelled, string bridge)
    {
        var contract = new AbstractType("IHold<>", "Probe", new Scope(null), null, null);
        Declare(contract);
        contract.MethodsList.Add(new Method("Read", Optional(contract), [], Public) { DeclaringType = contract });
        var conformer = HandBuiltModel.Class("Pairs");
        conformer.BaseAbstractTypes.Add(Close(contract, Pair("a", "b")));
        conformer.MethodsList.Add(new Method("Read", built.Interner.GetOrCreateUnionType([Pair("a", "b"), built.Type("Void")]), [], Public) { DeclaringType = conformer });
        Register(conformer);
        _ = Close(contract, Pair(spelled, "b"));
        var writer = new CSharpWriter();
        var anyEmitted = false;

        using var specialization = Enter();
        ConstraintSlotBridgeEmitter.Emit(conformer, writer, new DiagnosticBag(), ref anyEmitted);

        Assert.Equal(bridge.Length == 0 ? "" : $"(int, int)? {bridge}", writer.ToString().Trim());
    }

    [Theory]
    [InlineData("x", "(int, int)")]
    [InlineData("a", "(int a, int b)")]
    public void ADefaultRestatedForASharedCopyNamesNoElement(string spelled, string expected)
    {
        var contract = new AbstractType("IHold<>", "Probe", new Scope(null), null, null);
        Declare(contract);
        contract.MethodsList.Add(new Method("Read", Optional(contract), [], Public) { DeclaringType = contract });
        var echo = new Method("Echo", contract.TypeParametersList[0], [], Public) { DeclaringType = contract, Body = HandBuiltModel.Block() };
        var closing = Close(contract, Pair("a", "b"));
        _ = Close(contract, Pair(spelled, "b"));

        var restated = new RestatedDefault(echo, [closing], closing);

        using var specialization = Enter();
        using var copy = TypeNameEmitter.Substituting(DefaultMemberDuplication.Closing(HandBuiltModel.Class("Pairs"), restated));

        Assert.Equal(expected, TypeNameEmitter.Emit(echo.ReturnType));
    }

    [Theory]
    [InlineData("x", "(int, int)")]
    [InlineData("a", "(int a, int b)")]
    public void AnAbstractsParameterIsSpelledAsItsCopyDeclaresIt(string spelled, string expected)
    {
        var contract = new AbstractType("IHold<>", "Probe", new Scope(null), null, null);
        Declare(contract);
        contract.MethodsList.Add(new Method("Read", Optional(contract), [], Public) { DeclaringType = contract });
        var closing = Close(contract, Pair("a", "b"));
        _ = Close(contract, Pair(spelled, "b"));

        using var specialization = Enter();
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing));

        Assert.Equal(expected, TypeNameEmitter.Emit(contract.TypeParametersList[0]));
    }

    [Theory]
    [InlineData("x", "(int, int) Probe.IHold___Int32__Int32_.Size { get => this.Dim; }")]
    [InlineData("a", "(int a, int b) Probe.IHold___Int32_a__Int32_b_.Size { get => this.Dim; }")]
    public void AMappedPropertyIsWrittenAsTheCopyDeclaresIt(string spelled, string expected)
    {
        var contract = new AbstractType("IHold<>", "Probe", new Scope(null), null, null);
        Declare(contract);
        contract.MethodsList.Add(new Method("Read", Optional(contract), [], Public) { DeclaringType = contract });
        contract.PropertiesList.Add(Size("Size", contract.TypeParametersList[0], contract));
        var closing = Close(contract, Pair("a", "b"));
        _ = Close(contract, Pair(spelled, "b"));
        var conformer = HandBuiltModel.Class("Pairs");
        var source = Size("Dim", Pair("a", "b"), conformer);
        conformer.PropertiesList.Add(source);
        conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, closing, "Probe",
            [new PropertyMapping(source, Size("Size", Pair("a", "b"), contract), closing)], [], HandBuiltModel.Node()));
        Register(conformer);
        var writer = new CSharpWriter();
        var anyEmitted = false;

        using var specialization = Enter();
        ConformanceEmitter.Emit(conformer, writer, new DiagnosticBag(), ref anyEmitted);

        Assert.Equal(expected, writer.ToString().Trim());
    }

    private static Property Size(string name, IMistType type, MemberType declaring)
    {
        return new Property(name, type, Public) { DeclaringType = declaring, Getter = new PropertyAccessor() };
    }

    private IDisposable Enter()
    {
        return UnionSpecialization.Enter(built.Model, new DiagnosticBag());
    }

    private void Declare(MemberType generic)
    {
        generic.TypeParametersList.Add(new TypeParameter("T", 0, generic.Scope, generic));
        Register(generic);
    }

    private void Register(MemberType type)
    {
        type.Assembly = built.Model.AddSelfAssembly("Probe");
        unit.Types.Add(type);
        _ = built.Model.RegisterType(type);
    }

    private IMistType Optional(MemberType generic)
    {
        return built.Interner.GetOrCreateUnionType([generic.TypeParametersList[0], built.Type("Void")]);
    }

    private ConstructedType Close(IMistType generic, IMistType argument)
    {
        return built.Interner.GetOrCreateConstructedType(generic, [argument]);
    }

    private IMistType Pair(string? first, string? second)
    {
        var tuple = built.Interner.GetOrCreateTupleType([built.Type("Int32"), built.Type("Int32")]);
        return first is null && second is null ? tuple : new NamedTupleType(tuple, [first, second]);
    }

    private IMistType Nest(string shape, IMistType pair)
    {
        return shape switch
        {
            "in a tuple" => built.Interner.GetOrCreateTupleType([pair, built.Type("Int32")]),
            "in a list" => Close(built.Type("List<>"), pair),
            "in a union" => built.Interner.GetOrCreateUnionType([pair, built.Type("String")]),
            "in a function" => built.Interner.GetOrCreateFunctionType([pair], built.Type("Int32")),
            _ => pair,
        };
    }

    private static string Emitted(Expression expression)
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
        return writer.ToString();
    }
}