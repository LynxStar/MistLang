using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class CallBoundaryFragments
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType cell = HandBuiltModel.OwnedClass("Cell");
    private readonly ClassType pair = HandBuiltModel.OwnedClass("Pair");
    private readonly ClassType sink = HandBuiltModel.OwnedClass("Sink");
    private readonly ClassType probe = HandBuiltModel.Class("Probe");
    private readonly ClassType integer;
    private readonly ClassType unit;
    private readonly Field n;
    private readonly Field left;
    private readonly Field kept;
    private readonly Constructor cellConstructor;
    private readonly Constructor pairConstructor;
    private readonly Constructor emptySink;
    private readonly Constructor holdingSink;
    private readonly Method count;
    private readonly Method identity;
    private readonly Method wrap;
    private readonly Method freeze;
    private readonly Method borrow;
    private readonly Method view;
    private readonly Method take;
    private readonly Method takePair;
    private readonly Method attach;
    private readonly Method close;

    public CallBoundaryFragments()
    {
        integer = model.Type("Int32");
        unit = model.Type("Void");
        n = Field(cell, "N", integer);
        left = Field(pair, "Left", cell, OwnershipKind.Owned);
        kept = Field(sink, "Kept", cell, OwnershipKind.Owned);
        cellConstructor = Constructor(cell);
        pairConstructor = Constructor(pair);
        emptySink = Constructor(sink);
        holdingSink = Constructor(sink, Taking("c", cell));
        close = new Method("Close", unit, [], default) { DeclaringType = cell, DeclaredThisTier = ThisTier.Owned };
        cell.MethodsList.Add(close);
        attach = new Method("Attach", unit, [Taking("c", cell)], default) { DeclaringType = sink, DeclaredThisTier = ThisTier.Borrowed };
        sink.MethodsList.Add(attach);
        count = Static("Count", unit, null, new Parameter("n", integer));
        identity = new Method("Id", cell, [Taking("c", cell)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = probe,
            ReturnOwnership = OwnershipKind.Owned,
        };
        probe.MethodsList.Add(identity);
        freeze = Static("Freeze", unit, null, new Parameter("c", cell, new ParameterModifier(false, false, OwnershipKind.Frozen)));
        borrow = Static("Borrow", unit, null, new Parameter("c", cell, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        view = Static("View", unit, null, new Parameter("c", cell, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));
        take = Static("Take", unit, null, new Parameter("c", cell, new ParameterModifier(false, false, OwnershipKind.Owned)));
        takePair = Static("TakePair", unit, null, Taking("p", pair));
        var x = Owned("x", cell, parameter: true);
        wrap = Static("Wrap", unit, HandBuiltModel.Block(Run(Call(take, null, 0, Ref(x)))), x.Parameter!);
    }

    public IReadOnlyList<Diagnostic> Analyze(string name)
    {
        var c = Owned("c", cell);
        var p = Owned("p", pair);
        var s = new LocalVariable("s", sink);
        var fresh = Declare(c, New(cell, cellConstructor));
        var takeValue = Run(Call(take, null, 0, Ref(c)));
        var replaced = Run(Assign(Ref(c), New(cell, cellConstructor)));

        switch(name)
        {
            case "moved-to-a-static-method-then-returned-owned":
                return Returns(cell, fresh, takeValue, Return(Ref(c, 37)));
            case "moved-to-an-instance-method-then-returned-owned":
                return Returns(cell, fresh, Declare(s, New(sink, emptySink)), Run(Call(attach, Ref(s), 0, Ref(c))), Return(Ref(c, 37)));
            case "moved-to-a-constructor-then-returned-owned":
                return Returns(cell, fresh, Declare(s, New(sink, holdingSink, Ref(c))), Return(Ref(c, 37)));
            case "moved-to-a-local-function-then-returned-owned":
                var held = Owned("held", cell, parameter: true);
                var hold = new Method("Hold", unit, [held.Parameter!], default) { Body = HandBuiltModel.Block() };
                return Returns(cell, fresh, new LocalFunctionStatement(hold, [held]), Run(Call(hold, null, 0, Ref(c))), Return(Ref(c, 37)));
            case "moved-through-a-wrapper-then-returned-owned":
                return Returns(cell, fresh, Run(Call(wrap, null, 0, Ref(c))), Return(Ref(c, 37)));
            case "moved-then-result-aliased-then-returned-owned":
                return Returns(cell, fresh, Declare(new LocalVariable("alias", cell), Call(identity, null, 0, Ref(c))), Return(Ref(c, 37)));
            case "moved-on-one-branch-then-returned-owned":
                return Returns(cell, fresh, If(HandBuiltModel.Block(takeValue)), Return(Ref(c, 37)));
            case "moved-in-a-loop-then-returned-owned":
                return Returns(cell, fresh, While(HandBuiltModel.Block(takeValue)), Return(Ref(c, 37)));
            case "moved-then-mutated-then-returned-owned":
                return Returns(cell, fresh, takeValue, Run(Assign(Access(Ref(c), n), HandBuiltModel.Literal(integer, 1L))), Return(Ref(c, 37)));
            case "moved-whole-then-copyable-field-read":
                return Returns(integer, Declare(p, New(pair, pairConstructor)), Run(Call(takePair, null, 0, Ref(p))), Return(Access(Access(Ref(p), left), n, 37)));
            case "moved-then-moved-into-an-owned-binding":
                return Body(fresh, takeValue, Declare(Owned("d", cell), Ref(c, 37)));
            case "moved-then-moved-into-an-owned-parameter":
                return Body(fresh, takeValue, Run(Call(take, null, 0, Ref(c, 37))));
            case "moved-then-consumed-as-an-owned-receiver":
                return Body(fresh, takeValue, Run(Call(close, Ref(c, 37), 0)));
            case "moved-then-moved-into-an-owned-field":
                return Body(fresh, Declare(s, New(sink, emptySink)), takeValue, Run(Assign(Access(Ref(s), kept), Ref(c, 37))));
            case "moved-owned-parameter-then-moved-into-an-owned-binding":
                var given = Owned("c", cell, parameter: true);
                var method = Static("M", unit, HandBuiltModel.Block(Run(Call(take, null, 0, Ref(given))), Declare(Owned("d", cell), Ref(given, 37))), given.Parameter!);
                return model.Analyze(new OwnershipCheckAnalyzer(), method.Body, [cell, pair, sink, probe], owner: probe, member: method);
            case "lent-to-a-frozen-parameter-then-returned-owned":
                return Returns(cell, fresh, Run(Call(freeze, null, 0, Ref(c))), Return(Ref(c, 37)));
            case "lent-to-a-borrowed-parameter-then-returned-owned":
                return Returns(cell, fresh, Run(Call(borrow, null, 0, Ref(c))), Return(Ref(c, 37)));
            case "lent-to-a-readonly-ref-parameter-then-returned-owned":
                return Returns(cell, fresh, Run(Call(view, null, 0, Ref(c))), Return(Ref(c, 37)));
            case "moved-then-replaced-then-returned-owned":
                return Returns(cell, fresh, takeValue, replaced, Return(Ref(c, 37)));
            case "moved-on-one-branch-and-replaced-there-then-returned-owned":
                return Returns(cell, fresh, If(HandBuiltModel.Block(takeValue, replaced)), Return(Ref(c, 37)));
            case "moved-in-a-loop-and-replaced-then-returned-owned":
                return Returns(cell, fresh, While(HandBuiltModel.Block(takeValue, replaced)), Return(Ref(c, 37)));
            case "copied-value-field-then-returned-owned":
                return Returns(cell, fresh, Run(Call(count, null, 0, Access(Ref(c), n))), Return(Ref(c, 37)));
            default:
                throw new ArgumentException($"no call-boundary fragment named '{name}'", nameof(name));
        }
    }

    public IReadOnlyList<Diagnostic> SameCall(string name)
    {
        var c = Owned("c", cell);
        var fresh = Declare(c, New(cell, cellConstructor));
        var owned = new ParameterModifier(false, false, OwnershipKind.Owned);
        var borrowed = new ParameterModifier(false, false, OwnershipKind.Borrowed);
        var frozen = new ParameterModifier(false, false, OwnershipKind.Frozen);
        var viewed = new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted);

        return name switch
        {
            "owned-then-owned" => Twice(c, fresh, owned, owned),
            "owned-then-frozen" => Twice(c, fresh, owned, frozen),
            "borrowed-then-frozen" => Twice(c, fresh, borrowed, frozen),
            "borrowed-then-borrowed" => Twice(c, fresh, borrowed, borrowed),
            "frozen-then-borrowed" => Twice(c, fresh, frozen, borrowed),
            "frozen-then-owned" => Twice(c, fresh, frozen, owned),
            "readonly-ref-then-owned" => Twice(c, fresh, viewed, owned),
            "readonly-ref-then-borrowed" => Twice(c, fresh, viewed, borrowed),
            "readonly-ref-then-readonly-ref" => Twice(c, fresh, viewed, viewed),
            "frozen-then-frozen" => Twice(c, fresh, frozen, frozen),
            "frozen-then-readonly-ref" => Twice(c, fresh, frozen, viewed),
            "readonly-ref-then-frozen" => Twice(c, fresh, viewed, frozen),
            "owned-into-two-constructor-parameters" =>
                Body(fresh, Run(New(pair, Constructor(pair, new Parameter("left", cell, owned), new Parameter("right", cell, owned)), Ref(c), Ref(c, 37)))),
            "receiver-then-owned-argument" => Receiver(c, fresh, ThisTier.ReadonlyRef, owned),
            "borrowing-receiver-then-frozen-argument" => Receiver(c, fresh, ThisTier.Borrowed, frozen),
            "receiver-then-frozen-argument" => Receiver(c, fresh, ThisTier.ReadonlyRef, frozen),
            "borrowed-then-returned-then-moved" => Body(fresh, Run(Call(borrow, null, 0, Ref(c))), Run(Call(borrow, null, 0, Ref(c))), Run(Call(take, null, 0, Ref(c)))),
            _ => throw new ArgumentException($"no same-call fragment named '{name}'", nameof(name)),
        };
    }

    private IReadOnlyList<Diagnostic> Twice(LocalVariable c, Statement fresh, ParameterModifier first, ParameterModifier second)
    {
        var both = Static("Both", unit, null, new Parameter("a", cell, first), new Parameter("b", cell, second));
        return Body(fresh, Run(Call(both, null, 0, Ref(c), Ref(c, 37))));
    }

    private IReadOnlyList<Diagnostic> Receiver(LocalVariable c, Statement fresh, ThisTier tier, ParameterModifier argument)
    {
        var absorb = new Method("Absorb", unit, [new Parameter("other", cell, argument)], default) { DeclaringType = cell, DeclaredThisTier = tier };
        cell.MethodsList.Add(absorb);
        return Body(fresh, Run(Call(absorb, Ref(c), 0, Ref(c, 37))));
    }

    private IReadOnlyList<Diagnostic> Returns(IMistType returned, params Statement[] statements)
    {
        var make = new Method("Make", returned, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = probe,
            ReturnOwnership = ReferenceEquals(returned, integer) ? OwnershipKind.Unrestricted : OwnershipKind.Owned,
            Body = HandBuiltModel.Block(statements),
        };
        probe.MethodsList.Add(make);
        return model.Analyze(new OwnershipCheckAnalyzer(), make.Body, [cell, pair, sink, probe], owner: probe, member: make);
    }

    private IReadOnlyList<Diagnostic> Body(params Statement[] statements)
    {
        return model.Analyze(new OwnershipCheckAnalyzer(), HandBuiltModel.Block(statements), [cell, pair, sink, probe]);
    }

    private IfStatement If(Block then)
    {
        return new IfStatement(Condition(), then, null);
    }

    private WhileStatement While(Block body)
    {
        return new WhileStatement(Condition(), body);
    }

    private Expression Condition()
    {
        return HandBuiltModel.Literal(model.Type("Boolean"));
    }

    private Method Static(string name, IMistType returns, Block? body, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true }) { DeclaringType = probe, Body = body };
        probe.MethodsList.Add(method);
        return method;
    }

    private static Constructor Constructor(ClassType owner, params Parameter[] parameters)
    {
        var constructor = new Constructor(owner.Name, owner, [.. parameters], default) { DeclaringType = owner, Body = HandBuiltModel.Block() };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static Field Field(ClassType owner, string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted)
    {
        var field = new Field(name, type, ownership, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Parameter Taking(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, OwnershipKind.Owned));
    }

    private static LocalVariable Owned(string name, IMistType type, bool parameter = false)
    {
        return new LocalVariable(name, type)
        {
            Ownership = OwnershipKind.Owned,
            Parameter = parameter ? Taking(name, type) : null,
        };
    }

    private static NewExpression New(ClassType type, Constructor constructor, params Expression[] arguments)
    {
        return new NewExpression(Node(), type, arguments, constructor, [], [.. constructor.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static InvocationExpression Call(Method method, Expression? receiver, int offset, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(Node(), method)
            : new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(Node(offset), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static LocalDeclarationStatement Declare(LocalVariable local, Expression initializer)
    {
        return new LocalDeclarationStatement(local, initializer);
    }

    private static ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    private static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(Node(), target, value, target.Type);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field, int offset = 0)
    {
        return new MemberAccessExpression(Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static LocalReferenceExpression Ref(LocalVariable local, int offset = 0)
    {
        return new LocalReferenceExpression(Node(offset), local);
    }

    private static Storm.Runtime.SyntaxNode Node(int offset = 0)
    {
        return HandBuiltModel.Node(offset);
    }
}