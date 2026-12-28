using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The one pass that builds the signature of everything that can be called (ownership-v3 design, "Signatures"). It
/// is the only code that reads a body for an ownership fact about a member, and it reads each body as that member's
/// own: a call inside it is judged by <see cref="BodyCheck"/> from the signatures this pass has so far, never from
/// the called member's body (Requirement 21.5). Two fixpoints run over the whole program, and both end before
/// anything is reported. In the first a level and a context read only rise, which the pass enforces by
/// keeping the higher of what a signature had and what its body proved, so it ends whatever a body proves from one
/// round to the next. It runs with "every return is Fresh" at its starting answer, true, which no row reads; the
/// second fixpoint then lets that answer fall, asking again only of the bodies that still hold it. In every round a
/// body keeps its last check until a signature that check asked for, or the body's own, says something else
/// (<see cref="MemberSignature.ChecksAs"/>): the check is a function of those alone, so making it again would prove
/// the same. The last checks are the ones the program is reported from. A fact that is no single body's is summed
/// after each round: what an abstract member's fillers read, what a constructor's field initializers and unwritten
/// chain read, and what the <c>Clone()</c> members a derived <c>Clone()</c> calls read.
/// </summary>
internal sealed partial class SignaturePass
{
    private readonly FlowGraphs flowGraphs;

    private readonly Dictionary<object, MemberSignature> members = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, MemberSignature> getters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, MemberSignature> setters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, MemberSignature> initializers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PropertyAccessor, (object Declared, bool IsSetter)> accessors = new(ReferenceEqualityComparer.Instance);
    private readonly List<Checked> bodies = [];
    private readonly List<Sum> sums = [];
    private readonly CloneDerivation clones;
    private readonly Func<object, Promise> promises;
    private Method? cloneSlot;

    private SignaturePass(FlowGraphs flowGraphs, AnalysisScope program, TypeInterner interner, CloneDerivation clones, Func<object, Promise> promises)
    {
        this.flowGraphs = flowGraphs;
        this.clones = clones;
        this.promises = promises;
        Signatures = new Signatures(members, getters, setters, initializers);

        foreach(var root in program.Bodies)
        {
            flowGraphs.Register(root.Root);
        }

        foreach(var type in program.Types.OfType<MemberType>())
        {
            Declare(type);
        }

        foreach(var root in program.Bodies)
        {
            Enter(root);
        }

        foreach(var type in program.Types.OfType<ConcreteType>())
        {
            Total(type, interner);
        }

        Rise();
        Fall();
    }

    private enum Slot
    {
        Member,
        Getter,
        Setter,
        Initializer,
    }

    public Signatures Signatures { get; }

    public int Members => members.Count + getters.Count + setters.Count;

    public int Bodies => bodies.Count;

    public int Rising { get; private set; }

    public int Falling { get; private set; }

    public int Checks { get; private set; }

    public IEnumerable<(object Root, BodyFindings Found, CheckedBody Body)> Final => bodies.Select(body => (body.Root, Refreshed(Current(body)), body.Shape));

    public static Signatures Build(FlowGraphs flowGraphs, ProgramModelClass model, CloneDerivation clones, Func<object, Promise> promises)
    {
        var whole = new AnalysisScope([.. SourceTypes.Of(model)], [.. SourceBodies.Of(model)], [.. SourceTypes.ExtensionsOf(model)], []);

        return Build(flowGraphs, whole, model.TypeInterner, clones, promises);
    }

    public static Signatures Build(FlowGraphs flowGraphs, AnalysisScope program, TypeInterner interner, CloneDerivation clones, Func<object, Promise> promises)
    {
        return Solve(flowGraphs, program, interner, clones, promises).Signatures;
    }

    internal static SignaturePass Solve(FlowGraphs flowGraphs, AnalysisScope program, TypeInterner interner, CloneDerivation clones, Func<object, Promise> promises)
    {
        return new SignaturePass(flowGraphs, program, interner, clones, promises);
    }

    private void Rise()
    {
        for(var changed = true; changed; Rising++)
        {
            changed = false;

            foreach(var body in bodies)
            {
                if(!IsStale(body))
                {
                    continue;
                }

                var proved = Check(body).Proved;
                changed |= Raise(Table(body.Slot), body.Key, LevelOf(body, proved.Level), proved.Reads, body.Shape.Nesting == Nesting.None ? null : proved.Needs);
            }

            foreach(var sum in sums)
            {
                var read = UsesTable.ClosedByChain(sum.From.GetValueOrDefault(sum.Source, MemberSignature.Nothing), sum.Deriving);
                changed |= Raise(sum.Into, sum.Key, ThisTier.None, read.Reads, summed: true);
            }
        }
    }

