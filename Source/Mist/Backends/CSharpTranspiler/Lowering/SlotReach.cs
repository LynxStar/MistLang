using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where a value-routed slot's value reaches in the C# being written. A bare read names the hidden field or
/// the hidden parameter of the member it sits in, which every member of the declaring type, of the method
/// or block declaring the slot, every type nested in that type, which carries the slot as its own, and every
/// local function and lambda inside them has. A position that has neither enters a reach around
/// what it writes so that <see cref="DependentCarrierNames.ValueRead"/> finds the innermost: a C# operator or
/// conversion takes no hidden parameter, so it reads the owner's slot from the first operand whose type carries
/// it (one that no operand carries is emitted as a method instead, see <see cref="OperatorMethods"/>), and the
/// owner's construction factories and default witnesses from its operands of the declaring type; an
/// attribute argument is a constant; an abstract's default body
/// restated in an implementing type reads the abstract's slot as that type's closing supplies it; a
/// declaration copied per instantiation (see <see cref="UnionSpecialization"/>) with a closing standing in
/// a type argument, another declaration's or the closing's own, is one
/// C# copy for every value of that closing's slot, which belongs to whatever named the instance and not to
/// the copy's receiver or hidden parameter. When the argument and the body name the same slot, the
/// substitution marks the argument's occurrence so the body can still read its own value. A read no reach supplies
/// is refused by name rather than written as a member C# cannot find.
/// </summary>
internal sealed partial class SlotReach : IDisposable
{
    [ThreadStatic]
    private static SlotReach? current;

    private readonly SlotReach? enclosing;
    private readonly Dictionary<TypeParameter, string?> sources;
    private readonly IReadOnlyList<(ConstructorFactoryWitness Witness, string Source)> factories;
    private readonly IReadOnlyList<(IMistType Passed, string Source)> defaults;
    private readonly IReadOnlyList<PassedFactory> products;
    private readonly bool every;
    private readonly string site;
    private readonly Dictionary<TypeParameter, (List<IMistType> Types, Dictionary<TypeParameter, string?>? Sources)> passed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeParameter, List<TypeParameter>> foreign = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IMistType> left = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeParameter> contested = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SlotCapture, TypeParameter> outside = new(ReferenceEqualityComparer.Instance);
    private bool keys;
    private bool absorbs;
    private bool calls;

    private SlotReach(Dictionary<TypeParameter, string?> sources, bool every, string site,
        IReadOnlyList<(ConstructorFactoryWitness Witness, string Source)>? factories = null,
        IReadOnlyList<(IMistType Passed, string Source)>? defaults = null,
        IReadOnlyList<PassedFactory>? products = null)
    {
        enclosing = current;
        this.sources = sources;
        this.factories = factories ?? [];
        this.defaults = defaults ?? [];
        this.products = products ?? [];
        this.every = every;
        this.site = site;
        current = this;
    }

    public void Dispose()
    {
        current = enclosing;
    }

    public static string Read(TypeParameter slot)
    {
        return Read(slot, Unsourced(slot));
    }

    private static string Unsourced(TypeParameter slot)
    {
        var hidden = SlotRoutes.Hidden(slot);
        return ReadsThroughReceiver(TypeParameterReach.Written(slot)) ? $"{ReceiverSpelling.This}.{hidden}" : hidden;
    }

    private static bool ReadsThroughReceiver(TypeParameter slot)
    {
        var carried = ReceiverSpelling.CarriedType is ConstructedType closing ? closing.Definition : ReceiverSpelling.CarriedType;
        return carried is StructType owner
            && (SlotRoutes.Carried(owner).Contains(slot) || DefaultSynthesis.FlattenedAncestors(owner).Exists(link => SlotRoutes.Carried(link.Ancestor).Contains(slot)));
    }

