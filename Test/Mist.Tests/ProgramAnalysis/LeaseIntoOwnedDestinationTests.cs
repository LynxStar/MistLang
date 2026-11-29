using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A lease that reaches an owned destination has one verdict whatever holds it and whatever names the destination
/// (ownership-v3 Requirement 6.5): a lease the binder could not clone is refused once where it is read, MIST0264 (MIST0263 at
/// an owned return), and a with binding, which its scope owns, is MIST0479; the clone the binder gives a clonable lease is
/// admitted at the same place. Every <see cref="UseKind"/> and every <see cref="OwnedTarget"/> a store names is a column here
/// or named in <see cref="JudgedElsewhere"/>, so a kind added later fails <see cref="EveryOwnedDestinationIsAColumnOrJudgedElsewhere"/>.
/// </summary>
[Trait("Tier", "2")]
public sealed class LeaseIntoOwnedDestinationTests
{
    private enum Holder
    {
        BorrowedParameter,
        FrozenParameter,
        ReadonlyRefParameter,
        DeclaredBorrowedLocal,
        DeclaredFrozenLocal,
        DeclaredReadonlyRefLocal,
        InferredLease,
        PatternVariable,
        WithBinding,
        ClauseBinding,
        This,
    }

    private enum Destination
    {
        Binding,
        InferredBinding,
        Field,
        Slot,
        Argument,
        Return,
    }

    private static readonly Dictionary<OwnedTarget, Destination> Stores = new()
    {
        [OwnedTarget.Binding] = Destination.Binding,
        [OwnedTarget.Field] = Destination.Field,
        [OwnedTarget.Slot] = Destination.Slot,
    };

    private static readonly Dictionary<UseKind, Destination> Uses = new()
    {
        [UseKind.Store] = Destination.Binding,
        [UseKind.Argument] = Destination.Argument,
        [UseKind.Return] = Destination.Return,
    };

    private static readonly Dictionary<object, string> JudgedElsewhere = new()
    {
        [OwnedTarget.This] = $"a whole-this store in a struct constructor: {nameof(WholeThisMoveTests)}",
        [OwnedTarget.Setter] = $"a .NET setter takes what it is given (ownership-v3 Requirement 11.1): {nameof(ClrBoundaryFlowTests)}",
        [OwnedTarget.Reference] = "a ref return of an owned value is refused at its declaration (ownership-v3 Requirement 9.4)",
        [UseKind.Receiver] = $"a receiver a member consumes: {nameof(WholeThisMoveTests)}",
        [UseKind.Element] = $"an element of an owned tuple: {nameof(OwningUseAgreementTests)}",
        [UseKind.Split] = $"a tuple a deconstruction takes apart: {nameof(OwningUseAgreementTests)}",
        [UseKind.Install] = $"a value a with binding takes: {nameof(WithInstalledValueTests)}",
        [UseKind.Pattern] = $"a scrutinee a moving pattern takes: {nameof(OwningUseAgreementTests)}",
    };

    private readonly LendFragments f = new();

    public static TheoryData<string, string, int> Cells()
    {
        var cells = new TheoryData<string, string, int>();
        foreach(var holder in Enum.GetValues<Holder>())
        {
            foreach(var destination in Enum.GetValues<Destination>())
            {
                foreach(var hops in Stores.ContainsValue(destination) ? new[] { 0, 1, 2 } : [0])
                {
                    cells.Add(holder.ToString(), destination.ToString(), hops);
                }
            }
        }

        return cells;
    }

    [Fact]
    public void EveryOwnedDestinationIsAColumnOrJudgedElsewhere()
    {
        Assert.Equal(Enum.GetValues<OwnedTarget>().Order(), Stores.Keys.Concat(JudgedElsewhere.Keys.OfType<OwnedTarget>()).Order());
        Assert.Equal(Enum.GetValues<UseKind>().Order(), Uses.Keys.Concat(JudgedElsewhere.Keys.OfType<UseKind>()).Order());
    }

