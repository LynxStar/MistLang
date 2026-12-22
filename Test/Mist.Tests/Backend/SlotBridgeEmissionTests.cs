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

    [Theory]
    [InlineData("declared", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.Again(input);")]
    [InlineData("inherited", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.Again(input);")]
    [InlineData("hidden", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => ((Parent)this).Again(input);")]
    [InlineData("overload", "")]
    [InlineData("absent", "")]
    [InlineData("qualified", "")]
    public void ADefaultedSlotReturn_IsBridgedOnlyToAMemberThatFillsTheSlot(string filler, string expected)
    {
        var (converter, slot) = Converter(declaration: null);
        Defaulted(converter, slot);
        var (implementor, nested) = Implementor(converter);
        var parent = HandBuiltModel.Class("Parent");
        implementor.BaseType = parent;
        var result = new ConstructedType(nested, [built.Type("String")]);

        if(filler is "inherited" or "hidden")
        {
            _ = Member(parent, "Again", result, new Parameter("input", built.Type("Int32")));
        }

        if(filler is "hidden" or "overload")
        {
            _ = Member(implementor, "Again", result, new Parameter("input", built.Type("Int64")));
        }

        if(filler is "declared")
        {
            _ = Member(implementor, "Again", result, new Parameter("input", built.Type("Int32")));
        }

        if(filler is "qualified")
        {
            implementor.MethodsList.Add(new Method("Again", result, [new Parameter("input", built.Type("Int32"))], Public)
            {
                DeclaringType = implementor,
                ImplementedClosing = implementor.BaseAbstractTypes[0],
            });
        }

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal(expected, bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ADefaultedSlot_IsBridgedWhereADerivedClassImplementsItsAbstractAgain()
    {
        var (converter, slot) = Converter(declaration: null);
        Defaulted(converter, slot);
        var (parent, nested) = Implementor(converter);
        var derived = HandBuiltModel.Class("Derived", parent);
        _ = Member(derived, "Again", new ConstructedType(nested, [built.Type("String")]), new Parameter("input", built.Type("Int32")));

        var (bridge, diagnostics) = Bridge(derived, reimplemented: InheritedDefaultConformances.ReimplementedBy(derived).ToList());

        Assert.Equal("Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.Again(input);", bridge);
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
    public void APackTypedSlotReturn_IsBridgedOnceByTheBridgeThatUnpacksIt()
    {
        var (converter, slot) = Converter(declaration: null);
        var pack = new TypeParameter("TArgs", 1, converter.Scope, converter) { PackKind = TypePackKind.Unbracketed };
        converter.TypeParametersList.Add(pack);
        _ = Member(converter, "Convert", Converted(slot), new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true });
        var (implementor, nested) = Implementor(converter);
        var integer = built.Type("Int32");
        implementor.BaseAbstractTypes[0] = new ConstructedType(converter,
            [integer, new LiftedType(built.Type("Type"), new TypePackValue([integer, integer]))]);
        _ = Member(implementor, "Convert", new ConstructedType(nested, [built.Type("String")]), new Parameter("a", integer), new Parameter("b", integer));

        var (bridge, diagnostics) = Bridge(implementor, packs: true);

        Assert.Equal("Probe.ITransform<int, string> Probe.IConverter_2<int, int, int>.Convert((int, int) args) => this.Convert(args.Item1, args.Item2);", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void AGenericSlotReturn_IsForwardedToTheOverloadThatRequiresNoMoreThanItPromises()
    {
        var (converter, slot) = Converter(declaration: null);
        _ = Overload(converter, "T", Converted(slot));
        var (implementor, nested) = Implementor(converter);
        var result = new ConstructedType(nested, [built.Type("String")]);
        var strict = Overload(implementor, "U", result);
        strict.TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        strict.ConstraintOverloadName = "Convert\u02b90";
        Overload(implementor, "V", result).ConstraintOverloadName = "Convert\u02b91";

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal("Probe.ITransform<int, string> Probe.IConverter<int>.Convert<T>(T seed) => this.Convert\u02b91<T>(seed);", bridge);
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
        var bound = Assert.IsType<ConstructedType>(Assert.IsType<TypeConstraint>(Assert.Single(slot.ConstraintsList)).ConstraintType);
        var answer = spellsBound
            ? new ConstructedType(bound.Definition, [built.Type("Int32"), built.Type("String")])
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

    private static BodyTypeTypeDeclarationNode Declaration()
    {
        return new BodyTypeTypeDeclarationNode
        {
            Span = new Storm.Runtime.SourceSpan(7, 5),
            Origin = new ParsedOrigin(new SourceText("converter.mist", new string(' ', 20))),
        };
    }

    private static void Property(MemberType owner, IMistType type, bool settable)
    {
        owner.PropertiesList.Add(new Property("Current", type, Public)
        {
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

    private void Defaulted(AbstractType converter, TypeSlot slot)
    {
        converter.MethodsList.Add(new Method("Again", Converted(slot), [new Parameter("input", converter.TypeParametersList[0])], Public)
        {
            DeclaringType = converter,
            Body = HandBuiltModel.Block(),
        });
    }

    private static Method Member(MemberType owner, string name, IMistType result, params Parameter[] parameters)
    {
        var method = new Method(name, result, [.. parameters], Public) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Method Overload(MemberType owner, string name, IMistType result)
    {
        var parameter = new TypeParameter(name, 0, new Scope(owner.Scope), declaringType: null);
        var method = new Method("Convert", result, [new Parameter("seed", parameter)], Public) { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node() };
        method.TypeParametersList.Add(parameter);
        owner.MethodsList.Add(method);
        return method;
    }

    private (string Bridge, DiagnosticBag Diagnostics) Bridge(ClassType implementor, bool packs = false, IReadOnlyList<IMistType>? reimplemented = null)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var any = false;

        using(AsyncPromotion.Enter(built.Model))
        {
            SlotBridgeEmitter.Emit(implementor, writer, diagnostics, ref any, reimplemented);
            if(packs)
            {
                PackSlotBridgeEmitter.Emit(implementor, writer, diagnostics, ref any);
            }
        }

        return (writer.ToString().Trim(), diagnostics);
    }
}