    /// <summary>
    /// Whether the struct being written and a struct it absorbs, or two it absorbs, carry this one parameter with
    /// different values. Each body then means its own by it, which only the closing the body is written under tells.
    /// </summary>
    public static bool IsContested(TypeParameter slot)
    {
        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            if(reach.contested.Contains(TypeParameterReach.Written(slot)))
            {
                return true;
            }
        }

        return false;
    }

    public static string? Typed(TypeParameter slot, string? value)
    {
        return value is null ? null : $"(({SlotRoutes.Keyword(slot)})({value}))";
    }

    public static string Read(TypeParameter slot, string fallback)
    {
        var asked = slot;
        slot = TypeParameterReach.Written(slot);

        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            if(reach.contested.Contains(slot) && asked is not SettledParameter && !ReferenceEquals(TypeNameEmitter.Closed(asked), asked))
            {
                return Typed(slot, BodyEmitter.SlotValue(asked, diagnostics: null)) ?? fallback;
            }

            if(!reach.sources.TryGetValue(asked, out var source) && !reach.sources.TryGetValue(slot, out source) && !reach.every)
            {
                continue;
            }

            if(source is not null)
            {
                return reach.absorbs && ReadsThroughReceiver(slot) ? $"{ReceiverSpelling.This}.{source}" : source;
            }

            EmissionDiagnostics.Refuse(
                BackendDiagnostics.ValueRoutedSlotOutOfReach, new NameValue(slot.Name), new NameValue(Owner(slot)), new EnumValue(reach.site));
            return "default";
        }

        return fallback;
    }

    public static IReadOnlyList<TypeParameter> StructClosureSlots(MemberType? declaring, object body, StructType? owner = null)
    {
        owner ??= declaring as StructType;
        if(owner is null || declaring is not (StructType or AbstractType))
        {
            return [];
        }

        var restated = declaring is AbstractType;
        var copied = !ReferenceEquals(declaring, owner);
        var routed = SlotRoutes.ValueRouted(declaring).Where(slot => !restated || IsSupplied(slot))
            .Union<TypeParameter>(copied ? SlotRoutes.ValueRouted(owner) : [], ReferenceEqualityComparer.Instance).ToList();
        var stored = ClosingWitnesses.Stored(owner).Concat(ClosingWitnesses.Stored(declaring).Where(parameter => !restated || IsSupplied(parameter))).ToList();
        var carried = SlotRoutes.Carried(owner);
        var inherited = DefaultSynthesis.FlattenedAncestors(owner).SelectMany(link => SlotRoutes.Carried(link.Ancestor)).ToList();
        if(routed.Count == 0 && carried.Count == 0 && stored.Count == 0 && inherited.Count == 0)
        {
            return [];
        }

        var nested = StructClosureNodes(body).ToList();
        var grouped = StructClosureNodes(body, includeFunctionReferences: true).ToList();
        var referenced = nested.Select(node => node switch
            {
                TypeReferenceExpression reference => reference.ReferencedType,
                MemberAccessExpression { Receiver: ThisExpression } access when InstanceSlotReads.Through(access) is var (closing, slot) => IsContested(slot) ? closing : slot,
                TypeTestPattern test => test.NarrowedType,
                PropertyPattern pattern => pattern.NarrowedType,
                Expression expression => expression.Type,
                _ => null,
            })
            .OfType<IMistType>()
            .Concat(grouped.OfType<TypeReferenceExpression>().Select(reference => reference.ReferencedType))
            .Concat(grouped.OfType<FunctionReferenceExpression>().SelectMany(group => group.TypeArguments))
            .Concat(grouped.Select(node => OwnClosing(node, owner)).OfType<IMistType>())
            .Concat(nested.OfType<InvocationExpression>().SelectMany(call => BodyEmitter.CallTypeArguments(call)?.Arguments ?? []))
            .SelectMany(type => copied ? [type, TypeNameEmitter.Closed(type)] : new[] { type })
            .SelectMany(SlotSensitivity.Reached)
            .Select(TypeParameterReach.Written)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        var captures = routed.Where(referenced.Contains);
        if(carried.Count > 0 && grouped.Any(node => StaticHolders.ImplicitCallHolder(node, owner) is not null || PassesOwnSlots(node) || FindsHeldStorage(node, owner)))
        {
            captures = captures.Union<TypeParameter>(carried, ReferenceEqualityComparer.Instance);
        }

        if(inherited.Count > 0 && grouped.Any(PassesOwnSlots))
        {
            captures = captures.Union<TypeParameter>(inherited, ReferenceEqualityComparer.Instance);
        }

        if(grouped.Count > 0)
        {
            captures = captures.Union<TypeParameter>(stored, ReferenceEqualityComparer.Instance);
        }

        return [.. captures.SelectMany(slot => copied && IsContested(slot) ? [slot, slot.Settled] : new[] { slot })];
    }

    private static bool PassesOwnSlots(object node)
    {
        var method = node switch
        {
            InvocationExpression { Receiver: MethodReferenceExpression } call => call.Method,
            FunctionReferenceExpression { Receiver: null } reference => reference.Method,
            _ => null,
        };

        return method is { Modifiers.IsStatic: true, DeclaringType: StructType declaring } && SlotRoutes.Carried(declaring).Count > 0;
    }

    private static bool FindsHeldStorage(object node, StructType owner)
    {
        return node switch
        {
            FieldReferenceExpression { Field: var field } => StaticHolders.IsHeld(field, owner),
            PropertyReferenceExpression { Property: var property } => StaticHolders.IsHeld(property, owner),
            _ => false,
        };
    }

    private static IMistType? OwnClosing(object node, StructType owner)
    {
        var (method, receiver, selected) = node switch
        {
            InvocationExpression call => (call.Method, Operands.ReceiverOf(call), call.DefaultClosing),
            FunctionReferenceExpression group => (group.Method, group.Receiver, group.DefaultClosing),
            _ => (null, null, null),
        };

        return method is not null && QualifiedCall.OnSelf(receiver) && AbstractDispatch.Dispatched(method)
            && AbstractDispatch.Answer(method, owner, receiver) is null ? AbstractDispatch.Closing(method, receiver: null, owner, selected) : null;
    }

    private static bool IsSupplied(TypeParameter slot)
    {
        return Finds(slot, out var source) && source is not null;
    }

    public static bool IsOutOfReach(IMistType nested)
    {
        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            if(reach.calls)
            {
                return false;
            }

            if(reach.left.Contains(nested))
            {
                return true;
            }
        }

        return SlotRoutes.ValueRouted(nested).Any(slot => Finds(slot, out var source) && source is null);
    }

    public static IDisposable OfCaller()
    {
        return new SlotReach(new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance), every: false, "a call") { calls = true };
    }

    /// <summary>
    /// A bare nested type passed to a copy reads the same slot as one the copy's own body names, and only the
    /// parameter it was passed through tells them apart, so this takes the type as written, before it is closed.
    /// </summary>
    public static IDisposable? OfPassed(IMistType written)
    {
        var types = new List<IMistType>();
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);
        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            foreach(var parameter in reach.passed.Count > 0 ? TypeParameterReach.Collect(written) : [])
            {
                var (nested, handed) = reach.passed.GetValueOrDefault(parameter);
                types.AddRange(handed is null ? nested ?? [] : []);
                foreach(var (slot, source) in handed ?? [])
                {
                    _ = sources.TryAdd(slot, source);
                }
            }
        }

        if(types.Count == 0 && sources.Count == 0)
        {
            return null;
        }

        var leaving = new SlotReach(sources, every: false, "a type passed to a copy");
        leaving.left.UnionWith(types);
        return leaving;
    }

    public static IDisposable? OfTested(IMistType written)
    {
        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            var slots = reach.foreign.Count == 0 ? []
                : TypeParameterReach.Collect(written).SelectMany(parameter => reach.foreign.GetValueOrDefault(parameter) ?? []).ToHashSet(ReferenceEqualityComparer.Instance);
            if(slots.Count > 0)
            {
                return new SlotReach(slots.ToDictionary(slot => (TypeParameter)slot!, string? (_) => null, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance), every: false, reach.site);
            }
        }

        return null;
    }

    public static IDisposable? OfKey(IEnumerable<TypeParameter> witnesses)
    {
        if(!ClosingWitnesses.AnyPassedToCopies || IsKey)
        {
            return null;
        }

        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);
        foreach(var witness in witnesses)
        {
            sources[TypeParameterReach.Written(witness)] = $"{Read(witness)}.Key";
        }

        return new SlotReach(sources, every: false, "a witness's key") { keys = true };
    }

    public static bool IsKey
    {
        get
        {
            for(var reach = current; reach is not null; reach = reach.enclosing)
            {
                if(reach.keys)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public static bool LeftOutside(SlotCapture capture)
    {
        return Copy(capture) is not null;
    }

    public static string RefuseCapture(SlotCapture capture)
    {
        var copy = Copy(capture)!;
        return RefuseCapture(copy.outside[capture], copy.site);
    }

    public static string RefuseCapture(TypeParameter slot, string site)
    {
        EmissionDiagnostics.Refuse(
            BackendDiagnostics.ValueRoutedSlotOutOfReach, new NameValue(slot.Name), new NameValue(Owner(slot)), new EnumValue(site));
        return "default";
    }

    public static IEnumerable<(TypeParameter Slot, SlotCapture Capture)> Captured(IMistType type)
    {
        return SlotSensitivity.Constructed(type)
            .SelectMany(closing => ((closing.Definition as IHasTypeParameters)?.TypeParametersList ?? []).Zip(closing.TypeArguments))
            .Where(fill => fill.Second is CapturedValue).Select(fill => (fill.First, ((CapturedValue)fill.Second).Capture));
    }

    private static SlotReach? Copy(SlotCapture capture)
    {
        var reach = current;
        while(reach is not null && !reach.outside.ContainsKey(capture))
        {
            reach = reach.enclosing;
        }

        return reach;
    }

    private static bool Finds(TypeParameter slot, out string? source)
    {
        slot = TypeParameterReach.Written(slot);

        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            if(reach.sources.TryGetValue(slot, out source))
            {
                return true;
            }
        }

        source = null;
        return false;
    }

    public static IDisposable? OfStructWitness(IMistType closed, IMistType? enclosing, out string? held)
    {
        return OfStructLambda(TypeParameterReach.Collect(closed).Where(ClosingWitnesses.IsWitnessed).Concat(ClosingWitnesses.LentTo(closed)).Concat(SlotSensitivity.Captured(closed)), enclosing, out held);
    }

    public static string? Held(IMistType built, IMistType? enclosing, Func<string?> lambda)
    {
        using var holding = OfStructLambda(SlotSensitivity.Reached(built).Where(slot => SlotRoutes.IsValueRouted(slot) || ClosingWitnesses.IsWitnessed(slot)).Concat(ClosingWitnesses.LentTo(built)), enclosing, out var held);
        var written = lambda();
        return holding is not null && written is not null && holding.sources.Values.Any(name => written.Contains(name!, StringComparison.Ordinal))
            ? $"{held}{written} }}" : written;
    }

    private static SlotReach? OfStructLambda(IEnumerable<TypeParameter> slots, IMistType? enclosing, out string? held)
    {
        var read = slots.Select(TypeParameterReach.Written).Distinct<TypeParameter>(ReferenceEqualityComparer.Instance)
            .Where(parameter => parameter.DeclaringMethod is null
                && (enclosing is StructType || parameter.DeclaringType is StructType) && Read(parameter) == Unsourced(parameter)).ToList();
        if(read.Count == 0)
        {
            held = null;
            return null;
        }

        var names = read.ConvertAll(parameter => $"{SlotRoutes.Hidden(parameter)}ǀheld");
        held = read.Count == 1
            ? $"{Read(read[0])} switch {{ var {names[0]} => "
            : $"({string.Join(", ", read.Select(Read))}) switch {{ var ({string.Join(", ", names)}) => ";
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);
        for(var i = 0; i < read.Count; i++)
        {
            sources[read[i]] = names[i];
        }

        return new SlotReach(sources, every: false, "a lambda in a struct");
    }

    internal static IEnumerable<object> StructClosureNodes(object body, bool includeFunctionReferences = false)
    {
        return BodyWalker.DescendantsAndSelf(body, false,
                (node, nested) => nested || node is LocalFunctionStatement or LambdaExpression or AsyncBlockExpression or AsyncExpression { IsLift: true }
                    || (includeFunctionReferences && node is FunctionReferenceExpression))
            .Where(entry => entry.State)
            .Select(entry => entry.Node);
    }

    public static IDisposable? OfStructClosures(IReadOnlyList<TypeParameter> slots, CSharpWriter writer)
    {
        if(slots.Count == 0)
        {
            return null;
        }

        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);
        var names = new HashSet<string>(StringComparer.Ordinal);

        // A slot's value is fixed for the life of the struct, so C# closures can capture it independently of the receiver.
        foreach(var slot in slots)
        {
            var hidden = SlotRoutes.Hidden(slot);
            var local = $"{hidden}ǀcaptured";
            for(var suffix = 2; !names.Add(local); suffix++)
            {
                local = $"{hidden}ǀcaptured{suffix}";
            }

            var value = Read(slot, $"{(ReceiverSpelling.Carries ? ReceiverSpelling.This : "this")}.{hidden}");
            writer.WriteLine($"var {local} = {value};");
            sources.Add(slot, local);
        }

        return new SlotReach(sources, every: false, "a struct member's closure");
    }

    public static IDisposable? OfOperator(Method op)
    {
        var routed = SlotRoutes.Carried(op.DeclaringType);
        var factories = OperatorMethods.OperandFactories(op);
        var defaults = OperatorMethods.OperandDefaults(op);

        if(routed.Count == 0 && factories.Count == 0 && defaults.Count == 0)
        {
            return null;
        }

        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);

        foreach(var slot in routed)
        {
            sources[slot] = BodyEmitter.OperandRead(op, slot);
        }

        var site = op switch
        {
            CastOperator cast => $"the conversion from '{TypeDisplay.Mist(cast.SourceParameter.Type)}', whose operand does not carry it",
            Operator user => $"'operator {user.Symbol}', whose operands do not carry it",
            _ => $"'{op.Name}', whose operands do not carry it",
        };

        return new SlotReach(sources, every: false, site, factories, defaults);
    }

    public static IDisposable? OfConverted(StructType derived, string operand)
    {
        var sources = ClosingWitnesses.Stored(derived).ToDictionary(slot => slot, string? (slot) => $"{operand}.{SlotRoutes.Hidden(slot)}", (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var defaults = DefaultWitnesses.Stored(derived).Select(parameter => ((IMistType)parameter, $"{operand}.{DefaultConstraintWitness.Name(parameter)}")).ToList();
        var factories = ConstructorWitnesses.Stored(derived).Select(factory => (factory, $"{operand}.{ConstructorWitnesses.Name(factory)}")).ToList();
        return sources.Count == 0 && defaults.Count == 0 && factories.Count == 0 ? null
            : new SlotReach(sources, every: false, "the conversion to an absorbed struct", factories, defaults);
    }

    public static IDisposable OfAttributeArgument()
    {
        return new SlotReach(new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance), every: true, "an attribute argument, which is a constant");
    }

    public static IDisposable? OfInherited(IReadOnlyList<InheritedSlot> inherited)
    {
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);

        foreach(var slot in inherited.Where(slot => !slot.Contested && slot.Name != SlotRoutes.Hidden(slot.Slot)))
        {
            sources[slot.Slot] = slot.Name;
        }

        return OfInherited(sources, inherited, "the struct absorbing it", absorbs: true);
    }

    public static IDisposable? OfInheritedStatics(IReadOnlyList<InheritedSlot> inherited)
    {
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);

        foreach(var slot in inherited.Where(slot => !slot.Contested))
        {
            _ = sources.TryAdd(slot.Slot, slot.Value);
        }

        return OfInherited(sources, inherited, "the static storage of the struct absorbing it", absorbs: false);
    }

    private static SlotReach? OfInherited(Dictionary<TypeParameter, string?> sources, IReadOnlyList<InheritedSlot> inherited, string site, bool absorbs)
    {
        if(sources.Count == 0 && !inherited.Any(slot => slot.Contested))
        {
            return null;
        }

        var reach = new SlotReach(sources, every: false, site) { absorbs = absorbs };
        reach.contested.UnionWith(inherited.Where(slot => slot.Contested).Select(slot => slot.Slot));
        return reach;
    }

    public static IDisposable? OfAbsorbedStatic(Method method, MemberType absorbing)
    {
        if(absorbing is not StructType || method is not { Modifiers.IsStatic: true, DeclaringType: MemberType declaring } || ReferenceEquals(declaring, absorbing))
        {
            return null;
        }

        var carried = SlotRoutes.Carried(declaring);
        var closing = SlotRoutes.ClosingFrom(absorbing, declaring);
        var (factories, defaults, products) = Restated(declaring, (StructType)absorbing, closing);

        if(carried.Count == 0 && factories.Count == 0 && defaults.Count == 0 && products.Count == 0)
        {
            return null;
        }

        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);

        foreach(var slot in carried)
        {
            sources[slot] = SlotRoutes.Hidden(slot);
        }

        foreach(var slot in carried)
        {
            if(SlotRoutes.Argument(closing, slot) is TypeParameter passed && !sources.ContainsKey(passed))
            {
                sources[passed] = SlotRoutes.Hidden(slot);
            }
        }

        foreach(var own in carried.Count == 0 ? [] : SlotRoutes.Carried(absorbing))
        {
            _ = sources.TryAdd(IsContested(own) ? own.Settled : own, null);
        }

        return new SlotReach(
            sources, every: false,
            $"the static '{MistType.StripArity(method.Name)}' absorbed from '{MistType.StripArity(declaring.Name)}', whose hidden parameters carry only the slots '{MistType.StripArity(declaring.Name)}' is closed with",
            factories, defaults, products);
    }

    private static (IReadOnlyList<(ConstructorFactoryWitness, string)> Factories, IReadOnlyList<(IMistType, string)> Defaults, IReadOnlyList<PassedFactory> Products) Restated(
        MemberType declaring, StructType absorbing, ConstructedType? closing)
    {
        return declaring is StructType ancestor && closing is not null
            ? (ConstructorWitnesses.RestatedSources(absorbing, ancestor, closing), DefaultWitnesses.RestatedSources(ancestor, closing),
                ConstructorWitnesses.RestatedProducts(ancestor, closing))
            : ([], [], []);
    }

    public static IDisposable OfAbsorbingHolder(StructType holder, Method? absorbed = null)
    {
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);

        foreach(var slot in SlotRoutes.Carried(holder))
        {
            sources[slot] = StaticHolders.AbsorbingParameter(slot);
        }

        var (factories, defaults, products) = absorbed?.DeclaringType is MemberType declaring
            ? Restated(declaring, holder, SlotRoutes.ClosingFrom(holder, declaring)) : ([], [], []);

        return new SlotReach(sources, every: false, "the static method of the absorbing struct",
            [.. StaticHolders.AbsorbingFactories(holder).Select(factory => (factory, StaticHolders.AbsorbingFactory(factory))), .. factories], defaults, products);
    }

    public static string? Construction(IMistType product, IReadOnlyList<IMistType> signature)
    {
        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            foreach(var passed in reach.products)
            {
                if(ConversionRelation.IsIdentity(passed.Product, product) && ConstructorWitnesses.Same(passed.Signature, signature))
                {
                    return passed.Source;
                }
            }
        }

        return null;
    }

    public static string? Factory(ConstructorFactoryWitness witness)
    {
        return Factory(witness.Parameter, witness.Index)
            ?? (witness.Parameter is SettledParameter { Written: var written } ? Factory(written, witness.Index) : null);
    }

    private static string? Factory(TypeParameter parameter, int index)
    {
        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            foreach(var (held, source) in reach.factories)
            {
                if(ReferenceEquals(held.Parameter, parameter) && held.Index == index)
                {
                    return source;
                }
            }
        }

        return null;
    }

    public static string? Default(IMistType type)
    {
        return Passed(type) ?? (type is SettledParameter { Written: var written } ? Passed(written) : null);
    }

    private static string? Passed(IMistType type)
    {
        for(var reach = current; reach is not null; reach = reach.enclosing)
        {
            foreach(var (held, source) in reach.defaults)
            {
                if(ReferenceEquals(held, type) || (held is not TypeParameter && ConversionRelation.IsIdentity(held, type)))
                {
                    return source;
                }
            }
        }

        return null;
    }

    public static IDisposable? OfRestated(Method method, IReadOnlyList<ConstructedType> path, DiagnosticBag diagnostics)
    {
        var routed = SlotRoutes.Carried(method.DeclaringType);

        if(routed.Count == 0)
        {
            return null;
        }

        var closing = TypeSubstitution.ForPath(receiver: null, path, interner: null);
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);

        foreach(var slot in routed)
        {
            sources[slot] = slot.IsDependent
                ? BodyEmitter.SlotValue(closing.Apply(slot, interner: null), diagnostics) ?? EmissionDiagnostics.Fallback("slot value", $"{Owner(slot)}.{slot.Name}", "default")
                : BodyEmitter.Witness(closing.Apply(slot, interner: null), diagnostics, slot: slot);
        }

        return new SlotReach(sources, every: false, $"the restated default '{method.Name}'");
    }

    public static (TypeSubstitution Substitution, IDisposable? Reach) OfSpecialized(ConstructedType instance)
    {
        var own = (instance.Definition as IHasTypeParameters)?.TypeParametersList ?? [];

        return OfSpecialized(
            instance.TypeArguments, own, SlotRoutes.ValueRouted(instance), TypeSubstitution.ForReceiver(instance),
            $"the copy of '{MistType.StripArity(instance.Definition.Name)}' emitted for '{TypeDisplay.Mist(instance)}', which is one C# type for every value of it standing in its type arguments");
    }

    public static (TypeSubstitution Substitution, IDisposable? Reach) OfSpecialized(Method method, IReadOnlyList<IMistType> arguments, Method? answer = null)
    {
        var name = MistType.StripArity(method.Name);

        return OfSpecialized(
            arguments, UnionSpecialization.ParametersOf(method),
            [.. SlotRoutes.ValueRouted(method.DeclaringType), .. SlotRoutes.ValueRouted(UnionSpecialization.ParametersOf(method))],
            UnionSpecialization.Closing(method, arguments),
            $"the copy of '{name}' emitted for '{name}<{string.Join(", ", arguments.Select(TypeDisplay.Mist))}>', which is one C# method for every value of it standing in its type arguments",
            answer?.TypeParametersList);
    }

    private static (TypeSubstitution, IDisposable?) OfSpecialized(
        IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter> own, IReadOnlyList<TypeParameter> bodySlots,
        TypeSubstitution substitution, string site, IReadOnlyList<TypeParameter>? answering = null)
    {
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);
        var renamed = TypeSubstitution.Empty;
        var passed = new List<(TypeParameter Parameter, (List<IMistType> Types, Dictionary<TypeParameter, string?>? Sources) Nested)>();
        var captured = arguments.SelectMany(Captured).ToList();
        var foreign = new List<(TypeParameter Parameter, List<TypeParameter> Slots)>();

        for(var ordinal = 0; ordinal < arguments.Count && ordinal < own.Count; ordinal++)
        {
            var argument = arguments[ordinal];
            if(ReferenceEquals(argument, own[ordinal]))
            {
                continue;
            }

            foreach(var slot in TypeParameterReach.Collect(argument).Where(slot => SlotRoutes.IsValueRouted(slot) && bodySlots.Contains(slot)))
            {
                if(!renamed.Bindings.ContainsKey(slot))
                {
                    var fromArgument = new SpecializedSlot(slot);
                    sources[fromArgument] = BodyEmitter.HandedSlot(own[ordinal], argument, slot);
                    renamed = renamed.With(slot, fromArgument);
                }
            }

            foreach(var slot in SlotSensitivity.Reached(argument).Where(slot => SlotRoutes.IsValueRouted(slot) && !renamed.Bindings.ContainsKey(slot) && !bodySlots.Contains(slot)))
            {
                sources[slot] = BodyEmitter.HandedSlot(own[ordinal], argument, slot) ?? sources.GetValueOrDefault(slot);
            }

            var nested = SlotSensitivity.NestedInRouted(argument).Where(type => SlotRoutes.ValueRouted(type).Any(bodySlots.Contains)).ToList();
            if(nested.Count > 0)
            {
                var handed = nested.SelectMany(SlotRoutes.ValueRouted).Distinct<TypeParameter>(ReferenceEqualityComparer.Instance)
                    .ToDictionary(slot => slot, slot => BodyEmitter.HandedSlot(own[ordinal], argument, slot), (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
                var entry = (nested, handed.ContainsValue(null) ? null : handed);
                passed.Add((own[ordinal], entry));
                if(ordinal < answering?.Count)
                {
                    passed.Add((answering[ordinal], entry));
                }
            }

            var apart = PassedClosings.Foreign(own[ordinal], argument).Where(bodySlots.Contains).ToList();
            if(apart.Count > 0)
            {
                foreign.Add((own[ordinal], apart));
                if(ordinal < answering?.Count)
                {
                    foreign.Add((answering[ordinal], apart));
                }
            }

            var marked = renamed.Apply(argument, interner: null);
            if(!ReferenceEquals(marked, argument))
            {
                substitution = substitution.With(own[ordinal], marked);
            }
        }

        if(sources.Count == 0 && passed.Count == 0 && foreign.Count == 0 && captured.Count == 0)
        {
            return (substitution, null);
        }

        var copy = new SlotReach(sources, every: false, site);
        foreach(var (parameter, nested) in passed)
        {
            copy.passed[parameter] = nested;
        }

        foreach(var (slot, capture) in captured)
        {
            copy.outside[capture] = slot;
        }

        foreach(var (parameter, slots) in foreign)
        {
            copy.foreign[parameter] = slots;
        }

        return (substitution, copy);
    }

    internal static string Owner(TypeParameter slot)
    {
        return slot switch
        {
            { DeclaringMethod: { } method } => MistType.StripArity(method.Name),
            { DeclaringType: { } type } => MistType.StripArity(type.Name),
            { Scope: ExtensionScope { Block: { } block } } => Owner(block),
            _ => slot.Name,
        };
    }

    internal static string Owner(ExtensionBlock block)
    {
        return block.ResolvedReceiverType is { } receiver
            ? $"extension({TypeDisplay.Mist(receiver)} {block.ReceiverParameterName})"
            : $"extension({block.ReceiverParameterName})";
    }
}