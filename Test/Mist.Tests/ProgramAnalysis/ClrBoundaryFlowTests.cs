using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 11 over hand-built bodies: an owned value passed to .NET is moved there, a .NET member
/// is never run on one, and a .NET result of an owned type is unproven.
/// </summary>
[Trait("Tier", "2")]
public sealed class ClrBoundaryFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType api = new("Api", "System", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };

    public ClrBoundaryFlowTests()
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Engine,
            ReturnOwnership = OwnershipKind.Owned,
            Body = HandBuiltModel.Block(new ReturnStatement(New(f.Engine), f.Engine)),
        });
    }

    [Theory]
    [InlineData("an owned value used after it is passed to .NET", "MIST0227")]
    [InlineData("an owned value passed twice to .NET 'in' parameters", "MIST0227")]
    [InlineData("an owned value used after a .NET setter takes it", "MIST0227")]
    [InlineData("an owned value used after it is passed to a .NET constructor", "MIST0227")]
    [InlineData("a clone passed to .NET, the original used after", null)]
    [InlineData("a linear value passed to .NET", "MIST0598")]
    [InlineData("a linear value given to a .NET setter", "MIST0598")]
    [InlineData("a .NET method called on an owned value", "MIST0596")]
    [InlineData("an owned value passed to .NET by bare ref", "MIST0509")]
    [InlineData("an owned value stored in a .NET field", "MIST0486")]
    [InlineData("an owned value taken from a .NET call", "MIST0597 MIST0569")]
    [InlineData("an owned value interpolated", "MIST0596")]
    [InlineData("an owned value concatenated", "MIST0596")]
    [InlineData("a copyable value passed to .NET, used after", null)]
    public void AnOwnedValueCrossesIntoDotNetOnlyAsAMoveAndIsOneReport(string program, string? expected)
    {
        var e = Written("e", f.Engine);
        var x = Local("x", f.Engine, infers: true);
        var n = Local("n", f.Int32);
        var write = Native("WriteLine", Parameter("value", f.Model.Type("Object"), OwnershipKind.Unrestricted));
        var statements = program switch
        {
            "an owned value used after it is passed to .NET" => [Declare(e, New(f.Engine)), Run(Pass(write, Ref(e))), Run(CallOn(Ref(e, 37), f.Rev))],
            "an owned value passed twice to .NET 'in' parameters" =>
                [Declare(e, New(f.Engine)), Run(Pass(Native("Pair", In("left"), In("right")), Ref(e), Ref(e, 37)))],
            "an owned value used after a .NET setter takes it" => [Declare(e, New(f.Engine)), Run(Assign(Indexed(), Ref(e))), Run(CallOn(Ref(e, 37), f.Rev))],
            "an owned value used after it is passed to a .NET constructor" => [Declare(e, New(f.Engine)), Run(Made(Ref(e))), Run(CallOn(Ref(e, 37), f.Rev))],
            "a clone passed to .NET, the original used after" =>
                [Declare(e, New(f.Engine)), Run(Pass(write, new CloneExpression(HandBuiltModel.Node(), Ref(e)))), Run(CallOn(Ref(e, 37), f.Rev))],
            "a linear value passed to .NET" => Obligation(t => Pass(write, Ref(t, 37))),
            "a linear value given to a .NET setter" => Obligation(t => Assign(Indexed(), Ref(t, 37))),
            "a .NET method called on an owned value" => [Declare(e, New(f.Engine)), Run(CallOn(Ref(e, 37), Projected("Describe")))],
            "an owned value passed to .NET by bare ref" =>
                [Declare(e, New(f.Engine)), Run(Pass(Native("Bump", new Parameter("x", f.Engine, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))), Ref(e, 37)))],
            "an owned value stored in a .NET field" => [Declare(e, New(f.Engine)), Run(Assign(Access(Ref(Local("slot", api)), Pending()), Ref(e, 37)))],
            "an owned value taken from a .NET call" => [Declare(x, Pass(Native("Find", f.Engine), [], 37)), Run(CallOn(Ref(x), f.Rev))],
            "an owned value interpolated" => [Declare(e, New(f.Engine)), Run(new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(Ref(e, 37))], f.Model.Type("String")))],
            "an owned value concatenated" => [Declare(e, New(f.Engine)), Run(Concatenated(Ref(e, 37)))],
            _ => [Declare(n, HandBuiltModel.Literal(f.Int32, 1)), Run(Pass(write, Ref(n))), Run(Ref(n))],
        };
        var body = HandBuiltModel.Block(statements);

        var found = Every(body);

        Assert.Equal(expected?.Split(' ') ?? [], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("a Mist member's bare GetHashCode", "MIST0596")]
    [InlineData("a constructor handing its own this to .NET", "MIST0264")]
    [InlineData("a constructor handing a clone of its this to .NET", null)]
    [InlineData("a linear constructor handing its own this to .NET", "MIST0598")]
    public void ThisCrossesIntoDotNetOnlyWhereTheMemberOwnsIt(string program, string? expected)
    {
        var owner = program.StartsWith("a linear", StringComparison.Ordinal) ? f.Ticket : f.Engine;
        var write = Native("WriteLine", Parameter("value", f.Model.Type("Object"), OwnershipKind.Unrestricted));
        Expression self = new ThisExpression(HandBuiltModel.Node(37), owner);
        var statement = program switch
        {
            "a Mist member's bare GetHashCode" => Run(new InvocationExpression(HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(37), Universal("GetHashCode", f.Int32)), [], f.Int32, Universal("GetHashCode", f.Int32), [])),
            "a constructor handing a clone of its this to .NET" => Run(Pass(write, new CloneExpression(HandBuiltModel.Node(), self))),
            _ => Run(Pass(write, self)),
        };
        var body = HandBuiltModel.Block(statement);
        object member = program == "a Mist member's bare GetHashCode"
            ? new Method("Hash", f.Int32, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body }
            : new Constructor(owner.Name, owner, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body };

        var found = Every(body, owner, member);

        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a .NET property read on an owned value", "MIST0596")]
    [InlineData("a .NET indexer read on an owned value", "MIST0596")]
    [InlineData("a foreach over an owned value whose GetEnumerator is .NET's", "MIST0596")]
    [InlineData("Standard's universal ToString called on an owned local", "MIST0596")]
    [InlineData("an owned value from a .NET constructor", "MIST0597")]
    [InlineData("an owned value from a .NET property", "MIST0597 MIST0569")]
    [InlineData("an owned value from a .NET field", "MIST0597 MIST0569")]
    [InlineData("an owned value through a .NET out argument", "MIST0597")]
    [InlineData("a foreach whose .NET Current yields an owned value", "MIST0597")]
    [InlineData("a linear value in a .NET property's initializer entry", "MIST0598")]
    [InlineData("a borrowed lease of a linear value passed to .NET", "MIST0598")]
    [InlineData("a slot borrow passed to a .NET bare ref", "MIST0509")]
    [InlineData("an owned binding passed to a .NET out parameter", "MIST0509")]
    [InlineData("a foreach over a generic .NET method's enumerable of owned values", "MIST0597", "MIST0597")]
    [InlineData("a generic .NET method over another's enumerable of owned values", "MIST0597", "MIST0597")]
    public void EachSiteWhereAnOwnedValueMeetsDotNetIsReportedThere(string program, params string[] expected)
    {
        var e = Written("e", f.Engine);
        var x = Local("x", f.Engine, infers: true);
        var slot = Local("slot", api);
        var text = f.Model.Type("String");
        var write = Native("WriteLine", Parameter("value", f.Model.Type("Object"), OwnershipKind.Unrestricted));
        var enumerator = new Method("GetEnumerator", api, [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        var engines = new Property("Current", f.Engine, new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        var words = new Property("Current", text, new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        var named = new Property("Name", text, new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        var held = new Property("Held", f.Engine, new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        var boxed = new Property("Value", f.Model.Type("Object"), new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        var (parameter, statements) = program switch
        {
            "a .NET property read on an owned value" => (null, [Declare(e, New(f.Engine)), Run(Read(Ref(e, 37), named))]),
            "a .NET indexer read on an owned value" => (null, [Declare(e, New(f.Engine)), Run(Indexed(Ref(e, 37)))]),
            "a foreach over an owned value whose GetEnumerator is .NET's" =>
                (null, [Declare(e, New(f.Engine)), new ForEachStatement(Local("w", text), Ref(e, 37), HandBuiltModel.Block()) { GetEnumerator = enumerator, Current = words }]),
            "Standard's universal ToString called on an owned local" =>
                (null, [Declare(e, New(f.Engine)), Run(CallOn(Ref(e, 37), Universal("ToString", text)))]),
            "an owned value from a .NET constructor" => (null, [Declare(x, Created()), Run(CallOn(Ref(x), f.Rev))]),
            "an owned value from a .NET property" => (null, [Declare(x, Read(Ref(slot), held, 37)), Run(CallOn(Ref(x), f.Rev))]),
            "an owned value from a .NET field" => (null, [Declare(x, Access(Ref(slot), Kept(), 37)), Run(CallOn(Ref(x), f.Rev))]),
            "an owned value through a .NET out argument" =>
                (null, [Run(Pass(Native("Get", new Parameter("value", f.Engine, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Out))), Ref(new LocalVariable("r", f.Engine) { IsRef = true, Ownership = OwnershipKind.Owned }, 37)))]),
            "a foreach whose .NET Current yields an owned value" =>
                (null, [new ForEachStatement(Local("q", f.Engine), Ref(slot, 37), HandBuiltModel.Block()) { GetEnumerator = enumerator, Current = engines }]),
            "an owned binding passed to a .NET out parameter" =>
                (null, [Declare(e, New(f.Engine)), Run(Pass(Native("Get", new Parameter("value", f.Engine, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Out))), Ref(e, 37)))]),
            "a foreach over a generic .NET method's enumerable of owned values" =>
                (null, [new ForEachStatement(Local("q", f.Engine), Pass(Generic("Repeat", Enumerated(f.Engine)), [], 37), HandBuiltModel.Block()) { GetEnumerator = enumerator, Current = engines }]),
            "a generic .NET method over another's enumerable of owned values" =>
                (null, [Run(Pass(Generic("ToList", Enumerated(f.Engine), Parameter("source", Enumerated(f.Engine), OwnershipKind.Unrestricted)), [Pass(Generic("Repeat", Enumerated(f.Engine)), [], 37)], 0))]),
            "a linear value in a .NET property's initializer entry" => (null, Obligation(t => Initialized(boxed, Ref(t, 37)))),
            "a borrowed lease of a linear value passed to .NET" => Leased(f.Ticket, OwnershipKind.Borrowed, isRef: false, lease => Run(Pass(write, Ref(lease, 37)))),
            _ => Leased(f.Engine, OwnershipKind.Borrowed, isRef: true, lease => Run(Pass(
                Native("Bump", new Parameter("location", f.Engine, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))), Ref(lease, 37)))),
        };
        var body = HandBuiltModel.Block(statements);
        object? member = parameter is null ? null : new Method("Run", f.Void, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Counter, Body = body };

        var found = Every(body, member: member);

        Assert.Equal(expected.SelectMany(numbers => numbers.Split(' ')), found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains(found, diagnostic => Assert.IsType<SourceRange>(diagnostic.Location).Offset == 37);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ALinearValuePassedToADotNetBaseConstructorIsAnObligationRefused(bool projected, bool refused)
    {
        var weak = new ClassType("WeakReference", "System", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = projected } };
        var chained = new Constructor("WeakReference", weak, [new Parameter("target", HandBuiltModel.Class("Object"))], new MemberModifiers { IsClrProjected = projected })
        {
            DeclaringType = weak,
        };
        var holder = Class("Holder", default);
        holder.BaseType = weak;
        var t = Bound(new Parameter("t", f.Ticket, new ParameterModifier(false, false, OwnershipKind.Owned)));
        var constructor = new Constructor("Holder", holder, [t.Parameter!], DeclarationFragments.Public)
        {
            DeclaringType = holder,
            DeclarationNode = HandBuiltModel.Node(30),
            ChainedConstructor = chained,
            Body = HandBuiltModel.Block(),
        };
        constructor.ChainArgumentsList.Add(Ref(t, 37));
        holder.ConstructorsList.Add(constructor);

        Assert.Equal(refused, f.Model.Analyze(new ClrBoundaryAnalyzer(), types: [holder]).Any(found => found.Number.Value == "MIST0598"));
    }

    private static (Parameter, Statement[]) Leased(IMistType type, OwnershipKind tier, bool isRef, Func<LocalVariable, Statement> use)
    {
        var parameter = new Parameter("b", type, new ParameterModifier(false, isRef, tier)) { DeclarationNode = DeclarationFragments.At<Generated.ParameterNode>(0) };
        var lease = new LocalVariable("b", type) { Ownership = tier, IsRef = isRef, Parameter = parameter };
        return (parameter, [use(lease)]);
    }

    private static MemberAccessExpression Read(Expression receiver, Property property, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private NewExpression Created()
    {
        var constructor = new Constructor("Engine", f.Engine, [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        return new NewExpression(HandBuiltModel.Node(37), f.Engine, [], constructor, [], []);
    }

    private NewExpression Initialized(Property property, Expression value)
    {
        var constructor = new Constructor("Api", api, [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(37), property.Name, value, property.Type, member: new PropertyResult(property, api, []));
        return new NewExpression(HandBuiltModel.Node(), api, [], constructor, [entry], []);
    }

    private Method Generic(string name, IMistType returns, params Parameter[] parameters)
    {
        var method = Native(name, returns, parameters);
        method.TypeParametersList.Add(new TypeParameter("TSource", 0, new Scope(null), null));
        return method;
    }

    private IMistType Enumerated(IMistType element)
    {
        var enumerable = new AbstractType("IEnumerable<>", "System.Collections.Generic", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
        enumerable.TypeParametersList.Add(new TypeParameter("T", 0, enumerable.Scope, enumerable));
        return f.Model.Interner.GetOrCreateConstructedType(enumerable, [element]);
    }

    private Field Kept()
    {
        return new Field("Kept", f.Engine, OwnershipKind.Unrestricted, new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
    }

    private List<Diagnostic> Every(Block body, MistType? owner = null, object? member = null)
    {
        return
        [
            .. f.Model.Analyze(new OwnershipAnalyzer(), body, owner: owner, member: member), .. f.Model.Analyze(new HandOutAnalyzer(), body, owner: owner, member: member),
            .. f.Model.Analyze(new ClrBoundaryAnalyzer(), body, owner: owner, member: member), .. f.Model.Analyze(new TierAnalyzer(), body, owner: owner, member: member),
            .. f.Model.Analyze(new TierInferenceAnalyzer(), body, owner: owner, member: member), .. f.Model.Analyze(new EscapeAnalyzer(), body, owner: owner, member: member),
        ];
    }

    private Statement[] Obligation(Func<LocalVariable, Expression> handed)
    {
        var t = Local("t", f.Ticket);
        return [Declare(t, New(f.Ticket)), Run(handed(t))];
    }

    private Method Native(string name, params Parameter[] parameters)
    {
        return Native(name, f.Void, parameters);
    }

    private Method Native(string name, IMistType returns, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = api };
    }

    private Method Projected(string name)
    {
        return new Method(name, f.Model.Type("String"), [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
    }

    private Parameter In(string name)
    {
        return new Parameter(name, f.Model.Type("Object"), new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
    }

    private IndexExpression Indexed(Expression? receiver = null)
    {
        var indexer = new Indexer(f.Model.Type("Object"), [new Parameter("index", f.Int32)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        return new IndexExpression(HandBuiltModel.Node(), receiver ?? Ref(Local("list", api)), HandBuiltModel.Literal(f.Int32, 0), f.Model.Type("Object")) { Indexer = indexer };
    }

    private NewExpression Made(Expression argument)
    {
        var constructor = new Constructor("Api", api, [Parameter("value", f.Model.Type("Object"), OwnershipKind.Unrestricted)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
        return new NewExpression(HandBuiltModel.Node(), api, [argument], constructor, [], [f.Model.Type("Object")]);
    }

    private Field Pending()
    {
        var top = new ClassType("Object", "System", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
        return new Field("Pending", top, OwnershipKind.Unrestricted, new MemberModifiers { IsClrProjected = true }) { DeclaringType = api };
    }

    private BinaryExpression Concatenated(Expression value)
    {
        var text = f.Model.Type("String");
        text.Modifiers = new MemberModifiers { IsIntrinsic = true, IsOwned = true, IsReadonly = true };
        return new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(text, "x"), BinaryOperatorKind.Add, value, text);
    }

    private Method Universal(string name, IMistType returns)
    {
        var assembly = new AssemblyScope(new ProgramScope(f.Model.Model), new MistAssembly("Standard", MistAssemblyKind.Standard), f.Model.Model, new DiagnosticBag());
        var block = new ExtensionBlock("self", "Standard", new ExtensionScope(new FileScope(assembly, f.Model.Model, new DiagnosticBag())), null)
        {
            ResolvedReceiverType = UnknownType.Instance,
        };

        return new Method(name, returns, [], DeclarationFragments.Public) { DeclaringBlock = block, Body = HandBuiltModel.Block() };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return Pass(method, arguments, 0);
    }

    private static InvocationExpression Pass(Method method, Expression[] arguments, int offset)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static LocalVariable Written(string name, IMistType type)
    {
        return new LocalVariable(name, type) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned, DeclarationNode = HandBuiltModel.Node(37) };
    }
}