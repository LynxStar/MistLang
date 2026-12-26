using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether a value of one type is accepted where another is expected.
/// <para>
/// A false answer means no conversion is KNOWN, not that none exists -- variance and open type
/// parameters are declined. So a caller may use this to PREFER one candidate over
/// another, and none may use it to refuse a program.
/// </para>
/// </summary>
internal static class ConversionRelation
{
    /// <summary>
    /// Source type to every type it widens into. Must agree with what Roslyn does to the emitted code,
    /// and is spelled out rather than derived from widths because the signed and unsigned families do
    /// not form one ordering.
    /// <para>
    /// DO NOT DELETE in favour of the equivalent operators the stdlib declares. <see cref="IsWithin"/>
    /// has to hold without consulting an operator, so a numeric widening must be expressible as
    /// containment.
    /// </para>
    /// </summary>
    private static readonly Dictionary<string, string[]> NumericWidening = BuildNumericWidening();

    private static readonly string[] BaseDelegateNames = ["System.Delegate", "System.MulticastDelegate"];

    private const string ClrRootName = "System.Object";

    public static bool IsImplicit(IMistType from, IMistType to)
    {
        if(TypeIdentity.HasQualification(from) || TypeIdentity.HasQualification(to))
        {
            return IsWithin(Unrefined(from), Unrefined(to));
        }

        return ResultTypes.Of(to)?.Select(from, interner: null) is not null
            || IsWithin(Unrefined(from), Unrefined(to)) || CastOperatorSelection.Implicit(from, to, interner: null).Count > 0;
    }

    /// <summary>
    /// A refinement read as the type it narrows, named or a parameter's `where`. A refined value is
    /// always a value of its base, and a base value reaches a refined target -- whether its predicate
    /// holds is the refinement prover's to discharge, not applicability's to refuse -- so a call is
    /// selected as if the refinement were absent and judged afterwards. <see cref="IsWithin"/> keeps the
    /// refinement, since containment into a narrower set is exactly what it cannot assert.
    /// </summary>
    public static IMistType Unrefined(IMistType type)
    {
        return type switch
        {
            RefinedType refined => Unrefined(refined.BaseType),
            TypeAlias { AliasedType: RefinedType refined } => Unrefined(refined),
            _ => type,
        };
    }

    /// <summary>
    /// Whether every value of <paramref name="from"/> is already a value of <paramref name="to"/>. Not a
    /// weaker <see cref="IsImplicit"/>: an <c>implicit operator</c> may be lossy or a change of units, so
    /// it declares reachability without asserting containment, and cannot rank two candidate types.
    /// </summary>
    public static bool IsWithin(IMistType from, IMistType to)
    {
        return IsWithin(from, to, Copying.Unaided) || Ascends(from, to, Copying.Unaided);
    }

    public static bool IsWithinAsItself(IMistType from, IMistType to)
    {
        return IsWithin(from, to, Copying.None) || Ascends(from, to, Copying.None);
    }

    /// <summary>
    /// Whether a <paramref name="to"/> can hold a <paramref name="from"/> that a type test would find. A
    /// numeric widening makes a new value, so a <c>long</c> never holds an <c>int</c>.
    /// </summary>
    public static bool IsHeldAsItself(IMistType from, IMistType to)
    {
        return IsWithin(from, to, Copying.Never);
    }

    /// <summary>
    /// No type test accepts this containment (newtypes spec Requirement 2.1), even where it takes copies C#
    /// would not make unaided: on to the source's own source, or into an abstract.
    /// </summary>
    public static bool CopiesAClone(IMistType from, IMistType to)
    {
        return IsWithin(from, to, Copying.Chained) && !IsWithinAsItself(from, to);
    }

