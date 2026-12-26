using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which type parameters take a closing witness, decided once over the whole program (runtime-dependent-values design,
/// <em>Identity by value: a closing as a type argument</em>): a parameter <see cref="SlotSensitivity"/> marks for a
/// reason a description answers, that some closing in the program fills with a carried union or a type mentioning a closing
/// of a value-routed type or a parameter that takes a witness itself, to a fixed point. An abstract's method slot and every
/// method answering it take one together, because C# matches an implementation to its interface member by signature.
/// The witness travels as the value-routed slots do: a method takes it as a hidden leading parameter, a type keeps it
/// in a hidden field set from a hidden constructor parameter, and a static member takes the type's as a hidden
/// parameter. Its runtime is <see cref="Runtime"/>, a closed C# type's description holding the slot values in order, a
/// test and the stamp; two witnesses of one C# type are the same closing exactly when their values are equal. A
/// witnessed type has no constructor a C# constructor constraint could call, so a parameter some closing fills with
/// one, or with a parameter so filled, declares none in C# and builds only through its constructor witness, whose
/// factory supplies the witness. So does a parameter whose constraint names a type no public interface can
/// (<see cref="ConstructorConstraintInterfaces.IsConfined(TypeParameter)"/>), or one that a type parameter fills whose
/// own constraint is another interface (<see cref="ForwardedConstructors"/>).
/// A parameter of a type with static storage that <see cref="LengthClosings"/> finds filled at two lengths of one C#
/// type takes a witness too, and so does each parameter that passes it a length. Its witness holds the lengths apart
/// from the values, because static storage is one per closing and a test does not ask an array's length. So does one two
/// closings fill with a reference and with the same reference or its absence (<see cref="AbsentClosings"/>). A type witnessed
/// only on account of lengths keeps the constructors C# would have without them, <see cref="UnwitnessedConstructor"/>.
/// A struct CLR code zeroed has no witness, and reads the shared one where its argument is an ordinary type. A type
/// whose closing needs a witness of its own carries the <see cref="Mark"/> attribute, by which the runtime tells it
/// apart: a zeroed struct closed with it has lost the values, and no answer would be right. A carried union that holds
/// no value has lost nothing, so its carrier answers with the witness (<see cref="Describe"/>), unless two unions that
/// ask different questions share the carrier.
/// </summary>
internal sealed partial class ClosingWitnesses : IDisposable
{
    public const string Runtime = "MistClosing";

    private const string Marker = "MistDescribed";

    private const string Describer = "MistDescribes";

    private const string Holder = "MistWitness";

    [ThreadStatic]
    private static ClosingWitnesses? current;

    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static bool describes;

    private bool declares;

    private readonly HashSet<TypeParameter> witnessed;

    private readonly HashSet<TypeParameter> factored;

    private readonly HashSet<TypeParameter> sized;

    private HashSet<TypeParameter> placed = [];

    private readonly HashSet<TypeParameter> plain;

    private readonly HashSet<TypeParameter> plainlyFactored;

    private readonly HashSet<TypeParameter> forwarded;

    private readonly HashSet<IMistType> passedToCopies;

    private HashSet<TypeParameter> unanswered = [];

    private readonly HashSet<TypeParameter> lent;

    private bool readsZeroed;

    private bool readsHidden;

    private IReadOnlyList<(TypeParameter Taken, TypeParameter Stored)> viewed = [];

    private readonly Lazy<ILookup<string, UnionType>> filling;

    private readonly Lazy<ILookup<string, UnionType>> hidden;
    private readonly Dictionary<TypeParameter, IReadOnlyList<ConstructorFactoryWitness>> slotFactories = new(ReferenceEqualityComparer.Instance);

    private ClosingWitnesses(
        HashSet<TypeParameter> witnessed, HashSet<TypeParameter> factored, HashSet<TypeParameter> sized, HashSet<TypeParameter> plain,
        HashSet<TypeParameter> plainlyFactored, HashSet<TypeParameter> forwarded, HashSet<IMistType> passedToCopies,
        Func<IEnumerable<IMistType>> arguments, Func<IEnumerable<IMistType>> hiddenArguments, HashSet<TypeParameter> lent)
    {
        this.lent = lent;
        this.passedToCopies = passedToCopies;
        this.witnessed = witnessed;
        this.factored = factored;
        this.sized = sized;
        this.plain = plain;
        this.plainlyFactored = plainlyFactored;
        this.forwarded = forwarded;
        readsZeroed = witnessed.Any(parameter => !plain.Contains(parameter) && parameter is { DeclaringMethod: null, DeclaringType: MemberType owner } && HoldsStruct(owner));
        filling = new Lazy<ILookup<string, UnionType>>(() => ByCarrier(arguments()));
        hidden = new Lazy<ILookup<string, UnionType>>(() => ByCarrier(arguments().Concat(hiddenArguments())));
    }

    private static ILookup<string, UnionType> ByCarrier(IEnumerable<IMistType> arguments)
    {
        return arguments.Select(UnknownUnions.Carrier).OfType<UnionType>()
            .Distinct<UnionType>(ReferenceEqualityComparer.Instance).Where(union => TypeParameterReach.Collect(union).Count == 0)
            .ToLookup(UnionCarrierNames.CarrierName, StringComparer.Ordinal);
    }

    internal static bool HoldsStruct(MemberType type)
    {
        return type is StructType || type.NestedTypes.OfType<MemberType>().Any(HoldsStruct);
    }

    public static IDisposable Enter(ProgramModelClass model, DiagnosticBag diagnostics, ConstraintClosureMap? constructors = null)
    {
        var sensitivity = SlotSensitivity.Discover(model);
        SpikeReport.Count("SlotSensitivity", sensitivity.Sensitive.Count);
        sensitivity.Report(EmittedSources.Bodies(model), SlotSensitivity.SourceDeclared(model), SourceTypes.ExtensionsOf(model), diagnostics);
        var roots = EmittedSources.Bodies(model).Select(root => root.Root).ToList();
        var closings = SlotSensitivity.Closings(model, roots).ToList();
        var answers = SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0).ToList();
        var copied = UnionSpecialization.Fills().Where(fill => sensitivity.IsSensitive(fill.Parameter))
            .Select(fill => (fill.Parameter, Nested: (IReadOnlyList<IMistType>)[.. SlotSensitivity.NestedInRouted(fill.Argument)])).Where(fill => fill.Nested.Count > 0).ToList();
        var handed = copied.Count == 0 ? [] : Handed(copied, answers, DividedSlots.Of(closings, UnionSpecialization.Fills(), answers));
        var nodes = roots.SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        var stackAllocated = nodes.OfType<StackallocExpression>().Select(allocation => allocation.ElementType).ToList();
        var lent = EnclosingWitnesses.Lent(sensitivity, closings, answers, stackAllocated);
        var viewed = UnknownLocationRelays.Forwarded(model.TypeInterner.ConstructedTypes.Any(UnknownViewPlaces.HoldsUnknown) ? nodes : []).Distinct().ToList();
        var valued = Decide(sensitivity, closings, answers, viewed: viewed, lent: lent, handed: handed);
        var fills = SlotConstructorClosures.Constructed(model).ToList();
        var unanswered = new HashSet<TypeParameter>((constructors?.Unanswered() ?? []).Concat(fills.Where(fill => ConstraintClosureRegistry.Parameterized(fill.Slot)
            .Exists(signature => AppliedSlotConstraints.ReachesSeveral(fill.Filler, signature, fill.Close))).Select(fill => fill.Slot)), ReferenceEqualityComparer.Instance);
        var forwarded = ForwardedConstructors.Of(closings, model.ConstructorConstraintClosures.OpenClosings, fills, unanswered);
        var confined = Declared(model).Concat(EmittedSources.Types(model).OfType<AbstractType>().SelectMany(type => type.TypeSlotsList)).Where(ConstructorConstraintInterfaces.IsConfined).Concat(forwarded).ToList();
        var built = Factored(closings, answers, valued, confined, fills);

        var constructedByClr = ClrConstruction.ByTypeValue(nodes).ToList();
        var zeroed = stackAllocated.Concat(LengthClosings.Enumerated(nodes)).ToList();
        var sized = Sized(sensitivity, closings, answers, zeroed, constructedByClr);
        var placed = Sized(sensitivity, closings, answers, zeroed, constructedByClr, lengths => AbsentClosings.Split(model, lengths), StartedFromZero(model));

        if(sized.Count == 0 && placed.Count == 0)
        {
            return Enter(valued, built, arguments: () => filling(IsWitnessed), forwardedParameters: forwarded, passedToCopies: unhanded(valued), viewed: viewed, hiddenArguments: () => filling(isHidden),
                unansweredParameters: unanswered, lent: lent);
        }

        IEnumerable<IMistType> unhanded(HashSet<TypeParameter> taking)
        {
            return copied.Where(fill => !taking.Contains(fill.Parameter)).SelectMany(fill => fill.Nested);
        }

        IEnumerable<IMistType> filling(Func<TypeParameter, bool> isAsked)
        {
            return SlotSensitivity.Closings(model, roots).SelectMany(fill => fill.Definition.TypeParametersList.Zip(fill.Arguments))
                .Where(fill => isAsked(fill.First)).Select(fill => fill.Second);
        }

        bool isHidden(TypeParameter parameter)
        {
            return viewed.Exists(each => ReferenceEquals(each.Stored, parameter) && IsWitnessed(each.Taken));
        }

        var witnessed = Decide(sensitivity, closings, answers, sized, viewed, lent, handed);
        witnessed.UnionWith(placed);
        var factored = Factored(closings, answers, witnessed, confined, fills);
        return Enter(witnessed, factored, sized, witnessed.Where(parameter => !valued.Contains(parameter)), factored.Where(parameter => !built.Contains(parameter)),
            () => filling(IsWitnessed), forwarded, unhanded(witnessed), viewed, () => filling(isHidden), unanswered, lent, placed);
    }

    public static IDisposable Enter(
        IEnumerable<TypeParameter> parameters, IEnumerable<TypeParameter>? factoredParameters = null,
        IEnumerable<TypeParameter>? sizedParameters = null, IEnumerable<TypeParameter>? plainParameters = null,
        IEnumerable<TypeParameter>? plainlyFactoredParameters = null, Func<IEnumerable<IMistType>>? arguments = null,
        IEnumerable<TypeParameter>? forwardedParameters = null, IEnumerable<IMistType>? passedToCopies = null,
        IReadOnlyList<(TypeParameter Taken, TypeParameter Stored)>? viewed = null, Func<IEnumerable<IMistType>>? hiddenArguments = null,
        IEnumerable<TypeParameter>? unansweredParameters = null, IEnumerable<TypeParameter>? lent = null, IEnumerable<TypeParameter>? placedParameters = null)
    {
        current = new ClosingWitnesses(
            new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(factoredParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(sizedParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(plainParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(plainlyFactoredParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(forwardedParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<IMistType>(passedToCopies ?? [], ReferenceEqualityComparer.Instance), arguments ?? (() => []), hiddenArguments ?? (() => []),
            new HashSet<TypeParameter>(lent ?? [], ReferenceEqualityComparer.Instance))
        {
            viewed = viewed ?? [],
            unanswered = new HashSet<TypeParameter>(unansweredParameters ?? [], ReferenceEqualityComparer.Instance),
            placed = new HashSet<TypeParameter>(placedParameters ?? [], ReferenceEqualityComparer.Instance),
        };
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static void Reset()
    {
        used = false;
        describes = false;
    }

    public static string Declaring(string create)
    {
        current!.declares = true;
        return $" {{ Declared = {create} }}";
    }

    public static bool Used()
    {
        return used;
    }

    public static HashSet<TypeParameter> Decide(
        SlotSensitivity sensitivity,
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IEnumerable<TypeParameter>? sizedParameters = null,
        IReadOnlyList<(TypeParameter Taken, TypeParameter Stored)>? viewed = null,
        IReadOnlySet<TypeParameter>? lent = null,
        IReadOnlySet<TypeParameter>? handed = null)
    {
        var needing = Needing(sensitivity);
        var storing = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        if(lent is { Count: > 0 })
        {
            needing.UnionWith(lent);
            storing.UnionWith(lent.Concat(sensitivity.Reaching(SlotSensitivity.Kind.Storage)).Concat(sensitivity.Reaching(SlotSensitivity.Kind.Static)));
        }

        var found = new HashSet<TypeParameter>(sizedParameters ?? [], ReferenceEqualityComparer.Instance);
        var fills = closings.Where(fill => !SlotSensitivity.IsClrGeneric(fill.Definition)).ToList();
        var linked = answers.ToList();
        var viewing = (viewed ?? []).Select(each => (each.Taken, Filling: closings.SelectMany(fill => fill.Definition.TypeParametersList.Zip(fill.Arguments))
            .Where(fill => ReferenceEquals(fill.First, each.Stored)).Select(fill => fill.Second).ToList())).ToList();
        needing.UnionWith(Forwarding(viewed?.Where(each => needing.Contains(each.Taken)).Select(each => each.Stored) ?? [], fills, linked));
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (definition, arguments) in fills)
            {
                for(var i = 0; i < arguments.Count && i < definition.TypeParametersList.Count; i++)
                {
                    var parameter = definition.TypeParametersList[i];

                    if(!found.Contains(parameter) && needing.Contains(parameter) && (!Specialized(parameter) || handed?.Contains(parameter) == true)
                        && (Carries(arguments[i], found) || (storing.Contains(parameter) && EnclosingWitnesses.Stored(arguments[i]).Any(each => lent!.Contains(each) && found.Contains(each)))
                            || (parameter.ConstraintsList.OfType<ConstructorConstraint>().Any()
                            && Defaultability.DeclarationOf(arguments[i]) is { } built && StoresWitness(built, found))))
                    {
                        changed |= found.Add(parameter);
                    }
                }
            }

            foreach(var (taken, _) in viewing.Where(each => !found.Contains(each.Taken) && needing.Contains(each.Taken) && !Specialized(each.Taken)
                && each.Filling.Any(argument => Carries(argument, found))))
            {
                changed |= found.Add(taken);
            }

            foreach(var (slot, answer) in linked)
            {
                for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
                {
                    if(found.Contains(slot.TypeParametersList[i]) || found.Contains(answer.TypeParametersList[i]))
                    {
                        changed |= found.Add(slot.TypeParametersList[i]) | found.Add(answer.TypeParametersList[i]);
                    }
                }
            }
        }

        return found;
    }

    private static HashSet<TypeParameter> Forwarding(
        IEnumerable<TypeParameter> stored, List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills, List<(Method Slot, Method Answer)> answers)
    {
        var forwarding = new HashSet<TypeParameter>(stored, ReferenceEqualityComparer.Instance);
        var pending = new Queue<TypeParameter>(forwarding);

        while(pending.TryDequeue(out var filled))
        {
            var reaching = fills.SelectMany(fill => fill.Definition.TypeParametersList.Zip(fill.Arguments)).Where(fill => ReferenceEquals(fill.First, filled))
                .SelectMany(fill => SlotSensitivity.Parameters(fill.Second))
                .Concat(answers.SelectMany(link => link.Answer.TypeParametersList.Zip(link.Slot.TypeParametersList)).Where(link => ReferenceEquals(link.First, filled)).Select(link => link.Second));
            foreach(var parameter in reaching.Where(forwarding.Add).ToList())
            {
                pending.Enqueue(parameter);
            }
        }

        return forwarding;
    }

    public static HashSet<TypeParameter> Sized(
        SlotSensitivity sensitivity,
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IReadOnlyCollection<IMistType> zeroed,
        IEnumerable<ClrConstructed> constructedByClr,
        Func<LengthClosings, HashSet<TypeParameter>>? absent = null,
        IReadOnlyCollection<IMistType>? statics = null)
    {
        var every = closings.ToList();
        var fills = every.FindAll(fill => !SlotSensitivity.IsClrGeneric(fill.Definition));
        var linked = answers.ToList();
        var lengths = new LengthClosings(every, linked);
        var absences = absent?.Invoke(lengths);

        if(absences is { Count: 0 })
        {
            return absences;
        }

        var found = new HashSet<TypeParameter>(sensitivity.Sensitive.Where(parameter => parameter.DeclaringType is ConcreteType && !Specialized(parameter)
            && sensitivity.ReasonsOf(parameter).Any(reason => reason.Kind == SlotSensitivity.Kind.Static)
            && (absences?.Contains(parameter) ?? lengths.Splits(parameter))), ReferenceEqualityComparer.Instance);

        if(absences is not null)
        {
            lengths.HoldAbsences();
        }

        if(found.Count > 0)
        {
            found.ExceptWith(lengths.Unheld(zeroed, constructedByClr, statics));
        }

        var changed = found.Count > 0;

        while(changed)
        {
            changed = false;

            foreach(var (definition, arguments) in fills)
            {
                for(var i = 0; i < arguments.Count && i < definition.TypeParametersList.Count; i++)
                {
                    foreach(var passed in found.Contains(definition.TypeParametersList[i]) ? SlotSensitivity.Parameters(arguments[i]).ToList() : [])
                    {
                        changed |= !Specialized(passed) && lengths.Mentions(passed) && found.Add(passed);
                    }
                }
            }

            foreach(var (slot, answer) in linked)
            {
                for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
                {
                    if(found.Contains(slot.TypeParametersList[i]) || found.Contains(answer.TypeParametersList[i]))
                    {
                        changed |= found.Add(slot.TypeParametersList[i]) | found.Add(answer.TypeParametersList[i]);
                    }
                }
            }
        }

        return found;
    }

    public static HashSet<TypeParameter> Factored(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IReadOnlySet<TypeParameter> witnessedParameters,
        IEnumerable<TypeParameter>? confined = null,
        IReadOnlyList<SlotFill>? slotFills = null)
    {
        var found = new HashSet<TypeParameter>(confined ?? [], ReferenceEqualityComparer.Instance);
        var fills = closings.Where(fill => !SlotSensitivity.IsClrGeneric(fill.Definition)).ToList();
        var linked = answers.ToList();
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (definition, arguments) in fills)
            {
                for(var i = 0; i < arguments.Count && i < definition.TypeParametersList.Count; i++)
                {
                    var parameter = definition.TypeParametersList[i];

                    if(!found.Contains(parameter) && parameter.ConstraintsList.OfType<ConstructorConstraint>().Any()
                        && (BodyEmitter.Unaliased(arguments[i]) is TypeParameter forwarded ? found.Contains(Constrained(forwarded))
                            : Defaultability.DeclarationOf(BodyEmitter.Unaliased(arguments[i])) is { } declaration
                                && (SlotRoutes.ValueRouted(declaration).Count > 0 || StoresWitness(declaration, witnessedParameters)
                                    || ConstructorWitnesses.Stored(declaration).Any(witness => found.Contains(witness.Parameter)))))
                    {
                        changed |= found.Add(parameter);
                    }
                }
            }

            foreach(var fill in slotFills ?? [])
            {
                changed |= BodyEmitter.Unaliased(fill.Filler) is TypeParameter filler && found.Contains(Constrained(filler)) && found.Add(fill.Slot);
            }

            foreach(var (slot, answer) in linked)
            {
                for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
                {
                    if(found.Contains(slot.TypeParametersList[i]) || found.Contains(answer.TypeParametersList[i]))
                    {
                        changed |= found.Add(slot.TypeParametersList[i]) | found.Add(answer.TypeParametersList[i]);
                    }
                }
            }
        }

        return found;
    }

    private static List<IMistType> StartedFromZero(ProgramModelClass model)
    {
        var types = EmittedSources.Types(model).OfType<MemberType>().ToList();
        return [.. types.OfType<ConcreteType>().SelectMany(type => type.FieldsList).Where(field => field.Modifiers.IsStatic && StaticDefaults.Initializer(field) is null).Select(field => field.Type)
            .Concat(types.SelectMany(type => type.PropertiesList).Where(property => property is { Modifiers.IsStatic: true, HasBackingStorage: true } && StaticDefaults.Initializer(property) is null).Select(property => property.Type))
            .Where(type => BodyEmitter.Unaliased(type) is not UnionType)];
    }

    internal static IEnumerable<TypeParameter> Declared(ProgramModelClass model)
    {
        var hosts = EmittedSources.Types(model).OfType<IHasTypeParameters>().Concat(SourceTypes.ExtensionsOf(model)).ToList();
        return hosts.Concat(hosts.OfType<IMethodHost>().SelectMany(host => host.MethodsList))
            .SelectMany(generic => generic.TypeParametersList);
    }

    private static bool StoresWitness(MemberType declaration, IReadOnlySet<TypeParameter> witnessedParameters)
    {
        return declaration.TypeParametersList.Any(parameter => !parameter.IsDependent && witnessedParameters.Contains(parameter))
            || (declaration.DeclaringType is MemberType enclosing && StoresWitness(enclosing, witnessedParameters));
    }

    public static bool IsFactored(TypeParameter parameter)
    {
        return current?.factored.Contains(Constrained(parameter)) == true;
    }

    public static bool IsUnanswered(TypeParameter parameter)
    {
        return current?.unanswered.Contains(parameter) == true;
    }

    internal static TypeParameter Constrained(TypeParameter parameter)
    {
        return TypeParameterReach.Declared(parameter) is AssociatedType { Slot: var slot } ? slot : TypeParameterReach.Declared(parameter);
    }

    public static IReadOnlyList<ConstructorFactoryWitness> SlotFactories(TypeParameter receiver)
    {
        if(current?.factored.Any(parameter => parameter is TypeSlot) != true)
        {
            return [];
        }

        receiver = TypeParameterReach.Written(receiver);

        if(!current.slotFactories.TryGetValue(receiver, out var factories))
        {
            factories = ConstructorWitnesses.OfSlots(receiver);
            current.slotFactories[receiver] = factories;
        }

        return factories;
    }

    public static bool IsAnsweredByConformers(TypeParameter parameter)
    {
        return Constrained(parameter) is TypeSlot ? IsFactored(parameter) : ConstructorConstraintInterfaces.IsConfined(parameter) || current?.forwarded.Contains(parameter) == true;
    }

    public static bool ClrBuilds(TypeParameter parameter)
    {
        return current?.plainlyFactored.Contains(TypeParameterReach.Declared(parameter)) == true;
    }

    public static bool NeedsConstructionFactory(MemberType type)
    {
        return SlotRoutes.Carried(type).Count > 0
            || (type is ConcreteType concrete && ConstructorWitnesses.Stored(concrete).Any(witness => IsFactored(witness.Parameter)));
    }

    private static bool Specialized(TypeParameter parameter)
    {
        return parameter.DeclaringMethod is { } method ? UnionSpecialization.Specializes(method) : parameter.DeclaringType is { } owner && UnionSpecialization.Specializes(owner);
    }

    private static HashSet<TypeParameter> Needing(SlotSensitivity sensitivity)
    {
        var needing = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var parameter in sensitivity.Sensitive)
            {
                if(!needing.Contains(parameter) && sensitivity.ReasonsOf(parameter).Any(reason => reason.Kind switch
                {
                    SlotSensitivity.Kind.Test or SlotSensitivity.Kind.Storage or SlotSensitivity.Kind.Static or SlotSensitivity.Kind.Nested => true,
                    SlotSensitivity.Kind.Forwarded or SlotSensitivity.Kind.Answered => needing.Contains(reason.Target!),
                    _ => false,
                }))
                {
                    changed |= needing.Add(parameter);
                }
            }
        }

        return needing;
    }

    public static bool Carries(IMistType type, IReadOnlySet<TypeParameter> witnessedParameters)
    {
        return UnknownUnions.Carrier(type) is not null || SlotSensitivity.MentionsRouted(type)
            || SlotSensitivity.Parameters(type).Any(witnessedParameters.Contains);
    }

    public static bool Carries(IMistType type)
    {
        return current is not null && (Carries(type, current.witnessed) || LentTo(type).Any());
    }

    public static bool IsLent(TypeParameter parameter)
    {
        return current?.lent.Contains(TypeParameterReach.Declared(parameter)) == true && IsWitnessed(parameter);
    }

    public static bool LendsTo(IMistType type)
    {
        return current?.lent.Count > 0 && (type is ConstructedType { Enclosing: null } closing ? closing.Definition : type) is StructType { DeclaringType: MemberType } nested && LentTo(nested).Any();
    }

    public static IEnumerable<TypeParameter> LentTo(IMistType type)
    {
        return current?.lent.Count > 0
            ? SlotSensitivity.Bare(type).Where(nested => EnclosingWitnesses.IsWithin(nested, (BodyEmitter.EnclosingType ?? FieldReceiver.Emitting) as MemberType))
                .SelectMany(EnclosingWitnesses.Stored).Where(IsLent)
            : [];
    }

    public static bool IsWitnessed(TypeParameter parameter)
    {
        return current?.witnessed.Contains(TypeParameterReach.Declared(parameter)) == true;
    }

    private static bool Declares => current?.declares == true;

    public static bool HoldsLengths => current?.sized.Count > 0 || HoldsAbsences;

    public static bool HoldsAbsences => current?.placed.Count > 0;

    public static bool Places(TypeParameter parameter)
    {
        return current?.placed.Contains(TypeParameterReach.Declared(parameter)) == true;
    }

    public static bool OnlyPlaces(TypeParameter parameter)
    {
        return Places(parameter) && IsPlain(parameter) && !current!.sized.Contains(TypeParameterReach.Declared(parameter));
    }

    public static string Passed(string witness, TypeParameter from, TypeParameter? into)
    {
        return into is not null && Places(from) && !Places(into) ? $"{witness}.Unplaced()" : witness;
    }

    public static bool AnyPassedToCopies => current?.passedToCopies.Count > 0;

    /// <summary>
    /// A copy that takes no witness is handed no value for a nested type it is closed with, so its witness of the type holds none. Every other
    /// witness of the type has to equal that one, or static storage and a test would tell one closing from itself, so
    /// theirs hold none either: their test and stamp capture the enclosing slot, and <c>Key</c> drops it for storage.
    /// </summary>
    public static bool IsPassedToCopy(IMistType nested)
    {
        return current?.passedToCopies.Contains(nested) == true;
    }

    public static IReadOnlyList<TypeParameter> Witnessed(IReadOnlyList<TypeParameter> parameters)
    {
        return current is null ? [] : [.. parameters.Where(parameter => !parameter.IsDependent && IsWitnessed(parameter))];
    }

    public static IReadOnlyList<TypeParameter> Stored(IMistType? type)
    {
        var definition = type is ConstructedType constructed ? constructed.Definition : type;

        if(current is null || definition is not MemberType member)
        {
            return [];
        }

        return [.. member.DeclaringType is ConcreteType enclosing ? Stored(enclosing) : [], .. Witnessed(member.TypeParametersList)];
    }

    public static bool ConstructsPlain(ConcreteType? type)
    {
        return current is { plain.Count: > 0 } && SlotRoutes.Carried(type) is { Count: > 0 } carried && carried.All(current.plain.Contains);
    }

    public static bool IsPlain(TypeParameter parameter)
    {
        return current?.plain.Contains(TypeParameterReach.Declared(parameter)) == true;
    }

    private static bool ReadsZeroed => current?.readsZeroed == true;

    public static IReadOnlyList<(TypeParameter Taken, TypeParameter Stored)> Viewed => current?.viewed ?? [];

    private static bool ReadsHidden => current?.readsHidden == true;

    public static void DescribeHidden()
    {
        current!.readsHidden = true;
    }

    public static string? Unwitnessed(TypeParameter parameter, MemberType type)
    {
        return IsPlain(parameter) ? type is ConcreteType ? "Plain" : null
            : type is StructType && IsWitnessed(parameter) && ReadsZeroed ? "Zeroed" : null;
    }

    public static string? Mark(MemberType type, ConstructedType? instance)
    {
        return SlotRoutes.ValueRouted(type).Count > 0 || (instance is not null && SlotSensitivity.RoutedClosings(instance).Count > 0) ? Mark(nested: true) : null;
    }

    public static string? Mark(UnionType union)
    {
        return Mark(nested: SlotSensitivity.RoutedClosings(union).Count > 0);
    }

    public static string? Mark(bool nested)
    {
        if(!ReadsZeroed)
        {
            return null;
        }

        used = true;
        return $"[{TypeNames.Attribute(Marker)}({(nested ? "true" : "false")})]";
    }

    public static (string Contract, IReadOnlyList<string> Members)? Describe(string carrier)
    {
        var zeroed = ReadsZeroed ? Witness(current!.filling.Value[carrier]) : null;
        var hidden = ReadsHidden ? Witness(current!.hidden.Value[carrier]) : null;
        if(zeroed is null && hidden is null)
        {
            return null;
        }

        describes = true;
        var members = new List<string>();
        if(ReadsZeroed)
        {
            members.Add($"object {TypeNames.Of(Describer)}.Describe() => {zeroed ?? "null"};");
        }

        if(ReadsHidden)
        {
            members.Add($"object {TypeNames.Of(Describer)}.DescribeHidden() => {hidden ?? "null"};");
        }

        return (TypeNames.Of(Describer), members);
    }

    private static string? Witness(IEnumerable<UnionType> unions)
    {
        return unions.Select(BodyEmitter.ValuelessWitness).Distinct(StringComparer.Ordinal).ToList() is [{ } witness] ? witness : null;
    }

    public static string Field(TypeParameter parameter)
    {
        return $"{Name(parameter)}{SlotAnchors.Stored}";
    }

    public static string Held(TypeParameter parameter)
    {
        return $"{TypeNames.Of(Holder)}<{DependentCarrierNames.Parameter(parameter)}>";
    }

    public static string Name(TypeParameter parameter)
    {
        return $"__closing_{DependentCarrierNames.Parameter(parameter)}";
    }

    public static string Type(TypeParameter parameter)
    {
        return Of(Specialized(parameter) ? TypeNameEmitter.Emit(parameter) : DependentCarrierNames.Parameter(parameter));
    }

    public static string Of(string type)
    {
        used = true;
        return $"{TypeNames.Of(Runtime)}<{type}>";
    }
}