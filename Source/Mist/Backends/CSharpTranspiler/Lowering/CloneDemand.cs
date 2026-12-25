using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The derived <c>Clone</c>s some clone, call, conversion or <c>IClonable</c> requirement in this program reaches,
/// which are the only ones written. Reaching one class reaches its deriving subclasses, which a copy of the class
/// may turn out to be, and its deriving bases, whose <c>Clone</c> its own overrides; reaching a type reaches
/// whatever its copy clones in turn. An unsubstituted slot
/// retains every derivable generic argument type: inferred and forwarded arguments need not have a
/// written closing, and C# excludes ref structs from those arguments.
/// </summary>
internal sealed class CloneDemand
{
    [ThreadStatic]
    private static CloneDemand? active;

    private readonly Dictionary<Expression, OwnedCopy> privateCopies = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<ConcreteType> reached = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<StructType, List<OwnedCopy>> structCopies = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<ConcreteType> copying = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<ConcreteType, List<ConcreteType>> subclasses = new(ReferenceEqualityComparer.Instance);

    private readonly List<ConcreteType> derivable;

    private readonly List<ConcreteType> unchangeableIntrinsics;

    private readonly Queue<ConcreteType> pending = new();

    private readonly CloneDerivation clones;

    private readonly Func<CloneExpression, bool?> runsClone;

    private readonly AbstractType? clonable;

    private bool copiesGenericSlots;

