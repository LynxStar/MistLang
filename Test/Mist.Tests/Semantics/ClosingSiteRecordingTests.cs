using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ClosingSiteRecordingTests
{
    private readonly ProgramModelClass programModel = new();
    private readonly ClassType widget = new("Widget", "Probe", new Scope(null), null, null);
    private readonly AbstractType box = new("Box<>", "Probe", new Scope(null), null, null);
    private readonly BuilderContext context;
    private readonly ScopeResolver resolver;
    private readonly FileScope scope;

    public ClosingSiteRecordingTests()
    {
        var diagnostics = new DiagnosticBag();
        _ = programModel.AddSelfAssembly("Test");
        context = new BuilderContext(programModel, diagnostics, NullAmbientTypeProvider.Instance);
        _ = programModel.GetOrAddNamespace("Probe");
        _ = programModel.RegisterType(widget);
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        _ = programModel.RegisterType(box);
        scope = new FileScope(context.ScopeFor(programModel.SelfAssembly!), programModel, diagnostics);
        scope.DeclareImport("Probe");
        resolver = new ScopeResolver(context);
    }

    [Fact]
    public void AConstraintBoundCarriesItsSiteAndTheParameterItBounds()
    {
        var subject = new TypeParameter("U", 0, scope, null);
        var bound = new TypeConstraintConstraintNode { Type = new TypeReferenceNode { First = Box("Widget") } };

        new ConstraintResolver(context, resolver).ResolveConstraintList(new ConstraintListNode { Constraint = bound, Constraints = [] }, subject, scope);

        var closing = Assert.Single(programModel.ConstructorConstraintClosures.Closings);
        Assert.Equal(ClosingSite.ConstraintBound, closing.Site);
        Assert.Same(subject, closing.Subject);
    }

    [Fact]
    public void OnlyTheMarkedNameCarriesTheSiteAndAnArgumentNestedInItIsAnOrdinaryUse()
    {
        var outer = Box("Widget");
        outer.TypeArgs = new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = Box("Widget") } },
            TypeArguments = [],
        };
        programModel.ConstructorConstraintClosures.MarkSite(outer, ClosingSite.ImplementsList, widget);

        _ = resolver.Resolve(new TypeReferenceNode { First = outer }, scope);

        var sites = programModel.ConstructorConstraintClosures.Closings.ToDictionary(closing => closing.Node, closing => closing.Site);
        Assert.Equal(ClosingSite.ImplementsList, sites[outer]);
        Assert.Equal(ClosingSite.Written, Assert.Single(sites, site => !ReferenceEquals(site.Key, outer)).Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQualifiedNameMarksOnlyItsFinalTypeEvenWhenTheQualifierIsAnAlias(bool aliasQualifier)
    {
        var nested = new AbstractType("Nested<>", "Probe", box.Scope, box, null) { Modifiers = DeclarationFragments.Public };
        var nestedParameter = DeclarationFragments.Parameter(nested, nested.Scope, "U");
        box.NestedTypes.Add(nested);

        var qualifier = "Box";
        var qualifierParameter = Assert.Single(box.TypeParametersList);
        if(aliasQualifier)
        {
            var alias = new TypeAlias("Alias<>", "Probe", scope, null, BindingFragments.At<TypeAliasDeclarationNode>());
            qualifierParameter = DeclarationFragments.Parameter(alias, alias.Scope, "T");
            alias.AliasedType = new ConstructedType(box, [qualifierParameter]);
            _ = programModel.RegisterType(alias);
            qualifier = "Alias";
        }

        var at = BindingFragments.At<BaseTypeRefNode>();
        programModel.ConstructorConstraintClosures.MarkSite(at, ClosingSite.ImplementsList, widget);

        var type = Assert.IsType<ConstructedType>(resolver.ResolveNestedGeneric(
            BindingFragments.Name(qualifier), BindingFragments.TypeArguments("Widget"),
            BindingFragments.Name("Nested"), BindingFragments.TypeArguments("Widget"), scope, at));
        Assert.Same(nested, type.Definition);

        Assert.Collection(programModel.ConstructorConstraintClosures.Closings, outer =>
        {
            Assert.Same(qualifierParameter, outer.Parameter);
            Assert.Equal(ClosingSite.Written, outer.Site);
            Assert.Null(outer.Subject);
        }, outermost =>
        {
            Assert.Same(nestedParameter, outermost.Parameter);
            Assert.Equal(ClosingSite.ImplementsList, outermost.Site);
            Assert.Same(widget, outermost.Subject);
        });
    }

    [Fact]
    public void AnAliasTargetRetainsTheQualifierThatItsResolvedTypeErases()
    {
        var marker = new AbstractType("Marker", "Probe", scope, null, null);
        var nested = new TypeAlias("Mark", "Probe", box.Scope, box, BindingFragments.At<TypeAliasDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public,
            AliasedType = marker,
        };
        box.NestedTypes.Add(nested);
        var projectionDeclaration = BindingFragments.At<TypeAliasDeclarationNode>();
        var qualified = BindingFragments.At<NestedGenericSingleTypeRefSingleTypeRefNode>();
        qualified.Outer = BindingFragments.Name("Box");
        qualified.OuterArgs = BindingFragments.TypeArguments("T");
        qualified.Nested = BindingFragments.Name("Mark");
        projectionDeclaration.Type = new RefinableTypeExpressionNode
        {
            First = new RefinableSingleTypeExprNode { Type = qualified },
        };
        var projection = new TypeAlias("Projection<>", "Probe", scope, null, projectionDeclaration);
        var placeholder = DeclarationFragments.Parameter(projection, projection.Scope, "T");

        new TypeAliasBuilder(context, resolver).Build(projection);

        Assert.Same(marker, projection.AliasedType);
        Assert.Collection(projection.SubstitutionApplications, qualifier =>
        {
            Assert.False(qualifier.IsTarget);
            var construction = Assert.IsType<ConstructedType>(qualifier.Type);
            Assert.Same(box, construction.Definition);
            Assert.Same(placeholder, Assert.Single(construction.TypeArguments));
        }, final =>
        {
            Assert.True(final.IsTarget);
            Assert.Same(nested, Assert.IsType<ConstructedType>(final.Type).Definition);
        });
    }

    [Fact]
    public void AConformanceToAGenericAbstractCarriesItsSiteAndTheConformingType()
    {
        var declaration = BindingFragments.At<WithDeclarationNode>();
        declaration.TypeName = BindingFragments.Token("Widget");
        declaration.AbstractName = BindingFragments.Token("Box");
        declaration.AbstractTypeArgs = BindingFragments.TypeArguments("Widget");
        declaration.Mappings = [];
        context.PendingConformances.Add(new PendingConformance(declaration, scope, "Probe"));

        new ConformanceBuilder(context, resolver).BuildAll();

        var closing = Assert.Single(programModel.ConstructorConstraintClosures.Closings);
        Assert.Same(declaration, closing.Node);
        Assert.Equal(ClosingSite.Conformance, closing.Site);
        Assert.Same(widget, closing.Subject);
    }

    [Fact]
    public void AnUnclonedNewtypeUseRecordsItsOwnParametersClosing()
    {
        var newtype = new Newtype("Wrapped", "Probe", new Scope(null), null, BindingFragments.At<NewtypeDeclarationNode>());
        var placeholder = new TypeParameter("T", 0, newtype.Scope, newtype);
        newtype.TypeParametersList.Add(placeholder);
        var node = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>();

        programModel.ConstructorConstraintClosures.RecordType(newtype, [widget], node);

        var closing = Assert.Single(programModel.ConstructorConstraintClosures.Closings);
        Assert.Same(placeholder, closing.Parameter);
        Assert.Same(widget, closing.Argument);
        Assert.Same(widget, closing.Closing.Apply(placeholder, interner: null));
    }

    [Theory]
    [InlineData("member")]
    [InlineData("name")]
    public void AGenericTypeNamedForAStaticRecordsEverySlotItCloses(string written)
    {
        var f = new BindingFragments();
        var gauge = new ClassType("Gauge<>", "Probe", new Scope(null), null, null);
        var slot = new TypeParameter("T", 0, gauge.Scope, gauge);
        gauge.TypeParametersList.Add(slot);
        f.Register(gauge);
        var plain = HandBuiltModel.Class("Plain");
        f.Register(plain);
        Storm.Runtime.SyntaxNode node;

        if(written == "member")
        {
            var access = BindingFragments.At<GenericTypeMemberAccessExpressionPrimaryNode>();
            access.Type = BindingFragments.Name("Gauge");
            access.TypeArgs = BindingFragments.TypeArguments("Plain");
            access.Member = BindingFragments.Token("Count");
            node = access;
            _ = GenericTypeMemberBinder.BindMemberAccess(access, f.Binding, f.Builder);
        }
        else
        {
            var name = BindingFragments.At<GenericNameExpressionPrimaryNode>();
            name.Name = BindingFragments.Token("Gauge");
            name.TypeArgs = BindingFragments.TypeArguments("Plain");
            node = name;
            _ = f.Bind(name);
        }

        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.Closings);
        Assert.Same(slot, closing.Parameter);
        Assert.Same(plain, closing.Argument);
        Assert.Same(node, closing.Node);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedNongenericMethodRecordsItsReceiverClosingOnce(bool isStatic)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var integer = f.Built.Type("Int32");
        var selected = new Method("Store", f.Built.Type("Void"), [], DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        owner.MethodsList.Add(selected);
        var receiver = f.Built.Interner.GetOrCreateConstructedType(owner, [integer]);
        var at = HandBuiltModel.Node();
        var target = isStatic ? new TypeReferenceExpression(at, receiver) : f.Local("receiver", receiver);

        var group = PostfixBinder.BindMemberAccess(at, target, selected.Name, f.Binding, f.Builder);
        var invocation = PostfixBinder.BindInvocation(at, group, null, null, f.Binding, f.Builder);

        Assert.Same(selected, Assert.IsType<InvocationExpression>(invocation).Method);
        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.MemberClosings);
        Assert.Same(selected.Scope, closing.Target);
        Assert.Same(f.Scope, closing.BoundIn);
        Assert.Same(at, closing.Node);
        Assert.Same(integer, Assert.Single(closing.Substitution.Bindings).Value);
        Assert.Same(integer, closing.Substitution.Bindings[parameter]);
        Assert.Empty(f.Built.Model.ConstructorConstraintClosures.Closings);
    }

    [Fact]
    public void AConstructionRecordsTheSelectedConstructorAndItsReceiver()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var constructor = new Constructor("Outer", owner, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        owner.ConstructorsList.Add(constructor);
        f.Register(owner);
        var node = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
        node.Type = BindingFragments.Name("Outer");
        node.TypeArgs = BindingFragments.TypeArguments("Int32");

        _ = f.Bind(node);

        var registry = f.Built.Model.ConstructorConstraintClosures;
        var type = Assert.Single(registry.TypeClosings);
        Assert.Same(owner, type.Definition);
        var closing = Assert.Single(registry.MemberClosings);
        Assert.Same(constructor.Scope, closing.Target);
        Assert.Same(node, closing.Node);
        Assert.Same(f.Built.Type("Int32"), closing.Substitution.Bindings[parameter]);
    }

    [Theory]
    [InlineData("implicit", false)]
    [InlineData("explicit", false)]
    [InlineData("default", false)]
    [InlineData("implicit", true)]
    [InlineData("explicit", true)]
    [InlineData("default", true)]
    public void AConstructionClosesTheScopeContainingItsInitializerDependencies(string construction, bool defaultBlock)
    {
        var f = new BindingFragments();
        var cell = HandBuiltModel.Class("Cell<>");
        var owner = new ClassType("Outer<>", "Probe", f.Types, null, null);
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        _ = DeclarationFragments.Parameter(cell, cell.Scope, "V");
        f.Register(cell);
        f.Register(owner);
        var initialization = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
        initialization.Type = BindingFragments.Name("Cell");
        initialization.TypeArgs = BindingFragments.TypeArguments("T");
        var slot = f.Built.Interner.GetOrCreateConstructedType(cell, [parameter]);
        var value = new UnresolvedExpression(BindingFragments.Expression(initialization));
        owner.FieldsList.Add(new Field("Value", slot, OwnershipKind.Unrestricted, default)
        {
            DeclaringType = owner,
            Scope = new MemberScope(owner.Scope),
            Initializer = defaultBlock ? null : value,
        });

        if(defaultBlock)
        {
            owner.DefaultBlock = new DefaultBlock([new DefaultValueEntry("Value", value)], new DefaultBlockDeclarationNode());
        }

        MemberBinder.BindAll([owner], f.Builder);

        if(construction == "explicit")
        {
            owner.ConstructorsList.Add(new Constructor("Outer", owner, [], DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Scope = new MethodScope(owner.Scope),
            });
        }

        PrimaryNode node;
        if(construction == "default")
        {
            var expression = BindingFragments.At<DefaultExpressionPrimaryNode>();
            expression.Type = new TypeReferenceNode
            {
                First = new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("Outer"), TypeArgs = BindingFragments.TypeArguments("Int32") },
            };
            _ = Assert.IsType<DefaultExpression>(f.Bind(expression));
            node = expression;
        }
        else
        {
            var expression = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
            expression.Type = BindingFragments.Name("Outer");
            expression.TypeArgs = BindingFragments.TypeArguments("Int32");
            _ = Assert.IsType<NewExpression>(f.Bind(expression));
            node = expression;
        }

        var registry = f.Built.Model.ConstructorConstraintClosures;
        var use = Assert.Single(registry.TypeClosings, closing => ReferenceEquals(closing.Definition, cell));
        var scope = defaultBlock ? owner.DefaultInitializers : owner.InstanceInitializers;
        Assert.Same(scope, use.BoundIn!.Parent);
        Assert.Same(parameter, Assert.Single(use.Arguments));
        var initializers = registry.MemberClosings.Where(closure => ReferenceEquals(closure.Target, scope));
        if(defaultBlock && construction == "explicit")
        {
            Assert.Empty(initializers);
            return;
        }

        var closing = Assert.Single(initializers);
        Assert.Same(node, closing.Node);
        Assert.Same(f.Built.Type("Int32"), closing.Substitution.Bindings[parameter]);
    }

    [Fact]
    public void AListPatternRecordsItsCountIndexerAndSliceClosingsOnce()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Range"));
        var owner = HandBuiltModel.Class("Sequence<>");
        var slot = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var integer = f.Built.Type("Int32");
        var receiver = f.Built.Interner.GetOrCreateConstructedType(owner, [integer]);
        var count = new Property("Count", integer, DeclarationFragments.Public)
        {
            Scope = new MemberScope(owner.Scope),
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        var indexer = new Indexer(slot, [new Parameter("index", integer)], DeclarationFragments.Public)
        {
            Scope = new MemberScope(owner.Scope),
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(count);
        owner.IndexersList.Add(indexer);
        var slice = DeclarationFragments.Method(owner, "Slice", receiver);
        slice.ParametersList.AddRange([new Parameter("start", integer), new Parameter("length", integer)]);
        var node = BindingFragments.At<ListPatternPrimaryPatternNode>();
        var sliceNode = BindingFragments.At<SliceElementListPatternElementNode>();
        sliceNode.Subpattern = Pattern(BindingFragments.At<DiscardPatternPrimaryPatternNode>());
        node.Elements = new ListPatternElementListNode
        {
            ListPatternElement = new PatternElementListPatternElementNode { Pattern = Pattern(BindingFragments.At<DiscardPatternPrimaryPatternNode>()) },
            ListPatternElements = [sliceNode],
        };

        var bound = Assert.IsType<ListPattern>(PatternBinder.Bind(Pattern(node), receiver, f.Binding, f.Builder));

        Assert.False(bound.IsFailed);
        var closings = f.Built.Model.ConstructorConstraintClosures.MemberClosings;
        Assert.Equal(3, closings.Count);
        Assert.Same(node, Assert.Single(closings, closing => ReferenceEquals(closing.Target, count.Scope)).Node);
        Assert.Same(node, Assert.Single(closings, closing => ReferenceEquals(closing.Target, indexer.Scope)).Node);
        Assert.Same(sliceNode, Assert.Single(closings, closing => ReferenceEquals(closing.Target, slice.Scope)).Node);
        Assert.All(closings, closing => Assert.Same(integer, closing.Substitution.Bindings[slot]));
    }

    [Fact]
    public void AnImplicitBaseChainRecordsTheSelectedConstructorsClosing()
    {
        var f = new BindingFragments();
        var parent = HandBuiltModel.Class("Parent<>");
        var slot = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        var selected = new Constructor("Parent", parent, [], DeclarationFragments.Public)
        {
            DeclaringType = parent,
            Scope = new MethodScope(parent.Scope),
        };
        parent.ConstructorsList.Add(selected);
        var child = HandBuiltModel.Class("Child");
        var argument = f.Built.Type("Int32");
        child.BaseType = f.Built.Interner.GetOrCreateConstructedType(parent, [argument]);
        var node = BindingFragments.At<BlockNode>();
        node.Statements = [];
        var constructor = new Constructor("Child", child, [], DeclarationFragments.Public)
        {
            DeclaringType = child,
            Scope = new MethodScope(child.Scope),
            Body = new Block(node),
        };

        BodyBinder.BindDelegate(constructor, f.Builder);

        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.MemberClosings);
        Assert.Same(selected.Scope, closing.Target);
        Assert.Same(constructor.Scope, closing.BoundIn!.Parent);
        Assert.Same(node, closing.Node);
        Assert.Same(argument, closing.Substitution.Bindings[slot]);
    }

    private static PatternNode Pattern(PrimaryPatternNode primary)
    {
        return new PatternNode
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InferredAndWrittenMethodArgumentsProduceOneClosingForTheSelectedMember(bool writesArguments)
    {
        var f = new BindingFragments();
        var receiverType = HandBuiltModel.Class("Host<>");
        var receiverSlot = DeclarationFragments.Parameter(receiverType, receiverType.Scope, "T");
        var method = DeclarationFragments.Method(receiverType, "Inspect", f.Built.Type("Void"));
        var methodSlot = DeclarationFragments.Parameter(method, method.Scope, "U");
        methodSlot.DeclaringMethod = method;
        method.ParametersList.Add(new Parameter("value", methodSlot));
        var receiverArgument = f.Built.Type("Int32");
        var methodArgument = f.Built.Type("String");
        var receiver = f.Built.Interner.GetOrCreateConstructedType(receiverType, [receiverArgument]);
        _ = f.Local("receiver", receiver);
        _ = f.Local("value", methodArgument);
        var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token("Inspect");
        call.TypeArgs = writesArguments ? BindingFragments.TypeArguments("String") : null;
        call.Arguments = BindingFragments.Arguments(BindingFragments.Expression(BindingFragments.Identifier("value")));

        var bound = f.Bind(BindingFragments.Identifier("receiver"), call);

        Assert.Same(method, Assert.IsType<InvocationExpression>(bound).Method);
        var registry = f.Built.Model.ConstructorConstraintClosures;
        var closing = Assert.Single(registry.MemberClosings);
        Assert.Same(call, closing.Node);
        Assert.Same(method.Scope, closing.Target);
        Assert.Equal(2, closing.Substitution.Bindings.Count);
        Assert.Same(receiverArgument, closing.Substitution.Bindings[receiverSlot]);
        Assert.Same(methodArgument, closing.Substitution.Bindings[methodSlot]);
        Assert.Same(methodSlot, Assert.Single(registry.Closings).Parameter);
    }

    [Fact]
    public void ATupleLiteralRecordsItsBoundElementTypesAndScope()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Owner");
        var method = DeclarationFragments.Method(owner, "Inspect", f.Built.Type("Void"));
        var slot = DeclarationFragments.Parameter(method, method.Scope, "T");
        var builder = HandBuiltModel.Class("Builder");
        _ = f.Local("value", slot);
        _ = f.Local("builder", builder);
        var node = BindingFragments.At<TupleLiteralExpressionPrimaryNode>();
        node.First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = BindingFragments.Expression(BindingFragments.Identifier("value")) };
        node.Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = BindingFragments.Expression(BindingFragments.Identifier("builder")) };

        _ = Assert.IsType<TupleLiteralExpression>(f.Bind(node));

        var tuple = Assert.Single(f.Built.Model.CompositeApplications.Applications);
        Assert.Equal(CompositeKind.Tuple, tuple.Kind);
        Assert.True(tuple.FromLiteral);
        Assert.Same(node, tuple.Node);
        Assert.Same(f.Scope, tuple.BoundIn);
        Assert.Equal([slot, builder], tuple.Parts);
    }

    [Fact]
    public void AConcreteOwnersFirstGenericAbstractBaseIsRecordedOnce()
    {
        var entry = BindingFragments.At<BaseTypeRefNode>();
        entry.Name = BindingFragments.Name("Box");
        entry.TypeArgs = BindingFragments.TypeArguments("Widget");
        var declaration = new BodyTypeTypeDeclarationNode
        {
            TypeBody = new TypeBodyDeclarationNode { BaseList = new BaseListNode { First = entry, BaseTypeRefs = [] } },
        };
        var derived = new ClassType("Derived", "Probe", scope, null, declaration);

        new BaseTypeResolver(context, resolver).Resolve(declaration, derived);

        Assert.Same(box, Assert.IsType<ConstructedType>(Assert.Single(derived.BaseAbstractTypes)).Definition);
        var closing = Assert.Single(programModel.ConstructorConstraintClosures.Closings);
        Assert.Equal(ClosingSite.ImplementsList, closing.Site);
        Assert.Same(derived, closing.Subject);
        Assert.Same(entry, closing.Node);
    }

    [Fact]
    public void AnImplicitConversionRecordsTheSelectedOperatorWithItsReceiverArguments()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Outer<>");
        var slot = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var integer = f.Built.Type("Int32");
        var open = f.Built.Interner.GetOrCreateConstructedType(owner, [slot]);
        var cast = new CastOperator(integer, new Parameter("source", open), isImplicit: true, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        owner.CastOperatorsList.Add(cast);
        var source = f.Local("source", f.Built.Interner.GetOrCreateConstructedType(owner, [f.Built.Type("String")]));

        var converted = ImplicitConversions.At(source, integer, f.Built.Interner, (f.Scope, f.Builder));

        Assert.Same(cast, Assert.IsType<ImplicitConversionExpression>(converted).Operator);
        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.MemberClosings);
        Assert.Same(cast.Scope, closing.Target);
        Assert.Same(f.Built.Type("String"), closing.Substitution.Bindings[slot]);
        Assert.Same(source.Node, closing.Node);
    }

    private static NamedSingleTypeRefSingleTypeRefNode Box(string argument)
    {
        return new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("Box"), TypeArgs = BindingFragments.TypeArguments(argument) };
    }
}