using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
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
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IndexerReturnsFollowTheSelectedGetter(bool throughAbstract, bool overwrite)
    {
        var derived = Derived();
        var (factory, parameter, touch) = CloneFactory();
        var callable = new FunctionType([], f.Int);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, derived)), touch, callable);
        var owner = Class("Lookup");
        var getter = HandBuiltModel.Block(Return(group));
        var indexer = AddIndexer(owner, callable, new PropertyAccessor { Body = getter }, new PropertyAccessor());
        var selected = indexer;
        if(throughAbstract)
        {
            var slot = new AbstractType("ILookup", "Probe", f.Probe.Scope, null, null);
            owner.BaseAbstractTypes.Add(slot);
            selected = AddIndexer(slot, callable, new PropertyAccessor(), new PropertyAccessor());
        }

        var receiver = Ref(new LocalVariable("lookup", selected.DeclaringType!));
        var access = new IndexExpression(HandBuiltModel.Node(26), receiver, HandBuiltModel.Literal(f.Int, 0), callable) { Indexer = selected };
        var local = new LocalVariable("action", callable);
        List<Statement> statements = [new ExpressionStatement(New(owner)), new LocalDeclarationStatement(local, access)];
        if(overwrite)
        {
            statements.Add(Write(local, SafeTarget(callable)));
        }

        statements.Add(new ExpressionStatement(Invoke(local)));
        var findings = JudgeCalls(derived, [
            new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(getter, owner, MistAssembly.Synthetic, indexer),
            new(HandBuiltModel.Block([.. statements]), null, MistAssembly.Synthetic, null),
        ], [new(touch.Scope, TypeSubstitution.ForParameters([parameter], [derived]), group.Node, indexer.Scope)]);
        AssertClonePurity(findings, !overwrite);
    }

    [Theory]
    [InlineData(ProjectionUse.Invoke, true)]
    [InlineData(ProjectionUse.Overwrite, false)]
    [InlineData(ProjectionUse.Sibling, false)]
    [InlineData(ProjectionUse.Snapshot, true)]
    [InlineData(ProjectionUse.WriteThroughAlias, false)]
    [InlineData(ProjectionUse.Deconstruct, true)]
    [InlineData(ProjectionUse.Pattern, true)]
    [InlineData(ProjectionUse.Escape, true)]
    [InlineData(ProjectionUse.EscapeAndInvoke, true)]
    public void TupleStorageKeepsTargetsByProjection(ProjectionUse use, bool reaches)
    {
        var derived = Derived();
        var (factory, parameter, touch) = CloneFactory();
        var callable = new FunctionType([], f.Int);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, derived)), touch, callable);
        var tuple = new TupleType([callable, callable]);
        var named = new NamedTupleType(tuple, ["first", "second"]);
        var pair = new LocalVariable("pair", named);
        var safe = SafeTarget(callable);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [group, safe], [null, null], tuple);
        var local = new LocalVariable("action", callable);
        var other = new LocalVariable("other", callable);
        var alias = new LocalVariable("alias", callable) { IsRef = true };
        var projection = use == ProjectionUse.Sibling ? 1 : 0;
        var field = named.Fields[projection + 2];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(pair), field.Name, callable, member: new FieldResult(field, named, []));
        var invoke = new ExpressionStatement(Invoke(local));
        var snapshot = new LocalDeclarationStatement(local, read);
        var replace = new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), read, safe, callable));
        var outside = new Method("Outside", f.Int, [new Parameter("pair", named)], Public);
        var escape = new ExpressionStatement(Call(outside, null, 28, Ref(pair)));
        var pattern = new TuplePattern(HandBuiltModel.Node(),
            [new CatchAllPattern(HandBuiltModel.Node(), callable, local), new CatchAllPattern(HandBuiltModel.Node(), callable, null)], tuple, null, null);
        var condition = new IsPatternExpression(HandBuiltModel.Node(), Ref(pair), pattern, new StructType("Boolean", "System", null, null, null));
        List<Statement> statements = [new LocalDeclarationStatement(pair, literal)];
        statements.AddRange(use switch
        {
            ProjectionUse.Overwrite => [snapshot, Write(local, safe), invoke],
            ProjectionUse.Snapshot => [snapshot, replace, invoke],
            ProjectionUse.WriteThroughAlias => [new LocalDeclarationStatement(alias, read), Write(alias, safe), snapshot, invoke],
            ProjectionUse.Deconstruct => [new TupleDeconstructionStatement([local, other], Ref(pair)), invoke],
            ProjectionUse.Pattern => [new IfStatement(condition, HandBuiltModel.Block(invoke), null)],
            ProjectionUse.Escape => [escape],
            ProjectionUse.EscapeAndInvoke => [escape, snapshot, invoke],
            _ => [snapshot, invoke],
        });

        var findings = JudgeCalls(derived, [
            new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(HandBuiltModel.Block([.. statements]), null, MistAssembly.Synthetic, null),
        ], [new(touch.Scope, TypeSubstitution.ForParameters([parameter], [derived]), group.Node)]);
        AssertClonePurity(findings, reaches);
        if(reaches)
        {
            var refusal = Assert.Single(findings);
            var reason = use == ProjectionUse.Escape ? "dispatch unresolved because an escaped callable may be invoked" : "established dispatch";
            Assert.Contains(reason, DiagnosticRenderer.Render(refusal.Descriptor, [.. refusal.Args]), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnknownSiblingDoesNotMakeAKnownTupleCallbackEscapeItsArguments(bool invoke)
    {
        var derived = Derived();
        var (factory, parameter, touch) = CloneFactory();
        var callable = new FunctionType([], f.Int);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, derived)), touch, callable);
        var action = new Parameter("action", callable);
        var local = new LocalVariable(action.Name, callable) { Parameter = action };
        var apply = new Method("Apply", f.Int, [action], Public with { IsStatic = true })
        {
            DeclaringType = f.Probe,
            Scope = new MethodScope(f.Probe.Scope),
            Body = HandBuiltModel.Block(Return(invoke ? Invoke(local) : HandBuiltModel.Literal(f.Int, 17))),
        };
        var callback = new FunctionType([callable], f.Int);
        var target = new FunctionReferenceExpression(HandBuiltModel.Node(26), null, apply, callback);
        var pair = new TupleType([callback, f.Int]);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [target, HandBuiltModel.Literal(f.Int, 42)], [null, null], pair);
        var first = new MemberAccessExpression(HandBuiltModel.Node(), literal, "Item1", callback, member: new FieldResult(pair.PositionalFields[0], pair, []));
        var call = new InvocationExpression(HandBuiltModel.Node(), first, [group], f.Int, method: null, parameterTypes: [callable]);
        var findings = JudgeCalls(derived, [
            new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(apply.Body, f.Probe, MistAssembly.Synthetic, apply),
            new(call, null, MistAssembly.Synthetic, null),
        ], [new(touch.Scope, TypeSubstitution.ForParameters([parameter], [derived]), group.Node)]);
        AssertClonePurity(findings, invoke);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void AStaticConstructorActivatesCallableEffectsInItsHelpers(bool triggered, bool invokeInsideHelper, bool publicHelper)
    {
        var derived = Derived();
        var (factory, parameter, touch) = CloneFactory();
        var callable = new FunctionType([], f.Int);
        var dormant = Class("Dormant");
        var helperBody = HandBuiltModel.Block();
        var modifiers = Public with { IsStatic = true, Accessibility = publicHelper ? Accessibility.Public : Accessibility.Private };
        var helper = new Method("Build", invokeInsideHelper ? f.Int : callable, [], modifiers)
        {
            DeclaringType = dormant,
            Scope = new MethodScope(dormant.Scope) { IsStatic = true },
            Body = helperBody,
        };
        var argument = new TypeParameter("U", 0, helper.Scope, dormant);
        helper.TypeParametersList.Add(argument);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, publicHelper ? derived : argument)), touch, callable);
        var target = new LocalVariable("action", callable);
        helperBody.Statements = invokeInsideHelper ? [new LocalDeclarationStatement(target, group), Return(Invoke(target))] : [Return(group)];
        var build = Call(helper, null, 26);
        var initializer = new Constructor(dormant.Name, dormant, [], Public with { IsStatic = true })
        {
            DeclaringType = dormant,
            Scope = new MethodScope(dormant.Scope) { IsStatic = true },
            Body = invokeInsideHelper ? HandBuiltModel.Block(new ExpressionStatement(build))
                : HandBuiltModel.Block(new LocalDeclarationStatement(target, build), new ExpressionStatement(Invoke(target))),
        };
        dormant.ConstructorsList.Add(initializer);
        var trigger = AddMethod(dormant, "Trigger", f.Int, Public with { IsStatic = true });
        var activate = new FunctionReferenceExpression(HandBuiltModel.Node(27),
            new TypeReferenceExpression(HandBuiltModel.Node(), dormant), trigger, callable);
        var local = new LocalVariable("activate", callable);
        var root = HandBuiltModel.Block(new LocalDeclarationStatement(local, activate), Write(local, triggered ? activate : SafeTarget(callable)),
            new ExpressionStatement(Invoke(local)));
        var findings = JudgeCalls(derived, [
            new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(helperBody, dormant, MistAssembly.Synthetic, helper),
            new(initializer.Body, dormant, MistAssembly.Synthetic, initializer),
            new(root, null, MistAssembly.Synthetic, null),
        ], [
            new(touch.Scope, TypeSubstitution.ForParameters([parameter], [publicHelper ? derived : argument]), group.Node, helper.Scope),
            new(helper.Scope, TypeSubstitution.ForParameters([argument], [derived]), build.Node, initializer.Scope),
        ]);
        AssertClonePurity(findings, triggered);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AHelperCanBeReachedByADelegateIndependentlyOfAnInitializer(bool alsoInInitializer, bool invoked)
    {
        var derived = Derived();
        var (factory, parameter, touch) = CloneFactory();
        var callable = new FunctionType([], f.Int);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(25),
            new TypeReferenceExpression(HandBuiltModel.Node(), Closed(factory, derived)), touch, callable);
        var action = new LocalVariable("action", callable);
        var helper = new Method("Helper", f.Int, [], Public with { IsStatic = true })
        {
            DeclaringType = f.Probe,
            Scope = new MethodScope(f.Probe.Scope) { IsStatic = true },
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(action, group), Return(Invoke(action))),
        };
        var target = new FunctionReferenceExpression(HandBuiltModel.Node(26), null, helper, callable);
        var local = new LocalVariable("helper", callable);
        var root = HandBuiltModel.Block(new LocalDeclarationStatement(local, target), Write(local, invoked ? target : SafeTarget(callable)),
            new ExpressionStatement(Invoke(local)));
        List<SourceRoot> bodies = [
            new(touch.Body!, factory, MistAssembly.Synthetic, touch),
            new(helper.Body, f.Probe, MistAssembly.Synthetic, helper),
            new(root, null, MistAssembly.Synthetic, null),
        ];
        if(alsoInInitializer)
        {
            var owner = Class("Dormant");
            var initializer = new Constructor(owner.Name, owner, [], Public with { IsStatic = true })
            {
                DeclaringType = owner,
                Scope = new MethodScope(owner.Scope) { IsStatic = true },
                Body = HandBuiltModel.Block(new ExpressionStatement(Call(helper, null, 27))),
            };
            owner.ConstructorsList.Add(initializer);
            bodies.Add(new(initializer.Body, owner, MistAssembly.Synthetic, initializer));
        }

        var findings = JudgeCalls(derived, [.. bodies], [new(touch.Scope, TypeSubstitution.ForParameters([parameter], [derived]), group.Node, helper.Scope)]);
        AssertClonePurity(findings, invoked);
    }

    private FunctionReferenceExpression SafeTarget(FunctionType type)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), null, new Method("Safe", f.Int, [], Public), type);
    }

    private Finding[] JudgeCalls(ClassType derived, SourceRoot[] bodies, MemberClosing[] closings)
    {
        var box = PureBox();
        var (_, _, invocation) = Through();
        return Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), closings, [box, derived]));
    }

    public enum ProjectionUse
    {
        Invoke,
        Overwrite,
        Sibling,
        Snapshot,
        WriteThroughAlias,
        Deconstruct,
        Pattern,
        Escape,
        EscapeAndInvoke,
    }
}