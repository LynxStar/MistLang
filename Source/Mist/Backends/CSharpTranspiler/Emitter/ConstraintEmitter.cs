using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// C# FIXES THE ORDER WITHIN A CLAUSE -- <c>class</c>, <c>struct</c> or <c>unmanaged</c> first, then the types, then
/// <c>new()</c> -- and rejects any other, so the parts are collected into three buckets rather than
/// emitted as they were declared. Mist's own order is free.
/// <para>
/// The substructural and readonly kinds are Mist's alone and govern checks rather than emission, so
/// they contribute nothing here. A PARAMETERIZED <c>new(int)</c> becomes a synthesized interface
/// instead, which is a type constraint and so joins that bucket -- see
/// <see cref="ConstructorConstraintInterfaces"/>.
/// </para>
/// </summary>
internal static class ConstraintEmitter
{
    public static void Emit(IReadOnlyList<TypeParameter> typeParameters, CSharpWriter writer, bool liftSlots = false, bool overriding = false, AbstractType? inheriting = null)
    {
        writer.Indent();

        foreach(var line in Lines(typeParameters, liftSlots, overriding, inheriting: inheriting))
        {
            writer.WriteLine(line);
        }

        writer.Dedent();
    }

    public static List<string> Lines(IReadOnlyList<TypeParameter> typeParameters, bool liftSlots, bool overriding = false, ISet<TypeParameter>? released = null,
        AbstractType? inheriting = null)
    {
        var lines = new List<string>();
        var declaresSlots = typeParameters.Any(parameter => parameter is AssociatedType);
        liftSlots |= declaresSlots;
        var constrained = liftSlots && !declaresSlots
            ? typeParameters.Concat(SlotLift.Synthesized(typeParameters))
            : typeParameters;

        foreach(var parameter in constrained)
        {
            if(SlotRoutes.IsAnchored(parameter) && parameter.Domain is { } anchored && DependentCarrierNames.Witness(anchored) is { } anchor)
            {
                lines.Add($"where {DependentCarrierNames.Parameter(parameter)} : {TypeNames.Of("", anchor)}");
                continue;
            }

            if(SlotRoutes.IsValueRouted(parameter))
            {
                continue;
            }

            // An override inherits its constraints and C# refuses any restated but class or struct (CS0460);
            // that a fill promises no more than its slot is NativeSlotFills' to decide.
            var parts = overriding
                ? [.. Parts(parameter, liftSlots).Where(part => part is "class" or "struct")]
                : parameter is TypeSlot slot && inheriting is not null && SlotLift.Sharing(inheriting, slot).ToList() is [_, ..] shared
                    ? SharedParts(shared, liftSlots)
                    : parameter is AssociatedType associated && SlotLift.AtEachClosing(associated) is { Count: > 1 } closings
                        ? Joined(closings.SelectMany(closing => Parts(closing, liftSlots, released)), closings.SelectMany(closing => Types([closing])))
                        : Parts(parameter, liftSlots, released);

            // The witness is what makes a dependent parameter carry a value at all, so it is added
            // here rather than declared in Mist -- there is no Mist constraint that spells it.
            if(!overriding
                && parameter.Domain is { } domain
                && parameter.IsDependent
                && !parameter.IsPack
                && DependentCarrierNames.Witness(domain) is { } witness)
            {
                parts.Add(TypeNames.Of("", witness));
            }

            if(parts.Count > 0)
            {
                lines.Add($"where {DependentCarrierNames.Parameter(parameter)} : {string.Join(", ", parts)}");
            }
        }

        return lines;
    }

