using Mist.Generated;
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

[Trait("Tier", "2")]
public sealed class UnknownViewMemberBindingTests
{
    private readonly BindingFragments binding = new();

    private readonly ClassType list;

    private readonly Field item;

    private readonly Field count;

    public UnknownViewMemberBindingTests()
    {
        var built = binding.Built;
        list = HandBuiltModel.Class("MyList<>");
        list.Assembly = built.Model.AddSelfAssembly("Probe");
        var t = DeclarationFragments.Parameter(list, list.Scope, "T");
        item = new Field("item0", t, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = list };
        count = new Field("count", built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = list };
        list.FieldsList.AddRange([item, count]);
        binding.Register(list);
        _ = binding.Local("widened", built.Interner.GetOrCreateConstructedType(list, [UnknownType.Instance]));
    }

    [Fact]
    public void AReaderOverloadIsSelectedWhereTheWriterIsHidden()
    {
        var integer = binding.Built.Type("Int32");
        var t = Assert.Single(list.TypeParametersList);
        var self = OpenReceiver();
        list.MethodsList.Add(Writer("Add", t, self));
        var countAccess = ReadField(self, count, integer);
        var increment = new CompoundAssignmentExpression(HandBuiltModel.Node(), countAccess, BinaryOperatorKind.Add,
            HandBuiltModel.Literal(integer, 1), integer, @operator: null, IncrementForm.None);
        var reader = new Method("Add", integer, [new Parameter("label", binding.Built.Type("String"))], DeclarationFragments.Public)
        {
            DeclaringType = list,
            Body = HandBuiltModel.Block(new ExpressionStatement(increment), new ReturnStatement(countAccess, integer)),
        };
        list.MethodsList.Add(reader);
        binding.Builder.StorageWrites.MarkComplete(reader);

        var call = Assert.IsType<InvocationExpression>(binding.BindPostfix("widened.Add(\"x\")"));

        Assert.Same(reader, call.Method);
        Assert.Equal("string", TypeDisplay.Mist(reader.ParametersList[0].Type));
    }

    [Fact]
    public void ReadersAndFieldReadsStayAvailable()
    {
        var integer = binding.Built.Type("Int32");
        var reader = new Method("Size", integer, [], DeclarationFragments.Public)
        {
            DeclaringType = list,
            Body = HandBuiltModel.Block(new ReturnStatement(ReadField(OpenReceiver(), count, integer), integer)),
        };
        list.MethodsList.Add(reader);
        binding.Builder.StorageWrites.MarkComplete(reader);

        var size = Assert.IsType<InvocationExpression>(binding.BindPostfix("widened.Size()"));
        var read = Assert.IsType<MemberAccessExpression>(binding.BindPostfix("widened.item0"));

        Assert.Equal("int", TypeDisplay.Mist(size.Type));
        Assert.Equal("unknown", TypeDisplay.Mist(read.Type));
    }

    [Fact]
    public void AnExtensionWriterIsHiddenAndAnExtensionReaderIsNot()
    {
        var e = new TypeParameter("E", 0, new Scope(null), null);
        var receiver = binding.Built.Interner.GetOrCreateConstructedType(list, [e]);
        var declaration = ParsedSyntax.Parse("<E> extension(MyList<E> self) { }", MistParser.WithPositions.ParseExtensionBlockDeclaration);
        var block = ExtensionFragments.DeclareBlock(binding, "", receiver, "ListExtensions", declaration, e);
        var self = new LocalVariable("self", receiver);
        block.Receiver = self;
        var selfReference = new LocalReferenceExpression(HandBuiltModel.Node(), self);
        block.MethodsList.Add(Writer("Overwrite", e, selfReference, block));
        var reader = new Method("Look", e, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclarationNode = HandBuiltModel.Node(),
            Body = HandBuiltModel.Block(new ReturnStatement(ReadField(selfReference, item, e), e)),
        };
        block.MethodsList.Add(reader);
        binding.Builder.StorageWrites.MarkComplete(reader);

        _ = binding.BindStatement("widened.Overwrite(99);");
        var look = Assert.IsType<InvocationExpression>(binding.BindPostfix("widened.Look()"));

        Assert.Contains("'Overwrite' cannot be called on 'MyList<unknown>'", Assert.Single(binding.Errors("MIST0395")).Message, StringComparison.Ordinal);
        Assert.Equal("unknown", TypeDisplay.Mist(look.Type));
    }

    private Method Writer(string name, TypeParameter type, Expression self, ExtensionBlock? block = null)
    {
        var node = HandBuiltModel.Node();
        var value = new LocalReferenceExpression(node, new LocalVariable("value", type));
        var assignment = new AssignmentExpression(node, ReadField(self, item, type), value, type);
        var method = new Method(name, binding.Built.Type("Void"), [new Parameter("value", type)], DeclarationFragments.Public)
        {
            DeclaringType = block is null ? list : null,
            DeclaringBlock = block,
            DeclarationNode = node,
            Body = HandBuiltModel.Block(new ExpressionStatement(assignment)),
        };
        binding.Builder.StorageWrites.MarkComplete(method);
        return method;
    }

    private ThisExpression OpenReceiver()
    {
        var type = binding.Built.Interner.GetOrCreateConstructedType(list, list.TypeParametersList);
        return new ThisExpression(HandBuiltModel.Node(), type);
    }

    private static MemberAccessExpression ReadField(Expression receiver, Field field, IMistType type)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, type, member: new FieldResult(field, receiver.Type, []));
    }
}