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
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Helpers;

internal sealed class FreshCloneFragments
{
    private readonly CloneFragments f = new();
    private readonly ClassType cache;
    private readonly Field n;
    private readonly Field keep;
    private readonly Field shared;
    private readonly LocalVariable c;

    public FreshCloneFragments()
    {
        cache = Class("Cache");
        n = Field(cache, "N", f.Int);
        keep = Field(cache, "Keep", cache);
        shared = Field(cache, "Shared", cache, isStatic: true);
        c = new LocalVariable("c", cache);
    }

    public IReadOnlyList<Diagnostic> Analyze(string name)
    {
        var fresh = Declare(c, New(cache));
        var returned = Return(Ref(c, 37));

        return name switch
        {
            "construction" => Judge(Return(New(cache, 37))),
            "default" => Judge(Return(new DefaultExpression(HandBuiltModel.Node(37), cache))),
            "local-written-through-its-fields" => Judge(fresh, Run(Assign(Get(Ref(c), n), HandBuiltModel.Literal(f.Int, 1L))), returned),
            "coalesce-of-fresh-values" => Judge(fresh, Return(new CoalesceExpression(HandBuiltModel.Node(37), Ref(c), New(cache), cache))),
            "recursion-through-its-own-clone" => RecursesThroughItsOwnClone(),
            "slot-call-in-a-generic-helper" => SlotCallInAGenericHelper(),
            "this-of-a-copyable-struct" => ThisOfAStruct(holdsAnObject: false),
            "fresh-helper-result" => Judge(Return(Call(Static(f.Probe, "Make", cache, Return(New(cache))), null, 37))),
            "local-holding-a-fresh-helper-result" => Judge(Declare(c, Call(Static(f.Probe, "Make", cache, Return(New(cache))), null, 0)), returned),
            "mutually-recursive-fresh-helpers" => MutuallyRecursiveHelpers(),
            "fresh-getter" => FreshGetter(),
            "fresh-user-operator" => UserOperator(storesOperand: false),
            "closed-copy-of-a-fresh-extension-method" => ClosedCopyOfAnExtensionMethod(),
            "method-group-held-but-not-stored" => MethodGroup(stored: false),
            "static-field" => Judge(Return(Static(shared, 37))),
            "this-of-a-class" => Judge(Return(This(cache, 37))),
            "this-of-a-struct-holding-a-changeable-object" => ThisOfAStruct(holdsAnObject: true),
            "copy-of-this-in-a-struct" => CopyOfThisInAStruct(),
            "bodiless-call" => Judge(Return(Call(Method(f.Probe, "Make", cache, null, Public with { IsStatic = true }), null, 37))),
            "helper-with-one-shared-return" => Judge(Return(Call(Static(f.Probe, "Make", cache, If(f.Condition(), Return(Static(shared))), Return(New(cache))), null, 37))),
            "local-handed-to-a-method" => Judge(fresh, Run(Call(Static(f.Probe, "Hold", f.Unit), null, 0, Ref(c))), returned),
            "local-stored-in-a-field" => Judge(fresh, Run(Assign(Get(This(cache), keep), Ref(c))), returned),
            "local-captured-by-a-lambda" => CapturedByALambda(),
            "construction-leaking-this" => ConstructionLeakingThis(),
            "owned-clone-taking-this-owned" => OwnedCloneTakingThisOwned(),
            "abstract-default-body" => AbstractDefaultBody(),
            "extension-clone-returning-its-receiver" => ExtensionCloneReturningItsReceiver(owned: false),
            "copied-through-another-local" => CopiedThroughAnotherLocal(),
            "copied-through-a-pattern-binding" => CopiedThroughAPatternBinding(),
            "captured-by-a-stored-method-group" => MethodGroup(stored: true),
            "given-to-a-leaking-setter" => GivenToALeakingSetter(),
            "used-as-an-indexer-argument" => UsedAsAnIndexerArgument(),
            "given-to-a-user-operator" => UserOperator(storesOperand: true),
            "mapped-filler" => MappedFiller(),
            "owned-types-clone" => OwnedTypesClone(),
            "lambda-return" => LambdaReturn(),
            "static-clone" => f.Analyze(new CloneFreshnessAnalyzer(), Static(cache, "Clone", cache, Return(This(cache)))),
            "parameterised-clone" => f.Analyze(new CloneFreshnessAnalyzer(), Method(cache, "Clone", cache, HandBuiltModel.Block(Return(This(cache))), null, new Parameter("depth", f.Int))),
            "extension-clone-of-an-owned-type" => ExtensionCloneReturningItsReceiver(owned: true),
            "only-the-unfresh-return" => Judge(If(f.Condition(), Return(New(cache))), Return(This(cache, 37))),
            _ => throw new ArgumentException($"no fresh-clone fragment named '{name}'", nameof(name)),
        };
    }

