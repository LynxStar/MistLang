using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

/// <summary>
/// What the lowering reads from earlier stages besides the bound tree. Each is handed over once per body, so the
/// lowering asks no ambient scope for anything.
/// </summary>
internal sealed class LoweringFacts(CloneDerivation clones, Func<LifetimePlan>? plan = null, IMistType? truth = null, int milestone = 3)
{
    /// <summary>
    /// The frontend's judgment of which types copy freely, read to tell an owned value from an ordinary one.
    /// </summary>
    public CloneDerivation Clones { get; } = clones;

    /// <summary>
    /// Stage 5's lifetime plan for this body, asked for only when the body holds an owned value.
    /// </summary>
    public Func<LifetimePlan>? Plan { get; } = plan;

    /// <summary>
    /// The boolean type, for the answers of tests the lowering writes itself. No bound node carries one for it to borrow.
    /// </summary>
    public IMistType? Truth { get; } = truth;

    /// <summary>
    /// The last milestone of the spike to apply: 1 stops before patterns, 2 before owned locals.
    /// </summary>
    public int Milestone { get; } = milestone;
}

internal sealed class LoweringResult(LoweredBody? body, IReadOnlyList<string> refusals, LifetimePlan? plan)
{
    /// <summary>
    /// The lifetime plan, when the body held something owned and the lowering asked for it.
    /// </summary>
    public LifetimePlan? Plan { get; } = plan;

    /// <summary>
    /// The lowered body, or null when something in it is outside what the spike lowers.
    /// </summary>
    public LoweredBody? Body { get; } = body;

    /// <summary>
    /// Every construct that kept the body out, each named once.
    /// </summary>
    public IReadOnlyList<string> Refusals { get; } = refusals;
}

/// <summary>
/// Rewrites one bound body into the lowered form. It decides evaluation order, where a temporary is needed, which
/// expressions are places, and which conversions happen, and it knows nothing about any output language.
/// </summary>
internal sealed partial class BodyLowering
{
    private readonly Method method;

    private readonly LoweringFacts facts;

    private readonly List<string> refusals = [];

    private readonly Dictionary<object, LoweredLocal> locals = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LoweredLocal, int> lastWrite = [];

    private readonly HashSet<Parameter> unmentioned = [];

    private readonly HashSet<LocalVariable> ownedLocals = [];

    /// <summary>
    /// One entry per block being filled: the owned locals it must release when control leaves it, in the order they
    /// were declared, and whether the block is the body of a loop.
    /// </summary>
    private readonly List<(List<LoweredLocal> Owned, bool Loop)> frames = [];

    private LifetimePlan? plan;

    /// <summary>
    /// The one expression whose owned value is on its way to a holder: an initializer or a returned value.
    /// </summary>
    private Expression? moved;

    private readonly LoweredLocal? self;

    private List<LoweredStatement> current = [];

    private int clock;

    private int temporaries;

    private BodyLowering(Method method, LoweringFacts facts)
    {
        this.method = method;
        this.facts = facts;
        if(method is { Modifiers.IsStatic: false, DeclaringType: { } owner })
        {
            self = new LoweredLocal("this", owner, LoweredLocalKind.Self, owner);
        }
    }

    public static LoweringResult Lower(Method method, Block body, LoweringFacts facts)
    {
        var lowering = new BodyLowering(method, facts);
        lowering.CheckMember();
        var parameters = new List<LoweredLocal>();
        foreach(var parameter in method.ParametersList)
        {
            lowering.CheckParameter(parameter);
            var local = new LoweredLocal(parameter.Name, parameter.Type, LoweredLocalKind.Parameter, parameter);
            lowering.locals[parameter] = local;
            parameters.Add(local);
        }

        var block = lowering.Scope(body, () => lowering.LowerStatements(body.Statements));
        if(lowering.plan is { } asked && asked.Discarded.Any())
        {
            lowering.Refuse("release: a value nobody keeps");
        }

        var distinct = lowering.refusals.Distinct(StringComparer.Ordinal).ToList();
        return new LoweringResult(distinct.Count == 0 ? new LoweredBody(body, parameters, lowering.self, block) : null, distinct, lowering.plan);
    }