    private static bool IsWithin(IMistType from, IMistType to, Copying copying)
    {
        from = Structural(from);
        to = Structural(to);

        if(TypeIdentity.HasQualification(from) || TypeIdentity.HasQualification(to))
        {
            return TypeIdentity.Same(from, to)
                || WidensIntoUnion(from, to, copying)
                || WidensElementwise(from, to, copying)
                || DropsPurity(from, to);
        }

        if(ResultTypes.Of(from) is not null && ResultTypes.Of(to) is not null)
        {
            return IsIdentity(from, to);
        }

        if(WidensToUnknown(from, to))
        {
            return true;
        }

        // The one containment an indeterminate type does have: a value typed by a type parameter is a
        // value of that same parameter, so an open `T` argument reaches a `T` parameter of the same
        // declaration. Judged by reference, since two declarations may both name theirs `T`.
        if(from is TypeParameter parameter && (parameter.IsSameParameter(to) || (from is AssociatedType && IsIdentity(from, to))))
        {
            return true;
        }

        if(IsFirstOfSpread(from, to) || IsFirstOfSpread(to, from))
        {
            return true;
        }

        if(IsIndeterminate(from) || IsIndeterminate(to))
        {
            return false;
        }

        return IsIdentity(from, to)
            || (copying != Copying.Never && WidensNumerically(from.FullyQualifiedName, to.FullyQualifiedName))
            || Inherits(from, to)
            || WidensIntoUnion(from, to, copying)
            || WidensElementwise(from, to, copying)
            || WidensToUnknownArguments(from, to)
            || WidensToBaseDelegate(from, to)
            || DropsPurity(from, to)
            || (copying is Copying.Unaided or Copying.Chained && LeavesClone(from, to, copying))
            ;
    }

    /// <summary>
    /// A pure function type is within the same shape without <c>pure</c>, and never the reverse: no
    /// function value carries evidence of purity unless its type states it (purity spec Requirement 16.5).
    /// </summary>
    private static bool DropsPurity(IMistType from, IMistType to)
    {
        return from is IFunctionType { IsPure: true } source
            && to is IFunctionType { IsPure: false } target
            && DelegateShape.SameShape(source, target);
    }

    /// <summary>
    /// Containment per newtypes spec Requirement 2.4. <see cref="Copying.Unaided"/> stops where C# would not
    /// apply the emitted operator: into a union's carrier or the source's own source, a second user-defined
    /// conversion C# will not chain, or into an abstract, which takes no user-defined conversion.
    /// </summary>
    private static bool LeavesClone(IMistType from, IMistType to, Copying copying)
    {
        return (from is ConstructedType instance ? instance.Definition : from) is ConcreteType clone
            && clone.CastOperatorsList.Exists(castOperator => castOperator is { CopiesClone: true, IsImplicit: true })
            && CloneSourceOf(from) is { } source
            && (to is not UnionType || OptionalUnion.IsOptional(to))
            && (copying == Copying.Chained
                ? IsWithin(source, to, Copying.Chained)
                : !IsAbstract(OptionalUnion.InnerType(to) ?? to) && IsWithin(source, to, Copying.None));
    }

