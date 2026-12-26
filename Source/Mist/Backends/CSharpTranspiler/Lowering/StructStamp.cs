using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The value every element of an array creation or a stack allocation starts from when the element holds a
/// value-routed struct by value, at any depth, or a struct whose hidden fields keep a closing witness: the type's
/// own default where the backend synthesizes one, so a declared default is honoured as definite-assignment
/// Requirement 4.1b asks, and otherwise the struct built from its parts, each part the CLR zero it would have had
/// with the hidden fields filled in. Built once where the storage is made, with the closing written out in full; a
/// witnessed type parameter, whose closing the body cannot write, starts from its witness's stamp. A struct whose own
/// default is the CLR zero is built so only for the factories the registry refuses (<see cref="HeldFactories"/>).
/// </summary>
internal static class StructStamp
{
    [ThreadStatic]
    private static Use? building;

    [ThreadStatic]
    private static bool omits;

    public static string? ForStaticStorage(IMistType type, DiagnosticBag diagnostics)
    {
        var closed = TypeNameEmitter.Closed(type);
        return RefinementClosings.StorageNeedsValue(closed) ? null : Of(type, diagnostics, Use.Static) ?? OfFields(closed)
            ?? StaticEnumFields.Initializer(closed);
    }

    public static string? Of(IMistType element, DiagnosticBag diagnostics)
    {
        return Of(element, diagnostics, Use.Element);
    }

    public static string? OfWitness(IMistType closing, DiagnosticBag diagnostics, out bool omitsDefault)
    {
        var enclosing = omits;
        omits = false;
        var stamp = Of(closing, diagnostics, Use.Witness);
        omitsDefault = omits;
        omits = enclosing;
        return stamp;
    }

    /// <summary>
    /// Whether static storage of the closing, though it holds no value-routed struct, starts from a stamp: the zero would
    /// leave the witness the struct keeps null, and its members read that witness. Its declared defaults stay unread.
    /// </summary>
    public static bool KeepsWitnessInStatics(IMistType closing)
    {
        return HeldByValue(closing) is null && (StampRepresentation.SuppliesWitnessed(closing)
            || StampRepresentation.Holds(closing, held => ClosingWitnesses.Stored(held).Any(ClosingWitnesses.IsLent)));
    }

    public static bool KeepsSlotInStatics(IMistType closing)
    {
        return SlotRoutes.RoutesAny && HeldByValue(closing) is null && !StampRepresentation.KeepsFactory(closing) && HoldsParameter(closing);
    }

