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
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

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

    [Theory]
    [InlineData("declared", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.Again(input);")]
    [InlineData("inherited", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.Again(input);")]
    [InlineData("hidden", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => ((Parent)this).Again(input);")]
    [InlineData("overload", "")]
    [InlineData("absent", "")]
    [InlineData("qualified", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.__Again_IntConverter0(input);")]
    public void ADefaultedSlotReturn_IsBridgedOnlyToAMemberThatFillsTheSlot(string filler, string expected)
    {
        var (converter, slot) = Converter(declaration: null);
        Defaulted(converter, "Again", Converted(slot), new Parameter("input", converter.TypeParametersList[0]));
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
    public void AnOptionalDefaultedSlotReturn_IsBridgedOnceToTheMemberThatFillsTheSlot()
    {
        var (converter, slot) = Converter(declaration: null);
        Defaulted(converter, "Again", Optional(Converted(slot)), new Parameter("input", converter.TypeParametersList[0]));
        var (implementor, nested) = Implementor(converter);
        _ = Member(implementor, "Again", Optional(new ConstructedType(nested, [built.Type("String")])), new Parameter("input", built.Type("Int32")));

        var (bridge, diagnostics) = Bridge(implementor, everyEmitter: true);

        Assert.Equal("Probe.ITransform<int, string>? Probe.IConverter<int>.Again(int input) => this.Again(input);", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("filler", true, "", true)]
    [InlineData("filler", false, "", true)]
    [InlineData("bound", true, "Probe.ITransform<int, string> Probe.IConverter<int>.Again(Probe.ITransform<int, string> held) => this.Again(held);", false)]
    [InlineData("bound", false, "", false)]
    [InlineData("overload", true, "", false)]
    [InlineData("overload", false, "", false)]
    public void ADefaultedSlotWithAnErasedParameter_IsRefusedWhereTheMemberThatFillsItNarrowsTheArgument(
        string taken, bool returnsSlot, string expected, bool refused)
    {
        var (converter, slot) = Converter(declaration: null);
        IMistType text = built.Type("String");
        Defaulted(converter, "Again", returnsSlot ? Converted(slot) : text, new Parameter("held", Converted(slot)));
        var (implementor, nested) = Implementor(converter);
        IMistType filler = new ConstructedType(nested, [text]);
        if(taken == "bound")
        {
            implementor.NestedTypes.Clear();
            filler = Spelling(slot);
            var alias = new TypeAlias("Converted<>", "Probe", implementor.Scope, implementor, null!) { AliasedType = filler };
            alias.TypeParametersList.Add(new TypeParameter("W", 0, implementor.Scope, implementor));
            implementor.NestedTypes.Add(alias);
        }

        implementor.MethodsList.Add(new Method("Again", returnsSlot ? filler : text, [new Parameter("held", taken == "overload" ? text : filler)], Public)
        {
            DeclaringType = implementor,
            DeclarationNode = HandBuiltModel.Node(),
        });

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal(expected, bridge);
        Assert.Equal(refused ? [(BackendDiagnostics.ParameterizedTypeSlotInParameter.Number, "held", "Again")] : [], diagnostics.Admitted.Select(refusal =>
            (refusal.Number, Assert.IsType<NameValue>(refusal.Arguments[0]).Name, Assert.IsType<NameValue>(refusal.Arguments[2]).Name)));
    }

    [Theory]
    [InlineData("another type", false)]
    [InlineData("another type", true)]
    [InlineData("another closing", false)]
    [InlineData("another closing", true)]
    [InlineData("optional", false)]
    [InlineData("optional", true)]
    public void ADefaultedSlotReturn_IsNotBridgedToAMemberWhoseReturnTypeDiffers(string returned, bool inherited)
    {
        var (converter, slot) = Converter(declaration: null);
        Defaulted(converter, "Again", Converted(slot), new Parameter("input", converter.TypeParametersList[0]));
        var (implementor, nested) = Implementor(converter);
        var parent = HandBuiltModel.Class("Parent");
        implementor.BaseType = parent;
        IMistType result = returned switch
        {
            "another type" => built.Type("String"),
            "another closing" => new ConstructedType(nested, [built.Type("Int32")]),
            _ => Optional(new ConstructedType(nested, [built.Type("String")])),
        };
        _ = Member(inherited ? parent : implementor, "Again", result, new Parameter("input", built.Type("Int32")));

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal("", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("String", "Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.Again(input);")]
    [InlineData("Int32", "")]
    public void ADefaultedSlotReturn_IsClosedThroughAnAliasThatFillsTheSlot(string closing, string expected)
    {
        var (converter, slot) = Converter(declaration: null);
        Defaulted(converter, "Again", Converted(slot), new Parameter("input", converter.TypeParametersList[0]));
        var (implementor, _) = Implementor(converter);
        implementor.NestedTypes.Clear();
        var crate = new ClassType("Crate<>", "Probe", new Scope(null), null, null) { Assembly = Source };
        crate.TypeParametersList.Add(new TypeParameter("V", 0, crate.Scope, crate));
        var alias = new TypeAlias("Converted<>", "Probe", implementor.Scope, implementor, null!);
        alias.TypeParametersList.Add(new TypeParameter("W", 0, implementor.Scope, implementor));
        alias.AliasedType = new ConstructedType(crate, [alias.TypeParametersList[0]]);
        implementor.NestedTypes.Add(alias);
        _ = Member(implementor, "Again", new ConstructedType(crate, [built.Type(closing)]), new Parameter("input", built.Type("Int32")));

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal(expected, bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ADefaultedSlotReturn_NamedThroughAConstrainedParameter_IsBridgedAsTheBoundTheInterfaceDeclares()
    {
        var (converter, slot) = Converter(declaration: null);
        var (receiver, nested) = Implementor(converter);
        var user = new AbstractType("IUse<>", "Probe", new Scope(null), null, null) { Assembly = Source };
        var used = new TypeParameter("T", 0, user.Scope, user);
        var closing = new ConstructedType(converter, [built.Type("Int32")]);
        used.ConstraintsList.Add(new TypeConstraint(closing));
        user.TypeParametersList.Add(used);
        Defaulted(user, "Again", new AssociatedType(used, slot, closing, [built.Type("String")]));
        var implementor = HandBuiltModel.Class("User");
        implementor.BaseAbstractTypes.Add(new ConstructedType(user, [receiver]));
        _ = Member(implementor, "Again", new ConstructedType(nested, [built.Type("String")]));

        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal("Probe.ITransform<int, string> Probe.IUse<IntConverter>.Again() => this.Again();", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ADefaultedSlot_IsBridgedWhereADerivedClassImplementsItsAbstractAgain()
    {
        var (converter, slot) = Converter(declaration: null);
        Defaulted(converter, "Again", Converted(slot), new Parameter("input", converter.TypeParametersList[0]));
        var (parent, nested) = Implementor(converter);
        var derived = HandBuiltModel.Class("Derived", parent);
        _ = Member(derived, "Again", new ConstructedType(nested, [built.Type("String")]), new Parameter("input", built.Type("Int32")));

        var (bridge, diagnostics) = Bridge(derived, reimplemented: InheritedDefaultConformances.ReimplementedBy(derived).ToList());

        Assert.Equal("Probe.ITransform<int, string> Probe.IConverter<int>.Again(int input) => this.Again(input);", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ASlotReturnAStructsBaseAnswers_IsBridgedOnTheDerivedStruct()
    {
        var (converter, slot) = Converter(declaration: null);
        _ = Member(converter, "ConvertToString", Converted(slot), new Parameter("input", converter.TypeParametersList[0]));
        var root = HandBuiltModel.Struct("IntConverter");
        root.BaseAbstractTypes.Add(new ConstructedType(converter, [built.Type("Int32")]));
        var nested = Nested(root);
        _ = Member(root, "ConvertToString", new ConstructedType(nested, [built.Type("String")]), new Parameter("input", built.Type("Int32")));
        var leaf = HandBuiltModel.Struct("TaggedConverter");
        leaf.BaseType = root;

        var (bridge, diagnostics) = Bridge(leaf);

        Assert.Equal("Probe.ITransform<int, string> Probe.IConverter<int>.ConvertToString(int input) => this.ConvertToString(input);", bridge);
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
        var answer = spellsBound
            ? Spelling(slot)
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
    [InlineData("qualified-over-default", false)]
    [InlineData("qualified-over-default", true)]
    public void AnArgumentTypedByAnErasedSlot_IsRefusedOnlyWhereItsAnswerDoesNotSpellTheBound(string form, bool spellsBound)
    {
        var (converter, slot) = Converter(Declaration());
        var (implementor, nested) = Implementor(converter);
        IMistType declared = Converted(slot);
        IMistType answer = spellsBound
            ? Spelling(slot)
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
            case "qualified-over-default":
                member = "Put";
                Defaulted(converter, member, built.Type("String"), new Parameter("held", declared));
                _ = Member(implementor, member, built.Type("String"), Assert.Single(implementor.BaseAbstractTypes), new Parameter("held", answer));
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
            ? Spelling(slot)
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

    [Theory]
    [InlineData("promoted", "this.Make(seed).GetAwaiter().GetResult()")]
    [InlineData("fewer-constraints", "this.Make<T>(seed)")]
    [InlineData("constraint-overload", "this.Make\u02B91<T>(seed)")]
    [InlineData("qualified", "this.__Make_IntConverter0(seed)")]
    public void ADefaultedOptionalSlot_IsBridgedOnceToAnAnswerCSharpDoesNotMatch(string form, string call)
    {
        var (converter, slot) = Converter(declaration: null);
        var (implementor, nested) = Implementor(converter);
        var declared = Optional(Converted(slot));
        IMistType answer = Optional(form == "constraint-overload" ? Spelling(slot) : new ConstructedType(nested, [built.Type("String")]));

        if(form is "promoted" or "qualified")
        {
            Defaulted(converter, "Make", declared, new Parameter("seed", built.Type("Int32")));
            built.Model.TaskDrops.RecordDrop(Member(implementor, "Make", answer, new Parameter("seed", built.Type("Int32"))));

            if(form == "qualified")
            {
                _ = Member(implementor, "Make", answer, Assert.Single(implementor.BaseAbstractTypes), new Parameter("seed", built.Type("Int32")));
            }
        }
        else
        {
            _ = Generic(converter, declared, TypeParameterConstraintKind.Class, HandBuiltModel.Block());

            if(form == "constraint-overload")
            {
                Overloads(implementor, answer, TypeParameterConstraintKind.Struct, TypeParameterConstraintKind.Class);
                implementor.MethodsList.Reverse();
            }
            else
            {
                _ = Generic(implementor, answer, constraint: null);
            }
        }

        var (bridge, diagnostics) = Bridge(implementor, everyEmitter: true);

        var generic = form is "fewer-constraints" or "constraint-overload";
        Assert.Equal($"Probe.ITransform<int, string>? Probe.IConverter<int>.Make{(generic ? "<T>(T seed)" : "(int seed)")} => {call};", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnswerAmongConstraintOverloads_IsTheOneItsSlotsConstraintSelects(bool optional)
    {
        var (converter, slot) = Converter(declaration: null);
        var (implementor, nested) = Implementor(converter);
        IMistType answer = new ConstructedType(nested, [built.Type("String")]);
        _ = Generic(converter, optional ? Optional(Converted(slot)) : Converted(slot), TypeParameterConstraintKind.Class);
        Overloads(implementor, optional ? Optional(answer) : answer, TypeParameterConstraintKind.Struct, TypeParameterConstraintKind.Class);

        var (bridge, diagnostics) = Bridge(implementor, everyEmitter: true);

        Assert.Equal($"Probe.ITransform<int, string>{(optional ? "?" : "")} Probe.IConverter<int>.Make<T>(T seed) => this.Make\u02B91<T>(seed);", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("optional", true, false, "")]
    [InlineData("defaulted", true, false, "")]
    [InlineData("required", true, false, "this.__Make_Root0()")]
    [InlineData("optional", false, false, "this.__Make_Root0()")]
    [InlineData("lifted", true, false, "this.__Make_Root0()")]
    [InlineData("optional", true, true, "")]
    [InlineData("required", true, true, "")]
    [InlineData("optional", false, true, "this.Make()")]
    [InlineData("defaulted", false, true, "this.Make()")]
    [InlineData("required", false, true, "this.Make()")]
    public void AClassThatListsTheClosingAgain_BridgesItsOwnMemberOrElseTheBasesQualifiedOneWhereCSharpMatchesNeither(
        string form, bool spellsBound, bool fills, string call)
    {
        var (converter, slot) = Converter(declaration: null);
        var (implementor, nested) = Implementor(converter);
        var closing = Assert.Single(implementor.BaseAbstractTypes);
        IMistType declared = Converted(slot);
        IMistType answer = spellsBound ? Spelling(slot) : new ConstructedType(nested, [built.Type("String")]);
        var (erased, contract) = ("Probe.ITransform<int, string>", "Probe.IConverter<int>");

        if(form is "optional" or "lifted")
        {
            (declared, answer, erased) = (Optional(declared), Optional(answer), erased + "?");
        }

        if(form == "lifted")
        {
            converter.TypeSlotsList.Add(new TypeSlot("Item", 1, converter.Scope, converter));
            implementor.NestedTypes.Add(new TypeAlias("Item", "Probe", new Scope(implementor.Scope), implementor, new TypeAliasDeclarationNode()) { AliasedType = built.Type("Boolean") });
            contract = "Probe.IConverter<int, bool>";
        }

        if(form == "defaulted")
        {
            Defaulted(converter, "Make", declared);
        }
        else
        {
            _ = Member(converter, "Make", declared);
        }

        var root = HandBuiltModel.Class("Root");
        root.BaseAbstractTypes.Add(closing);
        _ = Member(root, "Make", answer, closing);
        implementor.BaseType = root;

        if(fills)
        {
            _ = Member(implementor, "Make", answer);
        }

        var (bridge, diagnostics) = Bridge(implementor, everyEmitter: true);

        Assert.Equal(call.Length > 0 ? $"{erased} {contract}.Make() => {call};" : "", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void ABaseStructsQualifiedMember_IsBridgedOnTheDerivedStructWhichHasNoBaseInCSharp(bool optional, bool spellsBound)
    {
        var (converter, slot) = Converter(declaration: null);
        _ = Member(converter, "Make", optional ? Optional(Converted(slot)) : Converted(slot));
        var closing = new ConstructedType(converter, [built.Type("Int32")]);
        var root = HandBuiltModel.Struct("Root");
        root.BaseAbstractTypes.Add(closing);
        IMistType answer = spellsBound ? Spelling(slot) : new ConstructedType(Nested(root), [built.Type("String")]);
        _ = Member(root, "Make", optional ? Optional(answer) : answer, closing);
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = root;

        var (bridge, diagnostics) = Bridge(leaf, everyEmitter: true);

        Assert.Equal($"Probe.ITransform<int, string>{(optional ? "?" : "")} Probe.IConverter<int>.Make() => this.__Make_Root0();", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("bound", true, "")]
    [InlineData("bound", false, "")]
    [InlineData("narrowed", true, "this.Make()")]
    [InlineData("narrowed", false, "this.Make()")]
    [InlineData("promoted", true, "this.Make().GetAwaiter().GetResult()")]
    [InlineData("promoted", false, "this.Make().GetAwaiter().GetResult()")]
    [InlineData("private", true, "this.Make()")]
    [InlineData("private", false, "")]
    [InlineData("undeclared", true, "")]
    public void ABaseClassThatQualifiesASlotItReachesThroughAnotherAbstract_LeavesItToTheMemberTheDerivingTypeDeclares(
        string own, bool listsTheSlotsAbstract, string call)
    {
        var (converter, slot) = Converter(declaration: null);
        _ = Member(converter, "Make", Converted(slot));
        var (implementor, nested) = Implementor(converter);
        var closing = Assert.Single(implementor.BaseAbstractTypes);
        var root = HandBuiltModel.Class("Root");
        root.BaseAbstractTypes.Add(Deriving(converter));
        _ = Member(root, "Make", Spelling(slot), closing);
        implementor.BaseType = root;

        if(!listsTheSlotsAbstract)
        {
            implementor.BaseAbstractTypes[0] = Deriving(converter);
        }

        if(own != "undeclared")
        {
            var answer = own == "narrowed" ? new ConstructedType(nested, [built.Type("String")]) : Spelling(slot);
            var declared = new Method("Make", answer, [], own == "private" ? Qualified : Public) { DeclaringType = implementor };
            implementor.MethodsList.Add(declared);

            if(own == "promoted")
            {
                built.Model.TaskDrops.RecordDrop(declared);
            }
        }

        var (bridge, diagnostics) = Bridge(implementor, everyEmitter: true);

        Assert.Equal(call.Length > 0 ? $"Probe.ITransform<int, string> Probe.IConverter<int>.Make() => {call};" : "", bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("implicit", true, "Make")]
    [InlineData("implicit", false, "Make")]
    [InlineData("optional", true, "Make")]
    [InlineData("qualified", true, "__Make_IntConverter0")]
    [InlineData("defaulted", true, "Make")]
    [InlineData("plain", true, "")]
    public void ATaskOfAnErasedSlot_IsAwaitedBeforeItIsWidened(string form, bool asynchronous, string called)
    {
        var (converter, slot) = Converter(declaration: null);
        var (implementor, nested) = Implementor(converter);
        IMistType declared = form == "plain" ? built.Type("String") : Converted(slot);
        IMistType answer = form == "plain" ? built.Type("String") : new ConstructedType(nested, [built.Type("String")]);
        if(form == "optional")
        {
            (declared, answer) = (Optional(declared), Optional(answer));
        }

        var modifiers = Public with { IsAsync = asynchronous };
        converter.MethodsList.Add(new Method("Make", TaskOf(declared), [new Parameter("seed", converter.TypeParametersList[0])], modifiers)
        {
            DeclaringType = converter,
            Body = form == "defaulted" ? HandBuiltModel.Block() : null,
        });
        implementor.MethodsList.Add(new Method("Make", TaskOf(answer), [new Parameter("from", built.Type("Int32"))],
            form == "qualified" ? Qualified with { IsAsync = true } : modifiers)
        {
            DeclaringType = implementor,
            ImplementedClosing = form == "qualified" ? Assert.Single(implementor.BaseAbstractTypes) : null,
        });

        var (bridge, diagnostics) = Bridge(implementor, everyEmitter: true);

        Assert.Equal(form == "plain" ? "" : Widened(form == "optional" ? "?" : "", "int seed", $"this.{called}(seed)"), bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("ref", false, "ref int seed", "ref seed")]
    [InlineData("ref", true, "ref int seed", "ref seed")]
    [InlineData("readonly ref", false, "ref readonly int seed", "in seed")]
    [InlineData("readonly ref", true, "ref readonly int seed", "in seed")]
    [InlineData("ref struct", false, "Window seed", "seed")]
    [InlineData("ref struct", true, "Window seed", "seed")]
    public void AParameterAnAsyncMethodCannotTake_StaysOnABridgeThatIsNotAsync(string form, bool defaulted, string parameter, string argument)
    {
        var (converter, slot) = Converter(declaration: null);
        var (implementor, nested) = Implementor(converter);
        var window = new StructType("Window", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        IMistType type = form == "ref struct" ? window : built.Type("Int32");
        var modifier = form switch
        {
            "ref" => new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref),
            "readonly ref" => new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.In),
            _ => default,
        };
        converter.MethodsList.Add(new Method("Make", TaskOf(Converted(slot)), [new Parameter("seed", type, modifier)], Public)
        {
            DeclaringType = converter,
            Body = defaulted ? HandBuiltModel.Block() : null,
        });
        _ = Member(implementor, "Make", TaskOf(new ConstructedType(nested, [built.Type("String")])), new Parameter("from", type, modifier));

        var (bridge, diagnostics) = Bridge(implementor, everyEmitter: true);

        Assert.Equal(Widened("", parameter, $"this.Make({argument})"), bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ATaskAnsweredThroughAStructsCell_IsWidenedAfterTheStructIsCopiedBack()
    {
        var (converter, slot) = Converter(declaration: null);
        _ = Member(converter, "Make", TaskOf(Converted(slot)), new Parameter("__slotTask", built.Type("Int32")));
        var implementor = HandBuiltModel.Struct("IntConverter");
        implementor.BaseAbstractTypes.Add(new ConstructedType(converter, [built.Type("Int32")]));
        var count = new Field("Count", built.Type("Int32"), OwnershipKind.Unrestricted, default) { DeclaringType = implementor };
        implementor.FieldsList.Add(count);
        var answer = TaskOf(new ConstructedType(Nested(implementor), [built.Type("String")]));
        var source = new Method("Make", answer, [new Parameter("from", built.Type("Int32"))], Public)
        {
            DeclaringType = implementor,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(LifetimeFragments.Store(count, HandBuiltModel.Literal(built.Type("Int32"), 1L)))),
        };
        implementor.MethodsList.Add(source);
        built.Model.TaskDrops.RecordDrop(source);
        var unit = new CompilationUnit { SourcePath = "converter.mist" };
        unit.Types.Add(implementor);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);

        using var promotion = AsyncPromotion.Enter(built.Model);
        using var signatures = AsyncReceiverSignatures.Enter(built.Model);
        var (bridge, diagnostics) = Bridge(implementor);

        Assert.Equal("""
            System.Threading.Tasks.Task<Probe.ITransform<int, string>> Probe.IConverter<int>.Make(int __slotTask)
            {
                var __slotCell = new System.Runtime.CompilerServices.StrongBox<IntConverter>(this);
                var __slotResult = IntConverter.Make(__slotCell, __slotTask).GetAwaiter().GetResult();
                this = __slotCell.Value;
                var __slotTask_ = __slotResult;
                return __slotWiden();
                async System.Threading.Tasks.Task<Probe.ITransform<int, string>> __slotWiden() => await __slotTask_;
            }
            """, bridge, ignoreLineEndingDifferences: true);
        Assert.Empty(diagnostics.Admitted);
    }

    private static string Widened(string suffix, string parameter, string call)
    {
        var task = $"System.Threading.Tasks.Task<Probe.ITransform<int, string>{suffix}>";
        return string.Join(Environment.NewLine,
            $"{task} Probe.IConverter<int>.Make({parameter})",
            "{",
            $"    var __slotTask = {call};",
            "    return __slotWiden();",
            $"    async {task} __slotWiden() => await __slotTask;",
            "}");
    }

    private ConstructedType TaskOf(IMistType result)
    {
        return new ConstructedType(built.Type("Task<>"), [result]);
    }

    private static void Overloads(MemberType owner, IMistType result, params TypeParameterConstraintKind[] constraints)
    {
        foreach(var (constraint, place) in constraints.Select((constraint, place) => (constraint, place)))
        {
            Generic(owner, result, constraint).ConstraintOverloadName = $"Make\u02B9{place}";
        }
    }

    private static Method Generic(MemberType owner, IMistType result, TypeParameterConstraintKind? constraint, Block? body = null)
    {
        var type = new TypeParameter("T", 0, owner.Scope, owner);
        var method = new Method("Make", result, [new Parameter("seed", type)], Public)
        {
            DeclaringType = owner,
            DeclarationNode = Declaration(),
            Body = body,
        };

        if(constraint is { } kind)
        {
            type.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        method.TypeParametersList.Add(type);
        type.DeclaringMethod = method;
        owner.MethodsList.Add(method);
        return method;
    }

    private static void Defaulted(MemberType owner, string name, IMistType result, params Parameter[] parameters)
    {
        owner.MethodsList.Add(new Method(name, result, [.. parameters], Public) { DeclaringType = owner, Body = HandBuiltModel.Block() });
    }

    private ConstructedType Spelling(TypeSlot slot)
    {
        return new ConstructedType(Bound(slot).Definition, [built.Type("Int32"), built.Type("String")]);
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
        return (implementor, Nested(implementor));
    }

    private static ClassType Nested(ConcreteType implementor)
    {
        var nested = new ClassType("Converted<>", "Probe", new Scope(implementor.Scope), implementor, null);
        nested.TypeParametersList.Add(new TypeParameter("TOut", 0, nested.Scope, nested));
        implementor.NestedTypes.Add(nested);
        return nested;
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

    private static Method Overload(MemberType owner, string name, IMistType result)
    {
        var parameter = new TypeParameter(name, 0, new Scope(owner.Scope), declaringType: null);
        var method = new Method("Convert", result, [new Parameter("seed", parameter)], Public) { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node() };
        method.TypeParametersList.Add(parameter);
        owner.MethodsList.Add(method);
        return method;
    }

    private (string Bridge, DiagnosticBag Diagnostics) Bridge(
        ConcreteType implementor, bool everyEmitter = false, bool packs = false, IReadOnlyList<IMistType>? reimplemented = null)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var any = false;

        using(AsyncPromotion.Enter(built.Model))
        {
            if(everyEmitter)
            {
                AsyncSlotBridgeEmitter.Emit(implementor, writer, diagnostics, ref any);
                ConstraintSlotBridgeEmitter.Emit(implementor, writer, diagnostics, ref any);
                DistinctAnswerEmitter.Emit(implementor, writer, diagnostics, ref any);
            }

            SlotBridgeEmitter.Emit(implementor, writer, diagnostics, ref any, reimplemented: reimplemented);
            if(packs)
            {
                PackSlotBridgeEmitter.Emit(implementor, writer, diagnostics, ref any);
            }
        }

        return (writer.ToString().Trim(), diagnostics);
    }
}