    private void CheckMember()
    {
        if(method is Constructor { Modifiers.IsStatic: true })
        {
            Refuse("member: static constructor");
        }

        if(method.Modifiers.IsAsync)
        {
            Refuse("member: async");
        }

        if(method.TypeParametersList.Count > 0 || method.SourceDeclaration is not null)
        {
            Refuse("member: generic method");
        }

        if(method.ContextBindingsList.Count > 0)
        {
            Refuse("member: context clause");
        }

        if(method.DeclaringBlock is not null || method.ClosedBlock is not null)
        {
            Refuse("member: extension block member");
        }

        if(method.DeclaringType is null)
        {
            Refuse("member: local function");
        }
        else if(method.DeclaringType is not (ClassType or StructType))
        {
            Refuse("member: declared on an abstract");
        }
        else if(Generic(method.DeclaringType))
        {
            Refuse("member: declared in a generic type");
        }
        else if(self is not null)
        {
            _ = Supported(self.Type, "receiver");
        }

        if(method is not Constructor && !OptionalUnionIsUnit(method.ReturnType))
        {
            _ = Supported(method.ReturnType, "result");
        }

        if(method.Modifiers.IsRef || method.Modifiers.ReturnsReadonlyRef)
        {
            Refuse("member: returns a reference");
        }
    }

    private void CheckParameter(Parameter parameter)
    {
        if(parameter.Modifier.IsRef || parameter.Modifier.Direction != ByRefDirection.None)
        {
            Refuse("parameter: by reference");
        }

        if(parameter.IsFlattened)
        {
            Refuse("parameter: variadic");
        }

        // A sequence the body never mentions needs nothing from the lowering; the check waits for a first mention.
        if(TypeClasses.IsInertSequence(parameter.Type, facts.Clones))
        {
            _ = unmentioned.Add(parameter);
            return;
        }

        _ = Supported(parameter.Type, "parameter");
    }