    private void Fall()
    {
        for(var changed = true; changed; Falling++)
        {
            changed = false;

            foreach(var body in bodies)
            {
                var table = Table(body.Slot);
                var known = table[body.Key];

                if(known.ReturnsFresh && !(Falling == 0 ? body.Last!.Found.Proved.ReturnsFresh : UsesTable.ReturnFreshness(Current(body).View).AllFresh))
                {
                    table[body.Key] = known with { ReturnsFresh = false };
                    changed = true;
                }
            }
        }
    }

    private BodyFindings Current(Checked body)
    {
        return IsStale(body) ? Check(body) : body.Last!.Found;
    }

    private BodyFindings Check(Checked body)
    {
        var tried = Table(body.Slot)[body.Key];
        var asked = new List<Asked>();
        var check = BodyCheck.Check(flowGraphs, BodyOf(body, tried), Signatures.Recording(asked), clones);
        var found = check with { View = check.View with { Signatures = Signatures } };
        body.Last = new LastCheck(tried, asked, found);
        Checks++;

        return found;
    }

    private bool IsStale(Checked body)
    {
        return body.Last is not { } last || !Table(body.Slot)[body.Key].ChecksAs(last.Tried) || last.Asked.Any(asked => !asked.Holds);
    }

    private static BodyFindings Refreshed(BodyFindings found)
    {
        var (allFresh, unfresh) = UsesTable.ReturnFreshness(found.View);

        return found with { UnfreshReturns = unfresh, Proved = found.Proved with { ReturnsFresh = allFresh } };
    }

    private static bool Raise(
        Dictionary<object, MemberSignature> table, object key, ThisTier level, ImmutableArray<ContextRead> reads, ImmutableArray<Need>? needs = null, bool summed = false)
    {
        var known = table.GetValueOrDefault(key, MemberSignature.Nothing);
        var read = known.Reads.ToList();

        foreach(var made in reads)
        {
            var held = read.FindIndex(other => ContextKeys.Same(other.Type, made.Type));

            if(held < 0)
            {
                read.Add(made);
                continue;
            }

            read[held] = read[held] with
            {
                Tier = made.Tier == Holder.Borrowed ? Holder.Borrowed : read[held].Tier,
                Through = summed ? read[held].Through ?? made.Through : made.Through ?? read[held].Through,
            };
        }

        var raised = known with { Level = level > known.Level ? level : known.Level, Reads = [.. read], Needs = needs ?? known.Needs };
        var changed = !raised.Equals(known);

        if(changed || table.ContainsKey(key))
        {
            table[key] = raised;
        }

        return changed;
    }

    private static ThisTier LevelOf(Checked body, ThisTier proved)
    {
        return body.Member switch
        {
            LambdaExpression or LocalFunctionStatement => proved,
            Constructor => ThisTier.None,
            Method { DeclaringType: ConcreteType } drop when body.HasLevel && OwnedTypes.IsDrop(drop) => Levels.OfDrop(drop.DeclaredThisTier, proved),
            Method method when method.DeclaredThisTier is not null || body.HasLevel => Levels.OfMethod(method.DeclaredThisTier, proved),
            Property or Indexer when body.HasLevel && body.Slot == Slot.Setter => Levels.OfSetter(),
            Property or Indexer when body.HasLevel && body.Slot == Slot.Getter => Levels.OfGetter(auto: false, body.Written, body.Inferred, proved),
            _ => ThisTier.None,
        };
    }

    private Dictionary<object, MemberSignature> Table(Slot slot)
    {
        return slot switch
        {
            Slot.Getter => getters,
            Slot.Setter => setters,
            Slot.Initializer => initializers,
            _ => members,
        };
    }

    private sealed record Checked(object Root, Slot Slot, object Key, object Member, PropertyAccessor? Accessor, CheckedBody Shape, bool HasLevel, Promise Written, Promise Inferred)
    {
        public LastCheck? Last { get; set; }
    }

    private sealed record LastCheck(MemberSignature Tried, IReadOnlyList<Asked> Asked, BodyFindings Found);

    private readonly record struct Sum(Dictionary<object, MemberSignature> Into, object Key, Dictionary<object, MemberSignature> From, object Source)
    {
        public ConcreteType? Deriving { get; init; }
    }
}