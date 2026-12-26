using System.Numerics;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The sizes .NET refuses to load. The language sets none, so only the emitter judges them. A size is a lower bound, which
/// leaves out the padding and the references C# adds, so a program is refused only where .NET is certain to stop it.
/// </summary>
internal sealed class StorageLimits(DiagnosticBag diagnostics)
{
    internal const int Element = 65535;

    internal const int Fields = 134217720;

    private static readonly HashSet<string> ArrayBacked = new(StringComparer.Ordinal)
    {
        "Standard.List<>",
        "System.Collections.Generic.Dictionary<,>",
        "System.Collections.Generic.HashSet<>",
        "System.Collections.Generic.Queue<>",
        "System.Collections.Generic.SortedList<,>",
        "System.Collections.Generic.Stack<>",
    };

    private static IMistType EntryWord { get; } = new ClassType("Int32", "Standard", null, null, null);

    private readonly Dictionary<IMistType, BigInteger> sizes = new(ReferenceEqualityComparer.Instance);

    private bool refused;

    public static bool Refused(ProgramModelClass model, DiagnosticBag diagnostics)
    {
        var types = SourceTypes.Of(model).ToList();
        if(!types.Exists(type => type is EnumType { Packing: not null } or MemberType { PackedRegions.Count: > 0 }))
        {
            return false;
        }

        var limits = new StorageLimits(diagnostics);
        foreach(var type in types)
        {
            limits.CheckDeclaration(type);
        }

        limits.CheckClosings(model);
        limits.CheckElements(model);
        return limits.refused;
    }

    internal void CheckDeclaration(MistType type)
    {
        if(type is EnumType { Packing: { } packing, PackedSource: null } flags)
        {
            var beyond = packing.Length is null
                ? flags.MembersList.Find(member => member.FlagBits is { } bits && bits.GetBitLength() > Element * 8)?.DeclarationNode : null;
            _ = Check(flags, Bytes(flags), Element, "a packed enum, whose values the backend keeps in an array", beyond ?? packing.LengthNode ?? packing.Node);
        }

        if(type is StructType { TypeParametersList.Count: 0 } value)
        {
            CheckRegions(value, value);
        }

        if(type is ClassType { TypeParametersList.Count: 0 } reference)
        {
            var total = BigInteger.Zero;
            foreach(var slot in InstanceStorage.Of(reference).Where(slot => !slot.TypeIsFailed))
            {
                total += Bytes(slot.Type);
                if(slot.DeclarationNode is { } node && Check(reference, total, Fields, "the fields of one object", node))
                {
                    break;
                }
            }
        }
    }

    internal BigInteger Bytes(IMistType type)
    {
        type = PackedStorage.Unwrap(type);
        if(!sizes.TryGetValue(type, out var size))
        {
            sizes[type] = 0;
            size = Measure(type);
            sizes[type] = size;
        }

        return size;
    }

    internal void CheckElement(SyntaxNode node, IMistType element, string use)
    {
        _ = Check(element, Bytes(element), Element, use, node);
    }

    private BigInteger Measure(IMistType type)
    {
        if(type is UnionType union)
        {
            // A wider union's carrier is an object, so only an optional stores its value inline.
            return OptionalUnion.InnerType(union) is { } inner ? Bytes(inner) : BigInteger.Zero;
        }

        if(EnumClosings.Declared(type) is { } flags)
        {
            return Whole(flags.FlagWidth);
        }

        if(PackedStorage.IsPacked(type))
        {
            return Whole(PackedLayout.Of(type).Bits);
        }

        if(type is not (ITupleType or StructType or ConstructedType { Definition: StructType }) && Defaultability.NewtypeShape(type) is null)
        {
            return Whole(PackedShape.Natural(type.FullyQualifiedName));
        }

        var regions = ((type as ConstructedType)?.Definition ?? type) is StructType owner ? owner.PackedRegions : [];
        var packed = regions.SelectMany(region => region.Entries).Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        var layout = ValueStorage.Describe(type);
        var size = layout.BaseType is { } inherited ? Bytes(inherited) : BigInteger.Zero;
        size += layout.Fields.Where(field => !packed.Contains(field.Name)).Aggregate(BigInteger.Zero, (sum, field) => sum + Bytes(field.Type));
        return regions.Aggregate(size, (sum, region) => sum + Whole(PackedLayout.Region(type, region).Bits));
    }

