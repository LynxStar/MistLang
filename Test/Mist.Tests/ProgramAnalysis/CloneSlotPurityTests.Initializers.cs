using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    [InlineData(InitializerMember.Getter, TriggeringUse.MemberRead, false)]
    [InlineData(InitializerMember.Getter, TriggeringUse.MemberRead, true)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.MemberRead, false)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.MemberRead, true)]
    [InlineData(InitializerMember.StaticAutoProperty, TriggeringUse.MemberRead, false)]
    [InlineData(InitializerMember.StaticAutoProperty, TriggeringUse.MemberRead, true)]
    [InlineData(InitializerMember.StaticBackingGetter, TriggeringUse.MemberRead, false)]
    [InlineData(InitializerMember.StaticBackingGetter, TriggeringUse.MemberRead, true)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.StaticCall, false)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.StaticCall, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.StaticCall, false)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.StaticCall, true)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.StaticCallWithoutConstructor, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.TypeReference, true)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.FunctionCall, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionCall, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionCall, false)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionAliasCall, true)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.FunctionAliasUnused, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionAliasUnused, true)]
    [InlineData(InitializerMember.StaticField, TriggeringUse.FunctionCallWithoutConstructor, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionOverwriteBeforeCall, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionOverwriteAfterCall, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionAliasBeforeOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionOverwriteOnOnePath, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.FunctionOverwriteOnBothPaths, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.CoalescingBeforeOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.CaptureAfterOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.CaptureCallAfterOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.CaptureCallBeforeOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.CaptureWithLaterImpureWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.CaptureWritesBeforeUse, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RefAliasAfterOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RefAliasCallAfterOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RefAliasCallBeforeOverwrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RefAliasWithLaterImpureWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RecursiveWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RecursiveNoWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.MutualRecursiveWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.MutualRecursiveNoWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RecursiveRefWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.RecursiveRefNoWrite, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.ReturnedDelegateInvoked, true)]
    [InlineData(InitializerMember.StaticConstructor, TriggeringUse.ReturnedDelegateOverwritten, true)]
    public void ACollectionInitializerCarriesItsEnclosingMemberClosingIntoAdd(InitializerMember owner, TriggeringUse trigger, bool impure)
    {
        var derived = Derived();
        var box = PureBox();
        var holder = Class("Holder");
        var element = new TypeParameter("T", 0, holder.Scope, holder);
        element.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(element)));
        holder.TypeParametersList.Add(element);
        var clone = Call(f.Slot, Ref(new LocalVariable("seed", element)), 20);
        var addBody = HandBuiltModel.Block(new ExpressionStatement(clone));
        var add = new Method("Add", new StructType("Void", "Standard", null, null, null), [new Parameter("seed", element)], Public)
        {
            DeclaringType = holder,
            Scope = new MethodScope(holder.Scope),
            Body = addBody,
        };
        holder.MethodsList.Add(add);

        var factory = Class("Factory");
        var parameter = new TypeParameter("T", 0, factory.Scope, factory);
        parameter.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(parameter)));
        factory.TypeParametersList.Add(parameter);
        var holderType = Closed(holder, parameter);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), memberName: null,
            Ref(new LocalVariable("seed", parameter)), targetType: null, add)
        {
            AddParameterTypes = [parameter],
        };
        var initializer = new NewExpression(HandBuiltModel.Node(), holderType, [], holder.ConstructorsList[0], [entry], []);
        var argument = impure ? derived : box;
        var closedFactory = Closed(factory, argument);
        var closedHolder = Closed(holder, argument);
        List<SourceRoot> bodies = [new(addBody, holder, MistAssembly.Synthetic, add)];
        List<MemberClosing> closings = [];
        var substitution = TypeSubstitution.ForParameters([parameter], [argument]);
        var initializerScope = AddInitializer(factory, holderType, initializer, closedFactory, closedHolder, owner, trigger,
            bodies, closings, substitution);
        closings.Add(new(add.Scope!, TypeSubstitution.ForParameters([element], [parameter]), entry.Node, initializerScope));
        if(trigger != TriggeringUse.MemberRead)
        {
            var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), closedFactory);
            if(trigger == TriggeringUse.TypeReference)
            {
                bodies.Add(new(receiver, null, MistAssembly.Synthetic, null));
            }
            else
            {
                var touch = AddMethod(factory, "Touch", f.Int, Public with { IsStatic = true });
                if(trigger is TriggeringUse.StaticCall or TriggeringUse.StaticCallWithoutConstructor)
                {
                    var call = Call(touch, receiver, 32);
                    closings.Add(new(touch.Scope!, substitution, call.Node));
                    bodies.Add(new(call, null, MistAssembly.Synthetic, null));
                }
                else
                {
                    AddFunctionUse(touch, receiver, trigger, substitution, bodies, closings);
                }
            }
        }

        var (_, _, invocation) = Through();
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), closings, [box, derived]));

        AssertClonePurity(findings, impure && trigger is TriggeringUse.MemberRead or TriggeringUse.StaticCall
            or TriggeringUse.FunctionCall or TriggeringUse.FunctionAliasCall or TriggeringUse.FunctionOverwriteAfterCall
            or TriggeringUse.FunctionAliasBeforeOverwrite or TriggeringUse.FunctionOverwriteOnOnePath
            or TriggeringUse.CaptureCallBeforeOverwrite or TriggeringUse.CaptureWithLaterImpureWrite
            or TriggeringUse.RefAliasCallBeforeOverwrite or TriggeringUse.RefAliasWithLaterImpureWrite
            or TriggeringUse.RecursiveWrite or TriggeringUse.MutualRecursiveWrite or TriggeringUse.RecursiveRefWrite or TriggeringUse.ReturnedDelegateInvoked);
    }

    private void AddFunctionUse(Method touch, Expression receiver, TriggeringUse trigger, TypeSubstitution substitution,
        List<SourceRoot> bodies, List<MemberClosing> closings)
    {
        var type = new FunctionType([], f.Int);
        var method = new FunctionReferenceExpression(HandBuiltModel.Node(32), receiver, touch, type);
        var ordinary = new FunctionReferenceExpression(HandBuiltModel.Node(), null,
            new Method("OrdinaryTouch", f.Int, [], Public with { IsStatic = true }), type);
        closings.Add(new(touch.Scope!, substitution, method.Node));
        if(trigger is TriggeringUse.RecursiveWrite or TriggeringUse.RecursiveNoWrite or TriggeringUse.MutualRecursiveWrite
            or TriggeringUse.MutualRecursiveNoWrite or TriggeringUse.RecursiveRefWrite or TriggeringUse.RecursiveRefNoWrite)
        {
            var root = RecursiveFunctionUse(type, ordinary, method, trigger);
            bodies.Add(new(root, null, MistAssembly.Synthetic, null));
            return;
        }

        if(trigger is TriggeringUse.ReturnedDelegateInvoked or TriggeringUse.ReturnedDelegateOverwritten)
        {
            var input = new LocalVariable("callback", type);
            var identity = new Method("Identity", type, [new Parameter("callback", type)], Public)
            {
                Body = HandBuiltModel.Block(new ReturnStatement(Ref(input), type)),
            };
            var saved = new LocalVariable("saved", type);
            List<Statement> uses = [new LocalFunctionStatement(identity, [input]), new LocalDeclarationStatement(saved, Call(identity, null, 33, method))];
            if(trigger == TriggeringUse.ReturnedDelegateOverwritten)
            {
                uses.Add(write(saved, ordinary));
            }

            uses.Add(new ExpressionStatement(invoke(saved)));
            bodies.Add(new(HandBuiltModel.Block([.. uses]), null, MistAssembly.Synthetic, null));
            return;
        }

        var storageType = trigger == TriggeringUse.CoalescingBeforeOverwrite
            ? f.Model.Interner.GetOrCreateUnionType([type, new StructType("Void", "Standard", null, null, null)])
            : type;
        var original = new LocalVariable("touch", storageType);
        var local = original;
        var restoresImpure = trigger is TriggeringUse.CaptureWithLaterImpureWrite or TriggeringUse.RefAliasWithLaterImpureWrite;
        List<Statement> statements = [new LocalDeclarationStatement(original, restoresImpure ? ordinary : method)];
        if(trigger is TriggeringUse.CaptureAfterOverwrite or TriggeringUse.RefAliasAfterOverwrite)
        {
            statements.Add(write(original, ordinary));
        }

        if(trigger is TriggeringUse.FunctionAliasCall or TriggeringUse.FunctionAliasUnused or TriggeringUse.FunctionAliasBeforeOverwrite)
        {
            local = new LocalVariable("copy", type);
            statements.Add(new LocalDeclarationStatement(local, Ref(original)));
        }

        if(trigger is TriggeringUse.RefAliasAfterOverwrite or TriggeringUse.RefAliasCallAfterOverwrite
            or TriggeringUse.RefAliasCallBeforeOverwrite or TriggeringUse.RefAliasWithLaterImpureWrite)
        {
            local = new LocalVariable("alias", type) { IsRef = true };
            statements.Add(new LocalDeclarationStatement(local, Ref(original)));
        }

        if(trigger is TriggeringUse.CaptureAfterOverwrite or TriggeringUse.CaptureCallAfterOverwrite
            or TriggeringUse.CaptureCallBeforeOverwrite or TriggeringUse.CaptureWithLaterImpureWrite)
        {
            local = new LocalVariable("call", type);
            var lambda = new LambdaExpression(HandBuiltModel.Node(), [], invoke(original), null, false, type);
            statements.Add(new LocalDeclarationStatement(local, lambda));
        }

        if(trigger == TriggeringUse.CaptureWritesBeforeUse)
        {
            var update = new LocalVariable("update", type);
            var returned = new ReturnStatement(HandBuiltModel.Literal(f.Int, 1), f.Int);
            var body = HandBuiltModel.Block(write(original, ordinary), returned);
            statements.Add(new LocalDeclarationStatement(update, new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, type)));
            statements.Add(new ExpressionStatement(invoke(update)));
        }

        switch(trigger)
        {
            case TriggeringUse.CoalescingBeforeOverwrite:
                statements.Add(new ExpressionStatement(
                    new AssignmentExpression(HandBuiltModel.Node(), Ref(original), ordinary, type, isCoalescing: true)));
                statements.Add(write(original, ordinary));
                break;
            case TriggeringUse.FunctionOverwriteBeforeCall or TriggeringUse.FunctionAliasBeforeOverwrite
                or TriggeringUse.RefAliasCallAfterOverwrite or TriggeringUse.CaptureCallAfterOverwrite:
                statements.Add(write(original, ordinary));
                break;
            case TriggeringUse.CaptureWithLaterImpureWrite:
                statements.Add(write(original, method));
                break;
            case TriggeringUse.RefAliasWithLaterImpureWrite:
                statements.Add(write(local, method));
                local = original;
                break;
            case TriggeringUse.FunctionOverwriteOnOnePath or TriggeringUse.FunctionOverwriteOnBothPaths:
                var condition = Ref(new LocalVariable("choice", new StructType("Boolean", "System", null, null, null)));
                var alternative = trigger == TriggeringUse.FunctionOverwriteOnBothPaths
                    ? HandBuiltModel.Block(write(original, ordinary)) : null;
                statements.Add(new IfStatement(condition, HandBuiltModel.Block(write(original, ordinary)), alternative));
                break;
        }

        if(trigger != TriggeringUse.FunctionAliasUnused)
        {
            statements.Add(new ExpressionStatement(invoke(local)));
        }

        if(trigger is TriggeringUse.FunctionOverwriteAfterCall or TriggeringUse.RefAliasCallBeforeOverwrite or TriggeringUse.CaptureCallBeforeOverwrite)
        {
            statements.Add(write(original, ordinary));
        }

        bodies.Add(new(HandBuiltModel.Block([.. statements]), null, MistAssembly.Synthetic, null));

        ExpressionStatement write(LocalVariable target, Expression value)
        {
            return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(target), value, type));
        }

        InvocationExpression invoke(LocalVariable target)
        {
            return new InvocationExpression(HandBuiltModel.Node(33), Ref(target), [], f.Int, method: null, parameterTypes: []);
        }
    }

    private Block RecursiveFunctionUse(FunctionType type, Expression ordinary, Expression method, TriggeringUse trigger)
    {
        var writes = trigger is TriggeringUse.RecursiveWrite or TriggeringUse.MutualRecursiveWrite or TriggeringUse.RecursiveRefWrite;
        var mutual = trigger is TriggeringUse.MutualRecursiveWrite or TriggeringUse.MutualRecursiveNoWrite;
        var byRef = trigger is TriggeringUse.RecursiveRefWrite or TriggeringUse.RecursiveRefNoWrite;
        var boolean = new StructType("Boolean", "System", null, null, null);
        var storage = new LocalVariable("touch", type);
        var alias = new LocalVariable("target", type) { IsRef = true };
        var change = new LocalVariable("change", boolean);
        var parameters = byRef ? new[] { change, alias } : [change];
        var callable = byRef ? alias : storage;
        var firstBody = HandBuiltModel.Block();
        var secondBody = HandBuiltModel.Block();
        var first = new Method("Call", f.Int, [], Public) { Body = firstBody };
        var second = mutual ? new Method("Next", f.Int, [], Public) { Body = secondBody } : first;

        List<Statement> whenTrue = [];
        if(writes)
        {
            whenTrue.Add(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(callable), method, type)));
        }

        whenTrue.Add(new ReturnStatement(invokeLocal(second, false, callable), f.Int));
        var invoke = new InvocationExpression(HandBuiltModel.Node(), Ref(callable), [], f.Int, method: null, parameterTypes: []);
        firstBody.Statements =
        [
            new IfStatement(Ref(change), HandBuiltModel.Block([.. whenTrue]), null),
            new ReturnStatement(invoke, f.Int),
        ];

        List<Statement> statements = [new LocalDeclarationStatement(storage, ordinary), new LocalFunctionStatement(first, parameters)];
        if(mutual)
        {
            secondBody.Statements = [new ReturnStatement(invokeLocal(first, false, callable), f.Int)];
            statements.Add(new LocalFunctionStatement(second, []));
        }

        statements.Add(new ExpressionStatement(invokeLocal(first, true, storage)));
        return HandBuiltModel.Block([.. statements]);

        InvocationExpression invokeLocal(Method callee, bool condition, LocalVariable target)
        {
            var literal = HandBuiltModel.Literal(boolean, condition);
            return byRef ? Call(callee, null, 34, literal, Ref(target)) : Call(callee, null, 34, literal);
        }
    }

    private static Scope AddInitializer(ClassType factory, IMistType holder, Expression initializer, ConstructedType closedFactory,
        IMistType closedHolder, InitializerMember owner, TriggeringUse trigger, List<SourceRoot> bodies, List<MemberClosing> closings,
        TypeSubstitution substitution)
    {
        Constructor? constructor = null;
        if(trigger is not (TriggeringUse.MemberRead or TriggeringUse.StaticCallWithoutConstructor
            or TriggeringUse.FunctionCallWithoutConstructor))
        {
            constructor = new Constructor(factory.Name, factory, [], Public with { IsStatic = true })
            {
                DeclaringType = factory,
                Scope = new MethodScope(factory.Scope) { IsStatic = true },
                Body = owner == InitializerMember.StaticConstructor
                    ? HandBuiltModel.Block(new ExpressionStatement(initializer))
                    : HandBuiltModel.Block(),
            };
            factory.ConstructorsList.Add(constructor);
            bodies.Add(new(constructor.Body, factory, MistAssembly.Synthetic, constructor));
        }

        if(owner == InitializerMember.StaticConstructor)
        {
            return new BodyScope(constructor!.Scope!);
        }

        var (member, memberScope, binderScope, use) = owner == InitializerMember.StaticField
            ? FieldInitializer(factory, holder, initializer, closedFactory, closedHolder)
            : PropertyInitializer(factory, holder, initializer, closedFactory, closedHolder, owner);
        bodies.Add(new(initializer, factory, MistAssembly.Synthetic, member));
        if(member is Property { Getter.ExpressionBody: BackingFieldReferenceExpression backing })
        {
            bodies.Add(new(backing, factory, MistAssembly.Synthetic, member));
        }

        if(trigger == TriggeringUse.MemberRead)
        {
            closings.Add(new(memberScope, substitution, use.Node));
            bodies.Add(new(use, null, MistAssembly.Synthetic, null));
        }

        return binderScope;
    }

    private static (object Member, Scope MemberScope, Scope BinderScope, MemberAccessExpression Use) FieldInitializer(
        ClassType factory, IMistType holder, Expression initializer, ConstructedType closedFactory, IMistType closedHolder)
    {
        var scope = new MemberScope(factory.Scope);
        var field = new Field("Shared", holder, OwnershipKind.Unrestricted, Public with { IsStatic = true })
        {
            DeclaringType = factory,
            Initializer = initializer,
            Scope = scope,
        };
        factory.FieldsList.Add(field);
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), closedFactory);
        var use = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, closedHolder,
            member: new FieldResult(field, closedFactory, []));
        return (field, scope, new BodyScope(factory.StaticInitializers), use);
    }

    private static (object Member, Scope MemberScope, Scope BinderScope, MemberAccessExpression Use) PropertyInitializer(
        ClassType factory, IMistType holder, Expression initializer, ConstructedType closedFactory, IMistType closedHolder, InitializerMember owner)
    {
        var scope = new MemberScope(factory.Scope);
        var isStatic = owner != InitializerMember.Getter;
        var hasBackingGetter = owner == InitializerMember.StaticBackingGetter;
        var getter = new PropertyAccessor { IsAuto = owner == InitializerMember.StaticAutoProperty };
        var property = new Property("Item", holder, Public with { IsStatic = isStatic })
        {
            DeclaringType = factory,
            Scope = scope,
            Getter = getter,
            Setter = hasBackingGetter ? new PropertyAccessor { IsAuto = true } : null,
            UsesBackingField = hasBackingGetter,
            Initializer = isStatic ? initializer : null,
        };
        getter.ExpressionBody = owner switch
        {
            InitializerMember.Getter => initializer,
            InitializerMember.StaticBackingGetter => new BackingFieldReferenceExpression(HandBuiltModel.Node(), property),
            _ => null,
        };
        factory.PropertiesList.Add(property);
        Expression receiver = isStatic
            ? new TypeReferenceExpression(HandBuiltModel.Node(), closedFactory)
            : new DefaultExpression(HandBuiltModel.Node(), closedFactory);
        var use = new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, closedHolder,
            member: new PropertyResult(property, closedFactory, []));
        return (property, scope, isStatic ? new BodyScope(factory.StaticInitializers) : scope, use);
    }

    public enum InitializerMember
    {
        Getter,
        StaticField,
        StaticAutoProperty,
        StaticBackingGetter,
        StaticConstructor,
    }

    public enum TriggeringUse
    {
        MemberRead,
        StaticCall,
        StaticCallWithoutConstructor,
        TypeReference,
        FunctionCall,
        FunctionAliasCall,
        FunctionAliasUnused,
        FunctionCallWithoutConstructor,
        FunctionOverwriteBeforeCall,
        FunctionOverwriteAfterCall,
        FunctionAliasBeforeOverwrite,
        FunctionOverwriteOnOnePath,
        FunctionOverwriteOnBothPaths,
        CoalescingBeforeOverwrite,
        CaptureAfterOverwrite,
        CaptureCallAfterOverwrite,
        CaptureCallBeforeOverwrite,
        CaptureWithLaterImpureWrite,
        CaptureWritesBeforeUse,
        RefAliasAfterOverwrite,
        RefAliasCallAfterOverwrite,
        RefAliasCallBeforeOverwrite,
        RefAliasWithLaterImpureWrite,
        RecursiveWrite,
        RecursiveNoWrite,
        MutualRecursiveWrite,
        MutualRecursiveNoWrite,
        RecursiveRefWrite,
        RecursiveRefNoWrite,
        ReturnedDelegateInvoked,
        ReturnedDelegateOverwritten,
    }
}