    private static bool Generic(MemberType type)
    {
        for(IMistType? outer = type; outer is not null; outer = outer.DeclaringType)
        {
            if(outer is MemberType { TypeParametersList.Count: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    private static bool OptionalUnionIsUnit(IMistType type)
    {
        return ProgramModel.OptionalUnion.IsVoid(TypeClasses.Unaliased(type));
    }

    /// <summary>
    /// Records that the body is outside the spike and carries on, so one pass names every construct in the way.
    /// </summary>
    private void Refuse(string reason)
    {
        refusals.Add(reason);
    }

    private Operand Refused(string reason, IMistType type, object? origin)
    {
        Refuse(reason);
        return new Constant(origin, null, type);
    }

    private LifetimePlan Lifetimes => plan ??= facts.Plan?.Invoke() ?? LifetimePlan.Empty;

    private bool Owned(IMistType type)
    {
        return facts.Milestone >= 3 && TypeClasses.IsOwned(type, facts.Clones);
    }

    private TypeClass Supported(IMistType type, string role)
    {
        var holds = role is "value" or "receiver" or "result" or "owned local" && Owned(type);
        var (found, refusal) = TypeClasses.Of(type, facts.Clones, owned: holds);
        if(holds)
        {
            // From here on the body's releases are the plan's to say.
            _ = Lifetimes;
            if(TypeClasses.IsRelevant(type))
            {
                Refuse($"type: relevant value ({role})");
            }
        }

        if(refusal is not null)
        {
            Refuse($"{refusal} ({role})");
        }
        else if(found == TypeClass.Unit && role != "result")
        {
            Refuse($"type: unit value ({role})");
        }

        return found;
    }

    private TypeClass ClassOf(IMistType type)
    {
        return TypeClasses.Of(type, facts.Clones, owned: true).Class;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return ReferenceEquals(left, right) || TypeIdentity.Same(left, right);
    }

    private void Emit(LoweredStatement statement)
    {
        current.Add(statement);
        clock++;
    }

    /// <summary>
    /// Fills a new block, leaving the enclosing one current again afterwards.
    /// </summary>
    private LoweredBlock Scope(object? origin, Action fill, bool loop = false)
    {
        var block = new LoweredBlock(origin);
        var enclosing = current;
        current = block.Statements;
        frames.Add(([], loop));
        try
        {
            fill();
            if(!Ends(block))
            {
                Release(frames[^1].Owned, origin);
            }
        }
        finally
        {
            frames.RemoveAt(frames.Count - 1);
            current = enclosing;
        }

        return block;
    }

    /// <summary>
    /// Whether control cannot run off the end of the statement.
    /// </summary>
    private static bool Ends(LoweredStatement statement)
    {
        return statement switch
        {
            Return or Break or Continue or Unreachable => true,
            LoweredBlock block => block.Statements.Count > 0 && Ends(block.Statements[^1]),
            Branch branch => branch.Otherwise is not null && Ends(branch.Then) && Ends(branch.Otherwise),
            _ => false,
        };
    }

    /// <summary>
    /// Releases what a block still owns, last declared first.
    /// </summary>
    private void Release(List<LoweredLocal> owned, object? origin)
    {
        for(var i = owned.Count - 1; i >= 0; i--)
        {
            Emit(new Release(origin, owned[i]));
        }
    }

    /// <summary>
    /// Releases everything the blocks being left own: every block of the body for a return, and the blocks up to the
    /// nearest loop for a break.
    /// </summary>
    private void ReleaseLeaving(bool loop, object? origin)
    {
        for(var i = frames.Count - 1; i >= 0; i--)
        {
            Release(frames[i].Owned, origin);
            if(loop && frames[i].Loop)
            {
                return;
            }
        }
    }

    private LoweredLocal Temporary(IMistType type, object? origin)
    {
        return new LoweredLocal($"t{++temporaries}", type, LoweredLocalKind.Temporary, origin);
    }

    /// <summary>
    /// An operand for the operation's value: the operand itself when the operation only copies one, and otherwise a new
    /// temporary that holds it from here on.
    /// </summary>
    private Operand Hold(Operation operation)
    {
        if(operation is Copy copy)
        {
            return copy.Value;
        }

        if(OptionalUnionIsUnit(operation.Type))
        {
            Emit(new Evaluate(operation.Origin, operation));
            return Refused("type: unit value (operand)", operation.Type, operation.Origin);
        }

        var temporary = Temporary(operation.Type, operation.Origin);
        Emit(new Declare(operation.Origin, temporary, operation));
        return new LocalValue(operation.Origin, temporary);
    }

    private void Wrote(Operand target)
    {
        if(target is Place { Root: { } root })
        {
            lastWrite[root] = ++clock;
        }
    }

    private LoweredLocal LocalOf(LocalVariable local)
    {
        if(local.Parameter is { } parameter && locals.TryGetValue(parameter, out var declared))
        {
            if(unmentioned.Remove(parameter))
            {
                _ = Supported(parameter.Type, "parameter");
            }

            return declared;
        }

        if(!locals.TryGetValue(local, out var found))
        {
            if(local.IsRef)
            {
                Refuse("local: reference local");
            }

            if(local.IsReceiver || local.IsContextBound || local.IsClauseBound)
            {
                Refuse("local: receiver or context binding");
            }

            _ = Supported(local.Type, ownedLocals.Contains(local) ? "owned local" : "local");
            found = new LoweredLocal(local.Name, local.Type, LoweredLocalKind.Declared, local);
            locals[local] = found;
        }

        return found;
    }

    /// <summary>
    /// Where an operand stood when it was evaluated, kept so its value can still be captured there if something
    /// evaluated after it turns out to write the local it reads.
    /// </summary>
    private readonly record struct Evaluated(Operand Operand, List<LoweredStatement> Block, int Index, int Clock);

    private Evaluated Mark(Operand operand)
    {
        return new Evaluated(operand, current, current.Count, clock);
    }

    /// <summary>
    /// Gives the operands of one operation the values they had when each was evaluated. An operand that reads a local
    /// is copied to a temporary at the point it was evaluated when a later operand wrote that local; everything else is
    /// already fixed.
    /// </summary>
    private Operand[] Settle(List<Evaluated> evaluated)
    {
        var settled = new Operand[evaluated.Count];
        for(var i = 0; i < evaluated.Count; i++)
        {
            var at = evaluated[i];
            settled[i] = at.Operand;
            if(Unsettled(at.Operand, at.Clock) is not { } read)
            {
                continue;
            }

            var temporary = Temporary(read.Type, read.Origin);
            at.Block.Insert(at.Index, new Declare(read.Origin, temporary, new Copy(read.Origin, read)));
            settled[i] = Rebased(at.Operand, read, new LocalValue(read.Origin, temporary));
            for(var later = i + 1; later < evaluated.Count; later++)
            {
                if(ReferenceEquals(evaluated[later].Block, at.Block) && evaluated[later].Index >= at.Index)
                {
                    evaluated[later] = evaluated[later] with { Index = evaluated[later].Index + 1 };
                }
            }
        }

        return settled;
    }

    private LocalValue? Unsettled(Operand operand, int since)
    {
        return operand switch
        {
            LocalValue { Local.IsTemporary: false } read when lastWrite.GetValueOrDefault(read.Local) > since => read,
            MemberPlace member => Unsettled(member.Holder, since),
            ElementPlace element => Unsettled(element.Holder, since) ?? Unsettled(element.Index, since),
            _ => null,
        };
    }

    private static Operand Rebased(Operand operand, LocalValue read, LocalValue captured)
    {
        return operand switch
        {
            _ when ReferenceEquals(operand, read) => captured,
            MemberPlace member => new MemberPlace(member.Origin, Rebased(member.Holder, read, captured), member.Member, member.Type),
            ElementPlace element => new ElementPlace(element.Origin, Rebased(element.Holder, read, captured), Rebased(element.Index, read, captured), element.Type),
            _ => operand,
        };
    }
}