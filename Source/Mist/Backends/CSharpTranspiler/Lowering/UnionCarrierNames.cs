using System.Globalization;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Names for the synthesized union carrier structs, shared by the generator and every
/// use-site spelling so the two agree by construction. A lifted value does not erase, an array's length among them: <c>int[3]</c>
/// and <c>int[5]</c> are distinct constituents that one carrier may hold side by side, and two
/// unions differing only in a length are distinct carriers. A refinement keeps its identity only
/// where erasing it would give two constituents one name, because a union's printed text is still
/// its carrier's name: an int refinement beside a byte one prints as <c>Union_Byte_Int32</c>. A
/// value-routed slot leaves the C# type (see <see cref="SlotRoutes"/>), so every closing of that type
/// is one constituent, named by the slot's domain whatever stands in the slot -- a literal, a capture,
/// the parameter itself.
/// </summary>
internal static class UnionCarrierNames
{
    [ThreadStatic]
    private static HashSet<string>? ambiguousCarriers;

    public static IDisposable Disambiguating(IEnumerable<UnionType> unions)
    {
        var previous = ambiguousCarriers;
        ambiguousCarriers = unions.GroupBy(DefaultCarrierName, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any() && group.Select(LayoutKey).Distinct(StringComparer.Ordinal).Skip(1).Any())
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        return new NamingScope(previous);
    }

    private sealed class NamingScope(HashSet<string>? previous) : IDisposable
    {
        public void Dispose()
        {
            ambiguousCarriers = previous;
        }
    }

    /// <summary>
    /// The accessor a pattern narrows THROUGH, answering the constituent or absent. A test needs to
    /// discriminate and bind at once, so the accessor supplies a pattern-testable value rather than a bool.
    /// </summary>
    public static string NarrowingAccessor(IMistType constituent, UnionType union)
    {
        return $"As{ConstituentName(constituent, union)}OrNull";
    }

    public static string TagTest(IMistType constituent, UnionType union)
    {
        return $"Is{ConstituentName(constituent, union)}";
    }

    public static string StoredAccessor(IMistType constituent, UnionType union)
    {
        return $"Stored{ConstituentName(constituent, union)}";
    }

    public const string SharedEntry = "Sharing";

    public static string TestAccessor(IMistType constituent, UnionType union)
    {
        var accessor = NarrowingAccessor(constituent, union);
        var tested = UnionStorage.AdmittedPurityVariants(union, constituent).Count > 0 || UnionStorage.SiblingClosings(union, constituent).Count > 0
            ? $"{accessor}ForTest"
            : accessor;
        var respelled = UnionStorage.Members(union).SelectMany(UnionStorage.OtherSpellings)
            .Any(other => other.FullyQualifiedName == constituent.FullyQualifiedName);
        return respelled ? $"{tested}ǀ{OverloadNames.Encoded(constituent.FullyQualifiedName)}" : tested;
    }

    public static string CarrierName(UnionType union)
    {
        var name = DefaultCarrierName(union);
        return ambiguousCarriers?.Contains(name) == true ? $"{name}ǀ{OverloadNames.Encoded(LayoutKey(union))}" : name;
    }

    public static string DefaultCarrierName(UnionType union)
    {
        var entries = UnionStorage.Members(union);
        var names = entries
            .Select(entry => ConstituentName(entry.Member, union))
            .OrderBy(name => name, StringComparer.Ordinal);

        var name = "Union_" + string.Join("_", names);
        return entries.Count == union.Constituents.Count
            ? name
            : $"{name}ǀ{OverloadNames.Encoded(UnionTypeKey.Of(union))}";
    }

    private static string LayoutKey(UnionType union)
    {
        return string.Join("|", UnionStorage.Members(union)
            .Select(entry => UnionTypeKey.Of(entry.Member, keepsRefinements: false))
            .Order(StringComparer.Ordinal));
    }

