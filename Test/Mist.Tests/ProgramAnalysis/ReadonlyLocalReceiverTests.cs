using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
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
    [InlineData("field", false)]
    [InlineData("property", false)]
    [InlineData("compound", false)]
    [InlineData("increment", false)]
    [InlineData("decrement", false)]
    [InlineData("indexer", false)]
    [InlineData("nested field", false)]
    [InlineData("nested property", false)]
    [InlineData("tuple element property", false)]
    [InlineData("field", true)]
    [InlineData("property", true)]
    [InlineData("compound", true)]
    [InlineData("increment", true)]
    [InlineData("indexer", true)]
    public void WritesThroughReadonlyLocalStorageAreRefused(string form, bool isClass)
    {
        var type = isClass ? (ConcreteType)f.Counter : plain;
        var root = Ref(new LocalVariable("value", type) { IsReadonly = true });
        var inner = Access(root, Hold(type, "Inner", plain));
        var tuple = Tuple(plain, f.Int32);
        var pair = Ref(new LocalVariable("pair", tuple) { IsReadonly = true });
        var element = Access(pair, tuple.PositionalFields[0]);
        Expression target = form switch
        {
            "field" => Access(root, Hold(type, "X", f.Int32)),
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
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void WritesAndCallsThroughACoalescedOperandNameTheReadonlyLocal(bool isReadonly, bool onTheLeft)
    {
        var root = Ref(new LocalVariable("value", f.Counter) { IsReadonly = isReadonly });
        var inner = Access(root, Hold(f.Counter, "Inner", f.Counter));
        var fallback = Ref(new LocalVariable("fallback", f.Counter));
        var selected = new CoalesceExpression(HandBuiltModel.Node(), onTheLeft ? inner : fallback, onTheLeft ? fallback : inner, f.Counter);
        var target = Access(selected, Hold(f.Counter, "X", f.Int32));

        var hit = ReadonlyLocalReceivers.WriteOf(Assign(target));
        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), Call(selected), _ => false);

        if(!isReadonly)
        {
            Assert.Null(hit);
            Assert.Null(refusal);
            return;
        }

        AssertReadonlyWrite(hit, target);
        Assert.Equal("MIST0253", Assert.NotNull(refusal).Diagnostic.Number.Value);
        Assert.Equal("'value.Inner', reached through readonly local variable 'value'", refusal.Value.Receiver);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MutableLocalsAndForeachClassVariablesCanBeWrittenAndCalled(bool isClass, bool isIterationVariable)
    {
        var type = isClass ? (ConcreteType)f.Counter : plain;
        var receiver = Ref(new LocalVariable("value", type)
        {
            IsReadonly = isIterationVariable,
            IsIterationVariable = isIterationVariable,
        });

        Assert.Null(ReadonlyLocalReceivers.WriteOf(Assign(Property(receiver))));
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), Call(receiver), _ => false));
    }

    [Theory]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("indexer")]
    [InlineData("method")]
    [InlineData("extension property")]
    [InlineData("conversion")]
    public void WritesThroughClassValuedMembersNameTheReadonlyStructLocal(string form)
    {
        var receiver = ClassMember(form);
        var target = Property(receiver);

        AssertReadonlyWrite(ReadonlyLocalReceivers.WriteOf(Assign(target)), target);
    }

    [Theory]
    [InlineData("field", "value.Counter")]
    [InlineData("property", "value.Counter")]
    [InlineData("indexer", "value[]")]
    [InlineData("method", "value.Counter()")]
    [InlineData("extension property", "value.Counter")]
    [InlineData("conversion", "value.Counter")]
    public void CallsThroughClassValuedMembersRequireReadonlyMethods(string form, string path)
    {
        var receiver = ClassMember(form);
        var call = Call(Access(receiver, Hold(f.Counter, "Inner", plain)));

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal($"'{path}.Inner', reached through readonly local variable 'value'", refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => true));
    }

    [Theory]
    [InlineData("direct", false, "readonly local variable 'value'")]
    [InlineData("field", false, "'value.Inner', reached through readonly local variable 'value'")]
    [InlineData("tuple", false, "'pair.Item1', reached through readonly local variable 'pair'")]
    [InlineData("direct", true, "readonly local variable 'value'")]
    [InlineData("field", true, "'value.Inner', reached through readonly local variable 'value'")]
    public void MutableCallsNameTheReadonlyLocal(string form, bool isClass, string expected)
    {
        var type = isClass ? (ConcreteType)f.Counter : plain;
        var root = Ref(new LocalVariable("value", type) { IsReadonly = true });
        var tuple = Tuple(plain, f.Int32);
        var pair = Ref(new LocalVariable("pair", tuple) { IsReadonly = true });
        Expression receiver = form switch
        {
            "field" => Access(root, Hold(type, "Inner", plain)),
            "tuple" => Access(pair, tuple.PositionalFields[0]),
            _ => root,
        };
        var call = Call(receiver);

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal(call.Method!.Name, refusal.Value.Member);
        Assert.Equal(expected, refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvokingAFunctionValuedFieldRequiresAPureFunction(bool isPure)
    {
        var type = new FunctionType([], f.Void, isPure);
        var root = Ref(new LocalVariable("value", plain) { IsReadonly = true });
        var field = Access(root, Hold(plain, "Action", type));
        var call = new InvocationExpression(field.Node, field, [], f.Void, null, []);

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false);

        if(isPure)
        {
            Assert.Null(refusal);
            return;
        }

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal("Invoke", refusal.Value.Member);
        Assert.Equal("'value.Action', reached through readonly local variable 'value'", refusal.Value.Receiver);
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
    [InlineData("property", "P", true)]
    [InlineData("class property", "P", true)]
    [InlineData("extension property", "P", true)]
    [InlineData("indexer", "this[]", true)]
    [InlineData("from-end count", "Count", true)]
    [InlineData("slice count", "Count", true)]
    [InlineData("property", "P", false)]
    public void GettersOnReadonlyPathsMustBeReadonly(string form, string member, bool isReadonly)
    {
        var root = Ref(new LocalVariable("value", plain) { IsReadonly = isReadonly });
        var crate = Access(root, Hold(plain, "Counter", f.Counter));
        var node = HandBuiltModel.Node();
        var property = new Property("P", f.Int32, default) { Getter = new PropertyAccessor() };
        var indexer = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default) { Getter = new PropertyAccessor() };
        var count = new Property("Count", f.Int32, default) { Getter = new PropertyAccessor() };
        Expression access = form switch
        {
            "class property" => Property(crate),
            "extension property" => new ExtensionPropertyAccessExpression(node, root, property, "Extensions", f.Int32),
            "indexer" => new IndexExpression(node, crate, Int(0), f.Int32) { Indexer = indexer },
            "from-end count" => new IndexExpression(node, root, Int(0), f.Int32)
            {
                FromEnd = new CountedIndexer(indexer, f.Int32, count),
                Indexer = indexer,
            },
            "slice count" => new IndexExpression(node, root, Int(0), plain)
            {
                Slice = new CountedSlice(count, null, new Method("Slice", plain, [], default)),
            },
            _ => Property(root),
        };

        var refusal = ReadonlyLocalReceivers.MutableGetter(new FlowGraphs(), access, AccessDirection.Read, _ => false, _ => false);

        if(isReadonly)
        {
            _ = Assert.NotNull(refusal);
            Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
            Assert.Equal(member, refusal.Value.Member);
            var path = form is "class property" or "indexer" ? "'value.Counter', reached through " : "";
            Assert.Equal(path + "readonly local variable 'value'", refusal.Value.Receiver);
        }
        else
        {
            Assert.Null(refusal);
        }

        Assert.Null(ReadonlyLocalReceivers.MutableGetter(new FlowGraphs(), access, AccessDirection.Read, _ => true, _ => true));
        Assert.Null(ReadonlyLocalReceivers.MutableGetter(new FlowGraphs(), access, AccessDirection.Write, _ => false, _ => false));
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

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal("readonly local variable 'value'", refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => true));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(TypeParameterConstraintKind.Class, false)]
    [InlineData(TypeParameterConstraintKind.Struct, false)]
    public void MutableGenericLocalsCanBeWrittenAndCalled(TypeParameterConstraintKind? constraint, bool isReadonly)
    {
        var receiver = Ref(new LocalVariable("value", TypeParameterWith(constraint)) { IsReadonly = isReadonly });

        Assert.Null(ReadonlyLocalReceivers.WriteOf(Assign(Property(receiver))));
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), Call(receiver), _ => false));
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

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal(expected, refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => true));
    }

    [Theory]
    [InlineData("span element")]
    [InlineData("span field")]
    [InlineData("span property")]
    [InlineData("span compound")]
    [InlineData("span increment")]
    [InlineData("ref indexer")]
    public void WritesThroughAddressableStructElementsAreRefused(string form)
    {
        var element = Indexed(form == "ref indexer" ? "ref indexer" : "span");
        Expression target = form switch
        {
            "span element" => element,
            "span field" => Access(element, Hold(plain, "X", f.Int32)),
            _ => Property(element),
        };
        var write = form switch
        {
            "span compound" => Compound(target, BinaryOperatorKind.Add, IncrementForm.None),
            "span increment" => Compound(target, BinaryOperatorKind.Add, IncrementForm.Postfix),
            _ => Assign(target),
        };

        var hit = ReadonlyLocalReceivers.WriteOf(write);

        Assert.NotNull(hit);
        Assert.Equal("MIST0207", hit.Descriptor.Number.Value);
        Assert.Equal("value", hit.Name);
        Assert.Same(target, hit.At);
    }

    [Theory]
    [InlineData("span")]
    [InlineData("ref indexer")]
    public void CallsThroughAddressableStructElementsRequireReadonlyMethods(string form)
    {
        var element = Indexed(form);
        var call = Call(Access(element, Hold(plain, "Inner", plain)));

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false);

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal("'value[].Inner', reached through readonly local variable 'value'", refusal.Value.Receiver);
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => true));
        Assert.Null(ReadonlyLocalReceivers.WriteOf(Property(element)));
    }

    [Fact]
    public void IndexingWritableSpansDoesNotRefuseMutation()
    {
        var element = Indexed("writable span");

        Assert.Null(ReadonlyLocalReceivers.WriteOf(Assign(Property(element))));
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), Call(element), _ => false));
    }

    [Theory]
    [InlineData("span slice", false)]
    [InlineData("span slice", true)]
    [InlineData("nested span slice", false)]
    [InlineData("nested span slice", true)]
    [InlineData("ref return", false)]
    [InlineData("ref return", true)]
    [InlineData("value return", true)]
    [InlineData("range indexer", true)]
    public void WritesToDerivedReadonlyStorageNameTheLocal(string form, bool nested)
    {
        var receiver = DerivedReceiver(form, isReadonly: true);
        var target = nested ? Property(receiver) : receiver;
        var replacement = new DefaultExpression(target.Node, target.Type);
        var assignment = new AssignmentExpression(target.Node, target, replacement, target.Type);

        AssertReadonlyWrite(ReadonlyLocalReceivers.WriteOf(assignment), target);
    }

    [Theory]
    [InlineData("span slice")]
    [InlineData("nested span slice")]
    [InlineData("ref return")]
    public void WritableReferencesToDerivedReadonlyStorageNameTheLocal(string form)
    {
        var receiver = DerivedReceiver(form, isReadonly: true);

        AssertReadonlyWrite(ReadonlyLocalReceivers.WriteThrough(receiver), receiver);
    }

    [Theory]
    [InlineData("span slice", true, false, "value[..][]")]
    [InlineData("nested span slice", true, false, "value[..][..][]")]
    [InlineData("ref return", true, false, "value.At()")]
    [InlineData("span slice", true, true, null)]
    [InlineData("nested span slice", true, true, null)]
    [InlineData("ref return", true, true, null)]
    [InlineData("span slice", false, false, null)]
    [InlineData("ref return", false, false, null)]
    [InlineData("value return", true, false, "value.At()")]
    [InlineData("range indexer", true, false, "value[][]")]
    [InlineData("class element", true, false, "value[]")]
    [InlineData("indexer by value", true, false, "value[]")]
    [InlineData("array", true, false, "value[]")]
    public void CallsOnDerivedStorageCheckTheLocalAndMethod(string form, bool isReadonly, bool methodIsReadonly, string? path)
    {
        var receiver = form is "class element" or "indexer by value" or "array" ? Indexed(form) : DerivedReceiver(form, isReadonly);

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), Call(receiver), _ => methodIsReadonly);

        if(path is null)
        {
            Assert.Null(refusal);
            return;
        }

        _ = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", refusal.Value.Diagnostic.Number.Value);
        Assert.Equal($"'{path}', reached through readonly local variable 'value'", refusal.Value.Receiver);
    }

    [Theory]
    [InlineData("span slice")]
    [InlineData("ref return")]
    public void WritesToDerivedWritableStorageAreAllowed(string form)
    {
        var receiver = DerivedReceiver(form, isReadonly: false);

        Assert.Null(ReadonlyLocalReceivers.WriteOf(Assign(Property(receiver))));
    }

    private static void AssertReadonlyWrite(ReadonlyHit? hit, Expression target)
    {
        Assert.NotNull(hit);
        Assert.Equal("MIST0207", hit.Descriptor.Number.Value);
        Assert.Equal("value", hit.Name);
        Assert.Same(target, hit.At);
    }

    private Expression ClassMember(string form)
    {
        var root = Ref(new LocalVariable("value", plain) { IsReadonly = true });
        var node = HandBuiltModel.Node();
        var property = new Property("Counter", f.Counter, default) { Getter = new PropertyAccessor() };
        var indexer = new Indexer(f.Counter, [new Parameter("index", f.Int32)], default) { Getter = new PropertyAccessor() };
        var method = new Method("Counter", f.Counter, [], new MemberModifiers { IsReadonly = true });
        var field = Access(root, Hold(plain, "Counter", f.Counter));
        return form switch
        {
            "property" => new MemberAccessExpression(node, root, property.Name, f.Counter, member: new PropertyResult(property, plain, [])),
            "indexer" => new IndexExpression(node, root, Int(0), f.Counter) { Indexer = indexer },
            "method" => new InvocationExpression(node, new MemberAccessExpression(node, root, method.Name, f.Counter), [], f.Counter, method, []),
            "extension property" => new ExtensionPropertyAccessExpression(node, root, property, "Extensions", f.Counter),
            "conversion" => new CastExpression(node, field, f.Counter, [], f.Counter),
            _ => field,
        };
    }

    private Expression DerivedReceiver(string form, bool isReadonly)
    {
        var node = HandBuiltModel.Node();
        if(form is "ref return" or "value return")
        {
            var root = Ref(new LocalVariable("value", plain) { IsReadonly = isReadonly });
            var method = new Method("At", plain, [], new MemberModifiers { IsRef = form == "ref return" });
            return new InvocationExpression(node, new MemberAccessExpression(node, root, method.Name, plain), [], plain, method, []);
        }

        var span = SpanOf(plain);
        var range = HandBuiltModel.Literal(new HandBuiltModel().Type(WellKnownTypes.Range.Name));
        var viewSource = Ref(new LocalVariable("value", form == "range indexer" ? plain : span) { IsReadonly = isReadonly });
        var slice = new IndexExpression(node, viewSource, range, span)
        {
            Indexer = form == "range indexer" ? new Indexer(span, [new Parameter("range", range.Type)], default) : null,
        };
        var view = form == "nested span slice" ? new IndexExpression(node, slice, range, span) : slice;
        return new IndexExpression(node, view, Int(0), plain);
    }

    private IndexExpression Indexed(string form)
    {
        var elementType = form == "class element" ? (ConcreteType)f.Counter : plain;
        var array = new ConstructedType(
            new ClassType(WellKnownTypes.Array.Name, "Standard", null, null, null), [plain, UnknownType.Instance]);
        IMistType receiverType = form switch
        {
            "ref indexer" or "indexer by value" => plain,
            "array" => array,
            _ => SpanOf(elementType),
        };

        var receiver = Ref(new LocalVariable("value", receiverType) { IsReadonly = form != "writable span" });
        return new IndexExpression(HandBuiltModel.Node(), receiver, Int(0), elementType)
        {
            Indexer = form is "ref indexer" or "indexer by value"
                ? new Indexer(plain, [new Parameter("index", f.Int32)], new MemberModifiers { IsRef = form == "ref indexer" })
                : null,
        };
    }

    private static ConstructedType SpanOf(IMistType elementType)
    {
        return new ConstructedType(
            new StructType(WellKnownTypes.Span.Name, "Standard", null, null, null), [elementType, UnknownType.Instance]);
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
        var property = new Property("P", f.Int32, default) { Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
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