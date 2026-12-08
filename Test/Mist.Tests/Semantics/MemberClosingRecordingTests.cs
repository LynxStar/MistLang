using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class MemberClosingRecordingTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType owner;
    private readonly TypeParameter slot;
    private readonly ConstructedType receiver;

    public MemberClosingRecordingTests()
    {
        owner = new ClassType("Outer<>", "Probe", f.Types, null, null) { Modifiers = DeclarationFragments.Public };
        slot = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        f.Register(owner);
        receiver = f.Built.Interner.GetOrCreateConstructedType(owner, [Integer]);
    }

    private ClassType Integer => f.Built.Type("Int32");

    private ConstraintClosureRegistry Registry => f.Built.Model.ConstructorConstraintClosures;

    [Theory]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("conditional")]
    public void AMemberAccessRecordsTheReceiverClosingOfTheStorageItNames(string shape)
    {
        var scope = shape == "property" ? AddProperty("Stored", slot).Scope : AddField("Stored").Scope;
        SyntaxNode at;
        if(shape == "conditional")
        {
            _ = f.Local("receiver", f.Built.Interner.GetOrCreateUnionType([receiver, f.Built.Type("Void")]));
            var suffix = BindingFragments.At<OptionalMemberAccessSuffixPostfixSuffixNode>();
            suffix.Name = BindingFragments.Token("Stored");
            at = suffix;
            _ = f.Bind(BindingFragments.Identifier("receiver"), suffix);
        }
        else
        {
            at = HandBuiltModel.Node();
            _ = PostfixBinder.BindMemberAccess(at, f.Local("receiver", receiver), "Stored", f.Binding, f.Builder);
        }

        AssertClosing(Assert.Single(Registry.MemberClosings), scope, at, Integer);
    }

    [Fact]
    public void ABareMemberInsideTheGenericDeclarationForwardsItsOwnParameters()
    {
        var field = AddField("Stored");
        var method = DeclarationFragments.Method(owner, "Read", f.Built.Type("Void"));
        var body = new BodyScope(method.Scope);
        var name = BindingFragments.Identifier("Stored");

        _ = PostfixBinder.BindPostfix(new PostfixNode { Target = name, Suffix = [] }, new BindingContext(body, null), f.Builder);

        var closing = Assert.Single(Registry.MemberClosings);
        AssertClosing(closing, field.Scope, name, slot);
        Assert.Same(body, closing.BoundIn);
    }

    [Fact]
    public void AnExtensionPropertyRecordsItsBlocksClosingAtTheAccess()
    {
        var block = new ExtensionBlock("self", "", new ExtensionScope(null), null);
        var blockSlot = DeclarationFragments.Parameter(block, block.Scope, "TItem");
        var pattern = f.Built.Interner.GetOrCreateConstructedType(owner, [blockSlot]);
        block.ResolvedReceiverType = pattern;
        var property = new Property("Peek", Integer, DeclarationFragments.Public) { Scope = new MemberScope(block.Scope) };
        block.PropertiesList.Add(property);
        f.Built.Model.GetOrAddNamespace("").Extensions[pattern] = [block];
        var at = HandBuiltModel.Node();

        _ = Assert.IsType<ExtensionPropertyAccessExpression>(
            PostfixBinder.BindMemberAccess(at, f.Local("receiver", receiver), property.Name, f.Binding, f.Builder));

        var closing = Assert.Single(Registry.MemberClosings);
        Assert.Same(property.Scope, closing.Target);
        Assert.Same(at, closing.Node);
        Assert.Same(Integer, Assert.Single(closing.Substitution.Bindings, binding => ReferenceEquals(binding.Key, blockSlot)).Value);
    }

    [Fact]
    public void AnInitializerMemberRecordsTheReceiverClosingOfItsStorage()
    {
        var field = AddField("Stored");
        var at = HandBuiltModel.Node();

        _ = MemberResolution.ResolveStorage(receiver, "Stored", at, f.Scope, f.Builder);

        AssertClosing(Assert.Single(Registry.MemberClosings), field.Scope, at, Integer);
    }

    [Fact]
    public void AnElementAccessRecordsTheSelectedIndexer()
    {
        var indexer = new Indexer(slot, [new Parameter("index", Integer)], DeclarationFragments.Public)
        {
            Scope = new MemberScope(owner.Scope),
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        owner.IndexersList.Add(indexer);
        _ = f.Local("receiver", receiver);
        _ = f.Local("position", Integer);
        var suffix = BindingFragments.At<IndexSuffixPostfixSuffixNode>();
        suffix.Index = BindingFragments.Expression(BindingFragments.Identifier("position"));

        _ = Assert.IsType<IndexExpression>(f.Bind(BindingFragments.Identifier("receiver"), suffix));

        AssertClosing(Assert.Single(Registry.MemberClosings), indexer.Scope, suffix, Integer);
    }

    [Fact]
    public void ARangeAccessRecordsItsCountAndItsSliceAtTheAccess()
    {
        f.Register(f.Built.Type("Range"));
        var count = AddProperty("Count", Integer);
        var slice = DeclarationFragments.Method(owner, "Slice", receiver);
        slice.ParametersList.AddRange([new Parameter("start", Integer), new Parameter("length", Integer)]);
        _ = f.Local("receiver", receiver);
        _ = f.Local("range", f.Built.Type("Range"));
        var suffix = BindingFragments.At<IndexSuffixPostfixSuffixNode>();
        suffix.Index = BindingFragments.Expression(BindingFragments.Identifier("range"));

        _ = Assert.IsType<IndexExpression>(f.Bind(BindingFragments.Identifier("receiver"), suffix));

        var closings = Registry.MemberClosings;
        Assert.Equal(2, closings.Count);
        AssertClosing(Assert.Single(closings, closing => ReferenceEquals(closing.Target, count.Scope)), count.Scope, suffix, Integer);
        AssertClosing(Assert.Single(closings, closing => ReferenceEquals(closing.Target, slice.Scope)), slice.Scope, suffix, Integer);
    }

    [Fact]
    public void ACountedSliceThroughARangeIndexerRecordsTheIndexer()
    {
        f.Register(f.Built.Type("Range"));
        var count = AddProperty("Count", Integer);
        var indexer = new Indexer(receiver, [new Parameter("range", f.Built.Type("Range"))], DeclarationFragments.Public)
        {
            Scope = new MemberScope(owner.Scope),
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        owner.IndexersList.Add(indexer);
        var at = HandBuiltModel.Node();

        _ = Assert.NotNull(Indexability.CountedSliceOf(receiver, count, at, f.Scope, f.Builder));

        AssertClosing(Assert.Single(Registry.MemberClosings), indexer.Scope, at, Integer);
    }

    [Fact]
    public void AnEnumerationRecordsItsThreeMembersAtTheLoop()
    {
        var cursor = new ClassType("Cursor<>", "Probe", f.Types, null, null) { Modifiers = DeclarationFragments.Public };
        var element = DeclarationFragments.Parameter(cursor, cursor.Scope, "U");
        var open = f.Built.Interner.GetOrCreateConstructedType(cursor, [slot]);
        var getEnumerator = DeclarationFragments.Method(owner, "GetEnumerator", open);
        var moveNext = DeclarationFragments.Method(cursor, "MoveNext", f.Built.Type("Boolean"));
        var current = new Property("Current", element, DeclarationFragments.Public)
        {
            Scope = new MemberScope(cursor.Scope),
            DeclaringType = cursor,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        cursor.PropertiesList.Add(current);
        var at = HandBuiltModel.Node();

        var members = EnumerableElement.Members(receiver, at, f.Scope, f.Builder);

        Assert.Same(current, members.Current);
        var closings = Registry.MemberClosings;
        Assert.Equal(3, closings.Count);
        AssertClosing(Assert.Single(closings, closing => ReferenceEquals(closing.Target, getEnumerator.Scope)), getEnumerator.Scope, at, Integer);
        Assert.All(closings.Where(closing => !ReferenceEquals(closing.Target, getEnumerator.Scope)), closing =>
        {
            Assert.Same(at, closing.Node);
            Assert.Same(Integer, closing.Substitution.Bindings[element]);
        });
        Assert.Contains(closings, closing => ReferenceEquals(closing.Target, moveNext.Scope));
        Assert.Contains(closings, closing => ReferenceEquals(closing.Target, current.Scope));
    }

    [Fact]
    public void AnExplicitCastRecordsTheSelectedOperatorWithItsReceiverArguments()
    {
        var open = f.Built.Interner.GetOrCreateConstructedType(owner, [slot]);
        var cast = new CastOperator(Integer, new Parameter("source", open), isImplicit: false, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        owner.CastOperatorsList.Add(cast);
        _ = f.Local("receiver", receiver);
        var node = new CastExpressionUnaryNode
        {
            TargetType = BindingFragments.TypeName("Int32"),
            Operand = MistAstGenerator.ExtractUnary(BindingFragments.Expression(BindingFragments.Identifier("receiver"))),
        };

        _ = Assert.IsType<CastExpression>(ExpressionBinder.BindExpression(BindingFragments.Expression(node), f.Binding, f.Builder));

        AssertClosing(Assert.Single(Registry.MemberClosings), cast.Scope, node, Integer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANongenericOperatorOfAGenericOwnerRecordsItsReceiverArguments(bool unary)
    {
        var open = f.Built.Interner.GetOrCreateConstructedType(owner, [slot]);
        var declared = new Operator(
            unary ? OperatorKind.Minus : OperatorKind.Plus, open, [.. Enumerable.Repeat(open, unary ? 1 : 2).Select((type, i) => new Parameter($"p{i}", type))],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        owner.OperatorsList.Add(declared);
        _ = f.Local("receiver", receiver);
        var operand = BindingFragments.Expression(BindingFragments.Identifier("receiver"));

        _ = ExpressionBinder.BindExpression(
            unary ? MistAstGenerator.MakeNegate(operand) : MistAstGenerator.MakeAdditive(operand, operand), f.Binding, f.Builder);

        var closing = Assert.Single(Registry.MemberClosings);
        Assert.Same(declared.Scope, closing.Target);
        Assert.Same(Integer, closing.Substitution.Bindings[slot]);
    }

    [Fact]
    public void ANongenericMethodGroupRecordsItsReceiverArguments()
    {
        var store = DeclarationFragments.Method(owner, "Store", f.Built.Type("Void"));
        var at = HandBuiltModel.Node();
        var group = Assert.IsType<MethodGroupExpression>(PostfixBinder.BindMemberAccess(at, f.Local("receiver", receiver), store.Name, f.Binding, f.Builder));

        _ = Assert.IsType<FunctionReferenceExpression>(MethodGroupConversion.Convert(group, new FunctionType([], f.Built.Type("Void"), isPure: false), f.Builder, out _, f.Scope));

        AssertClosing(Assert.Single(Registry.MemberClosings), store.Scope, at, Integer);
    }

    [Fact]
    public void ACollectionInitializerElementRecordsTheSelectedAdd()
    {
        var add = DeclarationFragments.Method(owner, "Add", f.Built.Type("Void"), slot);
        _ = f.Local("item", Integer);
        var element = BindingFragments.At<CollectionElementAssignmentPropertyAssignmentNode>(40);
        element.Value = BindingFragments.Expression(BindingFragments.Identifier("item"));
        var block = new PropertyInitializerBlockNode { Assignments = new PropertyAssignmentListNode { PropertyAssignment = element } };

        _ = Assert.Single(ObjectInitializerBinder.Bind(block, receiver, f.Binding, f.Builder));

        AssertClosing(Assert.Single(Registry.MemberClosings), add.Scope, element, Integer);
    }

    [Theory]
    [InlineData("abstract")]
    [InlineData("newtype")]
    public void AClosingOfAGenericDeclarationThatIsNotConcreteIsRecorded(string kind)
    {
        IHasTypeParameters definition = kind == "abstract"
            ? new AbstractType("Shape<>", "Probe", new Scope(null), null, null)
            : HandBuiltModel.Newtype("Wrapped<>", Integer);
        var parameter = new TypeParameter("V", 0, ((DeclaredType)definition).Scope, null);
        definition.TypeParametersList.Add(parameter);
        var at = HandBuiltModel.Node();

        Registry.RecordType((IMistType)definition, [Integer], at);

        var closing = Assert.Single(Registry.TypeClosings);
        Assert.Same(definition, closing.Definition);
        Assert.Same(at, closing.Node);
        Assert.Same(Integer, Assert.Single(closing.Arguments));
    }

    private Field AddField(string name)
    {
        var field = new Field(name, slot, OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = new MemberScope(owner.Scope),
        };
        owner.FieldsList.Add(field);
        return field;
    }

    private Property AddProperty(string name, IMistType type)
    {
        var property = new Property(name, type, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = new MemberScope(owner.Scope),
            Getter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private void AssertClosing(MemberClosing closing, Scope? target, SyntaxNode node, IMistType argument)
    {
        Assert.Same(target, closing.Target);
        Assert.Same(node, closing.Node);
        Assert.Same(argument, closing.Substitution.Bindings[slot]);
    }
}