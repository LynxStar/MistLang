using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed partial class CloneSlotPurityTests
{
    [Theory]
    [InlineData(CallableUse.RecursiveLocal, false)]
    [InlineData(CallableUse.RecursiveLocal, true)]
    [InlineData(CallableUse.RecursiveRef, false)]
    [InlineData(CallableUse.RecursiveRef, true)]
    [InlineData(CallableUse.RecursiveCapture, false)]
    [InlineData(CallableUse.RecursiveCapture, true)]
    [InlineData(CallableUse.MemberRef, false)]
    [InlineData(CallableUse.MemberRef, true)]
    [InlineData(CallableUse.SealedInstanceRef, false)]
    [InlineData(CallableUse.SealedInstanceRef, true)]
    [InlineData(CallableUse.InstanceRef, false)]
    [InlineData(CallableUse.InstanceRef, true)]
    [InlineData(CallableUse.MemberRefResult, false)]
    [InlineData(CallableUse.MemberRefResult, true)]
    [InlineData(CallableUse.PublicRefResult, false)]
    [InlineData(CallableUse.PublicRefResult, true)]
    [InlineData(CallableUse.PublicInstanceRefResult, false)]
    [InlineData(CallableUse.PublicInstanceRefResult, true)]
    [InlineData(CallableUse.MemberReturn, false)]
    [InlineData(CallableUse.MemberReturn, true)]
    [InlineData(CallableUse.PublicReturnOverwrite, false)]
    [InlineData(CallableUse.PublicReturnDiscard, false)]
    [InlineData(CallableUse.PublicReturnInvoke, true)]
    [InlineData(CallableUse.PublicReturnSavedCopy, true)]
    [InlineData(CallableUse.PublicReturnEscapedFactory, true)]
    [InlineData(CallableUse.LibraryReturnOverwrite, true)]
    [InlineData(CallableUse.MethodValue, false)]
    [InlineData(CallableUse.MethodValue, true)]
    [InlineData(CallableUse.LambdaValue, false)]
    [InlineData(CallableUse.LambdaValue, true)]
    [InlineData(CallableUse.LambdaCopy, false)]
    [InlineData(CallableUse.LambdaCopy, true)]
    [InlineData(CallableUse.LambdaEscape, false)]
    [InlineData(CallableUse.LambdaEscape, true)]
    [InlineData(CallableUse.OptionalLambdaReturn, false)]
    [InlineData(CallableUse.OptionalLambdaReturn, true)]
    [InlineData(CallableUse.SwitchMethodBinding, false)]
    [InlineData(CallableUse.SwitchMethodBinding, true)]
    [InlineData(CallableUse.SwitchLambdaBinding, false)]
    [InlineData(CallableUse.SwitchLambdaBinding, true)]
    [InlineData(CallableUse.ConditionBinding, false)]
    [InlineData(CallableUse.ConditionBinding, true)]
    public void MethodBodyDispatchRequiresAReachingCallable(CallableUse use, bool reaches)
    {
        var derived = Derived();
        var box = PureBox();
        var factory = Class("Factory");
        var parameter = new TypeParameter("T", 0, factory.Scope, factory);
        parameter.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(parameter)));
        factory.TypeParametersList.Add(parameter);
        var clone = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var touch = new Method("Touch", f.Int, [], Public with { IsStatic = true })
        {
            DeclaringType = factory,
            Scope = new MethodScope(factory.Scope),
            Body = HandBuiltModel.Block(new ExpressionStatement(clone)),
        };
        var type = new FunctionType([], f.Int);
        var factoryType = new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, derived));
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25), factoryType, touch, type);
        var direct = Call(touch, factoryType, 26);
        var ordinary = new FunctionReferenceExpression(HandBuiltModel.Node(), null, new Method("Safe", f.Int, [], Public), type);
        var local = new LocalVariable("touch", type);
        var usesLambda = use is CallableUse.LambdaValue or CallableUse.LambdaCopy or CallableUse.LambdaEscape
            or CallableUse.OptionalLambdaReturn or CallableUse.SwitchLambdaBinding;
        List<SourceRoot> bodies = [new(touch.Body, factory, MistAssembly.Synthetic, touch)];
        var root = use switch
        {
            CallableUse.RecursiveLocal => RecursiveActivation(local, ordinary, group, reaches, use),
            CallableUse.RecursiveRef or CallableUse.RecursiveCapture => RecursiveActivation(local, ordinary, group, reaches, use),
            CallableUse.MemberRef or CallableUse.SealedInstanceRef or CallableUse.InstanceRef =>
                MemberRefActivation(local, ordinary, group, reaches, use, bodies),
            CallableUse.MemberReturn or CallableUse.MemberRefResult or CallableUse.PublicRefResult or CallableUse.PublicInstanceRefResult =>
                MemberResultActivation(local, ordinary, group, reaches, use, bodies),
            CallableUse.PublicReturnOverwrite or CallableUse.PublicReturnDiscard or CallableUse.PublicReturnInvoke
                or CallableUse.PublicReturnSavedCopy or CallableUse.PublicReturnEscapedFactory or CallableUse.LibraryReturnOverwrite =>
                PublicReturnActivation(local, ordinary, group, use, bodies),
            CallableUse.LambdaValue or CallableUse.LambdaCopy or CallableUse.LambdaEscape =>
                LambdaActivation(local, ordinary, direct, reaches, use),
            CallableUse.OptionalLambdaReturn => OptionalLambdaActivation(local, ordinary, direct, reaches, bodies),
            CallableUse.SwitchMethodBinding or CallableUse.SwitchLambdaBinding or CallableUse.ConditionBinding =>
                PatternActivation(local, ordinary, usesLambda ? new LambdaExpression(HandBuiltModel.Node(), [], direct, null, false, type) : group,
                    reaches, use),
            _ => HandBuiltModel.Block(new LocalDeclarationStatement(local, group),
                Write(local, reaches ? group : ordinary), new ExpressionStatement(Invoke(local))),
        };
        bodies.Add(new(root, null, MistAssembly.Synthetic, null));
        var site = usesLambda ? direct.Node : group.Node;
        List<MemberClosing> closings = [new(touch.Scope, TypeSubstitution.ForParameters([parameter], [derived]), site)];
        var (_, _, invocation) = Through();
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), closings, [box, derived]));
        AssertClonePurity(findings, reaches);
    }

    private Block PatternActivation(LocalVariable local, Expression ordinary, Expression callable, bool reaches, CallableUse use)
    {
        var binding = new LocalVariable("selected", local.Type);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), local.Type, binding);
        var zero = HandBuiltModel.Literal(f.Int, 0);
        var declaration = new LocalDeclarationStatement(local, callable);
        if(use == CallableUse.ConditionBinding)
        {
            var boolean = new StructType("Boolean", "System", null, null, null);
            var condition = new IsPatternExpression(HandBuiltModel.Node(), Ref(local), pattern, boolean);
            Expression result = reaches ? Invoke(binding) : zero;
            return HandBuiltModel.Block(declaration, new IfStatement(condition, HandBuiltModel.Block(new ExpressionStatement(result)), null));
        }

        var fallback = new CatchAllPattern(HandBuiltModel.Node(), local.Type, null);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(local),
            [new SwitchArm(HandBuiltModel.Node(), pattern, null, Invoke(binding)), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], f.Int);
        return reaches
            ? HandBuiltModel.Block(declaration, new ExpressionStatement(choice))
            : HandBuiltModel.Block(declaration, Write(local, ordinary), new ExpressionStatement(choice));
    }

    private Block RecursiveActivation(LocalVariable local, Expression ordinary, Expression group, bool reaches, CallableUse use)
    {
        var byRef = use == CallableUse.RecursiveRef;
        var captured = use == CallableUse.RecursiveCapture;
        var boolean = new StructType("Boolean", "System", null, null, null);
        var change = new LocalVariable("change", boolean);
        var input = new LocalVariable("input", local.Type) { IsRef = byRef };
        var body = HandBuiltModel.Block();
        var recurse = new Method("Recurse", f.Int, [], Public) { Body = body };
        var yes = HandBuiltModel.Literal(boolean, true);
        var no = HandBuiltModel.Literal(boolean, false);
        var result = HandBuiltModel.Literal(f.Int, 0);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Invoke(local), null, false, local.Type);
        var first = use switch
        {
            CallableUse.RecursiveRef => HandBuiltModel.Block(new ExpressionStatement(Call(recurse, null, 27, no, Ref(local))),
                new ReturnStatement(Invoke(local), f.Int)),
            CallableUse.RecursiveCapture => HandBuiltModel.Block(Write(local, reaches ? group : ordinary),
                new ReturnStatement(Call(recurse, null, 27, no, lambda), f.Int)),
            _ => HandBuiltModel.Block(Write(local, reaches ? group : ordinary), new ExpressionStatement(Call(recurse, null, 27, no)),
                new ReturnStatement(Invoke(local), f.Int)),
        };
        var second = use switch
        {
            CallableUse.RecursiveRef => HandBuiltModel.Block(Write(input, reaches ? group : ordinary), new ReturnStatement(result, f.Int)),
            CallableUse.RecursiveCapture => HandBuiltModel.Block(new ReturnStatement(Invoke(input), f.Int)),
            _ => HandBuiltModel.Block(new ReturnStatement(result, f.Int)),
        };
        body.Statements = [new LocalDeclarationStatement(local, ordinary), new IfStatement(Ref(change), first, second)];

        var initial = new LocalVariable("initial", local.Type);
        var unused = new LocalVariable("unused", local.Type);
        var initialCall = byRef || captured ? Call(recurse, null, 28, yes, Ref(initial)) : Call(recurse, null, 28, yes);
        return HandBuiltModel.Block(new LocalDeclarationStatement(initial, ordinary), new LocalDeclarationStatement(unused, group),
            new LocalFunctionStatement(recurse, byRef || captured ? [change, input] : [change]), new ExpressionStatement(initialCall));
    }

    private Block MemberRefActivation(LocalVariable local, Expression ordinary, Expression group, bool reaches,
        CallableUse use, List<SourceRoot> bodies)
    {
        var isStatic = use == CallableUse.MemberRef;
        var owner = Class("Setter");
        owner.Modifiers = owner.Modifiers with { IsSealed = use == CallableUse.SealedInstanceRef };
        var parameter = new Parameter("target", local.Type, new ParameterModifier(IsReadonly: false, IsRef: true, Ownership: default));
        var alias = new LocalVariable(parameter.Name, parameter.Type) { Parameter = parameter, IsRef = true };
        var modifiers = isStatic ? Public with { IsStatic = true, Accessibility = Accessibility.Private } : Public;
        var method = new Method("SetSafe", f.Int, [parameter], modifiers)
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = reaches ? HandBuiltModel.Block() : HandBuiltModel.Block(Write(alias, ordinary)),
        };
        bodies.Add(new(method.Body, owner, MistAssembly.Synthetic, method));
        return HandBuiltModel.Block(new LocalDeclarationStatement(local, group),
            new ExpressionStatement(Call(method, isStatic ? null : New(owner), 29, Ref(local))), new ExpressionStatement(Invoke(local)));
    }

    private Block LambdaActivation(LocalVariable local, Expression ordinary, InvocationExpression direct, bool reaches, CallableUse use)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], direct, null, false, local.Type);
        var saved = new LocalVariable("saved", local.Type);
        List<Statement> statements = [new LocalDeclarationStatement(local, lambda)];
        if(use == CallableUse.LambdaCopy)
        {
            statements.Add(new LocalDeclarationStatement(saved, reaches ? Ref(local) : ordinary));
        }

        if(!reaches || use == CallableUse.LambdaCopy)
        {
            statements.Add(Write(local, ordinary));
        }

        var escape = new Method("Escape", f.Int, [new Parameter("callable", local.Type, default)], Public);
        var observe = use switch
        {
            CallableUse.LambdaCopy => Invoke(saved),
            CallableUse.LambdaEscape => Call(escape, null, 30, Ref(local)),
            _ => Invoke(local),
        };
        statements.Add(new ExpressionStatement(observe));
        return HandBuiltModel.Block([.. statements]);
    }

    private Block OptionalLambdaActivation(LocalVariable local, Expression ordinary, InvocationExpression direct, bool reaches,
        List<SourceRoot> bodies)
    {
        var optional = f.Model.Interner.GetOrCreateUnionType([local.Type, new StructType("Void", "Standard", null, null, null)]);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], direct, null, false, local.Type);
        var modifiers = Public with { IsStatic = true, Accessibility = Accessibility.Private };
        var make = new Method("Make", optional, [], modifiers)
        {
            DeclaringType = f.Probe,
            Scope = new MethodScope(f.Probe.Scope),
            Body = HandBuiltModel.Block(new ReturnStatement(lambda, optional)),
        };
        var relay = new Method("Relay", optional, [], modifiers)
        {
            DeclaringType = f.Probe,
            Scope = new MethodScope(f.Probe.Scope),
            Body = HandBuiltModel.Block(Return(Call(make, null, 31))),
        };
        bodies.Add(new(make.Body, f.Probe, MistAssembly.Synthetic, make));
        bodies.Add(new(relay.Body, f.Probe, MistAssembly.Synthetic, relay));

        var result = new CoalesceExpression(HandBuiltModel.Node(), Call(relay, null, 32), ordinary, local.Type);
        List<Statement> statements = [new LocalDeclarationStatement(local, result)];
        if(!reaches)
        {
            statements.Add(Write(local, ordinary));
        }

        statements.Add(new ExpressionStatement(Invoke(local)));
        return HandBuiltModel.Block([.. statements]);
    }

    private Block MemberResultActivation(LocalVariable local, Expression ordinary, Expression group, bool reaches,
        CallableUse use, List<SourceRoot> bodies)
    {
        var byRef = use != CallableUse.MemberReturn;
        var isStatic = use != CallableUse.PublicInstanceRefResult;
        var accessibility = use is CallableUse.PublicRefResult or CallableUse.PublicInstanceRefResult ? Accessibility.Public : Accessibility.Private;
        var owner = f.Probe;
        if(!isStatic)
        {
            owner = Class("Setter");
            owner.Modifiers = owner.Modifiers with { IsSealed = true };
        }

        var parameter = new Parameter("target", local.Type, new ParameterModifier(IsReadonly: false, IsRef: true, Ownership: default));
        var alias = new LocalVariable(parameter.Name, parameter.Type) { Parameter = parameter, IsRef = true };
        var method = new Method("Make", byRef ? f.Int : local.Type, byRef ? [parameter] : [],
            Public with { IsStatic = isStatic, Accessibility = accessibility })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = byRef ? HandBuiltModel.Block(Write(alias, group)) : HandBuiltModel.Block(new ReturnStatement(group, local.Type)),
        };
        bodies.Add(new(method.Body, owner, MistAssembly.Synthetic, method));
        List<Statement> statements = byRef
            ? [new LocalDeclarationStatement(local, ordinary), new ExpressionStatement(Call(method, isStatic ? null : New(owner), 29, Ref(local)))]
            : [new LocalDeclarationStatement(local, Call(method, null, 29))];
        if(!reaches)
        {
            statements.Add(Write(local, ordinary));
        }

        statements.Add(new ExpressionStatement(Invoke(local)));
        return HandBuiltModel.Block([.. statements]);
    }

    private static ExpressionStatement Write(LocalVariable target, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(target), value, target.Type));
    }

    private Block PublicReturnActivation(LocalVariable local, Expression ordinary, Expression group, CallableUse use,
        List<SourceRoot> bodies)
    {
        var assembly = new MistAssembly("Probe", MistAssemblyKind.Self) { IsLibrary = use == CallableUse.LibraryReturnOverwrite };
        var modifiers = Public with { IsStatic = true };
        var make = new Method("Make", local.Type, [], modifiers)
        {
            DeclaringType = f.Probe,
            Scope = new MethodScope(f.Probe.Scope),
            Body = HandBuiltModel.Block(new ReturnStatement(group, local.Type)),
        };
        var relay = new Method("Relay", local.Type, [], modifiers)
        {
            DeclaringType = f.Probe,
            Scope = new MethodScope(f.Probe.Scope),
            Body = HandBuiltModel.Block(new ReturnStatement(Call(make, null, 29), local.Type)),
        };
        bodies.Add(new(make.Body, f.Probe, assembly, make));
        bodies.Add(new(relay.Body, f.Probe, assembly, relay));
        var result = Call(relay, null, 30);
        var store = new LocalDeclarationStatement(local, result);
        var saved = new LocalVariable("saved", local.Type);
        var factoryType = new FunctionType([], local.Type);
        var passOutside = new Method("PassOutside", f.Int, [new Parameter("factory", factoryType)], modifiers);
        return use switch
        {
            CallableUse.PublicReturnDiscard => HandBuiltModel.Block(new ExpressionStatement(result)),
            CallableUse.PublicReturnInvoke => HandBuiltModel.Block(new ExpressionStatement(
                new InvocationExpression(HandBuiltModel.Node(), result, [], f.Int, method: null, parameterTypes: []))),
            CallableUse.PublicReturnSavedCopy => HandBuiltModel.Block(store, new LocalDeclarationStatement(saved, Ref(local)),
                Write(local, ordinary), new ExpressionStatement(Invoke(saved))),
            CallableUse.PublicReturnEscapedFactory => HandBuiltModel.Block(new ExpressionStatement(Call(passOutside, null, 31,
                new FunctionReferenceExpression(HandBuiltModel.Node(), null, relay, factoryType)))),
            _ => HandBuiltModel.Block(store, Write(local, ordinary), new ExpressionStatement(Invoke(local))),
        };
    }

    private InvocationExpression Invoke(LocalVariable target)
    {
        return new InvocationExpression(HandBuiltModel.Node(), Ref(target), [], f.Int, method: null, parameterTypes: []);
    }

    public enum CallableUse
    {
        RecursiveLocal,
        RecursiveRef,
        RecursiveCapture,
        MemberRef,
        SealedInstanceRef,
        InstanceRef,
        MemberRefResult,
        PublicRefResult,
        PublicInstanceRefResult,
        MemberReturn,
        PublicReturnOverwrite,
        PublicReturnDiscard,
        PublicReturnInvoke,
        PublicReturnSavedCopy,
        PublicReturnEscapedFactory,
        LibraryReturnOverwrite,
        MethodValue,
        LambdaValue,
        LambdaCopy,
        LambdaEscape,
        OptionalLambdaReturn,
        SwitchMethodBinding,
        SwitchLambdaBinding,
        ConditionBinding,
    }
}