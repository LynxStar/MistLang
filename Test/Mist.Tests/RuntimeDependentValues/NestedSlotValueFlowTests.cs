using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A slot nested in a type argument that stands for one value, judged by the refinement analyzer over
/// hand-built bodies (runtime-dependent-values Requirements 2.5, 7.6 and 8): a call's own capture of its
/// dependent parameter and a receiver's own slot are met by equality as well as by refinement equality, and
/// a receiver's own slot read through a member is that value wherever it is nested. A capture written inside a
/// type the call states stands for its refinement.
/// </summary>
[Trait("Tier", "2")]
public sealed class NestedSlotValueFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly TypeParameter capacity;
    private readonly MemberType list;
    private readonly LocalVariable n;
    private readonly LocalVariable m;

    public NestedSlotValueFlowTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        capacity = ring.TypeParametersList[0];
        list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
        n = new LocalVariable("n", range);
        m = new LocalVariable("m", range);
    }

    private IMistType Void => slots.Refinements.Built.Type("Void");

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static void Refused(IReadOnlyList<Diagnostic> diagnostics, string message)
    {
        var refused = Assert.Single(diagnostics);
        Assert.Equal("MIST0640", refused.Number.Value);
        Assert.Contains(message, refused.Message, StringComparison.Ordinal);
    }

    private ConstructedType Rings(IMistType slot)
    {
        return slots.Closed(list, slots.Closed(ring, slot));
    }

    private (LocalVariable Rings, LocalDeclarationStatement Declared) RingsOf(LocalVariable name)
    {
        var written = slots.Capture(name, slots.Int);
        var rings = new LocalVariable("rings", Rings(written.Value));
        return (rings, HandBuiltSlots.Declare(rings, HandBuiltRefinements.Local(rings.Type, "made"), written));
    }

    private static SlotCapture Own(LocalVariable receiver, TypeParameter parameter, IMistType domain, int position)
    {
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(receiver), parameter.Name, domain, member: new TypeResult(parameter));
        return new SlotCapture($"{receiver.Name}.{parameter.Name}", domain, domain, read, position);
    }

    [Fact]
    public void ACallsOwnCaptureNestedInAnArgumentIsMetByItsValueUnlessWrittenInsideAStatedType()
    {
        ExpressionStatement call(Expression rings, SlotCapture stated, bool insideType = false)
        {
            var element = slots.Closed(ring, stated.Value);
            var taken = slots.Closed(list, element);
            var method = new Method("Run", Void, [new Parameter("rings", taken)], new MemberModifiers { IsStatic = true });
            var callee = new MethodReferenceExpression(HandBuiltModel.Node(), method, [insideType ? element : stated.Value]);
            return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [rings], Void, method, [taken]) { Captures = [stated] });
        }

        var (rings, declared) = RingsOf(n);

        Refused(Analyze(declared, call(HandBuiltRefinements.Read(rings), slots.Capture(m, slots.Int))), "'n' and 'm' are not proven identical");
        Assert.Empty(Analyze(declared, call(HandBuiltRefinements.Read(rings), slots.Capture(m, slots.Int), insideType: true)));

        var literal = new LocalVariable("fifteen", Rings(slots.Literal(15)));
        var fifteen = slots.Refinements.Binary(HandBuiltRefinements.Read(m), BinaryOperatorKind.Equal, slots.Refinements.Literal(15L));
        var given = new LocalDeclarationStatement(literal, HandBuiltRefinements.Local(literal.Type, "made"));

        Assert.Empty(Analyze(given, HandBuiltRefinements.If(fifteen, call(HandBuiltRefinements.Read(literal), slots.Capture(m, slots.Int)))));
        Refused(Analyze(given, call(HandBuiltRefinements.Read(literal), slots.Capture(m, slots.Int))), "'15' and 'm' are not proven identical");
    }

    [Fact]
    public void ACallsOwnValueMeetingANameWrittenForItsRefinementSaysWhatEachSideHolds()
    {
        var returned = slots.Capture(m, slots.Int);
        var make = new Method("Make", Rings(capacity), [], new MemberModifiers { IsStatic = true });
        var made = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [returned.Value]), [], Rings(returned.Value), make, [])
        {
            Captures = [returned],
        };
        var written = slots.Capture(n, slots.Int);

        Refused(
            Analyze(HandBuiltSlots.Declare(new LocalVariable("made", Rings(written.Value)), made, written)),
            "'List<Ring<m>>' is not proven to be 'List<Ring<n>>': 'm' and 'n' are not proven identical: the result of 'Make<m>()' holds 'Ring's of exactly the value 'm' "
            + "had at the call, while 'List<Ring<n>>' as written holds 'Ring's of any value in 'Range', and a slot nested in a type argument must match exactly "
            + "because the 'List' is shared. Declare the local with 'var' to keep the call's own type.");

        var sameName = slots.Capture(m, slots.Int);
        Refused(
            Analyze(HandBuiltSlots.Declare(new LocalVariable("made", Rings(sameName.Value)), made, sameName)),
            "'List<Ring<m>>' is not proven to be 'List<Ring<Range>>': 'm' and 'Range' are not proven identical: the result of 'Make<m>()' holds 'Ring's of exactly the value 'm' "
            + "had at the call, while 'List<Ring<m>>' as written holds 'Ring's of any value in 'Range'");

        ExpressionStatement run(Expression rings)
        {
            var taking = slots.Capture(m, slots.Int);
            var taken = slots.Closed(list, slots.Closed(ring, taking.Value));
            var method = new Method("Run", Void, [new Parameter("rings", taken)], new MemberModifiers { IsStatic = true });
            var callee = new MethodReferenceExpression(HandBuiltModel.Node(), method, [taking.Value]);
            return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [rings], Void, method, [taken]) { Captures = [taking] });
        }

        var (rings, declared) = RingsOf(n);
        var literal = new LocalVariable("fifteen", Rings(slots.Literal(15)));

        Refused(
            Analyze(declared, run(HandBuiltRefinements.Read(rings))),
            "'List<Ring<n>>' is not proven to be 'List<Ring<m>>': 'n' and 'm' are not proven identical: 'Run<m>(rings)' takes 'Ring's of exactly the value 'm' had "
            + "at the call, while 'List<Ring<n>>' as written holds 'Ring's of any value in 'Range', and a slot nested in a type argument must match exactly because "
            + "the 'List' is shared. Pass a 'List' that a call closed with 'm' produced, directly or through a local declared with 'var'.");
        var fifteen = Assert.Single(Analyze(new LocalDeclarationStatement(literal, HandBuiltRefinements.Local(literal.Type, "made")), run(HandBuiltRefinements.Read(literal)))).Message;

        Assert.StartsWith("'List<Ring<15>>' is not proven to be 'List<Ring<m>>': '15' and 'm' are not proven identical (fails when m <= 14", fifteen, StringComparison.Ordinal);
        Assert.DoesNotContain("holds", fifteen, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFixForACallsResultIsTheOneItsSiteAllows()
    {
        InvocationExpression made()
        {
            var returned = slots.Capture(m, slots.Int);
            var make = new Method("Make", Rings(capacity), [], new MemberModifiers { IsStatic = true });
            return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [returned.Value]), [], Rings(returned.Value), make, [])
            {
                Captures = [returned],
            };
        }

        const string holding = ": the result of 'Make<m>()' holds 'Ring's of exactly the value 'm' had at the call, while 'List<Ring<n>>' as written holds 'Ring's of any value "
            + "in 'Range', and a slot nested in a type argument must match exactly because the 'List' is shared";
        var (rings, declared) = RingsOf(n);

        Refused(
            Analyze(declared, HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(rings), made()))),
            holding + ". Keep the result in a new local declared with 'var' to keep the call's own type.");

        var range = new RefinementArgument(slots.Int, n.Type, null);
        var get = new Method("Get", Rings(range), [], new MemberModifiers { IsStatic = true });
        var returning = slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(new ReturnStatement(made(), Rings(range))), member: get);

        Refused(
            returning,
            ": the result of 'Make<m>()' holds 'Ring's of exactly the value 'm' had at the call, while 'List<Ring<Range>>' as written holds 'Ring's of any value in 'Range', "
            + "and a slot nested in a type argument must match exactly because the 'List' is shared. Give the method a dependent parameter, as 'Make' has, write the "
            + "return type with it, and close the call with it.");

        var take = new Method("Take", Void, [new Parameter("rings", Rings(range))], new MemberModifiers { IsStatic = true });
        var taking = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take, []), [made()], Void, take, [Rings(range)]);
        var passed = Assert.Single(Analyze(HandBuiltRefinements.Evaluate(taking))).Message;

        Assert.EndsWith("because the 'List' is shared.", passed, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "'Pair<m, m>[]' is not proven to be 'Pair<Range, Range>[]': 'm' and 'Range' are not proven identical")]
    [InlineData(false, "'Pair<m, m>[]' is not proven to be 'Pair<n, Range>[]': 'm' and 'n' are not proven identical")]
    public void EveryCollidingWrittenSlotOfACallsResultIsNamedByItsRefinement(bool sameFirstName, string message)
    {
        var pair = Pair();
        var returned = slots.Capture(m, slots.Int);
        var result = Pairs(pair, returned.Value, returned.Value);
        var make = new Method("Make", result, [], new MemberModifiers { IsStatic = true });
        var made = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [returned.Value]), [], result, make, [])
        {
            Captures = [returned],
        };
        var first = slots.Capture(sameFirstName ? m : n, slots.Int);
        var second = slots.Capture(m, slots.Int);
        var written = new LocalVariable("pairs", Pairs(pair, first.Value, second.Value));

        Refused(Analyze(HandBuiltSlots.Declare(written, made, first, second)), message);
    }

    [Theory]
    [InlineData("Size", "Range")]
    [InlineData("Other", "box.Other")]
    public void RepeatedFieldCapturesAreNamedConsistentlyAcrossTheHeadingAndComparison(string writtenField, string expectedName)
    {
        var boxType = HandBuiltModel.Class("Box");
        var box = new LocalVariable("box", boxType);
        var size = new Field("Size", m.Type, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = boxType };
        var writtenSize = writtenField == size.Name ? size
            : new Field(writtenField, size.Type, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = boxType };

        SlotCapture capture(Field field, int position)
        {
            var read = new MemberAccessExpression(HandBuiltModel.Node(position), HandBuiltRefinements.Read(box), field.Name, field.Type,
                member: new FieldResult(field, boxType, []));
            return new SlotCapture($"box.{field.Name}", slots.Int, slots.Int, read, position);
        }

        var pair = Pair();
        var returned = capture(size, 1);
        var result = Pairs(pair, returned.Value, returned.Value);
        var make = new Method("Make", result, [], new MemberModifiers { IsStatic = true });
        var made = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [returned.Value]), [], result, make, [])
        {
            Captures = [returned],
        };
        var first = capture(writtenSize, 2);
        var second = capture(writtenSize, 3);
        var written = new LocalVariable("pairs", Pairs(pair, first.Value, second.Value));

        Refused(Analyze(HandBuiltSlots.Declare(written, made, first, second)),
            $"'Pair<box.Size, box.Size>[]' is not proven to be 'Pair<{expectedName}, {expectedName}>[]': 'box.Size' and '{expectedName}' are not proven identical");
    }

    [Theory]
    [InlineData(false, "size, size", "size")]
    [InlineData(true, "7, 7", "7")]
    public void AWrittenNestedRefinementKeepsItsNameInTheHeadingAndComparisonAfterAWrite(bool reassign, string expectedSlots, string expectedValue)
    {
        var pair = Pair();
        var local = new LocalVariable("size", slots.Int);
        var first = slots.Capture(local, slots.Int);
        var second = slots.Capture(local, slots.Int);
        var written = new LocalVariable("pairs", Pairs(pair, first.Value, second.Value));
        var declared = HandBuiltSlots.Declare(written, HandBuiltRefinements.Local(written.Type, "made"), first, second);
        var taking = slots.Capture(local, slots.Int);
        var taken = Pairs(pair, taking.Value, taking.Value);
        var take = new Method("Take", Void, [new Parameter("pairs", taken)], new MemberModifiers { IsStatic = true });
        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), take, [taking.Value]);
        var call = HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [HandBuiltRefinements.Read(written)], Void, take, [taken])
        {
            Captures = [taking],
        });
        var write = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(local), slots.Refinements.Literal(7L)));

        Refused(reassign ? Analyze(declared, write, call) : Analyze(declared, call),
            $"'Pair<int, int>[]' is not proven to be 'Pair<{expectedSlots}>[]': 'int' and '{expectedValue}' are not proven identical"
            + ": 'Take<size>(pairs)' takes 'Pair's of exactly the value 'size' had at the call");
    }

    private MemberType Pair()
    {
        var pair = HandBuiltSlots.Generic(HandBuiltModel.Class("Pair<>"), "A", slots.Int);
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        return pair;
    }

    private ConstructedType Pairs(MemberType pair, IMistType first, IMistType second)
    {
        return slots.Closed(slots.Array, slots.Closed(pair, first, second), UnknownType.Instance);
    }

    [Fact]
    public void ACreationsOwnCaptureNestedInAConstructorArgumentIsMetByItsValue()
    {
        var constructor = new Constructor("Ring", ring, [new Parameter("rings", Rings(capacity))], new MemberModifiers());

        ExpressionStatement create(Expression rings, LocalVariable closing)
        {
            var made = slots.Capture(closing, slots.Int);
            return HandBuiltRefinements.Evaluate(new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, made.Value), [rings], constructor, [], [Rings(made.Value)]) { Captures = [made] });
        }

        var (rings, declared) = RingsOf(n);
        var same = slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, slots.Refinements.Literal(15L));

        Refused(Analyze(declared, create(HandBuiltRefinements.Read(rings), m)), "'n' and 'm' are not proven identical");

        var literal = new LocalVariable("fifteen", Rings(slots.Literal(15)));
        var given = new LocalDeclarationStatement(literal, HandBuiltRefinements.Local(literal.Type, "made"));

        Assert.Empty(Analyze(given, HandBuiltRefinements.If(same, create(HandBuiltRefinements.Read(literal), n))));
    }

    [Fact]
    public void AReceiversOwnSlotReadThroughAMemberIsThatOneValueWhereverItIsNested()
    {
        var made = slots.Capture(m, slots.Int);
        var written = slots.Capture(n, slots.Int);
        var e = new LocalVariable("e", slots.Closed(ring, written.Value));
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, made.Value), [], null, [], []) { Captures = [made] };
        var declared = HandBuiltSlots.Declare(e, creation, written);
        var property = new Property("Rings", Rings(capacity), new MemberModifiers()) { DeclaringType = ring };

        Expression member()
        {
            var own = Own(e, capacity, slots.Int, 96);
            return new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(e), "Rings", Rings(own.Value), member: new PropertyResult(property, ring, []))
            {
                Captures = [own],
            };
        }

        var method = new Method("Run", Void, [new Parameter("rings", Rings(capacity))], new MemberModifiers()) { DeclaringType = ring };

        ExpressionStatement run(Expression rings)
        {
            var own = Own(e, capacity, slots.Int, 97);
            var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(e), "Run", Void) { Captures = [own] };
            return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [rings], Void, method, [Rings(own.Value)]));
        }

        Assert.Empty(Analyze(declared, run(member())));

        var (rings, ofN) = RingsOf(n);

        Refused(Analyze(declared, ofN, run(HandBuiltRefinements.Read(rings))), "'n' and 'e.Capacity' are not proven identical");

        var element = new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(rings), slots.Refinements.Literal(0), slots.Closed(ring, ofN.Captures[0].Value));
        var throughElement = new MemberAccessExpression(HandBuiltModel.Node(), element, "Run", Void);
        var itself = new InvocationExpression(HandBuiltModel.Node(), throughElement, [HandBuiltRefinements.Read(rings)], Void, method, [Rings(ofN.Captures[0].Value)]);

        Refused(Analyze(ofN, HandBuiltRefinements.Evaluate(itself)), "'n' and 'Ring<n>.Capacity' are not proven identical");

        var alias = slots.Capture(n, slots.Int);

        Refused(Analyze(declared, HandBuiltSlots.Declare(new LocalVariable("alias", Rings(alias.Value)), member(), alias)), "'e.Capacity' and 'n' are not proven identical");
    }
}