using System.Globalization;
using Mist.Common.Source;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The C# identifiers built from types, closings and constants. A readable spelling drops what no identifier can hold, so
/// two inputs can read alike: the first to ask keeps the readable name, and each later one takes an ordinal after U+01C0,
/// which no Mist name contains. A name is therefore settled by <see cref="Key"/> rather than by
/// <see cref="IMistType.FullyQualifiedName"/>, which spells type arguments and tuple elements by their short names.
/// </summary>
internal sealed class DistinctNames : IDisposable
{
    [ThreadStatic]
    private static DistinctNames? current;

    private readonly Dictionary<string, string> identities = new(StringComparer.Ordinal);

    private readonly DistinctNames? enclosing = current;

    public static IDisposable Enter()
    {
        current = new DistinctNames();
        return current;
    }

    public void Dispose()
    {
        current = enclosing;
    }

    public static string Of(string readable, string identity)
    {
        var name = readable;

        for(var ordinal = 2; current is { } names && !names.Holds(name, identity); ordinal++)
        {
            name = $"{readable}\u01C0{ordinal.ToString(CultureInfo.InvariantCulture)}";
        }

        return name;
    }

    public static string Letters(string spelled)
    {
        return string.Concat(spelled.Select(character => char.IsLetterOrDigit(character) ? character : '_'));
    }

    public static string Key(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => $"{Head(constructed)}<{Keys(constructed.TypeArguments)}>{constructed.ClrNonVectorArrayRank}",
            LiftedType { Value: TypePackValue pack } => $"[{Keys(pack.Elements)}]",
            LiftedType lifted => DependentCarrierNames.Carrier(lifted.Value) ?? lifted.FullyQualifiedName,
            INamedTupleType named => $"({Keys(named.ElementTypes)}:{string.Join(",", named.ElementNames)})",
            ITupleType tuple => $"({Keys(tuple.ElementTypes)})",
            IFunctionType function => $"{(function.IsPure ? "pure " : "")}func<{Keys([.. function.ParameterTypes, function.ReturnType])}>",
            UnionType union => $"({string.Join("|", union.Constituents.Select(Key).Order(StringComparer.Ordinal))})",
            IQualifiedType qualified => $"{qualified.Ownership}({Key(qualified.ReferentType)})",
            AnonymousType anonymous => $"{{{string.Join(",", anonymous.Fields.Select(field => $"{field.Name}:{Key(field.Type)}"))}}}",
            RefinedType refined => $"{Key(refined.BaseType)}{Refinement(refined)}",
            _ => type.FullyQualifiedName,
        };
    }

    public static string Keys(IReadOnlyList<IMistType> types)
    {
        return string.Join(",", types.Select(Key));
    }

    public static string Declaration(RefinedType refined)
    {
        var node = refined.PredicateNode;
        return $"{refined.Name}@{(node.Origin as ParsedOrigin)?.Source.Path}:{node.Span.Start}";
    }

    public static string Refinement(RefinedType refined)
    {
        var closing = refined.Closing.Where(pair => !ReferenceEquals(pair.Key, pair.Value))
            .OrderBy(pair => pair.Key.Name, StringComparer.Ordinal).Select(pair => $"{pair.Key.Name}={Key(pair.Value)}");
        return $"{Declaration(refined)}({string.Join(",", closing)})";
    }

    private static string Head(ConstructedType constructed)
    {
        return constructed.Enclosing is { } enclosing ? $"{Key(enclosing)}.{constructed.Definition.Name}" : constructed.Definition.FullyQualifiedName;
    }

    private bool Holds(string name, string identity)
    {
        return identities.TryAdd(name, identity) || identities[name] == identity;
    }
}