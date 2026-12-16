using Mist.Common.Diagnostics;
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

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The value positions no proof site of their own visits, where a value still meets a closing
/// (runtime-dependent-values Requirement 2.1 to 2.3 and 2.8, and design "A place moves onto the chain where the
/// flow graph has a step for it"): a switch arm's result, the right of <c>??</c>, a tuple literal's element typed by
/// the tuple it builds, an expression-bodied lambda's result, a property initializer and an indexer's or property's
/// expression getter. Each is judged where the flow evaluates the value, so it is proven where the facts or the
/// refinements make the slots fit and refused at the value where they do not. Each value here is placed where nothing
/// else judges it, so the closing it meets is recorded only by the position itself. A call's result refused at such a
/// position still says what each side holds, but no fix is offered, since it is not a local's initializer, an assignment,
/// a return or an argument (<see cref="NestedHolding"/>).
/// </summary>
[Trait("Tier", "2")]
public sealed class ClosingSiteValuePositionTests
{
    private const int At = 24;

    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly TypeParameter capacity;
    private readonly MemberType list;
    private readonly LocalVariable n;
    private readonly LocalVariable m;

    public ClosingSiteValuePositionTests()
    {
        n = new LocalVariable("n", slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));
        m = new LocalVariable("m", slots.Refinements.Between(slots.Int, 11L, 19L, "Small"));
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        capacity = ring.TypeParametersList[0];
        list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
    }

    private IMistType Void => slots.Refinements.Built.Type("Void");

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static Diagnostic RefusedAtTheValue(IReadOnlyList<Diagnostic> diagnostics, string number, string message)
    {
        var refused = Assert.Single(diagnostics);
        Assert.Equal(number, refused.Number.Value);
        Assert.Contains(message, refused.Message, StringComparison.Ordinal);
        Assert.Equal(At + 1, refused.Position().Start.Column);
        return refused;
    }

    // A ring created with n holds exactly n's value, which misses Small (11 to 19) where n is 20 or more; a ring held in a
    // local written 'Ring<n>' holds any value in Range (11 to 29), which misses Small exactly where its own slot is 20 to 29.
    private const string CreatedWithN = "'Ring<n>' is not proven to be 'Ring<m>': 'n' is not proven to lie in 'int >= 11 and <= 19' (fails when n >= 20).";

    private const string HeldAsRange = "'Ring<n>' is not proven to be 'Ring<Small>': 'n' is not proven to lie in 'int >= 11 and <= 19' (fails when a.Capacity >= 20 and a.Capacity <= 29).";

    private NewExpression Created(LocalVariable value)
    {
        var capture = slots.Capture(value, slots.Int);
        return new NewExpression(HandBuiltModel.Node(At), slots.Closed(ring, capture.Value), [], null, [], []) { Captures = [capture] };
    }

    private (LocalVariable Local, LocalDeclarationStatement Declared) Held(string name, LocalVariable value)
    {
        var capture = slots.Capture(value, slots.Int);
        var local = new LocalVariable(name, slots.Closed(ring, capture.Value));
        return (local, HandBuiltSlots.Declare(local, HandBuiltRefinements.Local(local.Type, $"{name}Source"), capture));
    }

    private IfStatement WhereEqual(params Statement[] statements)
    {
        return HandBuiltRefinements.If(slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(m)), statements);
    }

    private RefinedType Small => (RefinedType)m.Type;

    private ConstructedType RingOfSmall => slots.Closed(ring, new RefinementArgument(slots.Int, Small, null));

    [Fact]
    public void ASwitchArmMeetsTheSwitchsClosingWhereItIsEvaluated()
    {
        var (b, heldB) = Held("b", m);

        ExpressionStatement switched()
        {
            var arms = new[]
            {
                new SwitchArm(HandBuiltModel.Node(), new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, slots.Refinements.Literal(1L)), null, HandBuiltRefinements.Read(b)),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), null, Created(n)),
            };
            return HandBuiltRefinements.Evaluate(new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(n), arms, b.Type));
        }

        _ = RefusedAtTheValue(Analyze(heldB, switched()), "MIST0641", CreatedWithN);
        Assert.Empty(Analyze(heldB, WhereEqual(switched())));
    }

    [Fact]
    public void TheRightOfACoalesceMeetsItsClosingAndTheLeftMeetsNothing()
    {
        var made = slots.Capture(m, slots.Int);
        var closed = slots.Closed(ring, made.Value);
        var maybe = new LocalVariable("maybe", slots.Refinements.Built.Interner.GetOrCreateUnionType([closed, Void]));
        var heldMaybe = HandBuiltSlots.Declare(maybe, HandBuiltRefinements.Local(maybe.Type, "maybeSource"), made);

        ExpressionStatement coalesced()
        {
            return HandBuiltRefinements.Evaluate(new CoalesceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(maybe), Created(n), closed));
        }

        _ = RefusedAtTheValue(Analyze(heldMaybe, coalesced()), "MIST0641", CreatedWithN);
        Assert.Empty(Analyze(heldMaybe, WhereEqual(coalesced())));
    }

    [Fact]
    public void AnExpressionLambdasResultMeetsItsReturnClosingByRefinement()
    {
        var (a, heldA) = Held("a", n);
        var (b, heldB) = Held("b", m);
        var returning = slots.Refinements.Built.Interner.GetOrCreateFunctionType([], RingOfSmall);

        LocalDeclarationStatement lambda(LocalVariable result)
        {
            return new LocalDeclarationStatement(new LocalVariable("make", returning),
                new LambdaExpression(HandBuiltModel.Node(), [], HandBuiltRefinements.Read(result, At), null, false, returning));
        }

        _ = RefusedAtTheValue(Analyze(heldA, lambda(a)), "MIST0641", HeldAsRange);
        Assert.Empty(Analyze(heldB, lambda(b)));
    }

    [Fact]
    public void AnAsyncExpressionLambdasResultMeetsTheClosingItsTaskCompletesWith()
    {
        var (a, heldA) = Held("a", n);
        var (b, heldB) = Held("b", m);
        var task = slots.Refinements.Built.Type("Task<>");
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, task));
        var returning = slots.Refinements.Built.Interner.GetOrCreateFunctionType([], slots.Closed(task, RingOfSmall));

        LocalDeclarationStatement lambda(LocalVariable result)
        {
            return new LocalDeclarationStatement(new LocalVariable("make", returning),
                new LambdaExpression(HandBuiltModel.Node(), [], HandBuiltRefinements.Read(result, At), null, false, returning) { IsAsync = true });
        }

        _ = RefusedAtTheValue(Analyze(heldA, lambda(a)), "MIST0641", HeldAsRange);
        Assert.Empty(Analyze(heldB, lambda(b)));
    }

    [Fact]
    public void ATupleLiteralsElementMeetsTheElementOfTheTupleItBuildsWhereNothingElseMeetsTheLiteral()
    {
        var (a, heldA) = Held("a", n);
        var (b, heldB) = Held("b", m);
        var tuple = slots.Refinements.Built.Interner.GetOrCreateTupleType([RingOfSmall, slots.Int]);
        var returning = slots.Refinements.Built.Interner.GetOrCreateFunctionType([], tuple);

        LocalDeclarationStatement lambda(LocalVariable element)
        {
            var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [HandBuiltRefinements.Read(element, At), slots.Refinements.Literal(1L)], [null, null], tuple)
            {
                IsTargetTyped = true,
            };
            return new LocalDeclarationStatement(new LocalVariable("make", returning), new LambdaExpression(HandBuiltModel.Node(), [], literal, null, false, returning));
        }

        _ = RefusedAtTheValue(Analyze(heldA, lambda(a)), "MIST0641", HeldAsRange);
        Assert.Empty(Analyze(heldB, lambda(b)));
    }

    public static TheoryData<string> MemberRoots { get; } = ["property initializer", "property getter", "indexer getter"];

    [Theory]
    [MemberData(nameof(MemberRoots))]
    public void AMembersExpressionRootMeetsTheMembersDeclaredClosing(string root)
    {
        var own = new SlotCapture("Capacity", slots.Int, slots.Int, new TypeReferenceExpression(HandBuiltModel.Node(), capacity), 97);
        var made = slots.Create(own);
        var five = new ArrayCreationExpression(HandBuiltModel.Node(At), slots.Int, slots.Refinements.Literal(5L), slots.ArrayOf(slots.Literal(5)));

        Assert.Empty(slots.Refinements.Built.Analyze(new RefinementAnalyzer(), made, owner: ring, member: Member(root, made)));

        var refused = slots.Refinements.Built.Analyze(new RefinementAnalyzer(), five, owner: ring, member: Member(root, five));
        _ = RefusedAtTheValue(refused, "MIST0640", "'int[5]' is not proven to be 'int[Capacity]': '5' and 'Capacity' are not proven identical");
    }

    private object Member(string root, Expression value)
    {
        var type = slots.ArrayOf(capacity);
        return root switch
        {
            "property initializer" => new Property("Slots", type, new MemberModifiers()) { DeclaringType = ring, Getter = new PropertyAccessor { IsAuto = true }, Initializer = value },
            "property getter" => new Property("Slots", type, new MemberModifiers()) { DeclaringType = ring, Getter = new PropertyAccessor { ExpressionBody = value } },
            "indexer getter" => new Indexer(type, [new Parameter("i", slots.Int)], new MemberModifiers()) { DeclaringType = ring, Getter = new PropertyAccessor { ExpressionBody = value } },
            _ => throw new ArgumentOutOfRangeException(nameof(root), root, null),
        };
    }

    [Fact]
    public void ACallsResultAtAnArrayLiteralElementSaysWhatItHoldsAndOffersNoFix()
    {
        var returned = slots.Capture(m, slots.Int);
        var make = new Method("Make", slots.Closed(list, slots.Closed(ring, capacity)), [], new MemberModifiers { IsStatic = true });
        var rings = slots.Closed(list, slots.Closed(ring, returned.Value));
        var made = new InvocationExpression(HandBuiltModel.Node(At), new MethodReferenceExpression(HandBuiltModel.Node(), make, [returned.Value]), [], rings, make, [])
        {
            Captures = [returned],
        };
        var written = slots.Capture(n, slots.Int);
        var element = slots.Closed(list, slots.Closed(ring, written.Value));
        var literal = new ArrayLiteralExpression(HandBuiltModel.Node(), element, [made], slots.Closed(slots.Array, element, slots.Literal(1)));

        var refused = RefusedAtTheValue(Analyze(HandBuiltSlots.Declare(new LocalVariable("all", literal.Type), literal, written)), "MIST0640",
            "'List<Ring<m>>' is not proven to be 'List<Ring<n>>': 'm' and 'n' are not proven identical: the result of 'Make<m>()' holds 'Ring's of exactly the value 'm' "
            + "had at the call, while 'List<Ring<n>>' as written holds 'Ring's of any value in 'Range', and a slot nested in a type argument must match exactly "
            + "because the 'List' is shared.");

        Assert.EndsWith("because the 'List' is shared.", refused.Message, StringComparison.Ordinal);
    }
}