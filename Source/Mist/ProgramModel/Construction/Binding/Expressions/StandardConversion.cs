using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Whether C# itself converts one emitted type to another, which is how it ranks the targets of several declared
/// conversions. <see cref="ConversionRelation"/> cannot answer for it: that relation declines the variance of arrays
/// and delegates, and it takes a derived struct for its base, where the two are emitted as unrelated structs. A rule
/// may refuse on a false answer, so what the interfaces of a CLR type leave unknown is answered true.
/// </summary>
internal static class StandardConversion
{
    public static bool Exists(IMistType from, IMistType to, TypeInterner? interner)
    {
        return Exists(from, to, interner, elementsMayCallOperators: true);
    }

    private static bool Exists(IMistType from, IMistType to, TypeInterner? interner, bool elementsMayCallOperators)
    {
        if(EmittedType.IsSame(from, to, interner))
        {
            return true;
        }

        from = EmittedType.Stored(from, interner);
        to = EmittedType.Stored(to, interner);

        if(EmittedType.NullableValue(to) is { } slot)
        {
            return IsValue(from) && Exists(EmittedType.NullableValue(from) ?? from, slot, interner, elementsMayCallOperators);
        }

        if(EmittedType.Elements(from) is { } fromElements && EmittedType.Elements(to) is { } toElements)
        {
            return fromElements.Count == toElements.Count && fromElements.Zip(toElements).All(pair =>
                Exists(pair.First, pair.Second, interner, elementsMayCallOperators)
                || (elementsMayCallOperators && CallsAnOperator(pair.First, pair.Second, interner)));
        }

        if(IsValue(to))
        {
            return WidensNumerically(from.FullyQualifiedName, to.FullyQualifiedName);
        }

        return EmittedType.IsRoot(to) || EmittedType.IsDynamic(to)
            || (IsValue(from) && to.FullyQualifiedName == "System.ValueType")
            || ReachesReference(from, to, interner);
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
            return Exists(source, target, interner, elementsMayCallOperators: false);
        }
    }

    private static bool ReachesReference(IMistType from, IMistType to, TypeInterner? interner)
    {
        if(LiteralBinder.ArrayElementType(from) is { } element)
        {
            return ElementSlot(to) is { } target
                ? ConvertsReference(element, target, interner)
                : EmittedType.Definition(to) is AbstractType || to.FullyQualifiedName == "System.Array";
        }

        if(DelegateShape.Of(from) is { } source && DelegateShape.Of(to) is { } shape)
        {
            return IsSameDelegate(from, to)
                && source.ParameterTypes.Count == shape.ParameterTypes.Count
                && source.ParameterTypes.Zip(shape.ParameterTypes).All(pair => ConvertsReference(pair.Second, pair.First, interner))
                && ConvertsReference(source.ReturnType, shape.ReturnType, interner);
        }

        if(TaskResult.Of(to) is { } result && OptionalUnion.IsVoid(result))
        {
            return TaskResult.IsTask(from) && !IsValue(from) && !IsValue(to);
        }

        var wider = Wider(from);

        return wider.Exists(type => EmittedType.IsSame(type, to, interner))
            || (from is IFunctionType && ConversionRelation.IsWithinAsItself(from, to))
            || (EmittedType.IsForeign(to) && EmittedType.Definition(to) is AbstractType && MayImplement([from, .. wider], to, interner));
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