using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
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
    private readonly FormattingCallbacks formatting = new();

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
        var element = new ListPatternElement(new CatchAllPattern(node, f.Int32, new LocalVariable("item", f.Int32)), IsSlice: false, f.Int32);
        var slice = new Method("Slice", f.Int32, [], default);
        object site = form switch
        {
            "property" => new PropertySubpattern(node, property.Name, element.Subpattern!, f.Int32, new PropertyResult(property, f.Int32, [])),
            "empty list" => new ListPattern(node, [], f.Int32) { CountMember = new PropertyResult(count, f.Int32, []), Indexer = indexer },
            "slice indexer" => new ListPattern(node, [element with { IsSlice = true }], f.Int32) { Slice = new CountedSlice(count, indexer, null) },
            "slice method" => new ListPattern(node, [element with { IsSlice = true }], f.Int32) { Slice = new CountedSlice(count, null, slice) },
            _ => new ListPattern(node, [element], f.Int32) { CountMember = new PropertyResult(count, f.Int32, []), Indexer = indexer },
        };

        var refusal = ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), site, receiver, _ => false, p => form is not ("count" or "empty list") && p != property, _ => false);

        AssertCall(refusal, member, "readonly local variable 'value'");
        Assert.Null(ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), site, receiver, _ => true, _ => true, _ => true));
    }

    [Fact]
    public void DiscardedPropertyDoesNotCallItsGetter()
    {
        var receiver = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var property = new Property("P", f.Int32, default) { Getter = new PropertyAccessor() };
        var discard = new CatchAllPattern(receiver.Node, f.Int32, null);
        var subpattern = new PropertySubpattern(receiver.Node, property.Name, discard, f.Int32, new PropertyResult(property, f.Int32, []));

        Assert.Null(ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), subpattern, receiver, _ => false, _ => false, _ => false));
    }

    [Theory]
    [InlineData("Count", false)]
    [InlineData("Count", true)]
    [InlineData("Length", false)]
    [InlineData("Length", true)]
    public void ListPatternChecksTheBoundLengthGetter(string selected, bool isReadonly)
    {
        var root = Ref(new LocalVariable("s", f.Int32) { IsReadonly = true });
        var receiver = Access(root, Hold(f.Int32, "Box", f.Counter));
        var count = new Property("Count", f.Int32, default) { Getter = new PropertyAccessor() };
        var length = new Property("Length", f.Int32, default) { Getter = new PropertyAccessor() };
        f.Counter.PropertiesList.AddRange([count, length]);
        var getter = selected == "Count" ? count : length;
        var list = new ListPattern(receiver.Node, [], f.Counter) { CountMember = new PropertyResult(getter, f.Counter, []) };

        var refusal = ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), list, receiver, _ => true, property => property == getter && isReadonly, _ => true);

        if(isReadonly)
        {
            Assert.Null(refusal);
        }
        else
        {
            AssertCall(refusal, selected, "'s.Box', reached through readonly local variable 's'");
        }
    }

    [Theory]
    [InlineData("bare slice", false, false)]
    [InlineData("position discard", true, false)]
    [InlineData("slice discard", true, false)]
    [InlineData("position binding", true, true)]
    [InlineData("slice binding", true, true)]
    public void PatternsOnlyCheckAccessorsTheyInvoke(string form, bool readsCount, bool readsItem)
    {
        var node = HandBuiltModel.Node();
        var receiver = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var count = new Property("Count", f.Int32, default) { Getter = new PropertyAccessor() };
        var position = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default) { Getter = new PropertyAccessor() };
        var slice = new Method("Slice", f.Counter, [], default);
        var isSlice = form is "bare slice" or "slice discard" or "slice binding";
        var binding = readsItem ? new LocalVariable("item", f.Int32) : null;
        var pattern = form == "bare slice" ? null : new CatchAllPattern(node, f.Int32, binding);
        var list = new ListPattern(node, [new ListPatternElement(pattern, isSlice, pattern?.NarrowedType)], f.Int32)
        {
            CountMember = new PropertyResult(count, f.Int32, []),
            Indexer = position,
            Slice = pattern is not null && isSlice ? new CountedSlice(count, null, slice) : null,
        };

        var countCall = ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), list, receiver, _ => true, _ => false, _ => true);
        var itemCall = ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), list, receiver, _ => false, _ => true, _ => false);

        if(readsCount)
        {
            AssertCall(countCall, "Count", "readonly local variable 'value'");
        }
        else
        {
            Assert.Null(countCall);
        }

        if(readsItem)
        {
            AssertCall(itemCall, isSlice ? "Slice" : "this[]", "readonly local variable 'value'");
        }
        else
        {
            Assert.Null(itemCall);
        }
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

        var refusal = ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), bound, null, _ => false, _ => false, _ => false);

        if(isReadonly && !isStatic)
        {
            AssertCall(refusal, "Bump", "'value.Counter', reached through readonly local variable 'value'");
            Assert.Null(ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), bound, null, _ => true, _ => false, _ => false));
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

        var refusal = ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), loop, null, m => m == get ? readonlyGet : readonlyMove, _ => readonlyCurrent, _ => true);

        if(expected is null)
        {
            Assert.Null(refusal);
        }
        else
        {
            AssertCall(refusal, expected, "'value.Collection', reached through readonly local variable 'value'");
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void FormattingChecksTheIFormattableImplementation(bool formatterReadonly, bool readonlyReceiver)
    {
        var (contract, slot) = FormattingFragments.Formattable(HandBuiltModel.Class("String"));
        var overload = new Method("ToString", slot.ReturnType, [new Parameter("first", f.Int32), new Parameter("second", f.Int32)], slot.Modifiers);
        var formatter = new Method("ToString", slot.ReturnType, slot.ParametersList, slot.Modifiers);
        f.Counter.BaseAbstractTypes.Add(contract);
        f.Counter.MethodsList.AddRange([overload, formatter]);
        var root = Ref(new LocalVariable("value", f.Int32) { IsReadonly = readonlyReceiver });
        var receiver = Access(root, Hold(f.Int32, "Counter", f.Counter));

        var call = ReadonlyLocalReceivers.MutableFormatter(new FlowGraphs(), receiver, formatting, method => ReferenceEquals(method, formatter) == formatterReadonly);

        if(readonlyReceiver && !formatterReadonly)
        {
            AssertCall(call, "ToString", "'value.Counter', reached through readonly local variable 'value'");
        }
        else
        {
            Assert.Null(call);
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void FormattingUsesTheObjectSlotWhenThereIsNoIFormattableSlot(bool implementsFormattable, bool readonlyFallback, bool refuses)
    {
        var slots = new NativeSlotFragments();
        var native = new ClassType("Object", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        native.MethodsList.Add(new Method("ToString", slots.Text, [], DeclarationFragments.Public)
        {
            DeclaringType = native,
            SlotKind = NativeSlotKind.Defaulted,
            IsNativeNewSlot = true,
        });
        var parent = slots.Source("Parent", native);
        var fallback = slots.Member(parent, "ToString", slots.Text);
        var child = slots.Source("Child", parent);
        _ = slots.Member(child, "ToString", slots.Text, parameters: slots.Int);
        var (contract, slot) = FormattingFragments.Formattable(slots.Text);
        var formatted = new Method(slot.Name, slot.ReturnType, slot.ParametersList, slot.Modifiers);
        if(implementsFormattable)
        {
            child.BaseAbstractTypes.Add(contract);
            child.MethodsList.Add(formatted);
        }

        var root = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var receiver = Access(root, Hold(f.Int32, "Counter", child));
        var call = ReadonlyLocalReceivers.MutableFormatter(new FlowGraphs(), receiver, formatting,
            method => ReferenceEquals(method, readonlyFallback ? fallback : formatted));

        if(refuses)
        {
            AssertCall(call, "ToString", "'value.Counter', reached through readonly local variable 'value'");
        }
        else
        {
            Assert.Null(call);
        }
    }

    [Theory]
    [InlineData("interface")]
    [InlineData("constraint")]
    [InlineData("inherited constraint")]
    public void FormattingChecksTheSlotPromisedByTheStaticType(string type)
    {
        var (contract, slot) = FormattingFragments.Formattable(HandBuiltModel.Class("String"));
        var derived = new AbstractType("Derived", "", null, null, null);
        derived.BaseAbstractTypes.Add(contract);
        var parameter = new TypeParameter("T", 0, f.Counter.Scope, null);
        parameter.ConstraintsList.Add(new TypeConstraint(type == "inherited constraint" ? derived : contract));
        IMistType memberType = type == "interface" ? contract : parameter;
        var root = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var receiver = Access(root, Hold(f.Int32, "Counter", memberType));

        var call = ReadonlyLocalReceivers.MutableFormatter(new FlowGraphs(), receiver, formatting, method => !ReferenceEquals(method, slot));

        AssertCall(call, "ToString", "'value.Counter', reached through readonly local variable 'value'");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FormattingFollowsTheClassThatImplementsTheSlot(bool reimplements)
    {
        var (contract, slot) = FormattingFragments.Formattable(HandBuiltModel.Class("String"));
        var parent = HandBuiltModel.Class("Parent");
        parent.BaseAbstractTypes.Add(contract);
        var inherited = new Method(slot.Name, slot.ReturnType, slot.ParametersList, slot.Modifiers);
        parent.MethodsList.Add(inherited);
        f.Counter.BaseType = parent;
        f.Counter.MethodsList.Add(new Method(slot.Name, slot.ReturnType, slot.ParametersList, slot.Modifiers));
        if(reimplements)
        {
            f.Counter.BaseAbstractTypes.Add(contract);
        }

        var root = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var receiver = Access(root, Hold(f.Int32, "Counter", f.Counter));

        var call = ReadonlyLocalReceivers.MutableFormatter(new FlowGraphs(), receiver, formatting, method => !ReferenceEquals(method, inherited));

        if(reimplements)
        {
            Assert.Null(call);
        }
        else
        {
            AssertCall(call, "ToString", "'value.Counter', reached through readonly local variable 'value'");
        }
    }

    [Theory]
    [InlineData(false, "ToString")]
    [InlineData(true, "Render")]
    public void FormattingUsesTheExplicitInterfaceAnswer(bool mapped, string name)
    {
        var (contract, slot) = FormattingFragments.Formattable(HandBuiltModel.Class("String"));
        var ordinary = new Method(slot.Name, slot.ReturnType, slot.ParametersList, slot.Modifiers);
        var answer = new Method(name, slot.ReturnType, slot.ParametersList, default)
        {
            ImplementedClosing = mapped ? null : contract,
        };
        f.Counter.MethodsList.AddRange([ordinary, answer]);
        if(mapped)
        {
            f.Counter.ConformancesList.Add(new ConformanceDeclaration(
                f.Counter, contract, "", [new MethodMapping(answer, slot, contract)], [], HandBuiltModel.Node()));
        }
        else
        {
            f.Counter.BaseAbstractTypes.Add(contract);
        }

        var root = Ref(new LocalVariable("value", f.Int32) { IsReadonly = true });
        var receiver = Access(root, Hold(f.Int32, "Counter", f.Counter));

        AssertCall(ReadonlyLocalReceivers.MutableFormatter(new FlowGraphs(), receiver, formatting, method => method == ordinary),
            name, "'value.Counter', reached through readonly local variable 'value'");
    }

    private static void AssertCall(ReadonlyCall? refusal, string member, string receiver)
    {
        var call = Assert.NotNull(refusal);
        Assert.Equal("MIST0253", call.Diagnostic.Number.Value);
        Assert.Equal(member, call.Member);
        Assert.Equal(receiver, call.Receiver);
    }
}