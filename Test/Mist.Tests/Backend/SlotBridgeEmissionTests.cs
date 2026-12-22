using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// A parameterized associated type slot erases to its bound, so the interface asks for the bound and
// the implementor returns its own nested type: an explicit implementation forwards one to the other,
// and only in return position.
[Trait("Tier", "2")]
public sealed class SlotBridgeEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Qualified = new() { Accessibility = Accessibility.Private };
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(false, "Probe.ITransform<int, string> Probe.IConverter<int>.ConvertToString(int input) => this.ConvertToString(input);")]
    [InlineData(true, "Probe.ITransform<int, string> Probe.IConverter<int>.ConvertToString(int input) => this.ConvertToString(input).GetAwaiter().GetResult();")]
    public void ASlotReturn_IsBridgedAsItsBoundClosedByTheConformedArguments(bool promoted, string expected)
    {
        var (converter, slot) = Converter(declaration: null);
        _ = Member(converter, "ConvertToString", Converted(slot), new Parameter("input", converter.TypeParametersList[0]));
        var (implementor, nested) = Implementor(converter);
        var source = Member(implementor, "ConvertToString", new ConstructedType(nested, [built.Type("String")]), new Parameter("input", built.Type("Int32")));
        if(promoted)
        {
            built.Model.TaskDrops.RecordDrop(source);
        }

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal(expected, bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void AGenericSlotReturn_DeclaresAndForwardsTheSlotsMethodTypeParameters()
    {
        var (converter, slot) = Converter(declaration: null);
        var tag = new TypeParameter("TTag", 0, converter.Scope, converter);
        var output = new TypeParameter("TOut", 1, converter.Scope, converter);
        var contract = Member(converter, "GetConverter", new ConstructedType(slot, [output]));
        contract.TypeParametersList.AddRange([tag, output]);
        tag.DeclaringMethod = contract;
        output.DeclaringMethod = contract;

        var (implementor, nested) = Implementor(converter);
        var key = new TypeParameter("TKey", 0, implementor.Scope, implementor);
        var result = new TypeParameter("TResult", 1, implementor.Scope, implementor);
        var answer = Member(implementor, "GetConverter", new ConstructedType(nested, [result]));
        answer.TypeParametersList.AddRange([key, result]);
        key.DeclaringMethod = answer;
        result.DeclaringMethod = answer;

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal("Probe.ITransform<int, TOut> Probe.IConverter<int>.GetConverter<TTag, TOut>() => this.GetConverter<TTag, TOut>();", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ASlotTypedParameter_IsRefusedAtTheAbstract_AndLeavesNothingToBridge()
    {
        var (converter, slot) = Converter(Declaration());
        _ = Member(converter, "Apply", built.Type("String"),
            new Parameter("seed", converter.TypeParametersList[0]), new Parameter("converter", Converted(slot)));
        var (implementor, nested) = Implementor(converter);
        _ = Member(implementor, "Apply", built.Type("String"),
            new Parameter("seed", built.Type("Int32")), new Parameter("converter", new ConstructedType(nested, [built.Type("String")])));

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Empty(bridge);
        var refusal = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.ParameterizedTypeSlotInParameter.Number, refusal.Number);
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        var range = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal((7, 5), (range.Offset, range.Length));
        Assert.Equal("converter", Assert.IsType<NameValue>(refusal.Arguments[0]).Name);
        Assert.Equal("Apply", Assert.IsType<NameValue>(refusal.Arguments[2]).Name);
        Assert.Contains("'IConverter.Apply'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("slot 'Converted'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, "Probe.ITransform<int, string> Probe.IConverter<int>.Current => this.Current;")]
    [InlineData(false, true, "")]
    [InlineData(true, true, "")]
    public void APropertySlotRead_IsBridgedUnlessTheAnswerAlreadySpellsTheBound(bool settable, bool spellsBound, string expected)
    {
        var (converter, slot) = Converter(declaration: null);
        Property(converter, Converted(slot), settable);
        var (implementor, nested) = Implementor(converter);
        var answer = spellsBound
            ? new ConstructedType(Bound(slot).Definition, [built.Type("Int32"), built.Type("String")])
            : new ConstructedType(nested, [built.Type("String")]);
        Property(implementor, answer, settable);

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal(expected, bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ASettablePropertySlot_IsRefusedAtTheAbstractForItsValue_AndLeavesNothingToBridge()
    {
        var (converter, slot) = Converter(Declaration());
        Property(converter, Converted(slot), settable: true);
        var (implementor, nested) = Implementor(converter);
        Property(implementor, new ConstructedType(nested, [built.Type("String")]), settable: true);

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Empty(bridge);
        var refusal = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.ParameterizedTypeSlotInParameter.Number, refusal.Number);
        Assert.Equal(7, Assert.IsType<SourceRange>(refusal.Location).Offset);
        Assert.Equal("value", Assert.IsType<NameValue>(refusal.Arguments[0]).Name);
        Assert.Equal("Current", Assert.IsType<NameValue>(refusal.Arguments[2]).Name);
    }

    [Theory]
    [InlineData("inherited-abstract")]
    [InlineData("optional")]
    [InlineData("indexer")]
    [InlineData("inherited-answer")]
    [InlineData("qualified")]
    public void EachFormAnErasedSlotIsAnsweredIn_IsBridgedToItsAnswerOnce(string form)
    {
        var (converter, slot) = Converter(declaration: null);
        var (implementor, nested) = Implementor(converter);
        IMistType declared = Converted(slot);
        IMistType answer = new ConstructedType(nested, [built.Type("String")]);
        ConcreteType answering = implementor;
        IMistType? qualifier = null;
        var (erased, method, property) = ("Probe.ITransform<int, string>", "Make", "Current");

        switch(form)
        {
            case "inherited-abstract":
                implementor.BaseAbstractTypes.Clear();
                implementor.BaseAbstractTypes.Add(Deriving(converter));
                break;
            case "optional":
                (declared, answer, erased) = (Optional(declared), Optional(answer), erased + "?");
                break;
            case "inherited-answer":
                answering = HandBuiltModel.Class("Root");
                implementor.BaseType = answering;
                break;
            case "qualified":
                qualifier = Assert.Single(implementor.BaseAbstractTypes);
                (method, property) = ("__Make_IntConverter0", "__Current_IntConverter0");
                break;
        }

        const string contract = "Probe.IConverter<int>";
        var expected = new List<string>();

        if(form == "indexer")
        {
            Index(converter, declared, settable: false, new Parameter("at", converter.TypeParametersList[0]));
            Index(implementor, answer, settable: false, new Parameter("index", built.Type("Int32")));
            expected.Add($"{erased} {contract}.this[int at] => this[at];");
        }
        else
        {
            _ = Member(converter, "Make", declared, new Parameter("seed", converter.TypeParametersList[0]));
            Property(converter, declared, settable: false);
            _ = Member(answering, "Make", answer, qualifier, new Parameter("from", built.Type("Int32")));
            Property(answering, answer, settable: false, qualifier);
            expected.Add($"{erased} {contract}.Make(int seed) => this.{method}(seed);");
            expected.Add($"{erased} {contract}.Current => this.{property};");
        }

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal(expected, bridge.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AQualifiedMember_WritesItsOwnForwarderOnlyWhereItsSlotIsNotErased(bool erased, bool forwards)
    {
        var (converter, slot) = Converter(declaration: null);
        converter.TypeSlotsList.Add(new TypeSlot("Item", 1, converter.Scope, converter));
        var (implementor, nested) = Implementor(converter);
        implementor.NestedTypes.Add(new TypeAlias("Item", "Probe", new Scope(implementor.Scope), implementor, new TypeAliasDeclarationNode()) { AliasedType = built.Type("Boolean") });
        var closing = Assert.Single(implementor.BaseAbstractTypes);
        IMistType declared = erased ? Converted(slot) : built.Type("String");
        IMistType answer = erased ? new ConstructedType(nested, [built.Type("String")]) : built.Type("String");
        _ = Member(converter, "Make", declared);
        Property(converter, declared, settable: false);
        var method = Member(implementor, "Make", answer, closing);
        Property(implementor, answer, settable: false, closing);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        MethodEmitter.Emit(method, emitReadonly: false, writer, diagnostics);
        PropertyEmitter.Emit(Assert.Single(implementor.PropertiesList), emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        var emitted = writer.ToString();
        const string contract = "string Probe.IConverter<int, bool>.";
        Assert.Contains("__Make_IntConverter0()", emitted, StringComparison.Ordinal);
        Assert.Equal(forwards, emitted.Contains(contract + "Make() => this.__Make_IntConverter0();", StringComparison.Ordinal));
        Assert.Equal(forwards, emitted.Contains(contract + "Current { get => this.__Current_IntConverter0; }", StringComparison.Ordinal));
        Assert.Equal(forwards, emitted.Contains("IConverter", StringComparison.Ordinal));
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("optional", false)]
    [InlineData("optional", true)]
    [InlineData("inherited-abstract", false)]
    [InlineData("inherited-abstract", true)]
    [InlineData("indexer", false)]
    [InlineData("indexer", true)]
    [InlineData("indexer-value", false)]
    [InlineData("indexer-value", true)]
    public void AnArgumentTypedByAnErasedSlot_IsRefusedOnlyWhereItsAnswerDoesNotSpellTheBound(string form, bool spellsBound)
    {
        var (converter, slot) = Converter(Declaration());
        var (implementor, nested) = Implementor(converter);
        IMistType declared = Converted(slot);
        IMistType answer = spellsBound
            ? new ConstructedType(Bound(slot).Definition, [built.Type("Int32"), built.Type("String")])
            : new ConstructedType(nested, [built.Type("String")]);
        var (parameter, member) = ("held", "this[]");

        switch(form)
        {
            case "optional":
                member = "Put";
                _ = Member(converter, member, built.Type("String"), new Parameter("held", Optional(declared)));
                _ = Member(implementor, member, built.Type("String"), new Parameter("held", Optional(answer)));
                break;
            case "inherited-abstract":
                member = "Put";
                _ = Member(converter, member, built.Type("String"), new Parameter("held", declared));
                _ = Member(implementor, member, built.Type("String"), new Parameter("held", answer));
                implementor.BaseAbstractTypes.Clear();
                implementor.BaseAbstractTypes.Add(Deriving(converter));
                break;
            case "indexer":
                Index(converter, built.Type("String"), settable: false, new Parameter("held", declared));
                Index(implementor, built.Type("String"), settable: false, new Parameter("held", answer));
                break;
            default:
                parameter = "value";
                Index(converter, declared, settable: true, new Parameter("at", built.Type("Int32")));
                Index(implementor, answer, settable: true, new Parameter("at", built.Type("Int32")));
                break;
        }

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Empty(bridge);
        (DiagnosticNumber, string, string)[] refused = spellsBound ? [] : [(BackendDiagnostics.ParameterizedTypeSlotInParameter.Number, parameter, member)];
        Assert.Equal(refused, diagnostics.Admitted.Select(refusal =>
            (refusal.Number, Assert.IsType<NameValue>(refusal.Arguments[0]).Name, Assert.IsType<NameValue>(refusal.Arguments[2]).Name)));
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "Probe.ITransform<int, string> Probe.IConverter<int>.Make<T>(T? seed) where T : class => this.Make<T>(seed);")]
    public void AGenericAnswer_IsBridgedUnderItsSlotsClassConstraintUnlessItAlreadySpellsTheBound(bool spellsBound, string expected)
    {
        var (converter, slot) = Converter(declaration: null);
        var (implementor, nested) = Implementor(converter);
        IMistType answer = spellsBound
            ? new ConstructedType(Bound(slot).Definition, [built.Type("Int32"), built.Type("String")])
            : new ConstructedType(nested, [built.Type("String")]);

        foreach(var (owner, result) in new (MemberType, IMistType)[] { (converter, Converted(slot)), (implementor, answer) })
        {
            var seed = new TypeParameter("T", 0, owner.Scope, owner);
            seed.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
            var method = Member(owner, "Make", result, new Parameter("seed", Optional(seed)));
            method.TypeParametersList.Add(seed);
            seed.DeclaringMethod = method;
        }

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal(expected, bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    private ConstructedType Deriving(AbstractType converter)
    {
        var derived = new AbstractType("IDerived<>", "Probe", new Scope(null), null, null) { Assembly = Source };
        var input = new TypeParameter("TSeed", 0, derived.Scope, derived);
        derived.TypeParametersList.Add(input);
        derived.BaseAbstractTypes.Add(new ConstructedType(converter, [input]));
        return new ConstructedType(derived, [built.Type("Int32")]);
    }

    private UnionType Optional(IMistType type)
    {
        return new UnionType([type, built.Type("Void")]);
    }

    private static ConstructedType Bound(TypeSlot slot)
    {
        return Assert.IsType<ConstructedType>(Assert.IsType<TypeConstraint>(Assert.Single(slot.ConstraintsList)).ConstraintType);
    }

    private static void Index(MemberType owner, IMistType type, bool settable, Parameter parameter)
    {
        owner.IndexersList.Add(new Indexer(type, [parameter], Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = settable ? new PropertyAccessor { IsAuto = true } : null,
        });
    }

    private static BodyTypeTypeDeclarationNode Declaration()
    {
        return new BodyTypeTypeDeclarationNode
        {
            Span = new Storm.Runtime.SourceSpan(7, 5),
            Origin = new ParsedOrigin(new SourceText("converter.mist", new string(' ', 20))),
        };
    }

    private static void Property(MemberType owner, IMistType type, bool settable, IMistType? closing = null)
    {
        owner.PropertiesList.Add(new Property("Current", type, closing is null ? Public : Qualified)
        {
            ImplementedClosing = closing,
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = settable ? new PropertyAccessor { IsAuto = true } : null,
        });
    }

    private static (AbstractType Converter, TypeSlot Slot) Converter(BodyTypeTypeDeclarationNode? declaration)
    {
        var transform = new AbstractType("ITransform<>", "Probe", new Scope(null), null, null) { Assembly = Source };
        transform.TypeParametersList.Add(new TypeParameter("TIn", 0, transform.Scope, transform));
        transform.TypeParametersList.Add(new TypeParameter("TOut", 1, transform.Scope, transform));

        var converter = new AbstractType("IConverter<>", "Probe", new Scope(null), null, declaration) { Assembly = Source };
        var input = new TypeParameter("TIn", 0, converter.Scope, converter);
        converter.TypeParametersList.Add(input);
        var slot = new TypeSlot("Converted<>", 0, converter.Scope, converter);
        var output = new TypeParameter("TOut", 0, converter.Scope, slot);
        slot.TypeParametersList.Add(output);
        slot.ConstraintsList.Add(new TypeConstraint(new ConstructedType(transform, [input, output])));
        converter.TypeSlotsList.Add(slot);
        return (converter, slot);
    }

    private ConstructedType Converted(TypeSlot slot)
    {
        return new ConstructedType(slot, [built.Type("String")]);
    }

    private (ClassType Implementor, ClassType Nested) Implementor(AbstractType converter)
    {
        var implementor = HandBuiltModel.Class("IntConverter");
        implementor.BaseAbstractTypes.Add(new ConstructedType(converter, [built.Type("Int32")]));
        var nested = new ClassType("Converted<>", "Probe", new Scope(implementor.Scope), implementor, null);
        nested.TypeParametersList.Add(new TypeParameter("TOut", 0, nested.Scope, nested));
        implementor.NestedTypes.Add(nested);
        return (implementor, nested);
    }

    private static Method Member(MemberType owner, string name, IMistType result, params Parameter[] parameters)
    {
        return Member(owner, name, result, closing: null, parameters);
    }

    private static Method Member(MemberType owner, string name, IMistType result, IMistType? closing, params Parameter[] parameters)
    {
        var method = new Method(name, result, [.. parameters], closing is null ? Public : Qualified) { DeclaringType = owner, ImplementedClosing = closing };
        owner.MethodsList.Add(method);
        return method;
    }

    private (string Bridge, DiagnosticBag Diagnostics) Bridge(ClassType implementor)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var any = false;

        using(AsyncPromotion.Enter(built.Model))
        {
            SlotBridgeEmitter.Emit(implementor, writer, diagnostics, ref any);
        }

        return (writer.ToString().Trim(), diagnostics);
    }
}