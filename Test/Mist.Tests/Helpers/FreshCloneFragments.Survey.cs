using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Helpers;

internal sealed partial class FreshCloneFragments
{
    public IReadOnlyList<Diagnostic> OwnedReturnAfter(string name)
    {
        var engine = Class("Engine", owned: true);
        var rpm = Field(engine, "Rpm", f.Int);
        var r = new LocalVariable("r", engine);
        Expression use = name switch
        {
            "an-extension-call-that-keeps-nothing" => Call(ExtensionMethod(engine, "Fill", f.Unit, self => [Run(Assign(Get(Ref(self), rpm), HandBuiltModel.Literal(f.Int, 1L)))]), Ref(r), 0),
            "an-extension-property-read-that-keeps-nothing" => ExtensionRead(engine, self => Get(Ref(self), rpm), Ref(r)),
            "a-user-operator-borrowing-its-operands" => BorrowingOperator(engine, Ref(r)),
            _ => throw new ArgumentException($"no owned-return fragment named '{name}'", nameof(name)),
        };
        var make = Method(f.Probe, "Make", engine, HandBuiltModel.Block(Declare(r, New(engine)), Run(use), Return(Ref(r, 37))), Public with { IsStatic = true, IsOwned = true });
        return f.Analyze(new OwnershipAnalyzer(), make);
    }

    private IReadOnlyList<Diagnostic> Survey(string name)
    {
        return name switch
        {
            "given-to-a-compound-user-operator" => CompoundUserOperator(),
            "stored-through-a-ref-parameter" => StoredThroughARefParameter(),
            "stored-through-a-ref-local" => StoredThroughARefLocal(),
            "stored-through-a-switch-arm" => Stores(value => new SwitchExpression(HandBuiltModel.Node(), Get(This(cache), n), [CatchAll(value)], cache)),
            "stored-through-a-coalesce" => Stores(value => new CoalesceExpression(HandBuiltModel.Node(), Static(shared), value, cache)),
            "struct-copy-stored" => StructCopyStored(),
            "extension-method-keeping-its-receiver" => Judge(Fresh(), Run(Call(ExtensionMethod(cache, "Hold", f.Unit, self => [Run(Assign(Static(shared), Ref(self)))]), Ref(c), 0)), Return(Ref(c, 37))),
            "extension-property-keeping-its-receiver" => Judge(Fresh(), Run(ExtensionRead(cache, self => Assign(Static(shared), Ref(self)), Ref(c))), Return(Ref(c, 37))),
            "pure-member-handing-back-its-receiver" => Stores(value => Call(Method(cache, "Me", cache, HandBuiltModel.Block(Return(This(cache))), Public with { IsPure = true }), value, 0)),
            "ref-returning-call" => Judge(Return(Call(Method(f.Probe, "Slot", cache, HandBuiltModel.Block(Return(Static(shared))), Public with { IsStatic = true, IsRef = true }), null, 37))),
            "extension-method-writing-its-receiver" => Judge(Fresh(), Run(Call(ExtensionMethod(cache, "Fill", f.Unit, self => [Run(Assign(Get(Ref(self), n), HandBuiltModel.Literal(f.Int, 1L)))]), Ref(c), 0)), Return(Ref(c, 37))),
            "extension-property-reading-its-receiver" => Judge(Fresh(), Run(ExtensionRead(cache, self => Get(Ref(self), n), Ref(c))), Return(Ref(c, 37))),
            "pure-extension-method-with-a-plain-result" => PureExtensionMethodWithAPlainResult(),
            "user-operator-borrowing-its-operands" => Judge(Fresh(), Run(BorrowingOperator(cache, Ref(c))), Return(Ref(c, 37))),
            "setter-that-keeps-nothing" => SetterThatKeepsNothing(),
            "indexer-on-a-fresh-local-that-keeps-nothing" => IndexerOnAFreshLocal(),
            "pattern-binding-of-a-fresh-local" => PatternBindingOfAFreshLocal(),
            "switch-of-fresh-values" => Judge(Return(new SwitchExpression(HandBuiltModel.Node(37), Get(This(cache), n), [CatchAll(New(cache))], cache))),
            _ => throw new ArgumentException($"no fresh-clone fragment named '{name}'", nameof(name)),
        };
    }

    private LocalDeclarationStatement Fresh()
    {
        return Declare(c, New(cache));
    }

    private IReadOnlyList<Diagnostic> Stores(Func<Expression, Expression> stored)
    {
        return Judge(Fresh(), Run(Assign(Static(shared), stored(Ref(c)))), Return(Ref(c, 37)));
    }

