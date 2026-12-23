using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Whether the .NET type a primitive stands for lacks an abstract type. Its Mist declaration cannot answer: it lists
/// <c>IClonable</c>, which the .NET type does not implement, and leaves out every interface that type does implement.
/// The string is a sealed class, so the interfaces listed here are all it will ever have. A closing of a .NET interface
/// that names a type parameter is left alone, because C# decides that test when the program runs. An optional string
/// closes an interface as the string does, since C# erases the annotation.
/// </summary>
internal static class SuppliedInterfaces
{
    private static readonly Dictionary<string, WellKnownType?> OfText = new(StringComparer.Ordinal)
    {
        ["System.ICloneable"] = null,
        ["System.IComparable"] = null,
        ["System.IConvertible"] = null,
        ["System.Collections.IEnumerable"] = null,
        ["System.IComparable<>"] = WellKnownTypes.String,
        ["System.IEquatable<>"] = WellKnownTypes.String,
        ["System.IParsable<>"] = WellKnownTypes.String,
        ["System.ISpanParsable<>"] = WellKnownTypes.String,
        ["System.Collections.Generic.IEnumerable<>"] = WellKnownTypes.Char,
        [WellKnownTypes.IEnumerable.FullyQualifiedName] = WellKnownTypes.Char,
    };

    public static bool AreWithout(IMistType held, IMistType tested)
    {
        held = ConversionRelation.Unrefined(held);
        tested = ConversionRelation.Unrefined(tested);

        if(Definition(tested) is not AbstractType contract)
        {
            return false;
        }

        var isText = held.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
        var isClone = contract.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName;

        return CastAnalyzer.TypeParameters(tested).Any() ? isText && !isClone && contract.DeclarationNode is not null && !OfText.ContainsKey(contract.FullyQualifiedName)
            : isClone ? IsPrimitive(held)
            : isText && !IsOfText(contract, tested);
    }

    private static bool IsPrimitive(IMistType held)
    {
        return WellKnownTypes.PrimitiveTypes.Any(primitive => primitive.FullyQualifiedName == held.FullyQualifiedName);
    }

    private static bool IsOfText(AbstractType contract, IMistType tested)
    {
        return OfText.TryGetValue(contract.FullyQualifiedName, out var closedWith)
            && (closedWith is null || (tested is ConstructedType { TypeArguments: [var argument] }
                && Named(argument, closedWith) == closedWith.FullyQualifiedName));
    }

    private static string Named(IMistType argument, WellKnownType closedWith)
    {
        var written = ConversionRelation.Unrefined(argument);
        return ConversionRelation.Unrefined(closedWith == WellKnownTypes.String ? OptionalUnion.InnerType(written) ?? written : written).FullyQualifiedName;
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}