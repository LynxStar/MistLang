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
/// witnessed type parameter, whose closing the body cannot write, starts from its witness's stamp. The element's
/// hidden fields are what make its stamp differ from the CLR zero the storage would otherwise keep. A struct whose only
/// hidden fields are construction factories is built by <see cref="OverZero"/>, which leaves every declared part zero.
/// </summary>
internal static class StructStamp
{
    public static string? ForStaticStorage(IMistType type, DiagnosticBag diagnostics)
    {
        return RefinementClosings.StorageNeedsValue(TypeNameEmitter.Closed(type)) ? null : Of(type, diagnostics);
    }

    public static string? Of(IMistType element, DiagnosticBag diagnostics)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));

        if(closed is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter))
        {
            return $"{SlotReach.Read(parameter)}.Stamp()";
        }

        return Needed(closed) ? Build(closed, diagnostics) : null;
    }

    public static string WithFactories(IMistType element, DiagnosticBag diagnostics)
    {
        return Build(BodyEmitter.Unaliased(TypeNameEmitter.Closed(element)), diagnostics, factories: true);
    }

    public static string? OverZero(IMistType element, DiagnosticBag diagnostics)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));
        return HoldsFactory(closed) ? FromZero(closed, diagnostics) : null;
    }

    public static bool HoldsFactory(IMistType element)
    {
        return HoldsFactory(TypeNameEmitter.Closed(element), new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static bool HoldsFactory(IMistType type, HashSet<IMistType> seen)
    {
        if(!seen.Add(type))
        {
            return false;
        }

        var held = BodyEmitter.Unaliased(type);
        return held switch
        {
            ITupleType tuple => tuple.ElementTypes.Any(element => HoldsFactory(element, seen)),
            StructType or ConstructedType { Definition: StructType } => !UnknownClosings.IsView(held)
                && (ConstructorWitnesses.RequiredBy(held).Count > 0 || Members(held).Any(member => HoldsFactory(member, seen))),
            _ => false,
        };
    }

    public static bool Stamps(IMistType element)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));

        return (closed is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter)) || Needed(closed);
    }

    public static IEnumerable<ConstructorFactoryWitness> FactoryReads(IMistType element)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));
        return Needed(closed) || FilledOverZero(closed) ? PartFactoryReads(closed, new HashSet<IMistType>(ReferenceEqualityComparer.Instance)) : [];
    }

    public static IEnumerable<TypeParameter> DefaultReads(IMistType element)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(element));
        return FilledOverZero(closed) ? PartDefaultReads(closed, new HashSet<IMistType>(ReferenceEqualityComparer.Instance)) : [];
    }

    private static bool FilledOverZero(IMistType closed)
    {
        return HoldsFactory(closed) && DeclaredZero.Holds(closed);
    }

    private static IEnumerable<TypeParameter> PartDefaultReads(IMistType type, HashSet<IMistType> seen)
    {
        if(!seen.Add(type))
        {
            return [];
        }

        var held = BodyEmitter.Unaliased(type);
        return held switch
        {
            ITupleType tuple => tuple.ElementTypes.SelectMany(element => PartDefaultReads(element, seen)),
            StructType or ConstructedType { Definition: StructType } when Defaultability.DeclarationOf(held) is { } declaration
                => DefaultWitnesses.InputParameters(held, DefaultWitnesses.Of(declaration))
                    .Concat(ConstructorWitnesses.DefaultsForCreation(held))
                    .Concat(Members(held).SelectMany(member => PartDefaultReads(member, seen))),
            _ => [],
        };
    }

    private static IEnumerable<ConstructorFactoryWitness> PartFactoryReads(IMistType type, HashSet<IMistType> seen)
    {
        if(!seen.Add(type))
        {
            return [];
        }

        return type switch
        {
            TupleType tuple => tuple.ElementTypes.SelectMany(element => PartFactoryReads(element, seen)),
            NamedTupleType named => named.ElementTypes.SelectMany(element => PartFactoryReads(element, seen)),
            _ when DefaultSynthesis.DeclarationWithDefault(type) is not null => ConstructorWitnesses.ReadsForDefault(type),
            ConstructedType { Definition: StructType definition } constructed when Needed(type) || HoldsFactory(type)
                => PartFactoryReads(definition, TypeSubstitution.ForReceiver(constructed), type, seen),
            StructType definition when Needed(type) || HoldsFactory(type) => PartFactoryReads(definition, TypeSubstitution.Empty, type, seen),
            _ => [],
        };
    }

    private static IEnumerable<ConstructorFactoryWitness> PartFactoryReads(
        StructType definition, TypeSubstitution closing, IMistType type, HashSet<IMistType> seen)
    {
        return ConstructorWitnesses.ReadsForCreation(type)
            .Concat(Members(definition, closing).SelectMany(member => PartFactoryReads(member, seen)));
    }

    private static bool HoldsWitnessed(IMistType type, HashSet<IMistType> seen)
    {
        if(!seen.Add(type))
        {
            return false;
        }

        return BodyEmitter.Unaliased(type) switch
        {
            TypeParameter parameter => ClosingWitnesses.IsWitnessed(parameter),
            ConstructedType { Definition: StructType definition } constructed => ClosingWitnesses.Stored(definition).Count > 0
                || ConstructorWitnesses.RequiredBy(constructed).Any(factory => ClosingWitnesses.IsFactored(factory.Parameter))
                || Members(definition, TypeSubstitution.ForReceiver(constructed)).Any(member => HoldsWitnessed(member, seen)),
            StructType definition => Members(definition, TypeSubstitution.Empty).Any(member => HoldsWitnessed(member, seen)),
            TupleType tuple => tuple.ElementTypes.Any(element => HoldsWitnessed(element, seen)),
            NamedTupleType named => named.ElementTypes.Any(element => HoldsWitnessed(element, seen)),
            _ => false,
        };
    }

    private static IEnumerable<IMistType> Members(IMistType type)
    {
        return ((type as ConstructedType)?.Definition ?? type) is StructType definition
            ? Members(definition, TypeSubstitution.ForReceiver(type as ConstructedType))
            : [];
    }

    private static IEnumerable<IMistType> Members(StructType definition, TypeSubstitution closing)
    {
        var named = new HashSet<string>(StringComparer.Ordinal);
        var levels = StructFlattener.CollectAncestors(definition).Reverse()
            .Select(ancestor => (Struct: ancestor.Definition, Closing: closing.ThroughPath(ancestor.Path, interner: null)))
            .Prepend((Struct: definition, Closing: closing));

        foreach(var (level, reached) in levels)
        {
            foreach(var field in level.FieldsList.Where(field => !field.Modifiers.IsStatic))
            {
                yield return reached.Apply(field.Type, interner: null);
            }

            foreach(var property in level.PropertiesList)
            {
                if(named.Add(property.Name) && property.Modifiers is { IsStatic: false } && property.HasBackingStorage)
                {
                    yield return reached.Apply(property.Type, interner: null);
                }
            }
        }
    }

    public static bool Needed(IMistType type)
    {
        return HeldByValue(type) is not null || HoldsWitnessed(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    public static ConstructedType? HeldByValue(IMistType type)
    {
        return HeldByValue(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    public static ConstructedType? ZeroedOutsideRefinement(IMistType type, bool checkedOnReturn = false)
    {
        return HeldByValue(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance), checkedOnReturn ? Checked.OnReturn : Checked.Anchored)
            ?? DescribedByWitness(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static ConstructedType? DescribedByWitness(IMistType type, HashSet<IMistType> seen)
    {
        if(!seen.Add(type))
        {
            return null;
        }

        return BodyEmitter.Unaliased(type) switch
        {
            ConstructedType { Definition: StructType definition } constructed => ClosingWitnesses.Stored(definition)
                .SelectMany(parameter => SlotSensitivity.RoutedClosings(BodyEmitter.WitnessArgument(constructed, parameter))).FirstOrDefault()
                ?? DescribedByWitness(Members(definition, TypeSubstitution.ForReceiver(constructed)), seen),
            StructType definition => DescribedByWitness(Members(definition, TypeSubstitution.Empty), seen),
            TupleType tuple => DescribedByWitness(tuple.ElementTypes, seen),
            NamedTupleType named => DescribedByWitness(named.ElementTypes, seen),
            _ => null,
        };
    }

    private static ConstructedType? DescribedByWitness(IEnumerable<IMistType> parts, HashSet<IMistType> seen)
    {
        return parts.Select(part => DescribedByWitness(part, seen)).FirstOrDefault(found => found is not null);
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

    private static string Build(IMistType type, DiagnosticBag diagnostics, bool factories = false)
    {
        return type switch
        {
            TupleType tuple => $"({string.Join(", ", tuple.ElementTypes.Select(element => Part(element, diagnostics, factories)))})",
            NamedTupleType named => $"({string.Join(", ", named.ElementTypes.Select(element => Part(element, diagnostics, factories)))})",
            _ => DefaultSynthesis.Expression(type) ?? FromParts(type, diagnostics, member => Part(member, diagnostics, factories)),
        };
    }

    private static string Part(IMistType member, DiagnosticBag diagnostics, bool factories)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(member));

        if(closed is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter))
        {
            return $"{SlotReach.Read(parameter)}.Stamp()";
        }

        return Needed(closed) || (factories && StampRepresentation.KeepsFactory(closed))
            ? Build(closed, diagnostics, factories)
            : DefaultSynthesis.StorageZero(closed) ?? $"default({TypeNameEmitter.Emit(closed)})";
    }

    private static string FromZero(IMistType type, DiagnosticBag diagnostics)
    {
        return type is ITupleType tuple
            ? $"({string.Join(", ", tuple.ElementTypes.Select(element => ZeroPart(element, diagnostics)))})"
            : FromParts(type, diagnostics, member => ZeroPart(member, diagnostics));
    }

    private static string ZeroPart(IMistType member, DiagnosticBag diagnostics)
    {
        return OverZero(member, diagnostics) ?? $"default({TypeNameEmitter.Emit(TypeNameEmitter.Closed(member))})";
    }

    private static string FromParts(IMistType type, DiagnosticBag diagnostics, Func<IMistType, string> part)
    {
        if(((type as ConstructedType)?.Definition ?? type) is not StructType definition)
        {
            return EmissionDiagnostics.Fallback("struct stamp", TypeDisplay.Mist(type), "default");
        }

        var flattened = new StructFlattener(diagnostics).Flatten(definition);
        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        var arguments = BodyEmitter.SlotValues(type, diagnostics);
        arguments.AddRange(DefaultWitnesses.Arguments(DefaultWitnesses.Stored(definition), type) ?? []);
        arguments.AddRange(ConstructorWitnesses.Arguments(ConstructorWitnesses.RequiredBy(type), type));

        foreach(var member in StructAncestorFactory.MemberTypes(flattened))
        {
            arguments.Add(part(closing.Apply(member, interner: null)));
        }

        arguments.Add($"default({StructAncestorFactory.MarkerType})");

        return $"{TypeNameEmitter.Emit(type)}.{StructAncestorFactory.Name(flattened)}({string.Join(", ", arguments)})";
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
                : HeldByValue(Members(definition, TypeSubstitution.ForReceiver(constructed)), seen, inner),
            StructType definition => HeldByValue(Members(definition, TypeSubstitution.Empty), seen, inner),
            TupleType tuple => HeldByValue(tuple.ElementTypes, seen, inner),
            NamedTupleType named => HeldByValue(named.ElementTypes, seen, inner),
            _ => null,
        };
    }

    private static ConstructedType? HeldByValue(IEnumerable<IMistType> parts, HashSet<IMistType> seen, Checked valid)
    {
        return parts.Select(part => HeldByValue(part, seen, valid)).FirstOrDefault(found => found is not null);
    }
}