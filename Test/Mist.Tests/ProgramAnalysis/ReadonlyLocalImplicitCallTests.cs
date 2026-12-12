using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReadonlyLocalImplicitCallTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("property", "P")]
    [InlineData("count", "Count")]
    [InlineData("indexer", "this[]")]
    [InlineData("empty list", "Count")]
    [InlineData("slice indexer", "this[]")]
    [InlineData("slice method", "Slice")]
    public void PatternsRequireReadonlyAccessors(string form, string member)
    {
        var node = HandBuiltModel.Node();
        var receiver = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var count = new Property("Count", f.Int32, default) { Getter = new PropertyAccessor() };
        var property = new Property("P", f.Int32, default) { Getter = new PropertyAccessor() };
        var indexer = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default) { Getter = new PropertyAccessor() };
        var element = new ListPatternElement(new CatchAllPattern(node, f.Int32, null), IsSlice: false, f.Int32);
        var slice = new Method("Slice", f.Int32, [], default);
        object site = form switch
        {
            "property" => new PropertySubpattern(node, property.Name, element.Subpattern!, f.Int32, new PropertyResult(property, f.Int32, [])),
            "empty list" => new ListPattern(node, [], f.Int32) { Count = count, Indexer = indexer },
            "slice indexer" => new ListPattern(node, [element with { IsSlice = true }], f.Int32) { Slice = new CountedSlice(count, indexer, null) },
            "slice method" => new ListPattern(node, [element with { IsSlice = true }], f.Int32) { Slice = new CountedSlice(count, null, slice) },
            _ => new ListPattern(node, [element], f.Int32) { Count = count, Indexer = indexer },
        };

        var refusal = ReadonlyLocalReceivers.MutableImplicitCall(site, receiver, _ => false, p => form is not ("count" or "empty list") && p != property, _ => false);

        AssertCall(refusal, member, "readonly local variable 'value'");
        Assert.Null(ReadonlyLocalReceivers.MutableImplicitCall(site, receiver, _ => true, _ => true, _ => true));
    }

    [Theory]
    [InlineData("is")]
    [InlineData("switch")]
    [InlineData("arm")]
    [InlineData("property")]
    [InlineData("and")]
    [InlineData("or")]
    [InlineData("not")]
    [InlineData("list element")]
    [InlineData("tuple")]
    public void PatternChildrenRetainTheOriginalScrutinee(string form)
    {
        var node = HandBuiltModel.Node();
        var value = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var pattern = new CatchAllPattern(node, f.Int32, null);
        var arm = new SwitchArm(node, pattern, null, value);
        var field = Hold(f.Int32, "Field", f.Int32);
        var (parent, child, inherited) = form switch
        {
            "is" => ((object)new IsPatternExpression(node, value, pattern, f.Int32), (object)pattern, (Expression?)null),
            "switch" => (new SwitchExpression(node, value, [arm], f.Int32), arm, null),
            "arm" => (arm, pattern, value),
            "property" => (new PropertySubpattern(node, field.Name, pattern, f.Int32, new FieldResult(field, f.Int32, [])), pattern, value),
            "and" => (new ConjunctionPattern(node, f.Int32, [pattern]), pattern, value),
            "or" => (new DisjunctionPattern(node, f.Int32, [pattern]), pattern, value),
            "not" => (new NegatedPattern(node, f.Int32, pattern), pattern, value),
            "list element" => (new ListPatternElement(pattern, IsSlice: false, f.Int32), pattern, value),
            _ => (new TuplePattern(node, [pattern], f.Int32, null, null), pattern, value),
        };

        Assert.Same(value, ReadonlyLocalReceivers.PatternReceiver(parent, child, inherited));
    }

    [Fact]
    public void SwitchGuardDoesNotInheritThePatternReceiver()
    {
        var node = HandBuiltModel.Node();
        var value = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var pattern = new CatchAllPattern(node, f.Int32, null);
        var guard = new IsPatternExpression(node, Ref(new LocalVariable("other", f.Int32)), pattern, f.Int32);
        var arm = new SwitchArm(node, pattern, guard, value);

        Assert.Null(ReadonlyLocalReceivers.PatternReceiver(arm, guard, value));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void BoundMethodChecksTheSelectedInstanceMember(bool isReadonly, bool isClassRoot, bool isStatic)
    {
        var type = isClassRoot ? (ConcreteType)f.Counter : f.Int32;
        var root = Ref(new LocalVariable("value", type) { IsReadonly = isReadonly });
        var receiver = Access(root, Hold(type, "Counter", f.Counter));
        var method = new Method("Bump", f.Void, [], new MemberModifiers { IsStatic = isStatic });
        var bound = new FunctionReferenceExpression(receiver.Node, receiver, method, new FunctionType([], f.Void, isPure: false));

        var refusal = ReadonlyLocalReceivers.MutableImplicitCall(bound, null, _ => false, _ => false, _ => false);

        if(isReadonly && !isClassRoot && !isStatic)
        {
            AssertCall(refusal, "Bump", "'value.Counter', reached through readonly local variable 'value'");
            Assert.Null(ReadonlyLocalReceivers.MutableImplicitCall(bound, null, _ => true, _ => false, _ => false));
        }
        else
        {
            Assert.Null(refusal);
        }
    }

    [Theory]
    [InlineData(false, false, false, false, "GetEnumerator")]
    [InlineData(true, false, true, true, "GetEnumerator")]
    [InlineData(false, true, false, false, null)]
    [InlineData(true, true, false, false, "MoveNext")]
    [InlineData(true, true, true, false, "Current")]
    [InlineData(true, true, true, true, null)]
    public void EnumerationChecksCallbacksOnReadonlyStorage(
        bool returnsRef, bool readonlyGet, bool readonlyMove, bool readonlyCurrent, string? expected)
    {
        var root = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var collection = Access(root, Hold(f.Int32, "Collection", f.Counter));
        var get = new Method("GetEnumerator", f.Counter, [], new MemberModifiers { IsRef = returnsRef });
        var move = new Method("MoveNext", f.Int32, [], default);
        var current = new Property("Current", f.Int32, default) { Getter = new PropertyAccessor() };
        var loop = new ForEachStatement(new LocalVariable("item", f.Int32), collection, HandBuiltModel.Block())
        {
            GetEnumerator = get,
            MoveNext = move,
            Current = current,
        };

        var refusal = ReadonlyLocalReceivers.MutableImplicitCall(loop, null, m => m == get ? readonlyGet : readonlyMove, _ => readonlyCurrent, _ => true);

        if(expected is null)
        {
            Assert.Null(refusal);
        }
        else
        {
            AssertCall(refusal, expected, "'value.Collection', reached through readonly local variable 'value'");
        }
    }

    [Fact]
    public void FormattingUsesTheSameReceiverDecision()
    {
        var root = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var receiver = Access(root, Hold(f.Int32, "Counter", f.Counter));
        var formatter = new Method("ToString", f.Int32, [], default);

        AssertCall(ReadonlyLocalReceivers.MutableFormatter(receiver, formatter, _ => false),
            "ToString", "'value.Counter', reached through readonly local variable 'value'");
        Assert.Null(ReadonlyLocalReceivers.MutableFormatter(receiver, formatter, _ => true));
    }

    private static void AssertCall(ReadonlyCall? refusal, string member, string receiver)
    {
        var call = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", call.Diagnostic.Number.Value);
        Assert.Equal(member, call.Member);
        Assert.Equal(receiver, call.Receiver);
    }
}