    [Theory]
    [MemberData(nameof(Cells))]
    public void ALeaseStoredIntoAnOwningSlotHasOneVerdictWhateverHoldsItAndWhateverNamesTheSlot(string holding, string named, int hops)
    {
        var holder = Enum.Parse<Holder>(holding);
        var destination = Enum.Parse<Destination>(named);

        var verdict = holder == Holder.WithBinding ? "MIST0479" : destination == Destination.Return ? "MIST0263" : "MIST0264";
        var found = Judged(holder, destination, hops, cloned: false);

        var diagnostic = Assert.Single(found, diagnostic => diagnostic.Number.Value == verdict);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Equal(AlsoReported(holder, destination, hops).Concat(new[] { FollowOn(holder, destination) }.OfType<string>()).Order(), found.Where(other => other.Number.Value != verdict).Select(other => other.Number.Value).Order());
    }

    private static string? FollowOn(Holder holder, Destination destination)
    {
        return (holder, destination) switch
        {
            (Holder.ClauseBinding, Destination.Argument or Destination.Return or Destination.InferredBinding) => "MIST0479",
            (Holder.DeclaredReadonlyRefLocal, not Destination.Return) or (Holder.InferredLease, not Destination.InferredBinding) => "MIST0227",
            _ => null,
        };
    }

    private static string[] AlsoReported(Holder holder, Destination destination, int hops)
    {
        if(holder == Holder.PatternVariable)
        {
            return (destination == Destination.Field && hops < 2) || destination is Destination.Return or Destination.InferredBinding ? ["MIST0229", "MIST0508"] : ["MIST0229"];
        }

        var lease = holder is not (Holder.WithBinding or Holder.ClauseBinding or Holder.This or Holder.InferredLease);
        return destination switch
        {
            Destination.Field when hops < 2 && lease => ["MIST0508"],
            Destination.Return when lease => ["MIST0508"],
            Destination.InferredBinding when lease || holder == Holder.InferredLease => ["MIST0229"],
            _ => [],
        };
    }

    [Theory]
    [MemberData(nameof(Cells))]
    public void TheCloneOfTheSameLeaseIsAdmittedThere(string holding, string named, int hops)
    {
        Assert.Empty(Judged(Enum.Parse<Holder>(holding), Enum.Parse<Destination>(named), hops, cloned: true));
    }

    [Theory]
    [InlineData("declared owned", false, "MIST0479")]
    [InlineData("inferred", false, "MIST0479")]
    [InlineData("inferred", true, "MIST0479 MIST0227")]
    [InlineData("declared frozen", false, null)]
    [InlineData("declared borrowed", false, null)]
    [InlineData("declared frozen", true, "MIST0227")]
    public void AWithBindingStoredIntoALocalDeclaredOutsideItsScopeIsMovedUnlessTheLocalIsADeclaredLease(string outer, bool usedAfter, string? reported)
    {
        f.Box.MethodsList.Add(new Method("Drop", f.Model.Type("Void"), [], default) { DeclaringType = f.Box });
        var lender = new LocalVariable("a", f.Box) { Ownership = OwnershipKind.Owned };
        var keep = new LocalVariable("keep", f.Box)
        {
            InfersOwnership = outer == "inferred",
            Ownership = outer switch { "declared owned" => OwnershipKind.Owned, "declared frozen" => OwnershipKind.Frozen, "declared borrowed" => OwnershipKind.Borrowed, _ => default },
        };
        var installed = new LocalVariable("t", f.Box) { IsContextBound = true };
        Statement[] statements =
        [
            Declare(lender, Fresh(f.Box)),
            Declare(keep, outer.StartsWith("declared ", StringComparison.Ordinal) && outer != "declared owned" ? Ref(lender) : Fresh(f.Box)),
            new WithBlockStatement(Fresh(f.Box), HandBuiltModel.Block(Run(Store(Ref(keep), Ref(installed, 37)))), installed),
            .. usedAfter ? [Run(Access(Ref(keep), f.V))] : Array.Empty<Statement>(),
        ];
        var body = HandBuiltModel.Block(statements);
        var method = new Method("Keep", f.Model.Type("Void"), [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box, Body = body };
        f.Box.MethodsList.Add(method);
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new TierInferenceAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new TierAnalyzer()];

        var found = analyzers.SelectMany(analyzer => f.Analyze(analyzer, body, f.Box, method)).Select(diagnostic => diagnostic.Number.Value).ToList();

        Assert.Equal(reported is null ? [] : reported.Split(' '), found);
    }

