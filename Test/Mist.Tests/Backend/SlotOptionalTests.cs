using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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

// abstract ISource { type Item; }   class Words : ISource { type Item = string; }
[Trait("Tier", "2")]
public sealed class SlotOptionalTests
{
    private readonly HandBuiltModel built = new();
    private readonly AbstractType source;
    private readonly TypeSlot item;
    private readonly CompilationUnit unit = new() { SourcePath = "probe.mist" };
    private readonly MistAssembly self;

    public SlotOptionalTests()
    {
        self = built.Model.AddSelfAssembly("Probe");
        self.CompilationUnits.Add(unit);
        source = Declare(new AbstractType("ISource", "Probe", new Scope(null), null, null));
        item = new TypeSlot("Item", 0, source.Scope, source);
        source.TypeSlotsList.Add(item);
    }

    [Theory]
    [InlineData("default(Item)!", "Probe.ISource<string>", "Item")]
    [InlineData("default(Item)!", "Probe.ISource<string>", "Item", "String")]
    [InlineData("default(Itemλoptional)!", "Probe.ISource<string, string?>", "Itemλoptional", "Point")]
    [InlineData("default(Itemλoptional)!", "Probe.ISource<string, string?>", "Itemλoptional", "String", "Point")]
    public void AnOptionalOfASlot_HasItsOwnParameterOnlyWhereAFillerIsNoReference(string empty, string closed, string spelled, params string[] fillers)
    {
        var optional = Optional(item);
        foreach(var filler in fillers)
        {
            _ = Filling(filler, filler == "Point" ? HandBuiltModel.Struct(filler) : built.Type(filler));
        }

        var words = Filling("Words", built.Type("String"));
        using var scope = Lifting();

        Assert.Equal(empty, SlotOptionals.Empty(optional));
        Assert.Equal(spelled, TypeNameEmitter.Emit(optional).TrimEnd('?'));
        Assert.Equal(closed, TypeNameEmitter.Emit(SlotLift.Base(source, words)!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFillerThatIsAnUnconstrainedParameterOrAnOptional_IsNoReference(bool open)
    {
        var optional = Optional(item);
        _ = Filling("Words", open ? new TypeParameter("T", 0, new Scope(null), null) : Optional(built.Type("String")));

        using var scope = Lifting();

        Assert.Equal("default(Itemλoptional)!", SlotOptionals.Empty(optional));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Class)]
    [InlineData(TypeParameterConstraintKind.Struct)]
    public void AnOptionalCSharpCanSpell_KeepsNull(TypeParameterConstraintKind kind)
    {
        item.ConstraintsList.Add(new KeywordConstraint(kind));
        var optional = Optional(item);
        _ = Filling("Points", HandBuiltModel.Struct("Point"));

        using var scope = Lifting();

        Assert.Null(SlotOptionals.Lifted(item));
        Assert.Equal("null", SlotOptionals.Empty(optional));
        Assert.Equal("null", SlotOptionals.Empty(Optional(built.Type("String"))));
    }

    [Theory]
    [InlineData("String", false)]
    [InlineData("Point", true)]
    public void ADefaultThatNamesTheOptional_IsStatedByEachConformerWhereTheParameterIsLifted(string filler, bool closes)
    {
        var optional = Optional(item);
        var named = Default("Maybe", optional);
        var other = Default("Tag", item);
        var words = Filling("Words", filler == "Point" ? HandBuiltModel.Struct(filler) : built.Type(filler));

        using var scope = Lifting();

        Assert.Equal((closes, false), (SlotOptionals.Closes(named), SlotOptionals.Closes(other)));
        Assert.Equal(closes, Emit(source).Contains("Itemλoptional Maybe();", StringComparer.Ordinal));
        Assert.Contains($"public {(closes ? "Point" : "string")}? Maybe()", Emit(words));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("creation")]
    public void ADefaultThatNamesAGenericEmittedPerClosingAtTheSlot_IsStatedByEachConformerAtItsFiller(string form)
    {
        var box = Declare(HandBuiltModel.Class("Box"));
        var held = new TypeParameter("U", 0, box.Scope, box);
        box.TypeParametersList.Add(held);
        _ = Optional(held);
        Expression named = form == "call" ? CallAtTheSlot()
            : new NewExpression(HandBuiltModel.Node(), built.Interner.GetOrCreateConstructedType(box, [item]), [], null, [], null);
        var naming = Slot("Try", built.Type("Void"), HandBuiltModel.Block(new ExpressionStatement(named)));
        var other = Default("Tag", item);
        var text = built.Type("String");
        var words = Filling("Words", text);

        using var scope = SlotOptionals.Enter(built.Model);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal((true, false), (SlotOptionals.Closes(naming), SlotOptionals.Closes(other)));
        Assert.Equal([text], named is InvocationExpression { Method: { } method } ? Assert.Single(UnionSpecialization.InstancesOf(method)) : Assert.Single(UnionSpecialization.InstancesOf(box)).TypeArguments);
        Assert.Contains("void Try();", Emit(source));
        Assert.Contains("public void Try()", Emit(words));
    }

    [Theory]
    [InlineData("call", true)]
    [InlineData("index", true)]
    [InlineData("call inside a lambda", true)]
    [InlineData("call that takes no optional", false)]
    public void ADefaultThatHandsAPresentValueToAnOptional_IsStatedByEachConformer(string form, bool closes)
    {
        var optional = Optional(item);
        var taken = form.EndsWith("no optional", StringComparison.Ordinal) ? (IMistType)item : optional;
        var node = HandBuiltModel.Node();
        var truth = built.Type("Boolean");
        var held = new ThisExpression(node, source);
        Expression handed = form == "index"
            ? new IndexExpression(node, held, HandBuiltModel.Literal(item), truth) { ParameterType = taken }
            : new InvocationExpression(node, new MemberAccessExpression(node, held, "Has", truth), [HandBuiltModel.Literal(item)], truth, null, [taken]);
        var named = Slot("Try", built.Type("Void"), DeclarationFragments.Returning(form.EndsWith("lambda", StringComparison.Ordinal)
            ? new LambdaExpression(node, [], handed, null, false, new FunctionType([], truth))
            : handed));
        _ = Filling("Points", HandBuiltModel.Struct("Point"));

        using var scope = Lifting();

        Assert.Equal(closes, SlotOptionals.Closes(named));
    }

    [Theory]
    [InlineData("with block", false)]
    [InlineData("with block", true)]
    [InlineData("inheriting", false)]
    [InlineData("inheriting", true)]
    [InlineData("declaring its name", false)]
    public void AStructRunsTheDefaultItWouldLeaveToTheInterface_OnOneBoxedCopy(string form, bool asynchronous)
    {
        var named = Default("Maybe", Optional(item), asynchronous);
        var raw = Declare(HandBuiltModel.Struct("Raw"));
        var conformer = form == "inheriting" ? Declare(HandBuiltModel.Struct("Parent")) : raw;
        Fill(conformer, HandBuiltModel.Struct("Point"));
        if(form == "with block")
        {
            conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, source, "Probe", [], [], HandBuiltModel.Node()));
        }
        else
        {
            conformer.BaseAbstractTypes.Add(source);
        }

        if(form == "inheriting")
        {
            raw.BaseType = conformer;
        }
        else if(form == "declaring its name")
        {
            Hide(raw);
        }

        using var scope = Lifting();
        using var writes = AsyncReceiverSignatures.Enter(new Dictionary<(object, StructType), bool> { [(named, raw)] = asynchronous && form == "with block" });
        var diagnostics = new DiagnosticBag();
        var lines = Emit(raw, diagnostics);
        var answer = lines.IndexOf("Point? Probe.ISource<Point, Point?>.Maybe()");

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal($"{(asynchronous ? "async " : "")}Point? __mistHeldλ(Probe.ISource<Point, Point?> @this)", lines[answer + 2]);
        Assert.Contains("return __mistHeldλ(this);", lines);
    }