    public static IEnumerable<IMistType> Types(IEnumerable<TypeParameter> declared)
    {
        var constraints = declared.SelectMany(parameter => parameter.ConstraintsList).ToList();
        return constraints.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType)
            .Concat(constraints.OfType<ConstructorConstraint>().SelectMany(constraint => constraint.ParameterTypes));
    }

    private static List<string> SharedParts(List<(TypeSlot Slot, TypeSubstitution Closing)> shared, bool liftSlots)
    {
        var parts = new List<string>();

        foreach(var (slot, closing) in shared)
        {
            using var closed = TypeNameEmitter.Substituting(closing);
            parts.AddRange(Parts(slot, liftSlots));
        }

        return shared.Count == 1 ? parts : Joined(parts, shared.SelectMany(each => Types([each.Slot]).Select(type => each.Closing.Apply(type, interner: null))));
    }

    private static List<string> Joined(IEnumerable<string> parts, IEnumerable<IMistType> types)
    {
        // C# takes one class in a clause, and no keyword that class or another keyword already implies.
        var classes = types.Where(type => SlotLift.Definition(type) is ClassType).ToList();
        var bases = classes.Where(type => classes.Exists(other => !ConversionRelation.IsIdentity(other, type) && ConversionRelation.IsWithin(other, type)))
            .Select(TypeNameEmitter.EmitNominal).ToHashSet(StringComparer.Ordinal);
        var named = classes.Select(TypeNameEmitter.EmitNominal).ToHashSet(StringComparer.Ordinal);
        var joined = parts.Distinct(StringComparer.Ordinal).Where(part => !bases.Contains(part)).ToList();
        var isValue = joined.Contains("struct") || joined.Contains("unmanaged");

        return [.. joined.Where(part => part switch
            {
                "class" => named.Count == 0,
                "struct" => !joined.Contains("unmanaged"),
                "new()" => !isValue,
                _ => true,
            })
            .OrderBy(part => part switch
            {
                "class" or "struct" or "unmanaged" => 0,
                "new()" => 3,
                _ => named.Contains(part) ? 1 : 2,
            })];
    }

    public static List<string> Parts(TypeParameter parameter, bool liftSlots, ISet<TypeParameter>? released = null)
    {
        var kinds = new List<string>();
        var types = new List<string>();
        var parameterless = false;
        var stampable = parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable);

        if(stampable)
        {
            kinds.Add(StampRepresentation.IsManaged(parameter) ? "struct" : "unmanaged");
        }

        var declared = (parameter as AssociatedType)?.Slot.ConstraintsList ?? parameter.ConstraintsList;

        foreach(var (constraint, written) in parameter.ConstraintsList.Zip(declared))
        {
            switch(constraint)
            {
                case KeywordConstraint { Kind: TypeParameterConstraintKind.Class }:
                    if(ClassBounds.Holds(parameter))
                    {
                        kinds.Add("class");
                    }

                    break;

                case KeywordConstraint { Kind: TypeParameterConstraintKind.Struct }:
                    if(!stampable)
                    {
                        kinds.Add("struct");
                    }

                    break;

                case TypeConstraint typeConstraint when released is not null && Refused(typeConstraint.ConstraintType, TypeNameEmitter.Closed(typeConstraint.ConstraintType)):
                    _ = released.Add(parameter);
                    types.AddRange(Bounding(typeConstraint.ConstraintType, liftSlots, []));
                    break;

                case TypeConstraint typeConstraint:
                    types.Add(TypeNameEmitter.EmitNominal(
                        liftSlots ? SlotLift.Constraint(typeConstraint.ConstraintType, parameter) : typeConstraint.ConstraintType));
                    break;

                case ConstructorConstraint when ClosingWitnesses.IsFactored(parameter):
                    break;

                case ConstructorConstraint { ParameterTypes.Count: 0 }:
                    parameterless = true;
                    break;

                case ConstructorConstraint constructorConstraint:
                    types.Add(ConstructorConstraintInterfaces.Closed(
                        ((ConstructorConstraint)written).ParameterTypes, constructorConstraint.ParameterTypes, TypeNameEmitter.Emit(parameter)));
                    break;
            }
        }

        var parts = new List<string>(kinds);
        parts.AddRange(types.Distinct(StringComparer.Ordinal));

        if(parameterless && !stampable && !kinds.Contains("struct"))
        {
            parts.Add("new()");
        }

        return parts;
    }

    private static IEnumerable<string> Bounding(IMistType refused, bool liftSlots, HashSet<TypeParameter> seen)
    {
        if(refused is not TypeParameter bound || !seen.Add(bound))
        {
            yield break;
        }

        foreach(var constraint in bound.ConstraintsList.OfType<TypeConstraint>())
        {
            var type = liftSlots ? SlotLift.Constraint(constraint.ConstraintType, bound) : constraint.ConstraintType;
            var bounding = Refused(constraint.ConstraintType, TypeNameEmitter.Closed(constraint.ConstraintType))
                ? Bounding(constraint.ConstraintType, liftSlots, seen)
                : [TypeNameEmitter.EmitNominal(type)];

            foreach(var each in bounding)
            {
                yield return each;
            }
        }
    }

    /// <summary>
    /// A constraint that names the abstract's own type parameter, closed where C# takes no constraint (a struct, a
    /// sealed or intrinsic class, a union or a tuple, see <see cref="AbstractDispatch.Constrains"/>). A restated default
    /// cannot state it, so its copy states what that parameter is itself constrained to instead, which is all else the
    /// body can rely on: the explicit implementation that forwards to the copy inherits the constraint from its slot,
    /// and the body reaches the closed type through <c>object</c>.
    /// </summary>
    public static bool Refused(IMistType declared, IMistType closed)
    {
        return closed.FullyQualifiedName != declared.FullyQualifiedName && !AbstractDispatch.Constrains(closed);
    }
}