    private static bool IsAbstract(IMistType type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) is AbstractType;
    }

    public static IMistType? CloneSourceOf(IMistType type)
    {
        return type switch
        {
            ConcreteType { CloneSourceType: { } source } => source,
            ConstructedType { Definition: ConcreteType { CloneSourceType: { } source } } instance
                => TypeSubstitution.ForReceiver(instance).Apply(source, interner: null),
            _ => null,
        };
    }

    /// <summary>
    /// Every function value IS a delegate once emitted, so the CLR root of the delegate family
    /// contains all of them. Named by its CLR name because Mist has no spelling of its own for it: a
    /// function type is structural and reaches <c>System.Delegate</c> only through what it emits as.
    /// </summary>
    private static bool WidensToBaseDelegate(IMistType from, IMistType to)
    {
        return from is IFunctionType && Array.IndexOf(BaseDelegateNames, to.FullyQualifiedName) >= 0;
    }

    public static IEnumerable<ConversionFunction> DeclaredOn(IMistType type)
    {
        var (declaring, substitution) = type switch
        {
            ConstructedType { Definition: ConcreteType definition } constructed => (definition, TypeSubstitution.ForReceiver(constructed)),
            ConcreteType concrete => (concrete, TypeSubstitution.Empty),
            _ => (null, TypeSubstitution.Empty),
        };

        if(declaring is null)
        {
            yield break;
        }

        foreach(var castOperator in declaring.CastOperatorsList)
        {
            yield return new ConversionFunction(
                castOperator,
                substitution.Apply(castOperator.SourceParameter.Type, interner: null),
                substitution.Apply(castOperator.TargetType, interner: null))
            {
                Closing = substitution,
            };
        }

        if(declaring.BaseType is not { } baseType)
        {
            yield break;
        }

        foreach(var inherited in DeclaredOn(substitution.Apply(baseType, interner: null)))
        {
            yield return inherited;
        }
    }

    /// <summary>
    /// The element at a spread that more types follow keeps the spread as its type. Where the pack holds an element, that
    /// is the pack's first, and a closing whose pack holds none has no first element to convert to or from.
    /// </summary>
    private static bool IsFirstOfSpread(IMistType element, IMistType spread)
    {
        return element is PackElementType { Index: 0, Pack: var pack } && spread is SpreadType { Operand: TypeParameter operand } && ReferenceEquals(pack, operand);
    }

    /// <summary>
    /// Usually compared by name, since interning holds for most pairs but not every
    /// construction path, and with tuple element names dropped at every depth, since they are not part
    /// of a type's identity. One hole survives <see cref="IsIndeterminate"/>: a constructed type
    /// interpolates its arguments' names, so the same lifted value over an int and over a byte compares
    /// equal here.
    /// </summary>
    public static bool IsIdentity(IMistType left, IMistType right)
    {
        left = Structural(left);
        right = Structural(right);

        if(TypeIdentity.HasQualification(left) || TypeIdentity.HasQualification(right))
        {
            return TypeIdentity.Same(left, right);
        }

        if((IsIndeterminate(left) && left is not AssociatedType) || (IsIndeterminate(right) && right is not AssociatedType))
        {
            return false;
        }

        return SameName(left, right);
    }

    private static bool SameName(IMistType left, IMistType right, bool anonymousMember = false)
    {
        left = TypeIdentity.AsItsBodyNamesIt(Structural(left));
        right = TypeIdentity.AsItsBodyNamesIt(Structural(right));

        if(left is AssociatedType || right is AssociatedType)
        {
            return left is AssociatedType source && right is AssociatedType target
                && source.Receiver.IsSameParameter(target.Receiver) && ReferenceEquals(source.Slot, target.Slot)
                && SameNames(source.Arguments, target.Arguments, anonymousMember);
        }

        if(anonymousMember && ReferenceEquals(left, right))
        {
            return true;
        }

        if(left is AnonymousType || right is AnonymousType)
        {
            return left is AnonymousType leftShape && right is AnonymousType rightShape
                && (ReferenceEquals(leftShape, rightShape) || SameAnonymousShape(leftShape, rightShape));
        }

        if(!anonymousMember && (left is DeclaredType leftDeclared && right is DeclaredType rightDeclared
            ? DistinctDeclarations.NamesOneType(leftDeclared, rightDeclared)
            : string.Equals(left.FullyQualifiedName, right.FullyQualifiedName, StringComparison.Ordinal)
                && !DistinctDeclarations.Among(left, right)))
        {
            return true;
        }

        return (left, right) switch
        {
            (ConstructedType leftConstructed, ConstructedType rightConstructed) =>
                SameName(leftConstructed.Definition, rightConstructed.Definition, anonymousMember)
                && SameEnclosing(leftConstructed.Enclosing, rightConstructed.Enclosing, anonymousMember)
                && SameNames(leftConstructed.TypeArguments, rightConstructed.TypeArguments, anonymousMember),
            (ITupleType leftTuple, ITupleType rightTuple) =>
                SameNames(leftTuple.ElementTypes, rightTuple.ElementTypes, anonymousMember),
            (FunctionType leftFunction, FunctionType rightFunction) when anonymousMember =>
                leftFunction.IsPure == rightFunction.IsPure
                && SameName(leftFunction.ReturnType, rightFunction.ReturnType, anonymousMember)
                && SameNames(leftFunction.ParameterTypes, rightFunction.ParameterTypes, anonymousMember),
            (UnionType leftUnion, UnionType rightUnion) when anonymousMember =>
                SameNames(leftUnion.Constituents, rightUnion.Constituents, anonymousMember),
            (LiftedType leftLifted, LiftedType rightLifted) when anonymousMember =>
                leftLifted.Value.Equals(rightLifted.Value) && SameName(leftLifted.Type, rightLifted.Type, anonymousMember),
            (UnknownValueType leftUnknown, UnknownValueType rightUnknown) when anonymousMember =>
                SameName(leftUnknown.Domain, rightUnknown.Domain, anonymousMember),
            _ => false,
        };
    }

    private static bool SameAnonymousShape(AnonymousType left, AnonymousType right)
    {
        return left.Fields.Count == right.Fields.Count && left.Fields.Zip(right.Fields).All(pair =>
            pair.First.Name == pair.Second.Name && SameName(pair.First.Type, pair.Second.Type, anonymousMember: true));
    }

    private static bool SameEnclosing(ConstructedType? left, ConstructedType? right, bool anonymousMember)
    {
        return left is null || right is null
            ? TypeIdentity.IsSelfClosed(left ?? right)
            : SameName(left, right, anonymousMember);
    }

    private static bool SameNames(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, bool anonymousMember)
    {
        return left.Count == right.Count && left.Zip(right).All(pair => SameName(pair.First, pair.Second, anonymousMember));
    }

    /// <summary>
    /// Applied at the ENTRY of both relations rather than as an arm of either, because element names
    /// reach the name this compares by: two declarations of <c>(int x, int y)</c> share one interned
    /// underlying tuple but are separate non-interned decorations, so comparing them as they arrive makes
    /// a tuple unassignable to its own shape.
    /// </summary>
    private static IMistType Structural(IMistType type)
    {
        return type is INamedTupleType named ? named.Underlying : type;
    }

    /// <summary>
    /// Covariance keyed on the TOP TYPE and on nothing else: an argument position may only widen to
    /// <c>unknown</c>, never to another supertype -- general covariance would be unsound without a
    /// declared variance annotation, which Mist has no syntax for.
    /// <para>
    /// A CLASS definition only. A struct generic widened this way would have to box to reach the
    /// <c>dynamic</c> its emission uses, losing the value semantics that made it a struct.
    /// </para>
    /// </summary>
    internal static bool WidensToUnknownArguments(IMistType from, IMistType to)
    {
        if(from is not ConstructedType source
            || to is not ConstructedType target
            || source.Definition is not ClassType
            || ResultTypes.Projection(source) is not null
            || !IsIdentity(source.Definition, target.Definition)
            || source.TypeArguments.Count != target.TypeArguments.Count)
        {
            return false;
        }

        for(var i = 0; i < source.TypeArguments.Count; i++)
        {
            if(target.TypeArguments[i] is not UnknownType
                && !IsIdentity(source.TypeArguments[i], target.TypeArguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool WidensElementwise(IMistType from, IMistType to, Copying copying)
    {
        if(from is not ITupleType fromTuple || to is not ITupleType toTuple)
        {
            return false;
        }

        var targets = toTuple.ElementTypes;
        if(targets is [SpreadType { Operand: TypeParameter { IsPack: true, PackLength: { } length } }]
            && !fromTuple.ElementTypes.Any(element => element is SpreadType))
        {
            if(length != fromTuple.ElementTypes.Count)
            {
                return false;
            }

            targets = PackTupleElements.Positions(targets)!;
        }

        if(fromTuple.ElementTypes.Count != targets.Count)
        {
            return false;
        }

        for(var i = 0; i < fromTuple.ElementTypes.Count; i++)
        {
            if(!IsWithin(fromTuple.ElementTypes[i], targets[i], copying))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Types this relation declines to reason about. <see cref="LiftedType"/> and
    /// <see cref="RefinedType"/> are here because their names are not identities -- a lift is named for
    /// its value alone, a refinement omits its predicate -- and a false identity is a false
    /// applicability. A <see cref="MethodGroupType"/> holds several signatures, so choosing among them
    /// against a target is selection rather than conversion.
    /// </summary>
    private static bool IsIndeterminate(IMistType type)
    {
        return type is TypeParameter
            or ErrorType
            or UnknownType
            or UnknownValueType
            or CapturedValue
            or NotProjectedType
            or LiftedType
            or RefinedType
            or MethodGroupType
            or UnboundLambdaType
            ;
    }

    /// <summary>
    /// Every value is a value of <c>unknown</c>, so containment INTO it holds for anything that is a
    /// value at all. Answered ahead of <see cref="IsIndeterminate"/>, because unknown is itself
    /// indeterminate and the bail would otherwise reject this before it was asked.
    /// <para>
    /// APPLICABILITY IS NOT IDENTITY, which is why <see cref="IsIdentity"/> must keep excluding it.
    /// Unknown admits everything, so it discriminates nothing and cannot rank two candidates; but the
    /// question a parameter asks is whether the argument FITS, and for unknown the answer is always
    /// yes. Excluding it there would refuse <c>Console.WriteLine(7)</c>, the most common call in the
    /// language.
    /// </para>
    /// <para>
    /// The exclusions are the things that are not values: void has one inhabitant and no
    /// representation to widen, an error type would launder a failure into a resolution, and a method
    /// group is a set of signatures awaiting selection rather than something to convert.
    /// </para>
    /// <para>
    /// The projected CLR <c>System.Object</c> contains the same values, every one of which boxes or
    /// already is a reference to it once emitted. It stays a type of its own: neither it nor unknown is
    /// identical to the other, and nothing narrower is reached from it.
    /// </para>
    /// </summary>
    private static bool WidensToUnknown(IMistType from, IMistType to)
    {
        return (to is UnknownType || (to is ClassType && to.FullyQualifiedName == ClrRootName))
            && from is not (ErrorType or MethodGroupType or UnboundLambdaType or NotProjectedType)
            && !OptionalUnion.IsVoid(from)
            ;
    }

    public static bool WidensNumerically(string from, string to)
    {
        return NumericWidening.TryGetValue(from, out var targets)
            && Array.IndexOf(targets, to) >= 0
            ;
    }

    /// <summary>
    /// Containment into a union: a value of a constituent is already a value of the union, and
    /// a union is within another whose constituents cover its own. Each arm recurses through
    /// <see cref="IsWithin"/> so numeric widening and inheritance reach INTO the constituent
    /// test -- a byte is within <c>int | string</c>.
    /// </summary>
    private static bool WidensIntoUnion(IMistType from, IMistType to, Copying copying)
    {
        if(to is not UnionType toUnion)
        {
            return false;
        }

        var held = copying == Copying.Never ? Copying.Never : Copying.None;

        if(from is UnionType fromUnion)
        {
            var constituentCopying = OptionalUnion.IsOptional(toUnion) ? copying : held;

            return fromUnion.Constituents.All(
                constituent => toUnion.Constituents.Any(target => ReferenceEquals(constituent, target) || IsWithin(constituent, target, constituentCopying)));
        }

        return toUnion.Constituents.Any(constituent => IsWithin(from, constituent, held));
    }

    /// <summary>
    /// A with block's conformance counts, though member lookup skips it
    /// (<see cref="ConcreteType.ConformancesList"/>): asserting the type IS an instance of the abstract
    /// is containment, with or without a callable slot.
    /// </summary>
    public static bool Inherits(IMistType from, IMistType to)
    {
        return Inherits(from, to, new HashSet<string>(StringComparer.Ordinal));
    }

    private static bool Inherits(IMistType from, IMistType to, HashSet<string> visited)
    {
        foreach(var baseType in Bases(from))
        {
            if(IsIdentity(baseType, to) || (visited.Add(baseType.FullyQualifiedName) && Inherits(baseType, to, visited)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The upcast to a base closed with a lease qualification, only in the shapes the emitted C# converts:
    /// no carrier is rewrapped as another, and none is entered inside a value that itself enters a union or
    /// an optional. The other elements of a tuple are held to the same shapes, since containment alone admits
    /// some that C# refuses. It is asked beside the private containment and never within it, so an upcast cannot
    /// make a larger conversion hold there. <see cref="IsNarrower"/> counts the upcasts declined here, since
    /// ranking converts no value.
    /// </summary>
    private static bool Ascends(IMistType from, IMistType to, Copying copying)
    {
        from = Structural(from);
        to = Structural(to);

        if(!TypeIdentity.HasQualification(to))
        {
            return false;
        }

        if(from is ITupleType source && to is ITupleType target)
        {
            return source.ElementTypes.Count == target.ElementTypes.Count && source.ElementTypes.Zip(target.ElementTypes).All(pair =>
                Ascends(pair.First, pair.Second, copying)
                || (IsWithin(pair.First, pair.Second, copying) && ConvertsBesideAnUpcast(pair.First, pair.Second, entered: false)));
        }

        if(to is not UnionType union)
        {
            return InheritsQualified(from, to);
        }

        return from is UnionType
            ? AscendsWithoutEntry(from, to)
            : union.Constituents.Count(constituent => AscendsWithoutEntry(from, constituent)) == 1;
    }

    private static bool AscendsWithoutEntry(IMistType from, IMistType to)
    {
        from = Structural(from);
        to = Structural(to);

        if(from is ITupleType source && to is ITupleType target)
        {
            return source.ElementTypes.Count == target.ElementTypes.Count
                && source.ElementTypes.Zip(target.ElementTypes).All(pair => AscendsWithoutEntry(pair.First, pair.Second));
        }

        if(to is UnionType)
        {
            return TypeIdentity.Same(from, to)
                || (OptionalUnion.InnerType(to) is { } inner && AscendsWithoutEntry(OptionalUnion.InnerType(from) ?? from, inner));
        }

        return InheritsQualified(from, to) || IsWithin(from, to, Copying.None);
    }

    private static bool ConvertsBesideAnUpcast(IMistType from, IMistType to, bool entered)
    {
        from = Structural(from);
        to = Structural(to);

        if(from is ITupleType source && to is ITupleType target)
        {
            return source.ElementTypes.Zip(target.ElementTypes).All(pair => ConvertsBesideAnUpcast(pair.First, pair.Second, entered));
        }

        if(to is not UnionType union || TypeIdentity.Same(from, to))
        {
            return true;
        }

        if(from is UnionType && !OptionalUnion.IsOptional(from))
        {
            return false;
        }

        if(OptionalUnion.InnerType(to) is { } present)
        {
            return ConvertsBesideAnUpcast(OptionalUnion.InnerType(from) ?? from, present, entered: true);
        }

        var value = OptionalUnion.InnerType(from) ?? from;
        var claimed = union.Constituents.Where(constituent => TypeIdentity.Same(value, constituent)).ToList();

        if(claimed.Count == 0)
        {
            claimed = [.. union.Constituents.Where(constituent => IsWithin(value, constituent, Copying.None))];
        }

        return claimed is [var constituent]
            && ConvertsBesideAnUpcast(value, constituent, entered: true)
            && ((!entered && from is not UnionType)
                || (value is ClassType && union.Constituents.All(other => other is ClassType or StructType)));
    }

    public static bool IsNarrower(IMistType from, IMistType to)
    {
        if(IsWithin(from, to))
        {
            return true;
        }

        if(!TypeIdentity.HasQualification(from) && !TypeIdentity.HasQualification(to))
        {
            return false;
        }

        from = Structural(from);
        to = Structural(to);

        return WidensToUnknown(from, to)
            || Inherits(from, to)
            || (to is UnionType wider && (from is UnionType union ? union.Constituents : [from]).All(
                constituent => wider.Constituents.Any(target => IsNarrower(constituent, target))))
            || (from is ITupleType source && to is ITupleType target && source.ElementTypes.Count == target.ElementTypes.Count
                && source.ElementTypes.Zip(target.ElementTypes).All(pair => IsNarrower(pair.First, pair.Second)));
    }

    public static bool InheritsQualified(IMistType from, IMistType to)
    {
        return to is ConstructedType target
            && TypeIdentity.HasQualification(to)
            && (!TypeIdentity.HasQualification(from)
                || (from is ConstructedType { Enclosing: null } source && source.TypeArguments.All(argument =>
                    !TypeIdentity.HasQualification(argument) || target.TypeArguments.Any(carried => TypeIdentity.Same(argument, carried)))))
            && Inherits(from, to);
    }

    public static IEnumerable<IMistType> Bases(IMistType type)
    {
        if(EnumClosings.Declared(type)?.AmbientBase?.Invoke() is { } enumBase)
        {
            yield return enumBase;
            yield break;
        }

        var (declaring, substitution) = type switch
        {
            ConstructedType { Definition: MemberType definition } constructed
                => (definition, TypeSubstitution.ForReceiver(constructed)),
            MemberType member => (member, TypeSubstitution.Empty),
            _ => (null, TypeSubstitution.Empty),
        };

        if(declaring is null)
        {
            yield break;
        }

        if(declaring is ConcreteType { BaseType: { } baseType })
        {
            yield return substitution.Apply(baseType, interner: null);
        }

        foreach(var abstractBase in declaring.BaseAbstractTypes.Where(abstractBase => CopyingMembers.Conforms(declaring, abstractBase, substitution)))
        {
            yield return substitution.Apply(abstractBase, interner: null);
        }

        foreach(var conformance in (declaring as ConcreteType)?.ConformancesList ?? [])
        {
            yield return substitution.Apply(conformance.AbstractType, interner: null);
        }
    }

    private static Dictionary<string, string[]> BuildNumericWidening()
    {
        var sbyteT = WellKnownTypes.SByte.FullyQualifiedName;
        var byteT = WellKnownTypes.Byte.FullyQualifiedName;
        var shortT = WellKnownTypes.Int16.FullyQualifiedName;
        var ushortT = WellKnownTypes.UInt16.FullyQualifiedName;
        var intT = WellKnownTypes.Int32.FullyQualifiedName;
        var uintT = WellKnownTypes.UInt32.FullyQualifiedName;
        var longT = WellKnownTypes.Int64.FullyQualifiedName;
        var ulongT = WellKnownTypes.UInt64.FullyQualifiedName;
        var charT = WellKnownTypes.Char.FullyQualifiedName;
        var floatT = WellKnownTypes.Single.FullyQualifiedName;
        var doubleT = WellKnownTypes.Double.FullyQualifiedName;
        var decimalT = WellKnownTypes.Decimal.FullyQualifiedName;

        return new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [sbyteT] = [shortT, intT, longT, floatT, doubleT, decimalT],
            [byteT] = [shortT, ushortT, intT, uintT, longT, ulongT, floatT, doubleT, decimalT],
            [shortT] = [intT, longT, floatT, doubleT, decimalT],
            [ushortT] = [intT, uintT, longT, ulongT, floatT, doubleT, decimalT],
            [intT] = [longT, floatT, doubleT, decimalT],
            [uintT] = [longT, ulongT, floatT, doubleT, decimalT],
            [longT] = [floatT, doubleT, decimalT],
            [ulongT] = [floatT, doubleT, decimalT],
            [charT] = [ushortT, intT, uintT, longT, ulongT, floatT, doubleT, decimalT],
            [floatT] = [doubleT],
        };
    }

    private enum Copying
    {
        Never,
        None,
        Unaided,
        Chained,
    }
}