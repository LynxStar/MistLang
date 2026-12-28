using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class StorageWriteSummaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnfinishedConstructorUsesTheTrialChainWithoutChangingItsPriorState(bool writesStorage)
    {
        var box = InSource(new Generic("Box", "T"));
        var slot = box.ValueOf(This(box.Type));
        var target = box.Constructor([new Parameter("value", Int32)], writesStorage ? Body(Assign(slot, slot)) : Body());
        fragments.Builder.StorageWrites.MarkComplete(target);

        var chain = BindingFragments.At<ThisChainConstructorChainNode>();
        chain.Arguments = BindingFragments.Arguments(Zero());
        var body = HandBuiltModel.Block();
        var parkedStatements = body.Statements;
        var parkedArgument = Local("prior", box.T);
        IReadOnlyList<IMistType> parkedTypes = [box.T];
        IReadOnlyList<IMistType> parkedContexts = [Int32];
        IReadOnlyList<bool> parkedRefs = [true];
        var previouslySelected = writesStorage ? null : new Constructor(
            box.Type.Name, box.Type, [new Parameter("value", box.T)], DeclarationFragments.Public)
        { DeclaringType = box.Type };
        var chained = new Constructor(box.Type.Name, box.Type, [], DeclarationFragments.Public)
        {
            DeclaringType = box.Type,
            Scope = new MethodScope(box.Type.Scope),
            Body = body,
            ChainKind = ConstructorChainKind.This,
            ChainNode = chain,
            ChainedConstructor = previouslySelected,
            ChainParameterTypes = parkedTypes,
            ChainContextTypes = parkedContexts,
            ChainWrittenRef = parkedRefs,
        };
        chained.ChainArgumentsList.Add(parkedArgument);
        box.Type.ConstructorsList.Add(chained);

        Assert.Equal(writesStorage ? Set(box.T) : Set(), Writes(chained, StorageAccess.Read));
        Assert.Same(parkedStatements, body.Statements);
        Assert.Same(previouslySelected, chained.ChainedConstructor);
        Assert.Same(parkedArgument, Assert.Single(chained.ChainArgumentsList));
        Assert.Same(parkedTypes, chained.ChainParameterTypes);
        Assert.Same(parkedContexts, chained.ChainContextTypes);
        Assert.Same(parkedRefs, chained.ChainWrittenRef);
    }

    [Fact]
    public void AnImplicitTrialChainIgnoresAParkedSelectionAndArguments()
    {
        var parent = InSource(new Generic("Parent", "T"));
        var slot = parent.ValueOf(This(parent.Type));
        var target = parent.Constructor([], Body(Assign(slot, slot)));
        var parked = parent.Constructor([new Parameter("n", Int32)], Body());
        fragments.Builder.StorageWrites.MarkComplete(target);
        fragments.Builder.StorageWrites.MarkComplete(parked);
        var derived = InSource(Derived("Child", parent));
        var child = derived.Constructor([], HandBuiltModel.Block());
        child.ChainedConstructor = parked;
        child.ChainArgumentsList.Add(Local("prior", Int32));

        Assert.Equal(Set(derived.T), Writes(child, StorageAccess.Read));
        Assert.Same(parked, child.ChainedConstructor);
        _ = Assert.Single(child.ChainArgumentsList);
    }

    /// <summary>
    /// Neither direction's signature mentions T, so T can only come from the bodies the trial binds out
    /// of the syntax the declaration builder parked; the real binding later finds that parked form again.
    /// </summary>
    [Fact]
    public void AnUnfinishedAccessorIsBoundInTheTrialAndLeftAsItWasParked()
    {
        var box = InSource(new Generic("Box", "T"));
        var getter = new Block(Syntax(Touch(ThisSyntax), Return(Zero())));
        var parkedStatements = getter.Statements;
        var parkedExpression = new UnresolvedExpression(Touch(ThisSyntax));
        var lazy = new Property("Lazy", Int32, DeclarationFragments.Public)
        {
            DeclaringType = box.Type,
            Getter = new PropertyAccessor { Body = getter },
            Setter = new PropertyAccessor { ExpressionBody = parkedExpression },
        };
        box.Type.PropertiesList.Add(lazy);

        Assert.Equal(Set(box.T), Writes(lazy, StorageAccess.Read));
        Assert.Equal(Set(box.T), Writes(lazy, StorageAccess.Write));
        Assert.Same(parkedStatements, getter.Statements);
        Assert.Same(parkedExpression, lazy.Setter.ExpressionBody);
        Assert.Null(lazy.Setter.ValueParameter);
    }

    [Fact]
    public void TheTrialSetterReadsItsOwnValueAndOrdinaryBindingInstallsAFreshOne()
    {
        var box = InSource(new Generic("Box", "T"));
        var parked = new UnresolvedExpression(BindingFragments.Expression(BindingFragments.Identifier("value")));
        var setter = new PropertyAccessor { ExpressionBody = parked };
        var property = new Property("Item", Int32, DeclarationFragments.Public) { DeclaringType = box.Type, Setter = setter };
        var builder = fragments.Builder;

        var trial = BindingAttempt.Probe(builder, child =>
            BodyBinder.BindAccessorBodies(null, setter, new(Int32), [], false, property, box.Type.Scope, child));
        var bound = Assert.IsType<BoundAccessor>(trial.Setter);
        Assert.Same(bound.ValueParameter, Assert.IsType<LocalReferenceExpression>(bound.ExpressionBody).Local);
        Assert.Null(setter.ValueParameter);
        Assert.Same(parked, setter.ExpressionBody);

        BodyBinder.BindAccessors(null, setter, new(Int32), [], false, property, box.Type.Scope, builder);

        Assert.Same(setter.ValueParameter, Assert.IsType<LocalReferenceExpression>(setter.ExpressionBody).Local);
        Assert.NotSame(bound.ValueParameter, setter.ValueParameter);
    }

    [Fact]
    public void AFinishedAccessorIsReadAsItStandsAndAnAutoAccessorAnswersFromItsSignature()
    {
        var box = InSource(new Generic("Box", "T"));
        var lazy = box.Property("Lazy", box.T,
            getter: Body(Assign(box.ValueOf(This(box.Type)), box.ValueOf(This(box.Type)))),
            setter: Body(Assign(box.CountOf(This(box.Type)), Local("value", Int32))));
        var bound = lazy.Getter!.Body!.Statements;
        var item = new Property("Item", box.T, DeclarationFragments.Public)
        {
            DeclaringType = box.Type,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        box.Type.PropertiesList.Add(item);
        fragments.Builder.StorageWrites.MarkComplete(lazy);
        fragments.Builder.StorageWrites.MarkComplete(item);

        Assert.Equal(Set(box.T), Writes(lazy, StorageAccess.Read));
        Assert.Empty(Writes(lazy, StorageAccess.Write));
        Assert.Empty(Writes(item, StorageAccess.Read));
        Assert.Equal(Set(box.T), Writes(item, StorageAccess.Write));
        Assert.Same(bound, lazy.Getter.Body.Statements);
    }

    [Fact]
    public void AnUnfinishedExtensionPropertyIsBoundInTheBlocksScope()
    {
        var box = new Generic("Box", "T");
        var block = new ExtensionBlock("self", "Probe", new ExtensionScope(null), new ExtensionBlockDeclarationNode());
        var e = new TypeParameter("E", 0, block.Scope, null);
        block.TypeParametersList.Add(e);
        var receiver = Interner.GetOrCreateConstructedType(box.Type, [e]);
        block.ResolvedReceiverType = receiver;
        block.Receiver = new LocalVariable("self", receiver);
        var peek = new Property("Peek", Int32, DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor { Body = new Block(Syntax(Touch(() => BindingFragments.Identifier("self")), Return(Zero()))) },
        };
        block.PropertiesList.Add(peek);
        fragments.Built.Model.GetOrAddNamespace(block.NamespaceName).Extensions[box.Type] = [block];

        Assert.Equal(Set(e), Writes(peek, StorageAccess.Read));
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, false)]
    public void ADefaultBlockValueWritesOnlyForTheImplicitConstruction(bool finished, bool nested, bool declaresConstructor, bool expected)
    {
        var box = InSource(new Generic("Box", "T"));
        _ = box.Field("Static", box.T, isStatic: true);
        var bound = HandBuiltModel.Class("Bound");
        bound.FieldsList.Add(new Field("Side", box.T, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = bound });
        var stored = StaticField(box);
        var entry = new DefaultValueEntry(nested ? "Side" : "Value", finished
            ? Assign(stored, stored)
            : new UnresolvedExpression(StaticTouch()));
        var parked = entry.Value;
        box.Type.DefaultBlock = new DefaultBlock(
            nested ? [new DefaultBindingEntry("Value", bound, [entry], new DefaultTypeBindingDefaultFieldInitializerNode())] : [entry],
            new DefaultBlockDeclarationNode());
        var constructor = declaresConstructor ? box.Constructor([], Body()) : null;
        var outer = InSource(new Generic("Outer", "U"));
        var make = outer.Method("Make", [], Body(New(box, outer.T, constructor)));
        fragments.Builder.StorageWrites.MarkComplete(make);

        if(constructor is not null)
        {
            fragments.Builder.StorageWrites.MarkComplete(constructor);
        }

        if(finished)
        {
            fragments.Builder.StorageWrites.MarkComplete(entry);
        }

        Assert.Equal(expected ? Set(outer.T) : Set(), Writes(make, StorageAccess.Read));
        Assert.Same(parked, entry.Value);
    }

    [Fact]
    public void ADefaultReachedAtOneOfSeveralClosingsIsClassifiedByItsBody()
    {
        var box = InSource(new Generic("Box", "T"));
        var sink = new AbstractType("Sink<>", "Probe", new Scope(null), null, null) { Assembly = box.Type.Assembly };
        var element = new TypeParameter("E", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(element);
        _ = fragments.Built.Model.RegisterType(sink);
        var cell = Local("cell", Interner.GetOrCreateConstructedType(box.Type, [element]));
        var slot = new MemberAccessExpression(Node(), cell, "Value", element, member: new FieldResult(box.Value, box.Type, []));
        var observe = declare("Observe", Body());
        var store = declare("Store", Body(Assign(slot, slot)));

        foreach(var closing in new[] { Int32, String })
        {
            var closed = Interner.GetOrCreateConstructedType(sink, [closing]);

            Assert.Empty(Writes(observe.AtDefaultClosing(closed), StorageAccess.Read));
            Assert.Equal(Set(element), Writes(store.AtDefaultClosing(closed), StorageAccess.Read));
        }

        Method declare(string name, Block body)
        {
            var method = new Method(name, Int32, [new Parameter("item", element)], DeclarationFragments.Public)
            {
                DeclaringType = sink,
                Scope = new MethodScope(sink.Scope),
                Body = body,
            };
            sink.MethodsList.Add(method);
            fragments.Builder.StorageWrites.MarkComplete(method);
            return method;
        }
    }

    private static FieldReferenceExpression StaticField(Generic box)
    {
        return new FieldReferenceExpression(Node(), box.Type.FieldsList.Single(field => field.Modifiers.IsStatic));
    }

    private static ExpressionNode StaticTouch()
    {
        var assignment = (AssignmentFormExpressionNode)BindingFragments.Expression(BindingFragments.Identifier("Static"));
        assignment.Assignment.Group0 = new AssignmentNodeGroup0
        {
            Operator = BindingFragments.Token("="),
            Value = BindingFragments.Expression(BindingFragments.Identifier("Static")),
        };
        return assignment;
    }

    private IReadOnlySet<TypeParameter> Writes(object member, StorageAccess side)
    {
        Assert.True(fragments.Builder.StorageWrites.TryWrites(member, side, fragments.Builder, out var writes));
        return writes;
    }

    private Generic InSource(Generic generic)
    {
        generic.Type.Assembly = fragments.Built.Model.AddSelfAssembly("Probe");
        _ = fragments.Built.Model.RegisterType(generic.Type);
        return generic;
    }

    private static PrimaryNode ThisSyntax()
    {
        var node = BindingFragments.At<ThisExpressionPrimaryNode>();
        node.THIS = BindingFragments.Token("this");
        return node;
    }

    private static ExpressionNode Touch(Func<PrimaryNode> receiver)
    {
        var assignment = (AssignmentFormExpressionNode)BindingFragments.Expression(receiver(), ValueAccess());
        assignment.Assignment.Group0 = new AssignmentNodeGroup0
        {
            Operator = BindingFragments.Token("="),
            Value = BindingFragments.Expression(receiver(), ValueAccess()),
        };
        return assignment;
    }

    private static MemberAccessSuffixPostfixSuffixNode ValueAccess()
    {
        var suffix = BindingFragments.At<MemberAccessSuffixPostfixSuffixNode>();
        suffix.Name = BindingFragments.Token("Value");
        return suffix;
    }

    private static ExpressionNode Zero()
    {
        return BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("0") });
    }

    private static ReturnStatementStatementNode Return(ExpressionNode value)
    {
        return new ReturnStatementStatementNode { ReturnStatement = new ReturnStatementNode { Value = value } };
    }

    private static BlockNode Syntax(ExpressionNode touch, StatementNode last)
    {
        return new BlockNode
        {
            Statements = [new ExpressionStatementStatementNode { ExpressionStatement = new ExpressionStatementNode { Expression = touch } }, last],
        };
    }
}