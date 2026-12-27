using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed partial class CloneSlotPurityTests
{
    [Theory]
    [InlineData(AbstractFactoryUse.UnusedGroup, false)]
    [InlineData(AbstractFactoryUse.OverwrittenGroup, false)]
    [InlineData(AbstractFactoryUse.DiscardedResult, false)]
    [InlineData(AbstractFactoryUse.InvokedResult, true)]
    [InlineData(AbstractFactoryUse.OverwrittenDirectResult, false)]
    [InlineData(AbstractFactoryUse.InvokedDirectResult, true)]
    [InlineData(AbstractFactoryUse.EscapedGroup, true)]
    public void AbstractFactoryReturnsFollowTheReachingCall(AbstractFactoryUse use, bool reaches)
    {
        var derived = Derived();
        var box = PureBox();
        var (factory, typeParameter, touch) = CloneFactory();
        var instance = Class("Maker");
        var contract = new AbstractType("IMaker", "Probe", f.Probe.Scope, null, null);
        instance.BaseAbstractTypes.Add(contract);
        var callable = new FunctionType([], f.Int);
        var factoryType = new FunctionType([], callable);
        var slot = AddMethod(contract, "Make", callable, Public);
        var touchGroup = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, derived)), touch, callable);
        var make = new Method("Make", callable, [], Public)
        {
            DeclaringType = instance,
            Scope = new MethodScope(instance.Scope),
            Body = HandBuiltModel.Block(new ReturnStatement(touchGroup, callable)),
        };
        instance.MethodsList.Add(make);

        var getter = new LocalVariable("getter", factoryType);
        var result = new LocalVariable("result", callable);
        var receiver = Ref(new LocalVariable("maker", contract));
        var makeGroup = new FunctionReferenceExpression(HandBuiltModel.Node(26), receiver, slot, factoryType);
        var safe = new FunctionReferenceExpression(HandBuiltModel.Node(), null, new Method("Safe", f.Int, [], Public), callable);
        var safeFactory = new FunctionReferenceExpression(HandBuiltModel.Node(), null, new Method("SafeFactory", callable, [], Public), factoryType);
        var invokeGroup = new InvocationExpression(HandBuiltModel.Node(), Ref(getter), [], callable, method: null, parameterTypes: []);
        var outside = new Method("Outside", f.Int, [new Parameter("factory", factoryType)], Public);
        List<Statement> statements = [new ExpressionStatement(New(instance)), new LocalDeclarationStatement(getter, makeGroup)];
        statements.AddRange(use switch
        {
            AbstractFactoryUse.UnusedGroup => [],
            AbstractFactoryUse.OverwrittenGroup => [Write(getter, safeFactory), new ExpressionStatement(invokeGroup)],
            AbstractFactoryUse.DiscardedResult => [new ExpressionStatement(invokeGroup)],
            AbstractFactoryUse.InvokedResult => [new LocalDeclarationStatement(result, invokeGroup), new ExpressionStatement(Invoke(result))],
            AbstractFactoryUse.OverwrittenDirectResult => [new LocalDeclarationStatement(result, Call(slot, receiver, 27)),
                Write(result, safe), new ExpressionStatement(Invoke(result))],
            AbstractFactoryUse.InvokedDirectResult => [new LocalDeclarationStatement(result, Call(slot, receiver, 27)),
                new ExpressionStatement(Invoke(result))],
            _ => [new ExpressionStatement(Call(outside, null, 28, Ref(getter)))],
        });

        List<SourceRoot> bodies = [new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(make.Body!, instance, MistAssembly.Synthetic, make),
            new(HandBuiltModel.Block([.. statements]), null, MistAssembly.Synthetic, null)];
        MemberClosing[] closings = [new(touch.Scope!, TypeSubstitution.ForParameters([typeParameter], [derived]), touchGroup.Node, make.Scope)];
        var (_, _, invocation) = Through();
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), closings, [box, derived]));
        AssertClonePurity(findings, reaches);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, true)]
    public void AReturnedCallableKeepsItsOwnGenericClosing(bool overwrite, bool useSavedCopy, bool lambda, bool reaches)
    {
        var derived = Derived();
        var box = PureBox();
        var (factory, typeParameter, touch) = CloneFactory();
        var callable = new FunctionType([], f.Int);
        var returnBody = HandBuiltModel.Block();
        var make = new Method("Make", callable, [], Public with { IsStatic = true })
        {
            DeclaringType = f.Probe,
            Scope = new MethodScope(f.Probe.Scope),
            Body = returnBody,
        };
        var parameter = new TypeParameter("T", 0, make.Scope, f.Probe);
        make.TypeParametersList.Add(parameter);
        var touchGroup = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, parameter)), touch, callable);
        var direct = Call(touch, touchGroup.Receiver, 28);
        Expression returned = lambda ? new LambdaExpression(HandBuiltModel.Node(), [], direct, null, false, callable) : touchGroup;
        returnBody.Statements = [new ReturnStatement(returned, callable)];

        var first = Call(make, null, 26);
        var replacement = Call(make, null, 27);
        var current = new LocalVariable("current", callable);
        var saved = new LocalVariable("saved", callable);
        List<Statement> statements = [new LocalDeclarationStatement(current, first), new LocalDeclarationStatement(saved, Ref(current))];
        if(overwrite)
        {
            statements.Add(Write(current, replacement));
        }

        statements.Add(new ExpressionStatement(Invoke(useSavedCopy ? saved : current)));
        List<SourceRoot> bodies = [new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(returnBody, f.Probe, MistAssembly.Synthetic, make),
            new(HandBuiltModel.Block([.. statements]), null, MistAssembly.Synthetic, null)];
        MemberClosing[] closings = [
            new(touch.Scope!, TypeSubstitution.ForParameters([typeParameter], [parameter]), lambda ? direct.Node : touchGroup.Node, make.Scope),
            new(make.Scope!, TypeSubstitution.ForParameters([parameter], [derived]), first.Node),
            new(make.Scope!, TypeSubstitution.ForParameters([parameter], [box]), replacement.Node),
        ];
        var (_, _, invocation) = Through();
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), closings, [box, derived]));
        AssertClonePurity(findings, reaches);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AGetterReturnCountsWhenTheReturnedCallableReachesInvocation(bool union, bool reaches)
    {
        var derived = Derived();
        var box = PureBox();
        var (factory, typeParameter, touch) = CloneFactory();
        var type = new FunctionType([], f.Int);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, derived)), touch, type);
        var declared = union ? f.Model.Interner.GetOrCreateUnionType([type, f.Int]) : type;
        var property = new Property("GetTouch", declared, Public with { IsStatic = true })
        {
            Scope = new MemberScope(f.Probe.Scope),
            DeclaringType = f.Probe,
            Getter = new PropertyAccessor { ExpressionBody = group },
        };
        var local = new LocalVariable("target", declared);
        var read = new PropertyReferenceExpression(HandBuiltModel.Node(26), property);
        List<Statement> statements = [new LocalDeclarationStatement(local, read)];
        if(!reaches)
        {
            statements.Add(Write(local, new FunctionReferenceExpression(HandBuiltModel.Node(), null, new Method("Safe", f.Int, [], Public), type)));
        }

        statements.Add(new ExpressionStatement(Invoke(local)));
        List<SourceRoot> bodies = [new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(group, f.Probe, MistAssembly.Synthetic, property),
            new(HandBuiltModel.Block([.. statements]), null, MistAssembly.Synthetic, null)];
        MemberClosing[] closings = [new(touch.Scope!, TypeSubstitution.ForParameters([typeParameter], [derived]), group.Node, property.Scope)];
        var (_, _, invocation) = Through();
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), closings, [box, derived]));
        AssertClonePurity(findings, reaches);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedStaticInitializerNeedsAReachingTrigger(bool invokes)
    {
        var derived = Derived();
        var box = PureBox();
        var factory = Class("Factory");
        var type = new FunctionType([], f.Int);
        var touch = AddMethod(factory, "Touch", f.Int, Public with { IsStatic = true });
        var receiver = Ref(new LocalVariable("seed", f.ClonableOf(derived)));
        var initializer = new Constructor(factory.Name, factory, [], Public with { IsStatic = true })
        {
            DeclaringType = factory,
            Scope = new MethodScope(factory.Scope) { IsStatic = true },
            Body = HandBuiltModel.Block(new ExpressionStatement(Call(f.Slot, receiver, 20))),
        };
        factory.ConstructorsList.Add(initializer);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), factory), touch, type);
        var local = new LocalVariable("touch", type);
        var declaration = new LocalDeclarationStatement(local, group);
        var root = invokes ? HandBuiltModel.Block(declaration, new ExpressionStatement(Invoke(local))) : HandBuiltModel.Block(declaration);
        List<SourceRoot> bodies = [new(initializer.Body!, factory, MistAssembly.Synthetic, initializer),
            new(root, null, MistAssembly.Synthetic, null)];
        var (_, _, invocation) = Through();
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), [], [box, derived]));
        AssertClonePurity(findings, invokes);
    }

    private (ClassType Factory, TypeParameter Parameter, Method Touch) CloneFactory()
    {
        var factory = Class("Factory");
        var parameter = new TypeParameter("T", 0, factory.Scope, factory);
        parameter.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(parameter)));
        factory.TypeParametersList.Add(parameter);
        var touch = new Method("Touch", f.Int, [], Public with { IsStatic = true })
        {
            DeclaringType = factory,
            Scope = new MethodScope(factory.Scope),
            Body = HandBuiltModel.Block(new ExpressionStatement(Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20))),
        };
        return (factory, parameter, touch);
    }

    public enum AbstractFactoryUse
    {
        UnusedGroup,
        OverwrittenGroup,
        DiscardedResult,
        InvokedResult,
        OverwrittenDirectResult,
        InvokedDirectResult,
        EscapedGroup,
    }
}