    [Theory]
    [InlineData("owned binding", true)]
    [InlineData("owned binding", false)]
    [InlineData("borrowed ref slot", true)]
    [InlineData("borrowed ref slot", false)]
    [InlineData("owned return", true)]
    [InlineData("owned return", false)]
    public void ASelectionIsJudgedLeafByLeafSoOneLeaseLeafIsRefusedOnceThere(string destination, bool leaseLeaf)
    {
        var x = Parameter("x", f.Box, Tier("borrowed"));
        var slot = Parameter("slot", f.Box, Tier("borrowed ref"));
        var owner = new LocalVariable("d", f.Box) { Ownership = OwnershipKind.Owned };
        Expression leaf = leaseLeaf ? Ref(x, 37) : Fresh(f.Box, offset: 37);
        var selection = new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0L),
            [.. new[] { leaf, Fresh(f.Box) }.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, result))], f.Box);
        Statement taking = destination switch
        {
            "owned binding" => Declare(owner, selection),
            "borrowed ref slot" => Run(Store(Ref(slot), selection)),
            _ => new ReturnStatement(selection, f.Box),
        };
        var body = HandBuiltModel.Block(taking);
        var method = new Method("Keep", destination == "owned return" ? f.Box : f.Model.Type("Void"), [x.Parameter!, slot.Parameter!],
            new MemberModifiers { IsStatic = true, IsOwned = destination == "owned return" })
        {
            DeclaringType = f.Box,
            Body = body,
        };
        f.Box.MethodsList.Add(method);
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new TierInferenceAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new TierAnalyzer()];

        var found = analyzers.SelectMany(analyzer => f.Analyze(analyzer, body, f.Box, method)).ToList();

        if(leaseLeaf)
        {
            var verdict = destination == "owned return" ? "MIST0263" : "MIST0264";
            var diagnostic = Assert.Single(found, diagnostic => diagnostic.Number.Value == verdict);
            Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
            Assert.Equal(destination == "owned return" ? ["MIST0508"] : [], found.Where(other => other.Number.Value != verdict).Select(other => other.Number.Value));
        }
        else
        {
            Assert.Empty(found);
        }
    }

    private List<Diagnostic> Judged(Holder holder, Destination destination, int hops, bool cloned)
    {
        var (body, method) = Program(holder, destination, hops, cloned);
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new TierInferenceAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new TierAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Analyze(analyzer, body, f.Box, method))];
    }

    private (Block Body, Method Method) Program(Holder holder, Destination destination, int hops, bool cloned)
    {
        var parameters = new List<LocalVariable>();
        var before = new List<Statement>();
        var after = new List<Statement>();
        var take = new Method("Take", f.Model.Type("Void"), [new Parameter("b", f.Box, Tier("owned"))], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        f.Box.MethodsList.Add(take);
        if(cloned)
        {
            f.Box.MethodsList.Add(new Method("Clone", f.Box, [], new MemberModifiers { IsOwned = true }) { DeclaringType = f.Box });
        }

        var x = Parameter("x", f.Box, Tier(holder switch { Holder.FrozenParameter => "frozen", Holder.ReadonlyRefParameter => "readonly ref", _ => "borrowed" }));
        if(holder is Holder.BorrowedParameter or Holder.FrozenParameter or Holder.ReadonlyRefParameter or Holder.PatternVariable)
        {
            parameters.Add(x);
        }

        Expression? written = null;
        switch(destination)
        {
            case Destination.Binding:
                var d = new LocalVariable("d", f.Box) { Ownership = OwnershipKind.Owned };
                before.Add(Declare(d, Fresh(f.Box)));
                written = Ref(d);
                break;
            case Destination.InferredBinding:
                var inferred = new LocalVariable("d", f.Box) { InfersOwnership = true };
                before.Add(Declare(inferred, Fresh(f.Box)));
                after.Add(Run(Call(take, null, 0, Ref(inferred))));
                written = Ref(inferred);
                break;
            case Destination.Field:
                var p = Parameter("p", f.Holder, Tier("borrowed"));
                parameters.Add(p);
                written = Access(Ref(p), f.Kept);
                break;
            case Destination.Slot:
                var slot = Parameter("slot", f.Box, Tier("borrowed ref"));
                parameters.Add(slot);
                written = Ref(slot);
                break;
        }

        for(var hop = 0; hop < hops; hop++)
        {
            var alias = new LocalVariable($"r{hop}", f.Box) { IsRef = true, Referent = written };
            before.Add(Declare(alias, written!));
            written = Ref(alias);
        }

        Expression value;
        switch(holder)
        {
            case Holder.DeclaredBorrowedLocal or Holder.DeclaredFrozenLocal or Holder.DeclaredReadonlyRefLocal or Holder.InferredLease:
                var lender = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
                var lease = holder switch
                {
                    Holder.InferredLease => new LocalVariable("y", f.Box) { InfersOwnership = true },
                    Holder.DeclaredReadonlyRefLocal => new LocalVariable("y", f.Box) { IsRef = true, IsReadonly = true, Referent = Ref(lender) },
                    _ => new LocalVariable("y", f.Box) { Ownership = holder == Holder.DeclaredBorrowedLocal ? OwnershipKind.Borrowed : OwnershipKind.Frozen },
                };
                before.Add(Declare(lender, Fresh(f.Box)));
                before.Add(Declare(lease, Ref(lender)));
                if(holder == Holder.InferredLease)
                {
                    (destination == Destination.Return ? before : after).Add(destination == Destination.Return
                        ? Run(Access(Ref(lender), f.V)) : Run(Store(Access(Ref(lender), f.V), HandBuiltModel.Literal(f.Int32, 1L))));
                }
                else if(holder != Holder.DeclaredBorrowedLocal)
                {
                    after.Add(Run(Access(Ref(lender), f.V)));
                }

                value = Ref(lease, 37);
                break;
            case Holder.ClauseBinding:
                value = Ref(new LocalVariable("ctx", f.Box) { IsContextBound = true, IsClauseBound = true }, 37);
                break;
            case Holder.This:
                value = new ThisExpression(HandBuiltModel.Node(37), f.Box) { DeclaredTier = ThisTier.Borrowed };
                break;
            default:
                value = Ref(x, 37);
                break;
        }

        var body = HandBuiltModel.Block([.. before, Taking(holder, x, destination, written, take, value, cloned), .. after]);
        var method = new Method("Keep", destination == Destination.Return ? f.Box : f.Model.Type("Void"), [.. parameters.Select(parameter => parameter.Parameter!)],
            new MemberModifiers { IsOwned = destination == Destination.Return })
        {
            DeclaringType = f.Box,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = body,
        };
        f.Box.MethodsList.Add(method);
        return (body, method);
    }

    private Statement Taking(Holder holder, LocalVariable x, Destination destination, Expression? written, Method take, Expression value, bool cloned)
    {
        if(holder == Holder.PatternVariable)
        {
            var bound = new LocalVariable("y", f.Box) { InfersOwnership = true };
            var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Box, bound), f.Model.Type("Boolean"));
            return new IfStatement(test, HandBuiltModel.Block(Taking(destination, written, take, Ref(bound, 37), cloned)), null);
        }

        if(holder == Holder.WithBinding)
        {
            var installed = new LocalVariable("t", f.Box) { IsContextBound = true };
            return new WithBlockStatement(Fresh(f.Box), HandBuiltModel.Block(Taking(destination, written, take, Ref(installed, 37), cloned)), installed);
        }

        return Taking(destination, written, take, value, cloned);
    }

    private static Statement Taking(Destination destination, Expression? written, Method take, Expression value, bool cloned)
    {
        value = cloned ? new CloneExpression(HandBuiltModel.Node(37), value) : value;
        return destination switch
        {
            Destination.Argument => Run(Call(take, null, 0, value)),
            Destination.Return => new ReturnStatement(value, value.Type),
            _ => Run(Store(written!, value)),
        };
    }
}