    private CloneDemand(ProgramModelClass model, Func<CloneExpression, bool?> runsClone, LocalTiers tiers)
    {
        clones = model.Clones;
        this.runsClone = runsClone;
        clonable = model.TypesByFQN.GetValueOrDefault(WellKnownTypes.IClonable.FullyQualifiedName) as AbstractType;
        var types = SourceTypes.Of(model).OfType<ConcreteType>().ToList();
        derivable = types.Where(type => type.DerivedClone is not null && type is not StructType { IsRef: true }).ToList();
        unchangeableIntrinsics = types.Where(type => type is ClassType { IsSupplied: true, CloneSource: null }
            && clones.Judge(type).Kind == CloneKind.Unchangeable).ToList();

        foreach(var type in types)
        {
            if(Definition(type.BaseType) is ConcreteType baseType)
            {
                if(!subclasses.TryGetValue(baseType, out var known))
                {
                    subclasses[baseType] = known = [];
                }

                known.Add(type);
            }

            if(type is { DerivedClone: not null, DerivedCloneConformance: null }
                && type.BaseAbstractTypes.Exists(declared => declared is ConstructedType constructed && ReferenceEquals(constructed.Definition, clonable)))
            {
                pending.Enqueue(type);
            }

            if(clonable is not null && DerivedConformances.Inherits(type, clonable))
            {
                pending.Enqueue(type);
            }
        }

        foreach(var type in EmittedSources.Types(model))
        {
            NeedAll(DerivedConformances.ConvertedBy(type, model.TypeInterner));
        }

        foreach(var block in SourceTypes.ExtensionsOf(model))
        {
            NeedAll(DerivedConformances.ConvertedBy(block));
        }

        foreach(var closing in model.ConstructorConstraintClosures.Closings)
        {
            if(clonable?.TypeParametersList.Contains(closing.Parameter) == true || closing.Parameter.ConstraintsList.Exists(constraint => constraint is TypeConstraint { ConstraintType: var bound } && Mentions(bound)))
            {
                Need(closing.Argument);
            }
        }

        var openlyTested = new List<TypeParameter>();

        foreach(var root in EmittedSources.Bodies(model))
        {
            if(root.Member is Constructor { ChainedConstructor: { } chained } constructor
                && root.Root is Expression argument && constructor.ChainArgumentsList.IndexOf(argument) is var index
                && index >= 0 && CallArguments.ParameterAt(chained.ParametersList, index) is { } parameter)
            {
                NeedLentArguments(chained, [new CallArgument(argument, parameter, parameter.Modifier)]);
            }

            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                NeedAll(DerivedConformances.ConvertedBy(node, model.TypeInterner));
                openlyTested.AddRange(DerivedConformances.OpenlyTested(node));

                var arguments = CallArguments.Of(node, clones);
                if(arguments is not null)
                {
                    var callee = CallArguments.Callee(node);
                    if(node is InvocationExpression or NewExpression || CarriedOperator.Applies(callee as Operator) || AsyncOperators.Applies(callee))
                    {
                        NeedLentArguments(callee, arguments);
                    }
                }

                switch(node)
                {
                    case LocalDeclarationStatement declaration:
                        NeedLeaseCopy(StructLeases.Of(declaration.Local, tiers, addressable: true, asynchronous: false), declaration);
                        break;

                    case Block block:
                        NeedSuspendedLeaseCopies(block, tiers);
                        break;

                    case ForStatement { Initializer: LocalDeclarationStatement lease } loop
                        when BodyEmitter.ResumesByCopy(lease, tiers, following: null) && BodyEmitter.AwaitFollows(loop, lease, tiers):
                        NeedLeaseCopy(StructLease.Clone, lease);
                        break;

                    case CloneExpression clone when runsClone(clone) == false:
                        break;

                    case CloneExpression { CopiesOwnedFields: true } copy:
                        NeedConstruction(OwnedStructCopies.Of(copy.Type, clones));
                        break;

                    case CloneExpression clone:
                        Need(clone.Source.Type);
                        foreach(var leaf in SelectedLeaves(clone.Source))
                        {
                            Need(leaf.Type);
                        }

                        break;

                    case InvocationExpression { Method: { } called } when(called.SourceDeclaration ?? called).IsDerivedClone:
                        Need((called.SourceDeclaration ?? called).DeclaringType);
                        break;

                    case MethodGroupExpression group:
                        foreach(var candidate in group.Candidates.Where(candidate => candidate.IsDerivedClone))
                        {
                            Need(candidate.DeclaringType);
                        }

                        break;

                    case CastExpression { Operator: { } conversion } cast:
                        if(conversion.CopiesDerivedClone)
                        {
                            Need(conversion.SourceParameter.Type);
                            Need(conversion.TargetType);
                        }

                        NeedLentOperand(conversion, cast.Operand);
                        break;

                    case ImplicitConversionExpression { Operator: { } conversion } implicitly:
                        NeedLentOperand(conversion, implicitly.Operand);
                        break;
                }
            }
        }

