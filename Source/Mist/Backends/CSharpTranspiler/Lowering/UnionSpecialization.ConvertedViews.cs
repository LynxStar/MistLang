using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private HashSet<object> copiedForViews = [];

    private BoundViews? boundViews;

    public static bool IsRespelledForView(Expression value)
    {
        return active is { copiedForViews.Count: > 0 } plan && DynamicOperands.Is(value)
            && ((current is { } copy && TypeParameterOccurrences.BearsUnknown(copy) && plan.IsCopiedForView(copy.Definition as MistType))
                || (currentMethod is { } method && method.Arguments.Any(TypeParameterOccurrences.BearsUnknown) && plan.copiedForViews.Contains(method.Method))
                || plan.boundViews!.Read(value));
    }

    private bool IsCopiedForView(MistType? type)
    {
        return type is not null && (copiedForViews.Contains(type) || IsCopiedForView(type.DeclaringType));
    }

    private static (UnionSpecialization Plan, Withheld Reported) Plan(
        ProgramModelClass model, DiagnosticBag diagnostics, HashSet<MemberType> respelled, HashSet<Method> constrained)
    {
        using var timer = EmissionProfile.Time("UnionSpecialization.Plan");
        if(EmissionProfile.Current is { } profile)
        {
            profile.Program("UnionSpecialization.Plan", model.TypeInterner, $"{profile.Unordered(respelled)}/{profile.Unordered(constrained)}");
        }

        var views = new ConvertedViews(model);
        var (plan, reported) = Attempt(model, diagnostics, respelled, constrained, views);
        var generic = plan;
        var refused = new HashSet<MemberType>();
        var opened = new HashSet<MemberType>();
        var together = true;
        var assigns = false;

        while(!plan.unbounded)
        {
            var asking = (assigns ? views.Found.Union(views.Assigned) : views.Found).Where(each => !plan.types.ContainsKey(each) && !refused.Contains(each)).ToList();
            if(asking.Count == 0)
            {
                if(assigns || views.Assigned.All(plan.types.ContainsKey))
                {
                    break;
                }

                (assigns, together) = (true, true);
                refused.Clear();
                continue;
            }

            var asked = together ? asking : asking.GetRange(0, 1);
            var (widened, widenedReported) = Attempt(model, diagnostics, respelled, constrained, views.Asking(asked), "Union trial: converted view types");
            if(((!assigns && widened.StandsInFor(plan, model)) || widened.StandsInFor(plan, model, widens: true)) && widenedReported.Occurrences.Length <= reported.Occurrences.Length)
            {
                (plan, reported) = (widened, widenedReported);
                refused.UnionWith(asked.Where(each => !plan.types.ContainsKey(each)));
                continue;
            }

            views.Withdraw(asked);
            refused.UnionWith(asked.Count == 1 ? asked : []);
            opened.UnionWith(asked.Count == 1 ? widened.OpenedBeyond(plan, model, assigns) : []);
            together = false;
        }

        HashSet<object> forViews = [.. plan.types.Keys.Except(generic.types.Keys), .. plan.methods.Keys.Except(generic.methods.Keys)];
        views.CopiedOtherwise = [.. plan.methods.Keys];
        foreach(var tested in plan.unbounded ? [] : views.TestedExtensions().Where(method => !plan.methods.ContainsKey(method)))
        {
            var (widened, widenedReported) = Attempt(model, diagnostics, respelled, constrained, views.Asking(tested), "Union trial: converted view extension");
            if(widened.TakesView(tested) && widened.StandsInFor(plan, model) && widenedReported.Occurrences.Length <= reported.Occurrences.Length)
            {
                (plan, reported) = (widened, widenedReported);
            }
            else
            {
                views.Withdraw(tested);
            }
        }

        plan.opened.UnionWith(opened.Where(each => !plan.types.ContainsKey(each)));
        forViews.UnionWith(plan.opened);
        plan.copiedForViews = forViews;
        plan.boundViews = new BoundViews(plan.IsCopiedForView, forViews.Count == 0 ? [] : EmittedSources.Bodies(model).Select(root => root.Root));
        return (plan, reported);
    }

    private bool TakesView(Method method)
    {
        return methods.GetValueOrDefault(method)?.Exists(arguments => arguments.Any(argument => argument is not UnknownType && TypeParameterOccurrences.BearsUnknown(argument))) == true;
    }

    private static (UnionSpecialization Plan, Withheld Reported) Attempt(
        ProgramModelClass model, DiagnosticBag diagnostics, HashSet<MemberType> respelled, HashSet<Method> constrained, ConvertedViews views, string? trial = null)
    {
        using var timer = EmissionProfile.Time("UnionSpecialization.Attempt");
        using var trialTimer = trial is null ? default : EmissionProfile.Time(trial);
        if(EmissionProfile.Current is { } profile)
        {
            var input = $"{profile.Unordered(respelled)}/{profile.Unordered(constrained)}/{views.ProfileInput(profile)}";
            profile.Program("UnionSpecialization.Attempt", model.TypeInterner, input);
            if(trial is not null)
            {
                profile.Program(trial, model.TypeInterner, input);
            }
        }

        UnionSpecialization? plan = null;
        var reported = diagnostics.Withhold(() => plan = Discover(model, diagnostics, respelled, constrained, views));
        return (plan!, reported);
    }

    private bool StandsInFor(UnionSpecialization generic, ProgramModelClass model, bool widens = false)
    {
        var added = types.Where(entry => !generic.types.ContainsKey(entry.Key)).ToList();
        return !unbounded
            && !added.Exists(entry => IsExtended(entry.Key, model) || entry.Value.Exists(closing => CoincidesInCopy(entry.Key, closing, model)))
            && !added.Exists(entry => entry.Value.Exists(TypeParameterOccurrences.BearsUnknown) && AnswersClosedAbstract(entry.Key, model))
            && new CopiedBodies(model, this, generic, widens: widens).KeepMeaning();
    }

    private static bool IsExtended(MemberType type, ProgramModelClass model)
    {
        var extending = SourceTypes.ExtensionsOf(model).SelectMany(block => block.TypeParametersList).ToHashSet();
        return extending.Count > 0 && model.TypeInterner.ConstructedTypes.Any(constructed => ReferenceEquals(constructed.Definition, type)
            && TypeParameterReach.Carried(constructed).Select(TypeParameterReach.Declared).Any(extending.Contains));
    }

    private static bool CoincidesInCopy(MemberType type, ConstructedType closing, ProgramModelClass model)
    {
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing));
        var overloads = Overloads(type).Concat((type as ConcreteType)?.ConstructorsList ?? []).ToList();
        var respelled = overloads.Where(member => member.ParametersList.Exists(parameter => TypeParameterReach.Carried(parameter.Type).Count > 0)).Select(signature).ToHashSet(StringComparer.Ordinal);

        return overloads.Select(signature).Distinct(StringComparer.Ordinal).Count() < overloads.Count
            || Deriving(type, model).Where(each => !ReferenceEquals(each, type)).SelectMany(Overloads).Any(member => respelled.Contains(signature(member)));

        static string signature(IOverload member)
        {
            using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
            var types = member.ParametersList.Select(parameter => parameter.Type).Append((member as CastOperator)?.TargetType).OfType<IMistType>();
            return $"{(member as Method)?.Name}`{member.TypeParametersList.Count}({string.Join(",", types.Select(TypeNameEmitter.Emit)).Replace("dynamic", "object", StringComparison.Ordinal)})";
        }
    }

    private static IEnumerable<IOverload> Overloads(MemberType type)
    {
        return [.. type.MethodsList, .. type.OperatorsList, .. type.IndexersList, .. (type as ConcreteType)?.CastOperatorsList ?? []];
    }

    private static IEnumerable<MemberType> Deriving(MemberType type, ProgramModelClass model)
    {
        return model.TypesByFQN.Values.OfType<MemberType>()
            .Where(each => !each.OwesDeclarations && (ReferenceEquals(each, type) || DeclaringConstruction(each, type) is not null));
    }

    private static bool AnswersClosedAbstract(MemberType type, ProgramModelClass model)
    {
        return Deriving(type, model)
            .SelectMany(each => TypeSlots.Reached(each).Where(closing => !ReferenceEquals(closing, (each as ConcreteType)?.DerivedCloneConformance)))
            .Any(closing => TypeParameterOccurrences.BearsUnknown(closing) || TypeParameterReach.Carried(closing).Count > 0);
    }

    /// <summary>
    /// The bases closed with <c>unknown</c> that are handed a view only where C# converts it at run time: in a tuple literal,
    /// from a lambda, to an inherited method, or into an inherited field or property. The conversion takes an object that is nominally of the base's own closing,
    /// so the one generic stays where the program closes the view's type no other way or a copy could not stand in for it.
    /// A class whose statics two closings would share is found too (see <see cref="ClosingStatics"/>).
    /// </summary>
    private sealed class ConvertedViews(ProgramModelClass model)
    {
        private readonly HashSet<MemberType> asked = [];

        private readonly HashSet<Method> askedMethods = [];

        private ILookup<MistType?, Handing>? inherited;

        private List<MemberType>? sharing;

        public string ProfileInput(EmissionProfile profile)
        {
            return $"{profile.Unordered(asked)}/{profile.Unordered(askedMethods)}/{profile.Unordered(CopiedOtherwise)}";
        }

        public HashSet<MemberType> Found { get; } = [];

        public HashSet<MemberType> Assigned { get; } = [];

        public ConvertedViews Asking(IEnumerable<MemberType> bases)
        {
            asked.UnionWith(bases);
            return this;
        }

        public HashSet<Method> CopiedOtherwise { get; set; } = [];

        public bool AsksFrom(Method caller)
        {
            return askedMethods.Count > 0 && !CopiedOtherwise.Contains(caller);
        }

        public ConvertedViews Asking(Method extension)
        {
            _ = askedMethods.Add(extension);
            return this;
        }

        public void Withdraw(Method extension)
        {
            _ = askedMethods.Remove(extension);
        }

        public bool Asks(Method extension)
        {
            return askedMethods.Contains(extension);
        }

        public List<Method> TestedExtensions()
        {
            return model.TypeInterner.ConstructedTypes.Any(TypeParameterOccurrences.BearsUnknown) ? BlockMethods.TestingParameters(model) : [];
        }

        public void Withdraw(IEnumerable<MemberType> bases)
        {
            asked.ExceptWith(bases);
        }

        public IEnumerable<MemberType> Admitted(IReadOnlyList<MemberType> read)
        {
            inherited ??= (read.OfType<ClassType>().Any(type => type.BaseType is { } written && IsCopiable(written)) ? InheritedMembers() : []).ToLookup(entry => entry.Owner, entry => entry.Handing);
            sharing ??= [.. SharingStatics().Distinct()];
            Found.UnionWith(sharing);
            return read.Prepend(null).SelectMany(type => Admitted(type, TypeSubstitution.ForReceiver(null))).Concat(sharing.Where(asked.Contains)).ToList();
        }

        private IEnumerable<MemberType> SharingStatics()
        {
            return model.TypeInterner.ConstructedTypes.Where(TypeParameterOccurrences.BearsUnknown).ToList()
                .SelectMany(closing => ClosingStatics.SharedBy(closing).Where(keeper => HoldsAnother(closing, CanShare) || IsDerived(keeper)));
        }

        private static bool CanShare(ConstructedType other)
        {
            return TypeParameterOccurrences.BearsUnknown(other) || TypeParameterReach.Carried(other).Count > 0;
        }

        private bool IsDerived(MemberType type)
        {
            return model.TypesByFQN.Values.OfType<ClassType>().Any(each => ReferenceEquals((each.BaseType as ConstructedType)?.Definition, type));
        }

        public IEnumerable<MemberType> Admitted(MemberType? type, TypeSubstitution closing)
        {
            var chained = type is null ? null : BaseTakingView(type, closing, views: this);
            var handed = inherited![type].ToLookup(handing => handing.IsAssigned, handing => BaseHandedView(handing, type, closing));
            Found.UnionWith(handed[false].Append(chained).OfType<MemberType>());
            Assigned.UnionWith(handed[true].OfType<MemberType>());
            return handed.SelectMany(each => each).Append(chained).OfType<MemberType>().Where(asked.Contains).ToList();
        }

        public bool HoldsAnother(ConstructedType view, Func<ConstructedType, bool>? isCounted = null)
        {
            return model.TypeInterner.ConstructedTypes.Any(constructed => ReferenceEquals(constructed.Definition, view.Definition)
                && !ConversionRelation.IsIdentity(constructed, view)
                && isCounted?.Invoke(constructed) != false
                && TypeParameterReach.Carried(constructed).All(parameter => !ReferenceEquals(TypeParameterReach.Declared(parameter).DeclaringType, view.Definition)));
        }

        private IEnumerable<(MistType? Owner, Handing Handing)> InheritedMembers()
        {
            return EmittedSources.Bodies(model)
                .SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root).SelectMany(Handings).Select(handing => (root.Owner, Handing: handing)))
                .Where(entry => entry.Handing.Declaring is ClassType { TypeParametersList.Count: > 0, Assembly.Kind: not MistAssemblyKind.Ambient });
        }

        private IEnumerable<Handing> Handings(object node)
        {
            return node switch
            {
                InvocationExpression { Method: { } method, Arguments.Count: > 0 } call => [new Handing(method.DeclaringType, Operands.ReceiverOf(call)?.Type, (reached, closing) =>
                    HandsView(call.Arguments, method.ParametersList, method.ParametersList.ConvertAll(parameter => reached.Apply(parameter.Type, interner: null)), closing, views: this), IsAssigned: false)],
                AssignmentExpression { Target: not IndexExpression } assignment when CopiedBodies.Member(assignment.Target) is var (declaring, written)
                    => [Stored(declaring, (assignment.Target as MemberAccessExpression)?.Receiver.Type, written, assignment.Value)],
                NewExpression creation => creation.Initializer.SelectMany(entry => entry.Member switch
                {
                    FieldResult { Field: { } field } => [Stored(field.DeclaringType, creation.Type, field.Type, entry.Value)],
                    PropertyResult { Property: { } property } => [Stored(property.DeclaringType, creation.Type, property.Type, entry.Value)],
                    _ => Enumerable.Empty<Handing>(),
                }),
                _ => [],
            };
        }

        private Handing Stored(MistType? declaring, IMistType? held, IMistType written, Expression value)
        {
            return new Handing(declaring, held, (reached, closing) => TypeParameterReach.Carried(written).Count > 0 && HandsView(value, written, reached.Apply(written, interner: null), closing, views: this), IsAssigned: true);
        }

        private static MemberType? BaseHandedView(Handing handing, MistType? owner, TypeSubstitution closing)
        {
            using var closed = TypeNameEmitter.Substituting(closing);

            return handing.Declaring is ClassType declaring
                && (handing.Held ?? owner) is { } held
                && !ReferenceEquals((Present(held) as ConstructedType)?.Definition ?? Present(held), declaring)
                && DeclaringConstruction(held, declaring) is { } written
                && closing.Apply(written, interner: null) is ConstructedType reached
                && IsCopiable(reached)
                && handing.HandsView(TypeSubstitution.ForReceiver(reached), closing)
                    ? declaring
                    : null;
        }

        private static bool IsCopiable(IMistType written)
        {
            return BodyEmitter.Unaliased(written) is ConstructedType { Definition: ClassType { Assembly.Kind: not MistAssemblyKind.Ambient } } reached && TypeParameterOccurrences.BearsUnknown(reached);
        }

        private sealed record Handing(MistType? Declaring, IMistType? Held, Func<TypeSubstitution, TypeSubstitution, bool> HandsView, bool IsAssigned);
    }
}