    [Fact]
    public void AClassThatDeclaresTheDefaultsNameForItself_AnswersTheClosingExplicitly()
    {
        _ = Default("Maybe", Optional(item));
        var words = Filling("Points", HandBuiltModel.Struct("Point"));
        Hide(words);

        using var scope = Lifting();

        _ = Assert.Single(Emit(words), line => line == "Point? Probe.ISource<Point, Point?>.Maybe()");
    }

    [Theory]
    [InlineData("String", false)]
    [InlineData("Point", true)]
    public void AGenericThatHoldsTheOptionalOfItsParametersSlot_IsEmittedPerClosingWhereAFillerIsNoReference(string filler, bool expected)
    {
        var method = Generic();
        _ = Optional(new AssociatedType(method.TypeParametersList[0], item, source, []));
        _ = Filling("Words", filler == "Point" ? HandBuiltModel.Struct(filler) : built.Type(filler));

        using var scope = Lifting();
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(expected, UnionSpecialization.Specializes(method));
    }

    [Theory]
    [InlineData("void", true)]
    [InlineData("void in a method emitted per closing", false)]
    [InlineData("present", false)]
    [InlineData("the element a .NET member may not find", true)]
    [InlineData("the element a .NET member may not store", true)]
    [InlineData("the element a .NET member exchanges", false)]
    public void AGenericNeedsTheParameterOnlyWhereItReadsTheEmptyValueAtItsOwnParameter(string form, bool expected)
    {
        var body = HandBuiltModel.Block();
        var method = Generic(body);
        var optional = Optional(new AssociatedType(method.TypeParametersList[0], item, source, []));
        _ = Optional(item);
        _ = Filling("Points", HandBuiltModel.Struct("Point"));
        if(form.EndsWith("closing", StringComparison.Ordinal))
        {
            method.ParametersList.Add(new Parameter("held", optional));
        }

        body.Statements = [new LocalDeclarationStatement(new LocalVariable("read", optional), form switch
        {
            "present" => HandBuiltModel.Literal(optional),
            "void" or "void in a method emitted per closing" => Absent(optional),
            "the element a .NET member may not find" => FirstOrDefault(optional),
            _ => Storing(optional, form.EndsWith("store", StringComparison.Ordinal) ? ByRefDirection.Out : ByRefDirection.Ref),
        })];

        Assert.Equal(expected, Lifts());
    }