    private SwitchArm CatchAll(Expression result)
    {
        return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int, null), null, result);
    }

    private static ExtensionBlock Block(IMistType receiver)
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = receiver, Receiver = new LocalVariable("self", receiver) };
    }

    private static Method ExtensionMethod(IMistType receiver, string name, IMistType returns, Func<LocalVariable, Statement[]> body, MemberModifiers? modifiers = null)
    {
        var block = Block(receiver);
        var method = new Method(name, returns, [], modifiers ?? Public) { DeclaringBlock = block, Body = HandBuiltModel.Block(body(block.Receiver!)) };
        block.MethodsList.Add(method);
        return method;
    }

    private ExtensionPropertyAccessExpression ExtensionRead(IMistType receiver, Func<LocalVariable, Expression> read, Expression on)
    {
        var block = Block(receiver);
        var property = new Property("Level", f.Int, Public) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(read(block.Receiver!)), Return(HandBuiltModel.Literal(f.Int, 1L))) } };
        block.PropertiesList.Add(property);
        return new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), on, property, "Carrier", f.Int) { Block = block };
    }

    private BinaryExpression BorrowingOperator(ClassType operand, Expression left)
    {
        var a = Input("a", operand, OwnershipKind.Borrowed);
        var b = Input("b", operand, OwnershipKind.Borrowed);
        var greater = new Operator(OperatorKind.GreaterThan, f.Bool, [a.Parameter!, b.Parameter!], Public with { IsStatic = true })
        {
            DeclaringType = operand,
            Body = HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Bool))),
        };
        operand.OperatorsList.Add(greater);
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.GreaterThan, New(operand), f.Bool) { Operator = greater };
    }

    private IReadOnlyList<Diagnostic> CompoundUserOperator()
    {
        var holder = Class("Holder");
        var item = Field(holder, "Item", cache);
        var h = Input("h", holder);
        var a = Input("a", cache);
        var plus = new Operator(OperatorKind.Plus, holder, [h.Parameter!, a.Parameter!], Public with { IsStatic = true })
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(Run(Assign(Get(Ref(h), item), Ref(a))), Return(Ref(h))),
        };
        holder.OperatorsList.Add(plus);
        var held = new LocalVariable("held", holder);
        var add = new CompoundAssignmentExpression(HandBuiltModel.Node(), Ref(held), BinaryOperatorKind.Add, Ref(c), holder, plus, IncrementForm.None);
        return Judge(Fresh(), Declare(held, New(holder)), Run(add), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> StoredThroughARefParameter()
    {
        var slot = Input("slot", cache, isRef: true);
        var x = new LocalVariable("x", cache);
        var make = Method(f.Probe, "Make", cache, HandBuiltModel.Block(Declare(x, New(cache)), Run(Assign(Ref(slot), Ref(x))), Return(Ref(x))), Public with { IsStatic = true }, slot.Parameter!);
        return Judge(Return(Call(make, null, 37, Static(shared))));
    }

    private IReadOnlyList<Diagnostic> StoredThroughARefLocal()
    {
        var r = new LocalVariable("r", cache) { IsRef = true };
        return Judge(Fresh(), Declare(r, Static(shared)), Run(Assign(Ref(r), Ref(c))), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> StructCopyStored()
    {
        var bag = Struct("Bag");
        _ = Field(bag, "Items", cache);
        var kept = Field(bag, "Kept", bag, isStatic: true);
        var b = new LocalVariable("b", bag);
        var copy = new LocalVariable("copy", bag);
        return f.Analyze(new CloneFreshnessAnalyzer(), Clone(bag, Declare(b, New(bag)), Declare(copy, Ref(b)), Run(Assign(Static(kept), Ref(copy))), Return(Ref(b, 37))));
    }

    private IReadOnlyList<Diagnostic> PureExtensionMethodWithAPlainResult()
    {
        var of = Input("of", cache);
        var measure = Method(f.Probe, "Measure", f.Int, HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int, 1L))), Public with { IsStatic = true }, of.Parameter!);
        var size = ExtensionMethod(cache, "Size", f.Int, self => [Return(Call(measure, null, 0, Ref(self)))], Public with { IsPure = true });
        return Judge(Fresh(), Run(Call(size, Ref(c), 0)), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> SetterThatKeepsNothing()
    {
        var setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Get(This(cache), n), HandBuiltModel.Literal(f.Int, 1L)))) };
        var count = new Property("Count", f.Int, Public) { DeclaringType = cache, Setter = setter };
        cache.PropertiesList.Add(count);
        return Judge(Fresh(), Run(Assign(Get(Ref(c), count), HandBuiltModel.Literal(f.Int, 1L))), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> IndexerOnAFreshLocal()
    {
        var key = Input("key", f.Int);
        var getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(Get(This(cache), n))) };
        var indexer = new Indexer(f.Int, [key.Parameter!], Public) { DeclaringType = cache, Getter = getter };
        cache.IndexersList.Add(indexer);
        var read = new IndexExpression(HandBuiltModel.Node(), Ref(c), HandBuiltModel.Literal(f.Int, 1L), f.Int) { Indexer = indexer };
        return Judge(Fresh(), Run(read), Return(Ref(c, 37)));
    }

    private IReadOnlyList<Diagnostic> PatternBindingOfAFreshLocal()
    {
        var k = new LocalVariable("k", cache);
        return Judge(Fresh(), If(f.Is(Ref(c), k), Return(Ref(k, 37))), Return(Ref(c, 37)));
    }
}