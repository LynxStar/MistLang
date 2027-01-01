using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefStructPositionDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType cursor = new("Cursor", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };

    [Theory]
    [InlineData("direct")]
    [InlineData("constructed")]
    [InlineData("refined")]
    [InlineData("aliased")]
    public void ARefStructIsSeenHoweverItIsNamed(string shape)
    {
        IMistType type = shape switch
        {
            "direct" => cursor,
            "constructed" => model.Interner.GetOrCreateConstructedType(GenericCursor(), [model.Type("Int32")]),
            "refined" => HandBuiltModel.Refined(cursor, "Positive"),
            _ => new TypeAlias("Buffer", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = cursor },
        };

        Assert.True(RefStructs.Is(type));
    }

    [Fact]
    public void APlainStructIsNotARefStruct()
    {
        Assert.False(RefStructs.Is(HandBuiltModel.Struct("Point")));
    }

    [Theory]
    [InlineData("class", false, "MIST0243")]
    [InlineData("struct", false, "MIST0243")]
    [InlineData("class", true, "MIST0246")]
    [InlineData("ref-struct", true, "MIST0246")]
    public void AFieldThatWouldHoldARefStructOffTheStackIsRefused(string container, bool isStatic, string expected)
    {
        var field = new Field("Data", cursor, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic });

        Assert.Equal(expected, RefStructPositions.Field(Container(container), field)?.Number.Value);
    }

    [Fact]
    public void AnInstanceFieldOfAnotherRefStructIsAdmitted()
    {
        Assert.Null(RefStructPositions.Field(Container("ref-struct"), new Field("Data", cursor, OwnershipKind.Unrestricted, default)));
        Assert.Null(RefStructPositions.Field(Container("class"), new Field("Count", model.Type("Int32"), OwnershipKind.Unrestricted, default)));
    }

    [Theory]
    [InlineData("class", false, false, "MIST0245")]
    [InlineData("class", false, true, "MIST0245")]
    [InlineData("struct", true, false, "MIST0245")]
    [InlineData("ref-struct", true, true, "MIST0246")]
    public void APropertyThatWouldHoldARefStructOffTheStackIsRefused(string container, bool isStatic, bool isAuto, string expected)
    {
        Assert.Equal(expected, RefStructPositions.Property(Container(container), Property(isStatic, isAuto))?.Number.Value);
    }

    [Theory]
    [InlineData("ref-struct", false, true)]
    [InlineData("ref-struct", true, false)]
    [InlineData("abstract", false, false)]
    public void ARefStructPropertyWithNoHeapStorageIsAdmitted(string container, bool isStatic, bool isAuto)
    {
        Assert.Null(RefStructPositions.Property(Container(container), Property(isStatic, isAuto)));
    }

    [Theory]
    [InlineData("Tuple", "a tuple element")]
    [InlineData("Array", "an array element")]
    public void AnElementPositionIsNamedForItsComposite(string kind, string position)
    {
        Assert.Equal(position, RefStructPositions.Element(Enum.Parse<CompositeKind>(kind)).Position);
    }

    [Theory]
    [InlineData("ref-struct", "MIST0250")]
    [InlineData("Int32", "MIST0250")]
    [InlineData("Char", null)]
    [InlineData("refined-char", null)]
    [InlineData("plain-struct", null)]
    public void AHoleBoxesEveryRefStructButASpanOfCharacters(string shape, string? expected)
    {
        IMistType held = shape switch
        {
            "ref-struct" => cursor,
            "plain-struct" => HandBuiltModel.Struct("Point"),
            "refined-char" => SpanOf(HandBuiltModel.Refined(model.Type("Char"), "Letter")),
            _ => SpanOf(model.Type(shape)),
        };

        Assert.Equal(expected, RefStructPositions.Hole(held, model.Interner)?.Number.Value);
    }

    [Theory]
    [InlineData("String", false, true, null)]
    [InlineData("Int32", false, true, null)]
    [InlineData("String", true, true, null)]
    [InlineData("span of Char", false, true, null)]
    [InlineData("span of Int32", false, true, "MIST0250")]
    [InlineData("String", false, false, "MIST0250")]
    public void AHoleFormatsWhatAnImplicitConversionOfTheRefStructYields(string target, bool isGeneric, bool isImplicit, string? expected)
    {
        var declaring = isGeneric ? GenericCursor() : cursor;
        IMistType held = isGeneric ? model.Interner.GetOrCreateConstructedType(declaring, [model.Type("Int32")]) : cursor;
        IMistType result = target.StartsWith("span of ", StringComparison.Ordinal) ? SpanOf(model.Type(target["span of ".Length..])) : model.Type(target);
        declaring.CastOperatorsList.Add(new CastOperator(result, new Parameter("value", held), isImplicit, new MemberModifiers { IsStatic = true }));

        Assert.Equal(expected, RefStructPositions.Hole(held, model.Interner)?.Number.Value);
    }

    [Theory]
    [InlineData("Int32,Boolean", "MIST0156")]
    [InlineData("String,String", "MIST0156")]
    [InlineData("Int32,Int64", null)]
    [InlineData("String,Int32", null)]
    [InlineData("String,Int32,Boolean", null)]
    [InlineData("span of Char,Int32,Boolean", null)]
    [InlineData("unknown,Int32", null)]
    [InlineData("unknown,Int32,Boolean", "MIST0156")]
    [InlineData("unknown", "MIST0250")]
    public void AHoleTakesTheOneConversionPreferredAmongSeveral(string targets, string? expected)
    {
        foreach(var target in targets.Split(','))
        {
            IMistType result = target switch
            {
                "unknown" => UnknownType.Instance,
                "span of Char" => SpanOf(model.Type("Char")),
                _ => model.Type(target),
            };
            _ = HandBuiltModel.Conversion(cursor, cursor, result);
        }

        Assert.Equal(expected, RefStructPositions.Hole(cursor, model.Interner)?.Number.Value);
    }

    [Fact]
    public void AHoleDoesNotReadAnInheritedConversion()
    {
        var derived = new StructType("Derived", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true }, BaseType = cursor };
        _ = HandBuiltModel.Conversion(cursor, cursor, model.Type("Int32"));

        Assert.Null(RefStructPositions.Hole(cursor, model.Interner));
        Assert.Equal("MIST0250", RefStructPositions.Hole(derived, model.Interner)?.Number.Value);
    }

    [Theory]
    [InlineData(true, false, "MIST0244")]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    public void ARefStructCannotFillASlotThatTakesItAsATypeArgument(bool isRef, bool parameterized, string? expected)
    {
        var sequence = new AbstractType("ISequence", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Enumerator", 0, sequence.Scope, sequence);
        if(parameterized)
        {
            _ = DeclarationFragments.Parameter(slot, sequence.Scope, "T");
        }

        Assert.Equal(expected, RefStructPositions.Slot(slot, isRef ? cursor : HandBuiltModel.Struct("Point"))?.Number.Value);
    }

    [Theory]
    [InlineData("abstract")]
    [InlineData("unknown")]
    public void ARefStructConvertedToWhatIsNotOneIsBoxed(string target)
    {
        var thing = new AbstractType("IThing", "Probe", new Scope(null), null, null);
        cursor.BaseAbstractTypes.Add(thing);
        IMistType to = target == "abstract" ? thing : UnknownType.Instance;

        Assert.Equal("MIST0250", Assignability.Boxing(cursor, to, model.Interner)?.Number.Value);
    }

    [Theory]
    [InlineData("same")]
    [InlineData("union")]
    [InlineData("type-parameter")]
    [InlineData("plain-struct")]
    public void AConversionThatDoesNotBoxARefStructIsAdmitted(string shape)
    {
        var point = HandBuiltModel.Struct("Point");
        (IMistType From, IMistType To) conversion = shape switch
        {
            "same" => (cursor, cursor),
            "union" => (cursor, model.Interner.GetOrCreateUnionType([cursor, model.Type("String")])),
            "type-parameter" => (cursor, new TypeParameter("T", 0, new Scope(null), null)),
            _ => (point, UnknownType.Instance),
        };

        Assert.Null(Assignability.Boxing(conversion.From, conversion.To, model.Interner));
    }

    [Theory]
    [InlineData("base")]
    [InlineData("base of the base")]
    public void ARefStructCopiedToAStructItInheritsBoxesNothing(string target)
    {
        var root = HandBuiltModel.Struct("Root");
        var middle = HandBuiltModel.Struct("Middle");
        middle.BaseType = root;
        cursor.BaseType = middle;

        Assert.Null(Assignability.Boxing(cursor, target == "base" ? middle : root, model.Interner));
    }

    [Theory]
    [InlineData("optional abstract", "MIST0250")]
    [InlineData("abstract", "MIST0250")]
    [InlineData("alias", "MIST0250")]
    [InlineData("unknown", "MIST0250")]
    [InlineData("base", null)]
    [InlineData("base and abstract", null)]
    [InlineData("unrelated", null)]
    public void ARefStructEnteringAUnionIsBoxedWhereEveryConstituentItEntersBoxesIt(string shape, string? expected)
    {
        var thing = new AbstractType("IThing", "Probe", new Scope(null), null, null);
        var root = HandBuiltModel.Struct("Root");
        cursor.BaseAbstractTypes.Add(thing);
        cursor.BaseType = root;
        IMistType[] constituents = shape switch
        {
            "optional abstract" => [thing, model.Type("Void")],
            "abstract" or "alias" => [thing, model.Type("Int32")],
            "unknown" => [UnknownType.Instance, model.Type("Void")],
            "base" => [root, model.Type("Int32")],
            "base and abstract" => [root, thing],
            _ => [model.Type("String"), model.Type("Int32")],
        };
        var union = model.Interner.GetOrCreateUnionType(constituents);
        var to = shape == "alias" ? new TypeAlias("Held", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = union } : union;

        Assert.Equal(expected, Assignability.Boxing(cursor, to, model.Interner)?.Number.Value);
    }

    private static ConstructedType SpanOf(IMistType element)
    {
        var span = new StructType("Span<,>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        return new ConstructedType(span, [element]);
    }

    private static StructType GenericCursor()
    {
        var generic = new StructType("Cursor", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        _ = DeclarationFragments.Parameter(generic, generic.Scope, "T");
        return generic;
    }

    private static MemberType Container(string kind)
    {
        return kind switch
        {
            "class" => HandBuiltModel.Class("Holder"),
            "struct" => HandBuiltModel.Struct("Holder"),
            "abstract" => new AbstractType("IHolder", "Probe", new Scope(null), null, null),
            _ => new StructType("Holder", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } },
        };
    }

    private Property Property(bool isStatic, bool isAuto)
    {
        return new Property("Data", cursor, new MemberModifiers { IsStatic = isStatic })
        {
            Getter = isAuto ? new PropertyAccessor { IsAuto = true } : null,
        };
    }
}