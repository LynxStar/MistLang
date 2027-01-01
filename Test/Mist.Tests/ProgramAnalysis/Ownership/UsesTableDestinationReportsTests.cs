using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableDestinationReportsTests
{
    private readonly UsesFragments u = new();
    private readonly TypeParameter open = new("T", 0, new Scope(null), null);

    [Fact]
    public void InvocationCarriesTheDeclaredParameterType()
    {
        var value = OwnedArgument();
        var method = u.Static("Keep", u.F.Int32, new Parameter("item", open));
        var node = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, []),
            [value], u.F.Int32, method, [u.F.Engine]);

        SharedAt(node, value, open);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpecializedExtensionCallsCarryTheSourceParameterType(bool initializer)
    {
        var value = OwnedArgument();
        var collection = OwnedSlotFragments.Class("Collection<>", default);
        _ = DeclarationFragments.Parameter(collection, collection.Scope, "TItem");
        var interner = u.F.Model.Interner;
        var block = new ExtensionBlock("receiver", "Probe", new Scope(null), null)
        {
            ResolvedReceiverType = interner.GetOrCreateConstructedType(collection, [open]),
        };
        block.TypeParametersList.Add(open);
        var written = new Method(initializer ? "Add" : "Keep", u.F.Void, [new Parameter("item", open)], DeclarationFragments.Public) { DeclaringBlock = block };
        var bound = new Parameter("item", u.Top);
        var specialized = new Method(written.Name, written.ReturnType, [bound], written.Modifiers)
        {
            ClosedBlock = block,
            DeclaringBlock = block,
            SourceDeclaration = written,
        };
        u.Signs(written, ThisTier.ReadonlyRef);
        var closed = interner.GetOrCreateConstructedType(collection, [u.Top]);

        if(initializer)
        {
            var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), null, value, null, specialized) { AddParameterTypes = [u.Top] };
            SharedAt(entry, value, open, UsesFragments.New(closed, null, [], entry), bound);

            return;
        }

        var receiver = UsesFragments.Ref(u.Local("receiver", closed));
        var call = UsesFragments.Call(specialized, receiver, value);

        SharedAt(call, value, open, boundParameter: bound);
    }

    [Fact]
    public void ConstructionCarriesTheDeclaredParameterType()
    {
        var value = OwnedArgument();
        var constructor = new Constructor("Box", u.Top, [new Parameter("input", open)], default) { DeclaringType = u.Top };
        var node = new NewExpression(HandBuiltModel.Node(), u.Top, [value], constructor, [], [u.F.Engine]);

        SharedAt(node, value, open);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInitializerCarriesTheDeclaredDestinationType(bool collection)
    {
        var value = OwnedArgument();
        var add = u.Method(u.Gauge, "Add", u.F.Int32, ThisTier.Borrowed, default, new Parameter("item", open));
        var property = u.Property(u.Gauge, "Item", open, ThisTier.ReadonlyRef);
        var entry = collection
            ? new ObjectInitializerAssignment(HandBuiltModel.Node(), null, value, null, add) { AddParameterTypes = [u.F.Engine] }
            : new ObjectInitializerAssignment(HandBuiltModel.Node(), property.Name, value, u.F.Engine, member: new PropertyResult(property, u.Gauge, []));
        var creation = UsesFragments.New(u.Gauge, null, [], entry);

        SharedAt(entry, value, open, creation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIndexerCarriesTheTypeOfItsDeclaredIndex(bool setter)
    {
        var value = OwnedArgument();
        var indexer = u.Indexer(u.Top, ThisTier.Borrowed, new Parameter("position", open));
        var indexed = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("container", u.Top)), value, u.F.Int32)
        {
            Indexer = indexer,
            ParameterType = u.F.Engine,
        };
        Expression node = setter
            ? new AssignmentExpression(HandBuiltModel.Node(), indexed, HandBuiltModel.Literal(u.F.Int32, 1L), u.F.Int32)
            : indexed;

        SharedAt(node, value, open);
    }

    [Theory]
    [InlineData("unary")]
    [InlineData("binary")]
    [InlineData("compound")]
    public void AnOperatorCarriesTheTypeOfItsDeclaredOperand(string form)
    {
        var value = OwnedArgument();
        var target = UsesFragments.Ref(u.Local("target", u.F.Int32));
        var @operator = form == "unary"
            ? new Operator(OperatorKind.Minus, u.F.Int32, [new Parameter("value", open)], new MemberModifiers { IsStatic = true })
            : new Operator(OperatorKind.Plus, u.F.Int32, [new Parameter("left", u.F.Int32), new Parameter("right", open)], new MemberModifiers { IsStatic = true });
        Expression node = form switch
        {
            "unary" => new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, value, u.F.Int32)
            {
                Operator = @operator,
                ParameterTypes = [u.F.Engine],
            },
            "binary" => new BinaryExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, u.F.Int32)
            {
                Operator = @operator,
                ParameterTypes = [u.F.Int32, u.F.Engine],
            },
            _ => new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, u.F.Int32, @operator, IncrementForm.None)
            {
                ParameterTypes = [u.F.Int32, u.F.Engine],
            },
        };

        SharedAt(node, value, open);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionCarriesTheTypeOfItsDeclaredOperand(bool isImplicit)
    {
        var value = OwnedArgument();
        var @operator = new CastOperator(u.F.Int32, new Parameter("value", open), isImplicit, new MemberModifiers { IsStatic = true });
        ConversionFunction[] chosen = [new ConversionFunction(@operator, u.F.Engine, u.F.Int32)];
        Expression node = isImplicit
            ? new ImplicitConversionExpression(HandBuiltModel.Node(), value, u.F.Int32, chosen)
            : new CastExpression(HandBuiltModel.Node(), value, u.F.Int32, chosen, u.F.Int32);

        SharedAt(node, value, open);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ExpandedParamsArgumentsCarryTheTypeOfAnElement(int count)
    {
        var value = OwnedArgument();
        var array = u.F.Model.Interner.GetOrCreateConstructedType(u.F.Model.Type("Array<,>"), [u.Top]);
        var method = u.Static("Take", u.F.Int32, new Parameter("items", array) { IsFlattened = true });
        var node = UsesFragments.Call(method, null, count == 1 ? [value] : [HandBuiltModel.Literal(u.F.Int32, 1L), value]);

        SharedAt(node, value, u.Top);
    }

    [Fact]
    public void ExpandedGenericParamsArgumentsCarryTheDeclaredCollectionType()
    {
        var value = OwnedArgument();
        var definition = u.F.Model.Type("Array<,>");
        var declared = u.F.Model.Interner.GetOrCreateConstructedType(definition, [open]);
        var closed = u.F.Model.Interner.GetOrCreateConstructedType(definition, [u.F.Engine]);
        var method = u.Static("Take", u.F.Int32, new Parameter("items", declared) { IsFlattened = true });
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, []),
            [value], u.F.Int32, method, [closed]);

        SharedAt(call, value, declared);
    }

    [Fact]
    public void AParamsArgumentPassedWholeCarriesTheCollectionType()
    {
        var collection = u.F.Model.Interner.GetOrCreateConstructedType(u.F.Model.Type("IEnumerable<>"), [u.Top]);
        u.F.Engine.BaseAbstractTypes.Add(collection);
        var value = OwnedArgument();
        var method = u.Static("Take", u.F.Int32, new Parameter("items", collection) { IsFlattened = true });

        SharedAt(UsesFragments.Call(method, null, value), value, collection);
    }

    [Fact]
    public void ASelectedElementKeepsItsReportTypeEvenIfTheValueFitsTheCollection()
    {
        var collection = u.F.Model.Interner.GetOrCreateConstructedType(u.F.Model.Type("IEnumerable<>"), [u.Top]);
        u.F.Engine.BaseAbstractTypes.Add(collection);
        var value = OwnedArgument();
        var items = new Parameter("items", collection) { IsFlattened = true };
        var method = u.Static("Take", u.F.Int32, items);
        var form = new CallForm(true, 1, 0, collection, [new ArgumentMatch(0, items, items, u.Top)]);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, []),
            [value], u.F.Int32, method, [collection], form);

        SharedAt(call, value, u.Top);
    }

    [Fact]
    public void RefusedArgumentsOfAClosedValuePackCarryTheDeclaredPackType()
    {
        var value = OwnedArgument();
        var packType = new TupleType([u.F.Int32, u.Top]);
        var types = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var pack = new Parameter("items", new TupleType([new SpreadType(types)])) { IsFlattened = true };
        var method = u.Static("Take", u.F.Int32, pack);
        var node = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, []),
            [HandBuiltModel.Literal(u.F.Int32, 1L), value], u.F.Int32, method, [packType]);

        SharedAt(node, value, pack.Type);
    }

    [Fact]
    public void AnArrayLiteralCarriesItsOwnType()
    {
        var value = OwnedArgument();
        var array = u.F.Model.Interner.GetOrCreateConstructedType(u.F.Model.Type("Array<,>"), [u.Top]);
        var node = new ArrayLiteralExpression(HandBuiltModel.Node(), u.Top, [value], array);

        SharedAt(node, value, array);
    }

    private Expression OwnedArgument()
    {
        return UsesFragments.Ref(u.Local("input", u.F.Engine));
    }

    private void SharedAt(object node, Expression value, IMistType target, object? root = null, Parameter? boundParameter = null)
    {
        var refusal = Assert.Single(u.At(node, root).SelectMany(call => call.Refused));

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(value, refusal.At);

        if(boundParameter is not null)
        {
            Assert.Same(boundParameter, refusal.Subject);
        }

        var report = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, node), new StepRefusals([], [refusal]), u.View(root ?? node)));

        Assert.Equal("MIST0621", report.Descriptor.Number.Value);
        Assert.Equal(TypeDisplay.Mist(target), ReportFragments.Args(report)[2]);
        Assert.Same(target, refusal.TargetType);
    }
}