    private static BigInteger Whole(BigInteger bits)
    {
        return (bits + 7) / 8;
    }

    private void CheckRegions(ConcreteType owner, IMistType type)
    {
        foreach(var region in owner.PackedRegions)
        {
            _ = Check(type, Whole(PackedLayout.Region(type, region).Bits), int.MaxValue, "packed storage", region.LengthNode ?? region.Node);
        }
    }

    private void CheckClosings(ProgramModelClass model)
    {
        var packed = model.TypeInterner.ConstructedTypes.Where(type => type.Definition is ConcreteType { PackedRegions.Count: > 0 }).ToList<IMistType>();
        foreach(var closing in Followed(model, packed).OfType<ConstructedType>().DistinctBy(type => type.FullyQualifiedName))
        {
            CheckRegions((ConcreteType)closing.Definition, closing);
        }
    }

    private void CheckElements(ProgramModelClass model)
    {
        var held = SourceBodies.Of(model).SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).SelectMany(Elements).ToList();
        var open = held.Select(element => element.Type).Where(type => TypeParameterReach.Collect(type).Count > 0).Distinct().ToList();
        var filled = Followed(model, open).Any(type => Bytes(type) > Element);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach(var (node, type, use) in held)
        {
            var closings = !open.Contains(type) ? [type] : filled ? Followed(model, [type]) : [];
            if(closings.FirstOrDefault(closing => Bytes(closing) > Element) is { } beyond && reported.Add(beyond.FullyQualifiedName))
            {
                CheckElement(node, beyond, use);
            }
        }
    }

    private static IReadOnlyList<IMistType> Followed(ProgramModelClass model, IReadOnlyList<IMistType> types)
    {
        return types.Count == 0 ? types : StampInstantiations.Closings(model, types);
    }

    private static IEnumerable<(SyntaxNode Node, IMistType Type, string Use)> Elements(object node)
    {
        if(node is LocalDeclarationStatement { Local.DeclarationNode: { } at } local)
        {
            return ArrayElements(local.Local.Type).Select(element => (at, element, "an array element"));
        }

        if(node is TypeTestPattern test)
        {
            return ArrayElements(test.NarrowedType).Select(element => (test.Node, element, "an array element"));
        }

        if(node is not Expression expression)
        {
            return [];
        }

        var arrays = ArrayElements(expression.Type);
        if(arrays.Count > 0)
        {
            return arrays.Select(element => (expression.Node, element, "an array element"));
        }

        return expression is NewExpression && PackedStorage.Unwrap(expression.Type) is ConstructedType { Definition: MistType collection } closing
            && ArrayBacked.Contains(collection.FullyQualifiedName)
            ? Entries(collection, closing.TypeArguments).Select(entry => (expression.Node, entry, $"a value in a '{MistType.StripArity(collection.Name)}', which keeps its values in an array"))
            : [];
    }

    private static IReadOnlyList<IMistType> ArrayElements(IMistType type)
    {
        type = PackedStorage.Unwrap(type);
        if(type is UnionType)
        {
            // A wider union's carrier holds an array as an object, so .NET loads the array type only where a test names it.
            return OptionalUnion.InnerType(type) is { } inner ? ArrayElements(inner) : [];
        }

        return LiteralBinder.ArrayElementType(type) is { } element ? [element, .. ArrayElements(element)] : [];
    }

    private static IReadOnlyList<IMistType> Entries(MistType collection, IReadOnlyList<IMistType> arguments)
    {
        // Hash entries store a hash code and a next index beside their keys and values.
        return collection.FullyQualifiedName is "System.Collections.Generic.Dictionary<,>" or "System.Collections.Generic.HashSet<>"
            ? [new TupleType([EntryWord, EntryWord, .. arguments])] : arguments;
    }

    private bool Check(IMistType type, BigInteger bytes, int limit, string use, SyntaxNode node)
    {
        if(bytes <= limit)
        {
            return false;
        }

        refused = true;
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.StorageTooLarge, node, null, DiagnosticSnapshot.Type(type),
            new QuantityValue((Int128)BigInteger.Min(bytes, (BigInteger)Int128.MaxValue)), new QuantityValue(limit), new EnumValue(use));
        return true;
    }
}