    [Theory]
    [InlineData("Point", false, true)]
    [InlineData("Point", true, true)]
    [InlineData("String", false, false)]
    [InlineData("optional", false, false)]
    public void AConformerNeedsTheParameterWhereItStatesASlotAtAnOptionalTheBareParameterDoesNotSpell(string filler, bool overrides, bool expected)
    {
        IMistType filling = filler switch { "Point" => HandBuiltModel.Struct(filler), "optional" => Optional(built.Type("Int32")), _ => built.Type(filler) };
        var optional = Optional(item);
        var words = Filling("Words", filling);
        _ = Slot("Maybe", optional, overrides ? DeclarationFragments.Returning(HandBuiltModel.Literal(optional)) : null);
        words.MethodsList.Add(new Method("Maybe", filler == "optional" ? filling : Optional(filling), [], DeclarationFragments.Public)
        {
            DeclaringType = words,
            Scope = new MethodScope(words.Scope),
            Body = HandBuiltModel.Block(),
        });

        Assert.Equal(expected, Lifts());
    }

    [Fact]
    public void ADefaultOnlyAConformerCanState_NeedsTheParameterForItsOptional()
    {
        _ = Slot("Maybe", Optional(item), HandBuiltModel.Block(new ExpressionStatement(CallAtTheSlot())));
        _ = Filling("Points", HandBuiltModel.Struct("Point"));

        Assert.True(Lifts());
    }