    private static bool HoldsParameter(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)) switch
        {
            TypeParameter parameter => ClosingWitnesses.IsWitnessed(parameter) && !ClosingWitnesses.OnlyPlaces(parameter),
            var held when StampRepresentation.IsStructValue(held) && ValueStorage.Describe(held) is { IsComplete: true } layout
                => layout.Fields.Any(field => HoldsParameter(field.Type)) || (layout.BaseType is { } parent && HoldsParameter(parent)),
            _ => false,
        };
    }

    public static string? OfStatics(IMistType closing, DiagnosticBag diagnostics)
    {
        // A closing that holds a closing written with a constant is registered with its whole default, as a static declared at that type starts.
        var zero = Of(closing, diagnostics, KeepsWitnessInStatics(closing) ? Use.Static : Use.Zero);
        return StorageStamping.RegisteredStatic(closing) is { } registered ? $"{registered} is {{ }} __h ? ({TypeNameEmitter.Emit(closing)})__h : {zero}" : zero;
    }

    private static string? Of(IMistType element, DiagnosticBag diagnostics, Use use)
    {
        using var leaving = SlotReach.OfPassed(element);
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));

        if(closed is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter))
        {
            return Witnessed(parameter, use);
        }

        return use == Use.Zero ? Build(closed, diagnostics, use)
            : Needed(closed) ? Build(closed, diagnostics, KeepsZero(closed, use) ? use == Use.Static ? Use.Zero : Use.Held : use)
            : use == Use.Element && HoldsRefused(closed) ? Build(closed, diagnostics, Use.Held)
            : use == Use.Static && ZeroedFactories.AnyApart && Refusing(closed, declaresZero: false).Count > 0 ? Build(closed, diagnostics, Use.Zero) : null;
    }

    private static bool KeepsZero(IMistType type, Use use)
    {
        return ClosingWitnesses.HoldsLengths && HeldByValue(type) is null && (DeclaredZero.Holds(type) ? keeps(ClosingWitnesses.IsPlain)
            : use == Use.Static && ClosingWitnesses.HoldsAbsences && keeps(ClosingWitnesses.OnlyPlaces));

        bool keeps(Func<TypeParameter, bool> uncounted)
        {
            return !HoldsWitnessed(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance), includeFactories: true, uncounted);
        }
    }

    /// <summary>
    /// What a default reads while an element's stamp is built, where a type parameter in it has no default of its own in
    /// C#: a witnessed one its witness's stamp, and any other stampable part <see cref="StorageStamping.Held"/>. Without
    /// one the struct around it would lose the defaults it declares. A witness's stamp also starts static storage, which
    /// Requirement 4.1b does not reach, so it notes such a part instead and the witness declares the default apart.
    /// </summary>
    public static string? Supplied(IMistType type)
    {
        return building is not { } use ? null
            : type is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter) ? $"() => {Witnessed(parameter, Use.Element)}"
            : Stampability.IsStampable(type) && Starts(use) ? $"() => {Part(type, new DiagnosticBag(), Use.Element)}" : null;
    }

    private static bool Starts(Use use)
    {
        omits |= use == Use.Witness;
        return use == Use.Element;
    }

    public static string WithFactories(IMistType element, DiagnosticBag diagnostics)
    {
        return Build(BodyEmitter.Unaliased(TypeNameEmitter.Closed(element)), diagnostics, Use.Registration);
    }

    public static bool Stamps(IMistType element)
    {
        using var leaving = SlotReach.OfPassed(element);
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));

        return (closed is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter)) || Needed(closed) || HoldsRefused(closed);
    }

    public static IReadOnlyList<FactorySupply> Refused(IMistType element)
    {
        return [.. Refusing(element).SelectMany(held => ZeroedFactories.Refused(held))];
    }

    private static List<IMistType> Refusing(IMistType element, bool declaresZero = true)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));
        var holders = new List<IMistType>();

        if(!Needed(closed) && (!declaresZero || DeclaredZero.Holds(closed)))
        {
            _ = StampRepresentation.Holds(closed, held =>
            {
                if(ZeroedFactories.Refused(held, startsStatic: !declaresZero).Any())
                {
                    holders.Add(held);
                }

                return false;
            });
        }

        return holders;
    }

    private static bool HoldsRefused(IMistType type)
    {
        return Refused(type).Count > 0;
    }

    public static IEnumerable<ConstructorInput> FactoryInputs(IMistType element)
    {
        using var leaving = SlotReach.OfPassed(element);
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));
        return Needed(closed) || StorageStamping.Supplies(closed) ? PartFactoryInputs(closed, new HashSet<IMistType>(ReferenceEqualityComparer.Instance)).ToList()
            : [.. Refusing(closed).SelectMany(ConstructorWitnesses.CreationInputs).Select(input => input with { Nested = true })];
    }

    private static IEnumerable<ConstructorInput> PartFactoryInputs(IMistType type, HashSet<IMistType> seen)
    {
        if(!seen.Add(type))
        {
            return [];
        }

        return type switch
        {
            TupleType tuple => tuple.ElementTypes.SelectMany(element => PartFactoryInputs(element, seen)),
            NamedTupleType named => named.ElementTypes.SelectMany(element => PartFactoryInputs(element, seen)),
            _ when DefaultSynthesis.DeclarationWithDefault(type) is not null => ConstructorWitnesses.DefaultInputs(type),
            ConstructedType { Definition: StructType definition } constructed when Needed(type)
                => PartFactoryInputs(definition, TypeSubstitution.ForReceiver(constructed), type, seen),
            StructType definition when Needed(type) => PartFactoryInputs(definition, TypeSubstitution.Empty, type, seen),
            _ => [],
        };
    }

    private static IEnumerable<ConstructorInput> PartFactoryInputs(
        StructType definition, TypeSubstitution closing, IMistType type, HashSet<IMistType> seen)
    {
        return ConstructorWitnesses.CreationInputs(type)
            .Concat(Members(definition, closing).SelectMany(member => PartFactoryInputs(member, seen)));
    }

    private static bool HoldsWitnessed(IMistType type, HashSet<IMistType> seen, bool includeFactories = false, Func<TypeParameter, bool>? uncounted = null)
    {
        if(!seen.Add(type))
        {
            return false;
        }

        return BodyEmitter.Unaliased(type) switch
        {
            TypeParameter parameter => ClosingWitnesses.IsWitnessed(parameter) && counts(parameter),
            ConstructedType { Definition: StructType definition } constructed => ClosingWitnesses.Stored(definition).Any(counts)
                || (includeFactories && ConstructorWitnesses.RequiredBy(constructed).Any(factory => ClosingWitnesses.IsFactored(factory.Parameter) && (uncounted is null || !ClosingWitnesses.ClrBuilds(factory.Parameter))))
                || Members(definition, TypeSubstitution.ForReceiver(constructed)).Any(member => HoldsWitnessed(member, seen, includeFactories, uncounted)),
            StructType definition when includeFactories => ClosingWitnesses.LendsTo(definition) || Members(definition, TypeSubstitution.Empty)
                .Any(member => HoldsWitnessed(member, seen, includeFactories, uncounted)),
            TupleType tuple => tuple.ElementTypes.Any(element => HoldsWitnessed(element, seen, includeFactories, uncounted)),
            NamedTupleType named => named.ElementTypes.Any(element => HoldsWitnessed(element, seen, includeFactories, uncounted)),
            _ => false,
        };

        bool counts(TypeParameter parameter)
        {
            return uncounted?.Invoke(parameter) != true;
        }
    }

    private static IEnumerable<IMistType> Members(StructType definition, TypeSubstitution closing)
    {
        return definition.FieldsList.Where(field => !field.Modifiers.IsStatic).Select(field => closing.Apply(field.Type, interner: null))
            .Concat(definition.PropertiesList.Where(property => property.Modifiers is { IsStatic: false } && property.HasBackingStorage)
                .Select(property => closing.Apply(property.Type, interner: null)));
    }

    public static bool Needed(IMistType type)
    {
        return HeldByValue(type) is not null || HoldsWitnessed(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance), includeFactories: true);
    }

    public static bool HoldsByValue(IMistType written)
    {
        using var leaving = SlotReach.OfPassed(written);
        return HeldByValue(BodyEmitter.Unaliased(TypeNameEmitter.Closed(written))) is not null;
    }

    public static ConstructedType? HeldByValue(IMistType type)
    {
        return HeldByValue(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    public static ConstructedType? ZeroedOutsideRefinement(IMistType type, bool checkedOnReturn = false)
    {
        return HeldByValue(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance), checkedOnReturn ? Checked.OnReturn : Checked.Anchored);
    }

    public static bool ZeroesOutsideRefinement(IMistType type, bool checkedOnReturn = false)
    {
        return ZeroedOutsideRefinement(type, checkedOnReturn) is not null || HoldsWitnessed(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static bool Valid(ConstructedType closing, Checked valid)
    {
        if(valid == Checked.OnReturn && RunTimeClosings.Qualifies(closing))
        {
            return true;
        }

        return valid != Checked.Never && SlotRoutes.ValueRouted(closing.Definition).All(slot => SlotRoutes.IsAnchored(slot)
            && !RunTimeClosings.IsUnnamedRefinement(SlotRoutes.Argument(closing, slot) ?? slot)
            && (SlotRoutes.Argument(closing, slot) is not TypeParameter { IsDependent: true } parameter
                || !SlotRoutes.IsValueRouted(parameter) || SlotRoutes.IsAnchored(parameter)));
    }

    private enum Checked
    {
        Never,
        Anchored,
        OnReturn,
    }

    private enum Use
    {
        Element,
        Witness,
        Static,
        Registration,
        Held,
        Zero,
    }

    private static string Build(IMistType type, DiagnosticBag diagnostics, Use use)
    {
        return type switch
        {
            ITupleType tuple => Tuple(type, [.. TypeNameEmitter.Expand(tuple.ElementTypes).Select(element => Part(element, diagnostics, use))]),
            _ => (use is Use.Held or Use.Zero || (use == Use.Static && KeepsWitnessInStatics(type)) ? null : Default(type, use)) ?? FromParts(type, diagnostics, use),
        };
    }

    /// <summary>
    /// The default of a type closed over a part that has none of its own, such as a range. <see cref="Supplied"/> answers
    /// for a stampable part as it does inside an element's stamp, since the zero it starts from is one of its values.
    /// </summary>
    public static string? DefaultWithParts(IMistType type)
    {
        return Supplying(type, Use.Element);
    }

    private static string? Default(IMistType type, Use use)
    {
        return Supplying(type, use is Use.Element or Use.Witness && (DeclaredStart.Of(type) || ClosingWitnesses.LendsTo(type)) ? use : null)
            ?? (use == Use.Registration ? DefaultWithParts(type) : null);
    }

    private static string? Supplying(IMistType type, Use? supplying)
    {
        var enclosing = building;
        building = supplying;

        try
        {
            return DefaultSynthesis.Expression(type);
        }
        finally
        {
            building = enclosing;
        }
    }

    private static string Tuple(IMistType type, string[] parts)
    {
        var elements = string.Join(", ", parts);
        return parts.Length < 2 ? $"new {TypeNameEmitter.Emit(type)}({elements})" : $"({elements})";
    }

    private static string Part(IMistType member, DiagnosticBag diagnostics, Use use)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(member));

        if(closed is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter))
        {
            return Witnessed(parameter, use);
        }

        return Needed(closed) || (use == Use.Zero && HoldsParameter(closed)) || (use is not (Use.Static or Use.Zero) && closed is ITupleType) || (use == Use.Registration && StampRepresentation.Supplies(closed)) || (use == Use.Held && HoldsRefused(closed))
            ? Build(closed, diagnostics, use)
            : (use == Use.Zero ? null : DefaultSynthesis.StorageZero(closed)) ?? (StorageStamping.IsHeld(closed) && (use == Use.Registration || Starts(use)) ? StorageStamping.Held(closed) : null)
                ?? (use switch { Use.Element or Use.Registration => OfFields(closed), Use.Static => StaticEnumFields.Held(closed), _ => null }) ?? $"default({TypeNameEmitter.Emit(closed)})";
    }

    /// <summary>
    /// The start of a struct that has no default, because it declares a constructor: each field at the default its type
    /// declares. A field initializer belongs to the constructor, so it does not apply.
    /// </summary>
    public static string? OfFields(IMistType type)
    {
        return FieldsDeclare(type) ? Build(type, new DiagnosticBag(), Use.Element) : null;
    }

    private static bool FieldsDeclare(IMistType type)
    {
        if(!StampRepresentation.IsStructValue(type) || DefaultSynthesis.DeclarationWithDefault(type) is not null || !Stampability.IsStampable(type))
        {
            return false;
        }

        var layout = ValueStorage.Describe(type);
        return layout.Fields.Select(field => field.Type).Concat(layout.BaseType is { } parent ? [parent] : [])
            .Any(held => FieldsDeclare(held) || (DefaultSynthesis.StorageZero(held) is not null && !DeclaredZero.Holds(held)));
    }

    private static string Witnessed(TypeParameter parameter, Use use)
    {
        if(use is Use.Static or Use.Zero)
        {
            StorageStamping.ReadsStatic(parameter);
            return $"{SlotReach.Read(parameter)}.StaticStamp()";
        }

        StorageStamping.ReadsUnwitnessed(parameter);
        return $"{SlotReach.Read(parameter)}.Stamp()";
    }

    private static string FromParts(IMistType type, DiagnosticBag diagnostics, Use use)
    {
        if(((type as ConstructedType)?.Definition ?? type) is not StructType definition)
        {
            return EmissionDiagnostics.Fallback("struct stamp", TypeDisplay.Mist(type), "default");
        }

        var flattened = new StructFlattener(diagnostics).Flatten(definition);
        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        var arguments = BodyEmitter.SlotValues(type, diagnostics);
        arguments.AddRange(use is Use.Held or Use.Zero ? HiddenFields(definition, type, use) : DefaultWitnesses.Arguments(DefaultWitnesses.Stored(definition), type) ?? []);
        arguments.AddRange(use is Use.Held or Use.Zero ? [] : ConstructorWitnesses.Arguments(ConstructorWitnesses.RequiredBy(type), type));

        foreach(var member in StructAncestorFactory.MemberTypes(flattened))
        {
            arguments.Add(Part(closing.Apply(member, interner: null), diagnostics, use));
        }

        arguments.Add($"default({StructAncestorFactory.MarkerType})");

        return $"{TypeNameEmitter.Emit(type)}.{StructAncestorFactory.Name(flattened)}({string.Join(", ", arguments)})";
    }

    private static IEnumerable<string> HiddenFields(StructType definition, IMistType type, Use use)
    {
        var refused = ZeroedFactories.Refused(type, startsStatic: use == Use.Zero).ToDictionary(supply => supply.Field, StringComparer.Ordinal);
        return DefaultWitnesses.Stored(definition).Select(DefaultConstraintWitness.Name)
            .Concat(ConstructorWitnesses.Names(ConstructorWitnesses.RequiredBy(type)))
            .Select(field => refused.TryGetValue(field, out var supply) ? HeldFactories.Of(supply) : "null!");
    }

    private static ConstructedType? HeldByValue(IMistType type, HashSet<IMistType> seen, Checked valid = Checked.Never)
    {
        if(!seen.Add(type))
        {
            return null;
        }

        var inner = valid == Checked.OnReturn ? Checked.Anchored : valid;

        return BodyEmitter.Unaliased(type) switch
        {
            ConstructedType { Definition: StructType definition } constructed => SlotRoutes.ValueRouted(definition).Count > 0
                && !Valid(constructed, valid)
                ? constructed
                : HeldByValue(definition, TypeSubstitution.ForReceiver(constructed), seen, inner),
            StructType definition => valid == Checked.Never && SlotSensitivity.ReachesEnclosing(definition) && SlotRoutes.Closing(definition) is { } own
                ? own
                : HeldByValue(definition, TypeSubstitution.Empty, seen, inner),
            TupleType tuple => tuple.ElementTypes.Select(element => HeldByValue(element, seen, inner)).FirstOrDefault(found => found is not null),
            NamedTupleType named => named.ElementTypes.Select(element => HeldByValue(element, seen, inner)).FirstOrDefault(found => found is not null),
            _ => null,
        };
    }

    private static ConstructedType? HeldByValue(StructType definition, TypeSubstitution closing, HashSet<IMistType> seen, Checked valid)
    {
        foreach(var field in definition.FieldsList)
        {
            if(!field.Modifiers.IsStatic && HeldByValue(closing.Apply(field.Type, interner: null), seen, valid) is { } inField)
            {
                return inField;
            }
        }

        foreach(var property in definition.PropertiesList)
        {
            if(property.Modifiers is { IsStatic: false } && property.HasBackingStorage
                && HeldByValue(closing.Apply(property.Type, interner: null), seen, valid) is { } inProperty)
            {
                return inProperty;
            }
        }

        return null;
    }
}