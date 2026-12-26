using System.Runtime.CompilerServices;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeNameEmitter
{
    private static readonly ConditionalWeakTable<ConstructedType, object> Plain = [];

    private static string Unspelled => signing ? Emit(UnknownType.Instance) : Dynamic;

    /// <summary>
    /// A creation, a default and a static member need a class to name where every other position takes <c>dynamic</c>. A
    /// closing that holds <c>unknown</c> keeps for its arguments the spelling a generic that is not copied is given for them.
    /// </summary>
    public static string EmitNamed(IMistType type)
    {
        var spelled = Emit(type);
        return Unaliased(Closed(type)) is ConstructedType constructed && (spelled == Dynamic || Erased(constructed)) ? EmitConstructed(constructed, named: true) : spelled;
    }

    private static bool Erased(ConstructedType constructed)
    {
        return SlotBases.Answered(constructed) is { Definition: MemberType definition } && SlotBases.Erases(definition);
    }

    private static string EmitConstructed(ConstructedType constructed, bool named = false)
    {
        using var nominal = new NominalArgumentsScope(constructed.Definition is AbstractType);

        if(SlotLift.Erased(constructed) is { } erased)
        {
            return Emit(erased);
        }

        if(filing && EmitCopyKey(constructed) is { } key)
        {
            return key;
        }

        if(constructed.Enclosing is { } enclosing)
        {
            return EmitNested(constructed, enclosing, named);
        }

        if(ClrProjection.Name(constructed.Definition) is { } projected)
        {
            return $"{projected}<{string.Join(", ", constructed.TypeArguments.Select(Emit))}>";
        }

        if(LengthErasure.Emit(constructed, Emit) is { } lengthIndexed)
        {
            return lengthIndexed;
        }

        if(TaskProjection.Emit(constructed, Emit) is { } task)
        {
            return task;
        }

        if(!((named || asking) && Erased(constructed)) && SlotBases.Answered(constructed) is { } based)
        {
            return SlotBases.Spelled(based);
        }

        if(!IsPlain(constructed) && ((!named && ContainsUnknown(constructed, includeUnknownType: !nominalArguments)) || ReachesUnknownValue(constructed)))
        {
            return filing ? "object" : Unspelled;
        }

        if(constructed.Definition is ConcreteType { IsSupplied: true } intrinsic && ClrSpelling.Spelling(intrinsic) is { } substituted)
        {
            return $"{substituted}<{string.Join(", ", constructed.TypeArguments.Select(Emit))}>";
        }

        if(UnionSpecialization.NameOf(constructed) is { } specializedName)
        {
            return SpellSpecialization(constructed, specializedName, Spelled(constructed, anchorsOnly: true));
        }

        if(UnionSpecialization.SpecializeAll && constructed.Definition is AbstractType contract
            && constructed.TypeArguments.Count > contract.TypeParametersList.Count && UnionSpecialization.Specializes(contract))
        {
            var arity = contract.TypeParametersList.Count;
            var closing = new ConstructedType(contract, [.. constructed.TypeArguments.Take(arity)]);
            if(UnionSpecialization.NameOf(closing) is { } copy)
            {
                var anchors = Spelled(closing, anchorsOnly: true);
                return SpellSpecialization(closing, copy, [.. anchors, .. constructed.TypeArguments.Skip(arity).Select(Emit)]);
            }
        }

        // Asked after UnionSpecialization: a family emitted per instantiation has no per-width specialization to name.
        if(MonomorphReference.Emit(constructed, Emit,
            constructed.Definition is DeclaredType { DeclaringType: DeclaredType owner } ? Qualified(owner) : null) is { } specialized)
        {
            return specialized;
        }

        var baseName = MistType.StripArity(constructed.Definition.Name);
        var args = Spelled(constructed);

        return Qualify(constructed.Definition, baseName, args.Count == 0 ? "" : $"<{string.Join(", ", args)}>");
    }

    public static ConstructedType ErasingViews(ConstructedType closing)
    {
        return new ConstructedType(closing.Definition, [.. closing.TypeArguments.Select(ErasedView)], closing.Enclosing is { } enclosing ? ErasingViews(enclosing) : null, closing.ClrNonVectorArrayRank);
    }

    private static IMistType ErasedView(IMistType type)
    {
        return Unaliased(type) switch
        {
            var plain when !TypeParameterOccurrences.BearsUnknown(plain) => type,
            ConstructedType view when Emit(view) == Dynamic => UnknownType.Instance,
            ConstructedType { Definition: not AbstractType } constructed => ErasingViews(constructed),
            ITupleType tuple => new TupleType([.. tuple.ElementTypes.Select(ErasedView)]),
            FunctionType function => new FunctionType([.. function.ParameterTypes.Select(ErasedView)], ErasedView(function.ReturnType), function.IsPure, function.ClrDelegateType),
            UnionType optional when OptionalUnion.IsOptional(optional) => new UnionType([.. optional.Constituents.Select(ErasedView)]),
            _ => type,
        };
    }

    private static bool IsPlain(IMistType type)
    {
        return type is MemberType || (type is ConstructedType constructed
            && (bool)Plain.GetValue(constructed, closing => closing.TypeArguments.All(IsPlain)));
    }

    /// <summary>
    /// The context key of a view of a generic emitted once per closing, which has no class of its own: any copy of the
    /// generic stands for the generic, beside the arguments the view is closed with.
    /// </summary>
    private static string? EmitCopyKey(ConstructedType view)
    {
        if(!ContainsUnknown(view) || view.Definition is not MemberType definition || !UnionSpecialization.Specializes(definition))
        {
            return view.Enclosing is { } enclosing && EmitCopyKey(enclosing) is not null ? "object" : null;
        }

        var copies = UnionSpecialization.InstancesOf(definition);

        if(copies.Any(copy => UnionSpecialization.InstanceKey(copy) == UnionSpecialization.InstanceKey(view)))
        {
            return null;
        }

        return view.Enclosing is null && copies.FirstOrDefault(copy => !UnknownClosingRelays.Restricted(copy)) is { } standing
            ? $"{TypeNames.Of("MistContext")}.Pure<({string.Join(", ", Spelled(view).Prepend(Emit(standing)))})>"
            : "object";
    }

    /// <summary>
    /// The C# type arguments of a construction: every argument but those of value-routed slots, which
    /// the instance or the call carries instead (<see cref="SlotRoutes"/>).
    /// </summary>
    private static List<string> Spelled(ConstructedType constructed, bool anchorsOnly = false)
    {
        var spelled = new List<string>();
        var whole = TakesWhole(constructed);

        for(var ordinal = 0; ordinal < constructed.TypeArguments.Count; ordinal++)
        {
            if((!anchorsOnly || IsValueRouted(constructed.Definition, ordinal)) && Spelled(constructed, ordinal, whole) is { } argument)
            {
                spelled.Add(argument);
            }
        }

        if(!anchorsOnly)
        {
            spelled.AddRange(Fillers(constructed));
        }

        return spelled;
    }

    internal static bool TakesWhole(ConstructedType constructed)
    {
        var whole = spellingCase || SlotAnchors.Whole(constructed);
        spellingCase = false;
        return whole;
    }

    internal static string? Spelled(ConstructedType constructed, int ordinal, bool whole)
    {
        var argument = constructed.TypeArguments[ordinal];

        if(SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal) is not { } slot)
        {
            return EmitArgument(constructed.Definition, ordinal, argument);
        }

        return SlotRoutes.IsAnchored(slot)
            ? (asking ? UnknownClosings.StandIn(slot, argument) : null) ?? (whole ? SlotAnchors.Canonical(slot) : SlotAnchors.Carrier(slot, argument))
            : null;
    }

    internal static IEnumerable<string> Fillers(ConstructedType constructed)
    {
        return constructed.Definition is MemberType definition && !UnionSpecialization.Specializes(definition)
            ? SlotLift.Fillers(constructed.TypeArguments, definition.TypeParametersList).Select(Emit) : [];
    }

    /// <summary>
    /// A struct whose slots are anchored is a C# type per refinement, and so is a tuple or function type holding one, while
    /// a box or a union carrier holds every refinement of the type as one. Where a value is erased so, each such closing
    /// it holds through tuples and function types is spelled with its slots' whole-domain carriers: a value is re-encoded
    /// to that spelling where it is erased, and a test names it and re-encodes what it binds.
    /// </summary>
    public static bool IsWholeCase(IMistType constituent)
    {
        return HasView(constituent) && Unaliased(Closed(constituent)) is ConstructedType { Definition: MemberType { DeclaringType: null } };
    }

    public static bool HasView(IMistType type)
    {
        return Unaliased(Closed(type)) is ConstructedType { Definition: MemberType definition } closing
            && SlotAnchors.Viewed(definition)
            && (!UnionSpecialization.Specializes(definition) || UnionSpecialization.NameOf(closing) is not null);
    }

    public static bool ErasesDifferently(IMistType type)
    {
        if(!HoldsWholeCase(type))
        {
            return false;
        }

        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        return Emit(type) != EmitErased(type);
    }

    private static bool HoldsWholeCase(IMistType type)
    {
        return Unaliased(Closed(type)) switch
        {
            RefinedType refined => HoldsWholeCase(refined.BaseType),
            ConstructedType => IsWholeCase(type),
            ITupleType tuple => Expand(tuple.ElementTypes).Any(HoldsWholeCase),
            FunctionType function => Expand(function.ParameterTypes).Append(function.ReturnType).Any(HoldsWholeCase),
            _ => false,
        };
    }

    public static string EmitErased(IMistType type)
    {
        using var scope = Erasing();
        return Emit(type);
    }

    public static string EmitOptionalErased(IMistType type)
    {
        using var scope = Erasing();
        return EmitOptional(type);
    }

    public static IDisposable Erasing()
    {
        var outer = erasing;
        erasing = true;
        return new ErasingScope(outer);
    }

    private static string EmitErasedConstructed(ConstructedType constructed)
    {
        spellingCase = IsWholeCase(constructed);
        erasing = false;

        try
        {
            return EmitConstructed(constructed);
        }
        finally
        {
            spellingCase = false;
            erasing = true;
        }
    }

    private static string Unerased(Func<string> spell)
    {
        erasing = false;

        try
        {
            return spell();
        }
        finally
        {
            erasing = true;
        }
    }

    public static string EmitView(ConstructedType closing)
    {
        var enclosing = closing.Enclosing is { } outer ? EmitNamed(outer) : null;

        if(UnionSpecialization.NameOf(closing) is { } specializedName)
        {
            return SpellSpecialization(closing, specializedName, [], enclosing, SlotAnchors.ViewSuffix(closing.Definition));
        }

        if(MonomorphReference.EmitView(closing, Emit,
            enclosing ?? (closing.Definition is MemberType { DeclaringType: MemberType owner } ? Qualified(owner) : null)) is { } specialized)
        {
            return specialized;
        }

        var args = new List<string>();

        for(var ordinal = 0; ordinal < closing.TypeArguments.Count; ordinal++)
        {
            if(!IsValueRouted(closing.Definition, ordinal))
            {
                args.Add(EmitArgument(closing.Definition, ordinal, closing.TypeArguments[ordinal]));
            }
        }

        args.AddRange(Fillers(closing));
        var name = SlotAnchors.ViewName((MemberType)closing.Definition);
        var arguments = args.Count == 0 ? "" : $"<{string.Join(", ", args)}>";
        return enclosing is null ? Qualify(closing.Definition, name, arguments) : $"{enclosing}.{IdentifierSpelling.Of(name)}{arguments}";
    }

    private static bool IsValueRouted(IMistType definition, int ordinal)
    {
        return definition is IHasTypeParameters generic
            && ordinal < generic.TypeParametersList.Count
            && SlotRoutes.IsValueRouted(generic.TypeParametersList[ordinal]);
    }

    private static string Qualify(IMistType definition, string name, string arguments)
    {
        if(definition is MemberType { DeclaringType: MemberType declaring })
        {
            return $"{Qualified(declaring)}.{IdentifierSpelling.Of(name)}{arguments}";
        }

        return definition is DeclaredType declared
            ? TypeNames.Of(declared.NamespaceName, name) + arguments
            : IdentifierSpelling.Of(name) + arguments
            ;
    }

    /// <summary>
    /// An enclosing that spells <c>dynamic</c> has no members to name, so the nested type is
    /// <c>dynamic</c> with it.
    /// </summary>
    private static string EmitNested(ConstructedType nested, ConstructedType enclosing, bool named)
    {
        if(ArrayEnumeration.Emit(nested, Emit) is { } enumerator)
        {
            return enumerator;
        }

        var outer = named ? EmitNamed(enclosing) : Emit(enclosing);

        if(outer == Unspelled)
        {
            return outer;
        }

        if(UnionSpecialization.NameOf(nested) is { } specialized)
        {
            return SpellSpecialization(nested, specialized, Spelled(nested, anchorsOnly: true), outer);
        }

        if(MonomorphReference.Emit(nested, Emit, outer) is { } monomorph)
        {
            return monomorph;
        }

        var segment = IdentifierSpelling.Of(MistType.StripArity(nested.Definition.Name));
        var args = Spelled(nested);

        return args.Count == 0 ? $"{outer}.{segment}" : $"{outer}.{segment}<{string.Join(", ", args)}>";
    }

    private static string SpellSpecialization(
        ConstructedType instance, string name, IReadOnlyList<string> arguments, string? outer = null, string suffix = "")
    {
        arguments = [.. arguments, .. UnionSpecialization.OpenedIn(instance).Select(Emit)];
        var args = arguments.Count == 0 ? "" : $"<{string.Join(", ", arguments)}>";
        if(NestedUnionPlacement.For(instance) is { } placement)
        {
            var container = placement.Construction is { } closing ? Emit(closing) : Qualified(placement.Owner);
            return $"{container}.{placement.Name}{suffix}{args}";
        }

        return outer is null ? Qualify(instance.Definition, name + suffix, args) : $"{outer}.{IdentifierSpelling.Of(name + suffix)}{args}";
    }

    /// <summary>
    /// The one position where a lifted value is spelled as its CARRIER rather than its domain: the
    /// value is what the construction is identified BY, so erasing it would make two fixed buffers of
    /// different lengths one C# type. Array is handled before this and never reaches it.
    /// </summary>
    internal static string EmitArgument(IMistType definition, int ordinal, IMistType argument)
    {
        if(definition is not IHasTypeParameters generic || ordinal >= generic.TypeParametersList.Count)
        {
            return Emit(argument);
        }

        var slot = generic.TypeParametersList[ordinal];
        return DependentCarrierNames.SlotCarrier(slot, argument) is { } carrier
            ? TypeNames.Of("", carrier)
            : (asking ? UnknownClosings.StandIn(slot, argument) : null) ?? Emit(argument);
    }
}