    [Fact]
    public void ADefaultEveryConformerLeavesToTheInterface_NeedsNoParameter()
    {
        var named = Default("Maybe", Optional(item));
        _ = Filling("Points", HandBuiltModel.Struct("Point"));

        Assert.False(Lifts());
        Assert.False(SlotOptionals.Closes(named));
    }

    [Theory]
    [InlineData("result", false)]
    [InlineData("result tested for absence", true)]
    [InlineData("present argument", false)]
    [InlineData("optional argument", true)]
    [InlineData("method group", true)]
    [InlineData("result tested for absence, a class member", false)]
    [InlineData("present argument past a struct's nearer overload", true)]
    public void ACopyNeedsTheParameterWhereACastTakesItToADefaultAndTheBareOneCannotCross(string form, bool expected)
    {
        var body = HandBuiltModel.Block();
        var method = Generic(body);
        var parameter = method.TypeParametersList[0];
        method.ParametersList.Add(new Parameter("held", Optional(parameter)));
        var taking = Taking();
        var point = HandBuiltModel.Struct("Point");
        ConcreteType words = form.EndsWith("overload", StringComparison.Ordinal) ? Declare(HandBuiltModel.Struct("Raw")) : Filling("Points", point);
        if(words is StructType)
        {
            words.BaseAbstractTypes.Add(source);
            Fill(words, point);
            Hide(words, point);
        }
        else if(!form.EndsWith("member", StringComparison.Ordinal))
        {
            words.BaseAbstractTypes.Clear();
            words.ConformancesList.Add(new ConformanceDeclaration(words, source, "Probe", [], [], HandBuiltModel.Node()));
        }

        body.Statements = [new ExpressionStatement(Reaching(form, taking, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("s", parameter))))];
        built.Model.GenericCalls.Record(method, [words]);