    public IReadOnlyList<Diagnostic> OwnedReturnsOf(string name)
    {
        return name switch
        {
            "owned-clone-returning-a-shared-field" => f.Analyze(new OwnershipAnalyzer(), Method(cache, "Clone", cache, HandBuiltModel.Block(Return(Static(shared, 37))), Public with { IsOwned = true })),
            _ => throw new ArgumentException($"no owned-return fragment named '{name}'", nameof(name)),
        };
    }

    private IReadOnlyList<Diagnostic> Judge(params Statement[] body)
    {
        return f.Analyze(new CloneFreshnessAnalyzer(), Clone(cache, body));
    }

    private IReadOnlyList<Diagnostic> RecursesThroughItsOwnClone()
    {
        var body = HandBuiltModel.Block();
        var clone = Method(cache, "Clone", cache, body);
        body.Statements = [Return(Call(clone, Get(This(cache), keep), 37))];
        return f.Analyze(new CloneFreshnessAnalyzer(), clone);
    }

    private IReadOnlyList<Diagnostic> SlotCallInAGenericHelper()
    {
        var body = HandBuiltModel.Block();
        var dup = Method(f.Probe, "Dup", cache, body, Public with { IsStatic = true });
        var t = new TypeParameter("T", 0, f.Probe.Scope, null);
        t.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(t)));
        dup.TypeParametersList.Add(t);
        var x = Input("x", t);
        dup.ParametersList.Add(x.Parameter!);
        body.Statements = [Return(Call(f.Slot, Ref(x), 0))];
        return Judge(Return(Call(dup, null, 37, This(cache))));
    }

    private IReadOnlyList<Diagnostic> ThisOfAStruct(bool holdsAnObject)
    {
        var point = Struct("Point");
        _ = Field(point, "X", f.Int);

        if(holdsAnObject)
        {
            _ = Field(point, "Items", cache);
        }

        return f.Analyze(new CloneFreshnessAnalyzer(), Clone(point, Return(This(point, 37))));
    }

    private IReadOnlyList<Diagnostic> CopyOfThisInAStruct()
    {
        var bag = Struct("Bag");
        _ = Field(bag, "Items", cache);
        var copy = new LocalVariable("copy", bag);
        return f.Analyze(new CloneFreshnessAnalyzer(), Clone(bag, Declare(copy, This(bag)), Return(Ref(copy, 37))));
    }

    private IReadOnlyList<Diagnostic> MutuallyRecursiveHelpers()
    {
        var aBody = HandBuiltModel.Block();
        var a = Method(f.Probe, "A", cache, aBody, Public with { IsStatic = true });
        var b = Static(f.Probe, "B", cache, Return(Call(a, null, 0)));
        aBody.Statements = [If(f.Condition(), Return(Call(b, null, 0))), Return(New(cache))];
        return Judge(Return(Call(a, null, 37)));
    }

    private IReadOnlyList<Diagnostic> FreshGetter()
    {
        var blank = new Property("Blank", cache, Public) { DeclaringType = cache, Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(New(cache))) } };
        cache.PropertiesList.Add(blank);
        return Judge(Return(Get(This(cache), blank, 37)));
    }

    private IReadOnlyList<Diagnostic> UserOperator(bool storesOperand)
    {
        var a = Input("a", cache);
        var b = Input("b", cache);
        var body = storesOperand
            ? HandBuiltModel.Block(Run(Assign(Static(shared), Ref(a))), Return(Ref(b)))
            : HandBuiltModel.Block(Return(New(cache)));
        var plus = new Operator(OperatorKind.Plus, cache, [a.Parameter!, b.Parameter!], Public with { IsStatic = true }) { DeclaringType = cache, Body = body };
        cache.OperatorsList.Add(plus);
        var d = new LocalVariable("d", cache);
        var sum = new BinaryExpression(HandBuiltModel.Node(storesOperand ? 0 : 37), Ref(c), BinaryOperatorKind.Add, Ref(d), cache) { Operator = plus };

        return storesOperand
            ? Judge(Declare(c, New(cache)), Declare(d, New(cache)), Declare(new LocalVariable("e", cache), sum), Return(Ref(c, 37)))
            : Judge(Declare(c, New(cache)), Declare(d, New(cache)), Return(sum));
    }

    private IReadOnlyList<Diagnostic> ClosedCopyOfAnExtensionMethod()
    {
        var block = Extension(cache);
        var made = new Method("Made", cache, [], Public) { DeclaringBlock = block, Body = HandBuiltModel.Block(Return(New(cache))) };
        block.MethodsList.Add(made);
        var closed = new Method("Made", cache, [], Public) { ClosedBlock = block, SourceDeclaration = made };
        return Judge(Return(Call(closed, This(cache), 37)));
    }

    private IReadOnlyList<Diagnostic> MethodGroup(bool stored)
    {
        var read = Method(cache, "Read", f.Int, HandBuiltModel.Block(Return(Get(This(cache), n))));
        var group = f.Group(Ref(c), read);
        var held = new LocalVariable("held", group.Type);
        var hook = Field(cache, "Hook", group.Type);

        return stored
            ? Judge(Declare(c, New(cache)), Declare(held, group), Run(Assign(Get(This(cache), hook), Ref(held))), Return(Ref(c, 37)))
            : Judge(Declare(c, New(cache)), Declare(held, group), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> CapturedByALambda()
    {
        var function = f.Model.Interner.GetOrCreateFunctionType([], f.Int);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Get(Ref(c), n), null, false, function);
        return Judge(Declare(c, New(cache)), Declare(new LocalVariable("read", function), lambda), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> ConstructionLeakingThis()
    {
        var leaky = Class("Leaky");
        var last = Field(leaky, "Last", leaky, isStatic: true);
        leaky.ConstructorsList.Clear();
        _ = Constructor(leaky, HandBuiltModel.Block(Run(Assign(Static(last), This(leaky)))));
        return f.Analyze(new CloneFreshnessAnalyzer(), Clone(leaky, Return(New(leaky, 37))));
    }

    private static Method OwnedThisClone(ClassType owner)
    {
        var clone = new Method("Clone", owner, [], Public with { IsOwned = true })
        {
            DeclaringType = owner,
            DeclaredThisTier = ThisTier.Owned,
            Body = HandBuiltModel.Block(Return(This(owner, 37))),
        };
        owner.MethodsList.Add(clone);
        return clone;
    }

    private IReadOnlyList<Diagnostic> OwnedCloneTakingThisOwned()
    {
        return f.Analyze(new CloneFreshnessAnalyzer(), OwnedThisClone(cache));
    }

    private IReadOnlyList<Diagnostic> AbstractDefaultBody()
    {
        var factory = new AbstractType("IFactory", "Probe", new Scope(null), null, null);
        var make = Method(factory, "Make", cache, HandBuiltModel.Block(Return(New(cache))));
        var held = Field(cache, "Factory", factory);
        return Judge(Return(Call(make, Get(This(cache), held), 37)));
    }

    private static ExtensionBlock Extension(IMistType receiver)
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), null)
        {
            ResolvedReceiverType = receiver,
            Receiver = new LocalVariable("self", receiver),
        };
    }

    private IReadOnlyList<Diagnostic> ExtensionCloneReturningItsReceiver(bool owned)
    {
        var target = owned ? Class("Engine", owned: true) : cache;
        var block = Extension(target);
        var clone = new Method("Clone", target, [], Public) { DeclaringBlock = block, Body = HandBuiltModel.Block(Return(Ref(block.Receiver!, 37))) };
        block.MethodsList.Add(clone);
        return f.Model.Analyze(new CloneFreshnessAnalyzer(), clone.Body, member: clone, extensions: [block]);
    }

    private IReadOnlyList<Diagnostic> CopiedThroughAnotherLocal()
    {
        var alias = new LocalVariable("alias", cache);
        return Judge(Declare(c, New(cache)), Declare(alias, Ref(c)), Run(Assign(Get(This(cache), keep), Ref(alias))), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> CopiedThroughAPatternBinding()
    {
        var k = new LocalVariable("k", cache);
        return Judge(Declare(c, New(cache)), If(f.Is(Ref(c), k), Run(Assign(Get(This(cache), keep), Ref(k)))), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> GivenToALeakingSetter()
    {
        var setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Static(shared), This(cache)))) };
        var count = new Property("Count", f.Int, Public) { DeclaringType = cache, Setter = setter };
        cache.PropertiesList.Add(count);
        return Judge(Declare(c, New(cache)), Run(Assign(Get(Ref(c), count), HandBuiltModel.Literal(f.Int, 1L))), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> UsedAsAnIndexerArgument()
    {
        var key = Input("key", cache);
        var getter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Static(shared), Ref(key))), Return(HandBuiltModel.Literal(f.Int, 1L))) };
        var indexer = new Indexer(f.Int, [key.Parameter!], Public) { DeclaringType = cache, Getter = getter };
        cache.IndexersList.Add(indexer);
        var read = new IndexExpression(HandBuiltModel.Node(), This(cache), Ref(c), f.Int) { Indexer = indexer };
        return Judge(Declare(c, New(cache)), Run(read), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> MappedFiller()
    {
        var copy = Method(cache, "Copy", cache, HandBuiltModel.Block(Return(This(cache, 37))));
        cache.ConformancesList.Add(new ConformanceDeclaration(cache, f.ClonableOf(cache), "Probe", [new MethodMapping(copy, f.Slot, f.ClonableOf(cache))], [], HandBuiltModel.Node()));
        return f.Analyze(new CloneFreshnessAnalyzer(), copy);
    }

    private IReadOnlyList<Diagnostic> OwnedTypesClone()
    {
        var engine = Class("Engine", owned: true);
        return f.Analyze(new CloneFreshnessAnalyzer(), Clone(engine, Return(This(engine, 37))));
    }

    private IReadOnlyList<Diagnostic> LambdaReturn()
    {
        var function = f.Model.Interner.GetOrCreateFunctionType([], cache);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Return(This(cache))), false, function);
        return Judge(Declare(new LocalVariable("leak", function), lambda), Return(New(cache, 37)));
    }
}