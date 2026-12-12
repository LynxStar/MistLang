using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReadonlyLocalReceiverTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly StructType plain = new("Plain", "Probe", new Scope(null), null, null);

    [Theory]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("compound")]
    [InlineData("increment")]
    [InlineData("decrement")]
    [InlineData("indexer")]
    [InlineData("nested field")]
    [InlineData("nested property")]
    [InlineData("tuple element property")]
    public void WritesThroughReadonlyStructStorageAreRefused(string form)
    {
        var root = Ref(new LocalVariable("value", plain) { IsReadonly = true });
        var inner = Access(root, Hold(plain, "Inner", plain));
        var tuple = Tuple(plain, f.Int32);
        var pair = Ref(new LocalVariable("pair", tuple) { IsReadonly = true });
        var element = Access(pair, tuple.PositionalFields[0]);
        Expression target = form switch
        {
            "field" => Access(root, Hold(plain, "X", f.Int32)),
            "nested field" => Access(inner, Hold(plain, "X", f.Int32)),
            "nested property" => Property(inner),
            "tuple element property" => Property(element),
            "indexer" => new IndexExpression(HandBuiltModel.Node(), root, Int(0), f.Int32)
            {
                Indexer = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default) { Setter = new PropertyAccessor() },
            },
            _ => Property(root),
        };

        var write = form switch
        {
            "compound" => Compound(target, BinaryOperatorKind.Add, IncrementForm.None),
            "increment" => Compound(target, BinaryOperatorKind.Add, IncrementForm.Postfix),
            "decrement" => Compound(target, BinaryOperatorKind.Subtract, IncrementForm.Prefix),
            _ => Assign(target),
        };
        var hit = ReadonlyLocalReceivers.WriteOf(write);

        Assert.NotNull(hit);
        Assert.Equal("MIST0207", hit.Descriptor.Number.Value);
        Assert.Equal(form == "tuple element property" ? "pair" : "value", hit.Name);
        Assert.Equal("local variable", hit.Kind);
        Assert.Same(target, hit.At);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OtherReceiversCanBeWrittenAndCalled(bool isClass, bool isReadonly)
    {
        var type = isClass ? (ConcreteType)f.Counter : plain;
        var receiver = Ref(new LocalVariable("value", type) { IsReadonly = isReadonly });

        Assert.Null(ReadonlyLocalReceivers.WriteOf(Assign(Property(receiver))));
        Assert.Null(ReadonlyLocalReceivers.MutableCall(Call(receiver), _ => false));
    }

    [Fact]
    public void ReachingAClassFieldStopsTheReadonlyStructStoragePath()
    {
        var root = Ref(new LocalVariable("value", plain) { IsReadonly = true });
        var receiver = Access(root, Hold(plain, "Counter", f.Counter));

        Assert.Null(ReadonlyLocalReceivers.WriteOf(Assign(Property(receiver))));
        Assert.Null(ReadonlyLocalReceivers.MutableCall(Call(receiver), _ => false));
    }

    [Theory]
    [InlineData("direct", "readonly local variable 'value'")]
    [InlineData("field", "'value.Inner', reached through readonly local variable 'value'")]
    [InlineData("tuple", "'pair.Item1', reached through readonly local variable 'pair'")]
    public void MutableCallsNameTheReadonlyStructLocal(string form, string expected)
    {
        var root = Ref(new LocalVariable("value", plain) { IsReadonly = true });
        var tuple = Tuple(plain, f.Int32);
        var pair = Ref(new LocalVariable("pair", tuple) { IsReadonly = true });
        Expression receiver = form switch
        {
            "field" => Access(root, Hold(plain, "Inner", plain)),
            "tuple" => Access(pair, tuple.PositionalFields[0]),
            _ => root,
        };
        var call = Call(receiver);

        var refusal = ReadonlyLocalReceivers.MutableCall(call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Same(call.Method, refusal.Value.Method);
        Assert.Equal(expected, refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(call, _ => true));
    }

    [Fact]
    public void ReadingReadonlyStructStorageIsAllowed()
    {
        var receiver = Ref(new LocalVariable("value", plain) { IsReadonly = true });
        var field = Access(receiver, Hold(plain, "X", f.Int32));

        Assert.Null(ReadonlyLocalReceivers.WriteOf(field));
        Assert.Null(ReadonlyLocalReceivers.WriteOf(Property(receiver)));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct)]
    [InlineData(TypeParameterConstraintKind.Stampable)]
    public void WritesThroughReadonlyStructConstrainedLocalsAreRefused(TypeParameterConstraintKind constraint)
    {
        var target = Property(Ref(new LocalVariable("value", TypeParameterWith(constraint)) { IsReadonly = true }));

        var hit = ReadonlyLocalReceivers.WriteOf(Assign(target));

        Assert.NotNull(hit);
        Assert.Equal("MIST0207", hit.Descriptor.Number.Value);
        Assert.Equal("value", hit.Name);
        Assert.Same(target, hit.At);
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct)]
    [InlineData(TypeParameterConstraintKind.Stampable)]
    public void CallsThroughReadonlyStructConstrainedLocalsRequireAReadonlyMethod(TypeParameterConstraintKind constraint)
    {
        var call = Call(Ref(new LocalVariable("value", TypeParameterWith(constraint)) { IsReadonly = true }));

        var refusal = ReadonlyLocalReceivers.MutableCall(call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal("readonly local variable 'value'", refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(call, _ => true));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(TypeParameterConstraintKind.Class, true)]
    [InlineData(TypeParameterConstraintKind.Struct, false)]
    public void OtherGenericLocalsCanBeWrittenAndCalled(TypeParameterConstraintKind? constraint, bool isReadonly)
    {
        var receiver = Ref(new LocalVariable("value", TypeParameterWith(constraint)) { IsReadonly = isReadonly });

        Assert.Null(ReadonlyLocalReceivers.WriteOf(Assign(Property(receiver))));
        Assert.Null(ReadonlyLocalReceivers.MutableCall(Call(receiver), _ => false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritesThroughReadonlyRefStructLocalsAreRefused(bool nested)
    {
        var root = Ref(new LocalVariable("value", plain) { IsRef = true, IsReadonly = true });
        Expression receiver = nested ? Access(root, Hold(plain, "Inner", plain)) : root;
        var target = Property(receiver);

        var hit = ReadonlyLocalReceivers.WriteOf(Assign(target));

        Assert.NotNull(hit);
        Assert.Equal("MIST0207", hit.Descriptor.Number.Value);
        Assert.Equal("value", hit.Name);
        Assert.Same(target, hit.At);
    }

    [Theory]
    [InlineData(false, "readonly local variable 'value'")]
    [InlineData(true, "'value.Inner', reached through readonly local variable 'value'")]
    public void CallsThroughReadonlyRefStructLocalsRequireAReadonlyMethod(bool nested, string expected)
    {
        var root = Ref(new LocalVariable("value", plain) { IsRef = true, IsReadonly = true });
        Expression receiver = nested ? Access(root, Hold(plain, "Inner", plain)) : root;
        var call = Call(receiver);

        var refusal = ReadonlyLocalReceivers.MutableCall(call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal(expected, refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(call, _ => true));
    }

    private static TypeParameter TypeParameterWith(TypeParameterConstraintKind? constraint)
    {
        var type = new TypeParameter("T", 0, new Scope(null), null);
        if(constraint is { } kind)
        {
            type.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return type;
    }

    private MemberAccessExpression Property(Expression receiver)
    {
        var property = new Property("P", f.Int32, default) { Setter = new PropertyAccessor() };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, f.Int32, member: new PropertyResult(property, receiver.Type, []));
    }

    private Expression Assign(Expression target)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, Int(1), f.Int32);
    }

    private Expression Compound(Expression target, BinaryOperatorKind kind, IncrementForm form)
    {
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, kind, Int(1), f.Int32, @operator: null, form);
    }

    private InvocationExpression Call(Expression receiver)
    {
        var node = HandBuiltModel.Node();
        var method = new Method("Bump", f.Void, [], default);
        return new InvocationExpression(node, new MemberAccessExpression(node, receiver, method.Name, f.Void), [], f.Void, method, []);
    }

    private LiteralExpression Int(int value)
    {
        return new LiteralExpression(HandBuiltModel.Node(), value, f.Int32);
    }
}