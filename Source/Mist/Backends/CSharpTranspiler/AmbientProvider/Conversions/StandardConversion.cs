using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

/// <summary>
/// Whether C# itself converts one emitted type to another, which is how it ranks the targets of several declared
/// conversions. <see cref="ConversionRelation"/> cannot answer for it: that relation declines the variance of arrays
/// and delegates, and it takes a derived struct for its base, where the two are emitted as unrelated structs.
/// </summary>
internal static class StandardConversion
{
    public static bool Exists(IMistType from, IMistType to, TypeInterner? interner)
    {
        return Check(from, to, interner).IsProven;
    }

    public static ConversionEvidence Check(IMistType from, IMistType to, TypeInterner? interner, bool elementsMayCallOperators = true)
    {
        if(EmittedType.IsSame(from, to, interner))
        {
            return ConversionEvidence.Proven(ConversionReason.Identity);
        }

        from = EmittedType.Stored(from, interner);
        to = EmittedType.Stored(to, interner);

        if(EmittedType.NullableValue(to) is { } slot)
        {
            return IsValue(from)
                ? Check(EmittedType.NullableValue(from) ?? from, slot, interner, elementsMayCallOperators)
                : ConversionEvidence.Impossible(ConversionReason.Nullable);
        }

        if(EmittedType.Elements(from) is { } fromElements && EmittedType.Elements(to) is { } toElements)
        {
            return fromElements.Count == toElements.Count
                ? ConversionEvidence.Weakest(fromElements.Zip(toElements, element))
                : ConversionEvidence.Impossible(ConversionReason.Parts);
        }

        if(IsValue(to))
        {
            return WidensNumerically(from.FullyQualifiedName, to.FullyQualifiedName)
                ? ConversionEvidence.Proven(ConversionReason.Numeric)
                : ConversionEvidence.Impossible(ConversionReason.Numeric);
        }

        if(EmittedType.IsRoot(to) || (IsValue(from) && to.FullyQualifiedName == "System.ValueType"))
        {
            return ConversionEvidence.Proven(IsValue(from) ? ConversionReason.Boxing : ConversionReason.Reference);
        }

        if(LiteralBinder.ArrayElementType(from) is null && ConversionRelation.WidensToUnknownArguments(from, to))
        {
            return ConversionEvidence.Proven(ConversionReason.UnknownTypeRequirement8);
        }

        return EmittedType.IsDynamic(to)
            ? ConversionEvidence.Possible(ConversionReason.Dynamic)
            : Reference(from, to, interner);

        ConversionEvidence element(IMistType source, IMistType target)
        {
            var standard = Check(source, target, interner, elementsMayCallOperators);
            return standard.IsImpossible && elementsMayCallOperators && CallsAnOperator(source, target, interner)
                ? ConversionEvidence.Possible(ConversionReason.Operator)
                : standard;
        }
    }

    private static bool CallsAnOperator(IMistType from, IMistType to, TypeInterner? interner)
    {
        from = EmittedType.Stored(from, interner);
        to = EmittedType.Stored(to, interner);

        if(EmittedType.NullableValue(to) is { } slot)
        {
            (from, to) = (EmittedType.NullableValue(from) ?? from, slot);
        }

        return (IsStruct(from) && IsStruct(to) && ConversionRelation.Inherits(from, to))
            || (to is UnionType && ConversionRelation.IsWithin(from, to))
            || (EnumClosings.Underlying(from) is { } underlying && !EmittedType.IsForeign(from) && converts(underlying, to))
            || ConversionRelation.DeclaredOn(from).Concat(ConversionRelation.DeclaredOn(to)).Any(function =>
                function.Operator.IsImplicit && converts(from, function.Parameter) && converts(function.Result, to));

        bool converts(IMistType source, IMistType target)
        {
            return Check(source, target, interner, elementsMayCallOperators: false).IsProven;
        }
    }