        Assert.Equal(expected, Lifts());
    }

    [Theory]
    [InlineData("result", false)]
    [InlineData("present argument", false)]
    [InlineData("optional argument", true)]
    [InlineData("method group", true)]
    public void AConformersCopyOfADefaultNeedsTheParameterWhereItHandsAnOptionalToTheInterface(string form, bool expected)
    {
        var uses = Slot("Uses", built.Type("Void"), HandBuiltModel.Block());
        uses.Body!.Statements = [new ExpressionStatement(Reaching(form, Taking(), new ThisExpression(HandBuiltModel.Node(), source)))];
        _ = Filling("Points", HandBuiltModel.Struct("Point"));

        Assert.Equal(expected, Lifts());
    }

    // Helpers.Is<Item>(...), where Is<V>(V? given) is emitted once per closing
    private InvocationExpression CallAtTheSlot()
    {
        var node = HandBuiltModel.Node();
        var truth = built.Type("Boolean");
        var helpers = Declare(HandBuiltModel.Class("Helpers"));
        var method = new Method("Is", truth, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = helpers, Body = HandBuiltModel.Block() };
        var parameter = new TypeParameter("V", 0, helpers.Scope, null) { DeclaringMethod = method };
        method.TypeParametersList.Add(parameter);
        method.ParametersList.Add(new Parameter("given", Optional(parameter)));
        helpers.MethodsList.Add(method);
        built.Model.GenericCalls.Record(method, [item]);
        return new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(helpers), "Is", truth, [item]), [HandBuiltModel.Literal(item)], truth, method, null);
    }

    private Method Taking()
    {
        var taking = Default("Maybe", Optional(item));
        taking.ParametersList.Add(new Parameter("given", Optional(item)));
        return taking;
    }

    private Expression Reaching(string form, Method taking, Expression receiver)
    {
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, taking.Name, taking.ReturnType);
        var given = HandBuiltModel.Literal(form == "optional argument" ? taking.ReturnType : item);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [given], taking.ReturnType, taking, null);
        return form switch
        {
            "method group" => new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, taking, built.Type("Object")),
            _ when form.Contains("tested", StringComparison.Ordinal) => new CoalesceExpression(HandBuiltModel.Node(), call, HandBuiltModel.Literal(item), item),
            _ => call,
        };
    }

    private bool Lifts()
    {
        using var scope = SlotOptionals.Enter(built.Model);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        return SlotOptionals.Lift(built.Model);
    }

    private IDisposable Lifting()
    {
        var optional = Optional(item);
        _ = Slot("Empty", optional, DeclarationFragments.Returning(Absent(optional)));
        var scope = SlotOptionals.Enter(built.Model);
        _ = SlotOptionals.Lift(built.Model);
        return scope;
    }

    private static VoidLiteralExpression Absent(UnionType optional)
    {
        return new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
    }

    private static InvocationExpression FirstOrDefault(UnionType optional)
    {
        var projected = new MemberModifiers { IsClrProjected = true, IsStatic = true };
        var element = new TypeParameter("TSource", 0, new Scope(null), null);
        var called = new Method("FirstOrDefault", optional, [], projected) { SourceDeclaration = new Method("FirstOrDefault", element, [], projected) };
        return new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(optional), [], optional, called, null);
    }

    private InvocationExpression Storing(UnionType optional, ByRefDirection direction)
    {
        var projected = new MemberModifiers { IsClrProjected = true, IsStatic = true };
        var element = new TypeParameter("TValue", 0, new Scope(null), null);
        var called = new Method("TryGetValue", built.Type("Boolean"), [new Parameter("value", element, new ParameterModifier(false, true, OwnershipKind.Unrestricted, direction))], projected);
        return new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(optional), [HandBuiltModel.Literal(optional)], called.ReturnType, called, null);
    }

    private UnionType Optional(IMistType type)
    {
        return (UnionType)built.Interner.GetOrCreateUnionType([type, built.Type("Void")]);
    }

    private Method Default(string name, IMistType returns, bool asynchronous = false)
    {
        return asynchronous ? Slot(name, returns, DeclarationFragments.Returning(HandBuiltModel.Literal(returns)), asynchronous) : QualifiedFixture.Default(source, name, returns);
    }

    private Method Slot(string name, IMistType returns, Block? body, bool asynchronous = false)
    {
        var method = new Method(name, returns, [], new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = asynchronous })
        {
            DeclarationNode = HandBuiltModel.Node(25),
            DeclaringType = source,
            Scope = new MethodScope(source.Scope),
            Body = body,
        };
        source.MethodsList.Add(method);
        return method;
    }

    private void Hide(ConcreteType conformer, params IMistType[] taken)
    {
        conformer.MethodsList.Add(new Method("Maybe", built.Type("Boolean"), [.. taken.Select(type => new Parameter("own", type))], new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = conformer,
            Scope = new MethodScope(conformer.Scope),
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(built.Type("Boolean"))),
        });
    }

    private Method Generic(Block? body = null)
    {
        var helpers = Declare(HandBuiltModel.Class("Helpers"));
        var method = new Method("Use", built.Type("Void"), [], DeclarationFragments.Public) { DeclaringType = helpers, Body = body };
        var parameter = new TypeParameter("T", 0, helpers.Scope, null) { DeclaringMethod = method };
        parameter.ConstraintsList.Add(new TypeConstraint(source));
        method.TypeParametersList.Add(parameter);
        helpers.MethodsList.Add(method);
        return method;
    }

    private ClassType Filling(string name, IMistType filler)
    {
        var conformer = Declare(HandBuiltModel.Class($"{name}Source"));
        conformer.BaseAbstractTypes.Add(source);
        Fill(conformer, filler);
        return conformer;
    }

    private static void Fill(ConcreteType conformer, IMistType filler)
    {
        conformer.NestedTypes.Add(new TypeAlias("Item", "Probe", conformer.Scope, conformer, null!) { AliasedType = filler });
    }

    private T Declare<T>(T type) where T : MemberType
    {
        type.Assembly = self;
        unit.Types.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private static List<string> Emit(MemberType type, DiagnosticBag? diagnostics = null)
    {
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics ?? new DiagnosticBag());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}