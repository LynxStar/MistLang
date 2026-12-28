using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class WellKnownTypeMap
{
    private enum Direction { Both, Import, Emit }

    private sealed record Identity(
        WellKnownType Mist,
        Direction Direction,
        string ClrNamespace = "System",
        int ErasedParameters = 0,
        int? DelegateResultSlots = null)
    {
        public string MetadataName { get; } = DelegateResultSlots is null
            ? NameFormatTranslator.MistNameToClrName(Mist.Name, ErasedParameters)
            : MistType.StripArity(Mist.Name);

        public IEnumerable<string> ImportedNames()
        {
            if(DelegateResultSlots is not int results)
            {
                yield return MetadataName;
                yield break;
            }

            for(var parameters = 0; parameters <= 16; parameters++)
            {
                yield return NameFormatTranslator.ClrName(MetadataName, parameters + results);
            }
        }
    }

    private const int ErasedLength = 1;

    private static ImmutableArray<Identity> Identities { get; } =
    [
        new(WellKnownTypes.Int32, Direction.Both),
        new(WellKnownTypes.Int64, Direction.Both),
        new(WellKnownTypes.Int16, Direction.Both),
        new(WellKnownTypes.Byte, Direction.Both),
        new(WellKnownTypes.SByte, Direction.Both),
        new(WellKnownTypes.UInt32, Direction.Both),
        new(WellKnownTypes.UInt64, Direction.Both),
        new(WellKnownTypes.UInt16, Direction.Both),
        new(WellKnownTypes.Single, Direction.Both),
        new(WellKnownTypes.Double, Direction.Both),
        new(WellKnownTypes.Decimal, Direction.Both),
        new(WellKnownTypes.String, Direction.Both),
        new(WellKnownTypes.Boolean, Direction.Both),
        new(WellKnownTypes.Char, Direction.Both),
        new(WellKnownTypes.Void, Direction.Import),
        new(WellKnownTypes.Index, Direction.Both),
        new(WellKnownTypes.Range, Direction.Both),
        new(WellKnownTypes.Task, Direction.Import, "System.Threading.Tasks"),
        new(WellKnownTypes.TaskGeneric, Direction.Both, "System.Threading.Tasks"),
        new(WellKnownTypes.ValueTask, Direction.Import, "System.Threading.Tasks"),
        new(WellKnownTypes.ValueTaskGeneric, Direction.Both, "System.Threading.Tasks"),
        new(WellKnownTypes.IEnumerable, Direction.Both, "System.Collections.Generic"),
        new(WellKnownTypes.IEnumerator, Direction.Both, "System.Collections.Generic"),
        new(WellKnownTypes.Array, Direction.Both, ErasedParameters: 2),
        new(WellKnownTypes.Span, Direction.Both, ErasedParameters: ErasedLength),
        new(WellKnownTypes.ReadOnlySpan, Direction.Both, ErasedParameters: ErasedLength),
        new(WellKnownTypes.Func, Direction.Both, DelegateResultSlots: 1),
        new(new("Action<>", "Standard", null), Direction.Import, DelegateResultSlots: 0),
        new(new("Math", "Standard", null), Direction.Emit),
        new(new("Console", "Standard", null), Direction.Emit),
        new(new("Convert", "Standard", null), Direction.Emit),
        new(WellKnownTypes.Type, Direction.Emit),
        new(WellKnownTypes.Regex, Direction.Emit, "System.Text.RegularExpressions"),
        new(new("List<>", "Standard", null), Direction.Emit, "System.Collections.Generic"),
    ];

    public static ReadOnlyDictionary<(string Namespace, string TypeName), (WellKnownType Mist, bool IsDelegateFamily)> Entries { get; } =
        Identities.Where(identity => identity.Direction != Direction.Emit)
            .SelectMany(identity => identity.ImportedNames(), (identity, name) => (identity, name))
            .ToDictionary(pair => (pair.identity.ClrNamespace, pair.name),
                pair => (pair.identity.Mist, pair.identity.DelegateResultSlots.HasValue))
            .AsReadOnly();

    public static ReadOnlyDictionary<string, string> Spellings { get; } =
        Identities.Where(identity => identity.Direction != Direction.Import)
            .ToDictionary(identity => identity.Mist.FullyQualifiedName,
                identity => $"{identity.ClrNamespace}.{identity.MetadataName}", StringComparer.Ordinal)
            .AsReadOnly();
}