    private static ConversionEvidence Reference(IMistType from, IMistType to, TypeInterner? interner)
    {
        if(LiteralBinder.ArrayElementType(from) is { } element)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Variance, ElementSlot(to) is { } target
                ? ConvertsReference(element, target, interner)
                : EmittedType.Definition(to) is AbstractType || to.FullyQualifiedName == "System.Array");
        }

        if(DelegateShape.Of(from) is { } source && DelegateShape.Of(to) is { } shape)
        {
            return IsSameDelegate(from, to)
                ? EmittedConversion.DelegateVariance(source, shape, (given, taken) => ConvertsReference(given, taken, interner))
                : ConversionEvidence.Impossible(ConversionReason.Variance);
        }

        if(TaskResult.Of(to) is { } result && OptionalUnion.IsVoid(result))
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Reference, TaskResult.IsTask(from) && !IsValue(from) && !IsValue(to));
        }

        var wider = Wider(from);
        if(wider.Exists(type => EmittedType.IsSame(type, to, interner))
            || (from is IFunctionType && ConversionRelation.IsWithinAsItself(from, to)))
        {
            return ConversionEvidence.Proven(ConversionReason.Reference);
        }

        return EmittedType.IsForeign(to) && EmittedType.Definition(to) is AbstractType
            ? ConversionEvidence.PossibleIf(ConversionReason.ForeignType, MayImplement([from, .. wider], to, interner))
            : ConversionEvidence.Impossible(ConversionReason.Reference);
    }

    private static IMistType? ElementSlot(IMistType type)
    {
        return LiteralBinder.ArrayElementType(type)
            ?? (type is ConstructedType { Definition: AbstractType, TypeArguments: [var argument] } ? argument : null);
    }

    private static bool MayImplement(List<IMistType> types, IMistType target, TypeInterner? interner)
    {
        var views = types.OfType<ConstructedType>()
            .Where(type => target is ConstructedType closed && ConversionRelation.IsIdentity(type.Definition, closed.Definition)).ToList();

        return views.Count > 0
            ? views.Exists(view => view.TypeArguments.Zip(((ConstructedType)target).TypeArguments).All(pair =>
                ConvertsReference(pair.First, pair.Second, interner) || ConvertsReference(pair.Second, pair.First, interner)))
            : types.Exists(type => type is ITupleType or IFunctionType || EnumClosings.Declared(type) is not null || EmittedType.IsForeign(type));
    }

    private static List<IMistType> Wider(IMistType type)
    {
        var found = new List<IMistType>();
        var visited = new HashSet<object>();
        var pending = new Queue<IMistType>([type]);

        while(pending.TryDequeue(out var current))
        {
            var bases = current is TypeParameter parameter
                ? parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType)
                : ConversionRelation.Bases(current).Where(wider => !IsStruct(wider));

            foreach(var wider in bases.Where(wider => visited.Add(wider is TypeParameter ? wider : wider.FullyQualifiedName)))
            {
                found.Add(wider);
                pending.Enqueue(wider);
            }
        }

        return found;
    }

    private static bool ConvertsReference(IMistType from, IMistType to, TypeInterner? interner)
    {
        return EmittedType.IsSame(from, to, interner) || (IsReference(from) && Exists(from, to, interner));
    }

    internal static bool IsReference(IMistType type)
    {
        return !IsValue(type) && (type is not TypeParameter parameter
            || parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Class })
            || Wider(parameter).Exists(bound => bound is not TypeParameter && EmittedType.Definition(bound) is not AbstractType && !IsValue(bound)));
    }

    private static bool IsValue(IMistType type)
    {
        return EmittedType.IsValue(type) || TaskResult.IsValueTask(type);
    }

    private static bool IsStruct(IMistType type)
    {
        return EmittedType.Definition(type) is StructType;
    }

    private static bool IsSameDelegate(IMistType left, IMistType right)
    {
        return left is IFunctionType || right is IFunctionType
            ? IsFunctionOrItsClrName(left) && IsFunctionOrItsClrName(right)
            : ConversionRelation.IsIdentity(EmittedType.Definition(left)!, EmittedType.Definition(right)!);
    }

    private static bool IsFunctionOrItsClrName(IMistType type)
    {
        return type is IFunctionType || MistType.StripArity(EmittedType.Definition(type)!.FullyQualifiedName) is "System.Func" or "System.Action";
    }

    internal static bool WidensNumerically(string from, string to)
    {
        var source = from switch
        {
            "System.IntPtr" => WellKnownTypes.Int64.FullyQualifiedName,
            "System.UIntPtr" => WellKnownTypes.UInt64.FullyQualifiedName,
            _ => from,
        };
        var target = to switch
        {
            "System.IntPtr" => WellKnownTypes.Int32.FullyQualifiedName,
            "System.UIntPtr" => WellKnownTypes.UInt32.FullyQualifiedName,
            _ => to,
        };

        return source == target || ConversionRelation.WidensNumerically(source, target);
    }
}