        NeedAll(DerivedConformances.Closing(
            openlyTested, model.ConstructorConstraintClosures, SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0)));

        while(pending.TryDequeue(out var type))
        {
            Reach(type);
        }
    }

    private void NeedSuspendedLeaseCopies(Block block, LocalTiers tiers)
    {
        for(var i = 0; i < block.Statements.Count; i++)
        {
            if(block.Statements[i] is LocalDeclarationStatement declaration)
            {
                var following = block.Statements.Skip(i + 1);
                if(BodyEmitter.ResumesByCopy(declaration, tiers, following) && BodyEmitter.AwaitPrecedesRead(declaration, following, tiers))
                {
                    NeedLeaseCopy(StructLease.Clone, declaration);
                }
            }
        }
    }

    private void NeedLeaseCopy(StructLease lease, LocalDeclarationStatement declaration)
    {
        if(LentCopies.Lease(lease, declaration, clones, copy => runsClone(copy) == false) is { } construction)
        {
            NeedConstruction(construction);
        }
    }

    private void NeedLentArguments(Method? callee, IReadOnlyList<CallArgument> arguments)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            var (argument, parameter) = arguments[i];
            var cell = AsyncLentLocations.TakesCell(callee, parameter);
            if(!cell && !ArgumentKeywords.BorrowsByRef(parameter, callee))
            {
                if(LentCopies.ClonesArgument(parameter, argument, clones, copy => runsClone(copy) == false))
                {
                    Need(argument.Type);
                }

                continue;
            }

            if(!LendingConvention.AllowsPrivateCopy(parameter, argument.Type)
                || !LendingConvention.ClonesStructCopy(parameter, argument.Type, clones))
            {
                continue;
            }

            if(cell)
            {
                Need(argument.Type);
            }
            else
            {
                var acrossAwait = arguments.Skip(i + 1).Any(next => BodyEmitter.ContainsAwait(next.Argument));
                NeedPrivateCopies(argument, acrossAwait, construct: false);
            }
        }
    }

    private void NeedLentOperand(CastOperator conversion, Expression operand)
    {
        if(LentCopies.ClonesOperand(conversion.SourceParameter, operand, clones, copy => runsClone(copy) == false))
        {
            NeedConstruction(OwnedStructCopies.Of(operand.Type, clones));
        }
        else if(CastLowering.ByLocation(conversion) && LendingConvention.AllowsPrivateCopy(operand.Type))
        {
            NeedPrivateCopies(operand, acrossAwait: false, construct: true);
        }
    }

    private void NeedPrivateCopies(Expression argument, bool acrossAwait, bool construct)
    {
        foreach(var source in BodyEmitter.PrivateLocations(argument, acrossAwait))
        {
            if(LentCopies.Fresh(source, clones, copy => runsClone(copy) == false))
            {
                continue;
            }

            var plan = construct ? OwnedStructCopies.Of(source.Type, clones) : new OwnedCopy(source.Type, OwnedCopyKind.Clone, [], []);
            if(plan.Required)
            {
                privateCopies[source] = plan;
                NeedConstruction(plan);
            }
        }
    }

    private static IEnumerable<Expression> SelectedLeaves(Expression expression)
    {
        return Operands.Unwrapped(expression) switch
        {
            ResultIdentityExpression identity => SelectedLeaves(identity.Operand),
            CoalesceExpression coalesce => SelectedLeaves(coalesce.Left).Concat(SelectedLeaves(coalesce.Right)),
            SwitchExpression choice => choice.Arms.SelectMany(arm => SelectedLeaves(arm.Result)),
            var leaf => [leaf],
        };
    }

    public static IDisposable Enter(ProgramModelClass model, Func<CloneExpression, bool?>? runsClone = null, LocalTiers? tiers = null)
    {
        var enclosing = active;
        active = new CloneDemand(model, runsClone ?? CheckedClone, tiers ?? LocalTiers.Current);
        return new Scope(() => active = enclosing);
    }

    public static OwnedCopy? PrivateCopy(Expression source)
    {
        return active?.privateCopies.GetValueOrDefault(source);
    }

    public static bool IsSkipped(CloneExpression clone)
    {
        return (active is { } demand ? demand.runsClone(clone) : CheckedClone(clone)) == false;
    }

    private static bool? CheckedClone(CloneExpression clone)
    {
        return FlowGraphs.Shared.Check()?.RunsClone(clone);
    }

    public static CloneDerivation? Clones => active?.clones;

    public static AbstractType? ClonableAbstract => active?.clonable;

    public static bool CopiesGenericSlots => active?.copiesGenericSlots == true;

    public static IReadOnlyList<ConcreteType> UnchangeableIntrinsics => active?.unchangeableIntrinsics ?? [];

    public static bool Emits(ConcreteType type)
    {
        return active?.reached.Contains(type) == true;
    }

    public static bool Constructs(StructType type)
    {
        return active?.structCopies.ContainsKey(type) == true;
    }

    public static IReadOnlyList<OwnedCopy> Constructions(StructType type)
    {
        return active?.structCopies.GetValueOrDefault(type) ?? [];
    }

    private void NeedConstruction(OwnedCopy copy)
    {
        if(!copy.Required)
        {
            return;
        }

        if(copy.Kind == OwnedCopyKind.Clone)
        {
            Need(copy.Type);
        }
        else if(copy.Kind == OwnedCopyKind.Struct && Definition(copy.Type) is StructType structure)
        {
            if(!structCopies.TryGetValue(structure, out var copies))
            {
                structCopies.Add(structure, copies = []);
            }

            if(!copies.Exists(known => known.Type.FullyQualifiedName == copy.Type.FullyQualifiedName))
            {
                copies.Add(copy);
            }
        }

        foreach(var child in copy.Slots.Select(slot => slot.Copy).Concat(copy.Elements))
        {
            NeedConstruction(child);
        }
    }

    public static bool CopiesSlotsOf(ConcreteType type)
    {
        return active?.copying.Contains(type) == true;
    }

    public static bool Overrides(ConcreteType type)
    {
        return Definition(type.BaseType) is ConcreteType { DerivedClone: not null } baseType && Emits(baseType);
    }

    public static IReadOnlyList<ConcreteType> SubclassesOf(ConcreteType type)
    {
        return active?.subclasses.GetValueOrDefault(type) ?? [];
    }

    public static bool IsOverridden(ConcreteType type)
    {
        return active?.subclasses.GetValueOrDefault(type)?.Exists(Emits) == true;
    }

    private void Reach(ConcreteType type)
    {
        if(!reached.Add(type))
        {
            return;
        }

        for(var current = type; current is not null; current = Definition(current.BaseType) as ConcreteType)
        {
            if(current.DerivedClone is not null)
            {
                pending.Enqueue(current);
            }

            if(SlotsNeedingCopy(current, clones).Any())
            {
                _ = copying.Add(current);
            }
        }

        foreach(var subclass in subclasses.GetValueOrDefault(type) ?? [])
        {
            Need(subclass);
        }

        foreach(var slot in SlotsNeedingCopy(type, clones))
        {
            Need(slot.Type);
        }
    }

    private void NeedAll(IEnumerable<ConcreteType> types)
    {
        foreach(var type in types)
        {
            Need(type);
        }
    }

    private void Need(IMistType? type)
    {
        switch(type)
        {
            case null:
                return;

            case TypeAlias { AliasedType: var aliased }:
                Need(aliased);
                return;

            case RefinedType refined:
                Need(refined.BaseType);
                return;

            case Newtype { SourceType: var source }:
                Need(source);
                return;

            case UnionType union:
                foreach(var constituent in union.Constituents)
                {
                    Need(constituent);
                }

                return;

            case ITupleType tuple:
                foreach(var element in tuple.ElementTypes)
                {
                    Need(element);
                }

                return;

            case TypeParameter:
                if(copiesGenericSlots)
                {
                    return;
                }

                copiesGenericSlots = true;

                foreach(var candidate in derivable)
                {
                    pending.Enqueue(candidate);
                }

                return;
        }

        if(Definition(type) is ConcreteType concrete && !reached.Contains(concrete))
        {
            if(concrete.DerivedClone is not null)
            {
                pending.Enqueue(concrete);
            }
            else
            {
                foreach(var subclass in subclasses.GetValueOrDefault(concrete) ?? [])
                {
                    Need(subclass);
                }
            }
        }
    }

    public static IEnumerable<InstanceStorage> SlotsNeedingCopy(ConcreteType type, CloneDerivation clones)
    {
        return InstanceStorage.Of(type).Where(slot => clones.Judge(slot.Type).Kind != CloneKind.Unchangeable || StoredLocations.SharedByCopy(slot.Type));
    }

    private static bool Mentions(IMistType type)
    {
        return type is ConstructedType constructed
            && (constructed.Definition.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName || constructed.TypeArguments.Any(Mentions));
    }

    private static MistType? Definition(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as MistType;
    }

    private sealed class Scope(Action exit) : IDisposable
    {
        public void Dispose()
        {
            exit();
        }
    }
}