    public static string EntryFactory(IMistType constituent, UnionType union)
    {
        return $"From{ConstituentName(constituent, union)}";
    }

    public static string ConstituentName(IMistType constituent, UnionType union)
    {
        var members = UnionStorage.Members(union).Select(entry => entry.Member).ToList();
        var keepsRefinements = !Unique(members, ConstituentName);
        var name = Spelled(constituent, keepsRefinements);
        if(Unique(members, member => Spelled(member, keepsRefinements)))
        {
            return name;
        }

        if(Unique(members, member => Spelled(member, keepsRefinements, keepsPurity: true)))
        {
            return Spelled(constituent, keepsRefinements, keepsPurity: true);
        }

        var qualified = Spelled(constituent, keepsRefinements, qualifies: true, keepsPurity: true);
        return Unique(members, member => Spelled(member, keepsRefinements, qualifies: true, keepsPurity: true))
            ? qualified
            : OverloadNames.Encoded(UnionTypeKey.Of(constituent));
    }

    private static bool Unique(List<IMistType> members, Func<IMistType, string> name)
    {
        return members.Select(name).Distinct(StringComparer.Ordinal).Count() == members.Count;
    }

    public static string ConstituentName(IMistType type)
    {
        return Spelled(type, keepsRefinements: false);
    }

    public static string Spelled(IMistType type, bool keepsRefinements, bool qualifies = false, bool keepsPurity = false)
    {
        string spelled(IMistType part)
        {
            return Spelled(part, keepsRefinements, qualifies, keepsPurity);
        }

        return type switch
        {
            IQualifiedType qualified => $"{qualified.Ownership}_{spelled(qualified.ReferentType)}",
            RefinedType refined when keepsRefinements => $"{spelled(refined.BaseType)}_{RefinedConstituentNames.Of(refined)}",
            RefinedType refined => spelled(refined.BaseType),
            ConstructedType constructed when IsArray(constructed)
                => $"{spelled(constructed.TypeArguments[0])}Array"
                    + (LengthErasure.ErasedLength(constructed)?.ToString(CultureInfo.InvariantCulture) ?? ""),
            ConstructedType constructed
                => $"{Declaration(constructed.Definition, qualifies)}_{constructed.TypeArguments.Count}_"
                    + string.Join("_", constructed.TypeArguments.Select((argument, ordinal) => spelled(Erased(constructed, ordinal) ?? argument))),
            LiftedType { Value: TypePackValue pack }
                => $"Pack_{pack.Elements.Length}_" + string.Join("_", pack.Elements.Select(spelled)),
            LiftedType lifted => DependentCarrierNames.Carrier(lifted.Value) ?? spelled(lifted.Type),
            UnknownValueType unknownValue => spelled(unknownValue.Domain),
            CapturedValue captured => spelled(captured.Domain),
            UnionType union => "Choice_" + string.Join("_", UnionTypeKey.Ordered(union).Select(part => ConstituentName(part, union))),
            ITupleType tuple => $"Tuple_{tuple.ElementTypes.Count}_" + string.Join("_", tuple.ElementTypes.Select(spelled)),
            IFunctionType function
                => $"{(keepsPurity && function.IsPure ? "PureFunc" : "Func")}_{function.ParameterTypes.Count + 1}_"
                    + string.Join("_", function.ParameterTypes.Append(function.ReturnType).Select(spelled)),
            TypeAlias { AliasedType: { } aliased } => spelled(aliased),
            _ => Declaration(type, qualifies),
        };
    }

    private static string Declaration(IMistType type, bool qualifies)
    {
        return MistType.StripArity(qualifies ? ClrSpelling.DeclaredName(type) : type.Name).Replace('.', '_');
    }

    private static IMistType? Erased(ConstructedType constructed, int ordinal)
    {
        return SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal)?.Domain;
    }

    private static bool IsArray(ConstructedType constructed)
    {
        return constructed.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName;
    }
}