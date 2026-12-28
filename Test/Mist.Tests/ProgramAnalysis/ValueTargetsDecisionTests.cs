using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ValueTargetsDecisionTests
{
    private readonly HandBuiltModel model = new();

    private IMistType Integer => model.Type("Int32");

    private IMistType Text => model.Type("String");

    private IMistType Void => model.Type("Void");

    [Fact]
    public void APropertyRootSelectsItsOwnValueAndKeepsTheDeclarationSite()
    {
        var getter = HandBuiltModel.Literal(Integer);
        var setter = HandBuiltModel.Literal(Integer);
        var property = new Property("Count", Integer, default)
        {
            DeclarationNode = HandBuiltModel.Node(12),
            Initializer = HandBuiltModel.Literal(Integer),
            Getter = new PropertyAccessor { ExpressionBody = getter },
            Setter = new PropertyAccessor { ExpressionBody = setter },
        };
        var root = new SourceRoot(getter, null, MistAssembly.Synthetic, property);

        var destination = ValueDestination.ForRoot(root);

        Assert.Same(getter, destination?.Value);
        Assert.Equal(DestinationKind.Getter, destination?.Kind);
        Assert.Same(property.DeclarationNode, destination?.DeclarationSite);
        Assert.Null(ValueDestination.ForRoot(root with { Root = setter }));
    }

    [Fact]
    public void AWithBlockOnlyGivesTheValueADestinationWhenItsKeyDiffers()
    {
        var value = HandBuiltModel.Literal(Text);
        var ambient = new WithBlockStatement(value, HandBuiltModel.Block(), keyType: Integer) { DeclarationNode = HandBuiltModel.Node(7) };

        var destination = Assert.Single(ValueDestination.Of(ambient));

        Assert.Same(value, destination.Value);
        Assert.Same(Integer, destination.Type);
        Assert.Same(ambient.DeclarationNode, destination.DeclarationSite);
        Assert.Empty(ValueDestination.Of(new WithBlockStatement(value, HandBuiltModel.Block())));
    }

    [Fact]
    public void AnExtensionPropertysExpressionBodyMeetsThePropertysType()
    {
        var body = HandBuiltModel.Literal(Text);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null);
        block.PropertiesList.Add(new Property("Block", Integer, default) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } });
        block.PropertiesList.Add(new Property("Count", Integer, default) { Getter = new PropertyAccessor { ExpressionBody = body } });

        AssertSite(Assert.Single(ValueTargets.Getters(block)), body, Text, Integer);
    }

    [Fact]
    public void AnAbstractTypesDefaultGetterMeetsThePropertysType()
    {
        var body = HandBuiltModel.Literal(Text);
        var contract = Abstract("ICounter");
        contract.PropertiesList.Add(new Property("Count", Integer, default) { Getter = new PropertyAccessor { ExpressionBody = body } });

        AssertSite(Assert.Single(ValueTargets.Declared(contract, model.Interner)), body, Text, Integer);
    }

    [Fact]
    public void ADefaultBindingMeetsItsFieldAndItsOverridesMeetTheBoundTypesClosedFields()
    {
        var shape = Abstract("IShape");
        var box = HandBuiltModel.Class("Box<>");
        var element = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(element);
        box.FieldsList.Add(new Field("Item", element, default, default));
        var bound = model.Interner.GetOrCreateConstructedType(box, [Integer]);
        var value = HandBuiltModel.Literal(Text);
        var binding = new DefaultBindingEntry("Primary", bound, [new DefaultValueEntry("Item", value)], new DefaultTypeBindingDefaultFieldInitializerNode());
        var holder = HandBuiltModel.Class("Holder");
        holder.FieldsList.Add(new Field("Primary", shape, default, default));
        holder.DefaultBlock = new DefaultBlock([binding], new DefaultBlockDeclarationNode());

        Assert.Collection(
            ValueTargets.Declared(holder, model.Interner),
            site =>
            {
                AssertSite(site, null, bound, shape);
                Assert.Same(binding.BindingNode, site.At);
            },
            site => AssertSite(site, value, Text, Integer));
    }

    [Theory]
    [InlineData(true, "task-of-int", "int")]
    [InlineData(false, "task-of-int", "task-of-int")]
    [InlineData(true, "task-of-void", null)]
    [InlineData(false, "void", null)]
    public void ALambdasResultMeetsWhatItsDelegateYieldsUnlessThatIsVoid(bool isAsync, string returned, string? expected)
    {
        var body = HandBuiltModel.Literal(Text);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], body, null, false, model.Interner.GetOrCreateFunctionType([], type(returned)))
        {
            IsAsync = isAsync,
        };

        var sites = ValueTargets.Of(lambda, model.Interner);

        if(expected is null)
        {
            Assert.Empty(sites);
        }
        else
        {
            AssertSite(Assert.Single(sites), body, Text, type(expected));
        }

        IMistType type(string name)
        {
            return name switch
            {
                "int" => Integer,
                "void" => Void,
                "task-of-int" => model.Interner.GetOrCreateConstructedType(model.Type("Task<>"), [Integer]),
                _ => model.Interner.GetOrCreateConstructedType(model.Type("Task<>"), [Void]),
            };
        }
    }

    [Fact]
    public void AConvertedTupleElementLeavesItsUnconvertedSiblingASite()
    {
        var pair = new TupleType([Integer, Text]);
        var initializer = HandBuiltModel.Literal(new NamedTupleType(pair, ["count", "name"]));
        var converted = new LocalVariable("count", model.Type("Double"));
        var plain = new LocalVariable("name", model.Type("Boolean")) { DeclarationNode = HandBuiltModel.Node(20) };
        var conversion = new ImplicitConversionExpression(HandBuiltModel.Node(), new ElementReadExpression(HandBuiltModel.Node(), Integer), converted.Type, []);

        var site = Assert.Single(ValueTargets.Of(new TupleDeconstructionStatement([converted, plain], initializer, [conversion, null]), model.Interner));

        AssertSite(site, null, Text, plain.Type);
        Assert.Same(plain.DeclarationNode, site.At);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADeclarationFromAnExchangeIsASiteUnlessItIsATake(bool isTake)
    {
        var slot = HandBuiltRefinements.Local(Integer);
        var exchange = new ReplaceExpression(HandBuiltModel.Node(), slot, HandBuiltModel.Literal(Integer), Integer, isTake);
        var sites = ValueTargets.Of(new LocalDeclarationStatement(new LocalVariable("old", Text), exchange), model.Interner);

        if(isTake)
        {
            Assert.Empty(sites);
        }
        else
        {
            AssertSite(Assert.Single(sites), exchange, Integer, Text);
        }
    }

    [Theory]
    [InlineData(ByRefDirection.In, false, true)]
    [InlineData(ByRefDirection.Ref, false, true)]
    [InlineData(ByRefDirection.Ref, true, true)]
    [InlineData(ByRefDirection.None, false, false)]
    public void AnArgumentPassedByReferenceIsJudgedByItsDeclaredStorage(ByRefDirection direction, bool converted, bool byStorage)
    {
        var optional = model.Interner.GetOrCreateUnionType([Integer, Void]);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", optional), Integer);
        Expression argument = converted ? new ImplicitConversionExpression(read.Node, read, Integer, []) : read;
        var modifier = new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, OwnershipKind.Unrestricted, direction);
        var callee = new Method("Take", Void, [new Parameter("value", Integer, modifier)], default);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), callee), [argument], Void, callee, [Integer]);

        AssertSite(Assert.Single(ValueTargets.Of(call, model.Interner)), argument, byStorage ? optional : Integer, Integer, byStorage);
    }

    [Theory]
    [InlineData("array-literal")]
    [InlineData("replacement")]
    [InlineData("assignment")]
    public void AValueLentToAnArrayElementMeetsTheElementsReferent(string shape)
    {
        var page = HandBuiltModel.OwnedClass("Page");
        var element = model.Interner.GetOrCreateUnionType([model.Interner.GetOrCreateQualifiedType(page, OwnershipKind.Borrowed), Void]);
        var array = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [element, model.Interner.GetOrCreateUnknownValue(Integer)]);
        var slot = new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(array, "pages"), HandBuiltModel.Literal(Integer, 0L), element);
        var lender = HandBuiltRefinements.Local(page, "page");
        Expression root = shape switch
        {
            "array-literal" => new ArrayLiteralExpression(HandBuiltModel.Node(), element, [lender], array),
            "replacement" => new ReplaceExpression(HandBuiltModel.Node(), slot, lender, element),
            _ => HandBuiltRefinements.Assign(slot, lender),
        };

        AssertSite(Assert.Single(ValueTargets.Of(root, model.Interner)), lender, page, page);
    }

    [Theory]
    [InlineData("abstract", true)]
    [InlineData("constrained-parameter", true)]
    [InlineData("transitively-constrained-parameter", true)]
    [InlineData("unconstrained-parameter", false)]
    [InlineData("class", false)]
    public void AnAbstractSlotsDeclaredParameterFollowsTheArgumentWhenTheReceiverIsReachedThroughIt(string receiver, bool carried)
    {
        var contract = Abstract("ISink");
        var declared = new Parameter("value", Integer);
        var accept = new Method("Accept", Void, [declared], default) { DeclaringType = contract };
        var implementation = HandBuiltModel.Class("Sink");
        implementation.BaseAbstractTypes.Add(contract);
        IMistType type = receiver switch
        {
            "abstract" => contract,
            "constrained-parameter" => Constrained("T", contract),
            "transitively-constrained-parameter" => Constrained("T", Constrained("U", contract)),
            "unconstrained-parameter" => Constrained("T"),
            _ => implementation,
        };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(type, "sink"), accept.Name, Void);
        var argument = HandBuiltModel.Literal(Text);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [argument], Void, accept, [Integer]);

        var site = Assert.Single(ValueTargets.Of(call, model.Interner));

        AssertSite(site, argument, Text, Integer);
        Assert.Same(carried ? declared : null, site.AbstractParameter);
    }

    private static void AssertSite(ValueTarget site, Expression? value, IMistType from, IMistType to, bool requiresIdentity = false)
    {
        Assert.Same(value, site.Value);
        Assert.Same(from, site.From);
        Assert.Same(to, site.To);
        Assert.Equal(requiresIdentity, site.RequiresIdentity);
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }

    private static TypeParameter Constrained(string name, params IMistType[] constraints)
    {
        var parameter = new TypeParameter(name, 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(constraints.Select(constraint => new TypeConstraint(constraint)));
        return parameter;
    }
}