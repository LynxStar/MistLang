using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class EnumerableElementConformanceTests
{
    [Fact]
    public void InheritedConstructedConformanceSuppliesTheClosedElementIdentity()
    {
        var element = new ClassType("Element", "Probe", null, null, null);
        var other = new ClassType("Other", "Probe", null, null, null);
        var enumerable = new AbstractType("IEnumerable<>", "Standard", null, null, null);
        _ = Parameter(enumerable, "TElement");
        var sequence = new AbstractType("Sequence<>", "Probe", null, null, null);
        var sequenceSlot = Parameter(sequence, "TItem");
        sequence.BaseAbstractTypes.Add(new AbstractType("Unrelated", "Probe", null, null, null));
        sequence.BaseAbstractTypes.Add(new ConstructedType(enumerable, [sequenceSlot]));

        var baseClass = new ClassType("Base<,>", "Probe", null, null, null);
        _ = Parameter(baseClass, "TMetadata");
        var baseSlot = Parameter(baseClass, "TValue");
        baseClass.ConformancesList.Add(new ConformanceDeclaration(
            baseClass, new ConstructedType(sequence, [baseSlot]), "Probe", [], [], new WithDeclarationNode()));

        var derived = new ClassType("Derived<,>", "Probe", null, null, null);
        var derivedElement = Parameter(derived, "T");
        var derivedOther = Parameter(derived, "U");
        derived.BaseType = new ConstructedType(baseClass, [derivedOther, derivedElement]);

        Assert.Same(element, EnumerableElement.Of(new ConstructedType(derived, [element, other])));
        Assert.Same(other, EnumerableElement.Of(new ConstructedType(derived, [other, element])));
    }

    [Fact]
    public void ANestedCollectionClosesItsElementWithTheEnclosingInstantiation()
    {
        var first = new ClassType("First", "Probe", null, null, null);
        var second = new ClassType("Second", "Probe", null, null, null);
        var (outer, keys, values) = Map();
        var instantiation = new ConstructedType(outer, [first, second]);

        Assert.Same(first, EnumerableElement.Of(new ConstructedType(keys, [], instantiation)));
        Assert.Same(second, EnumerableElement.Of(new ConstructedType(values, [], instantiation)));
    }

    [Fact]
    public void ABaseNestedInAnotherInstantiationOfTheSameTypeClosesThroughBoth()
    {
        var first = new ClassType("First", "Probe", null, null, null);
        var second = new ClassType("Second", "Probe", null, null, null);
        var (outer, keys, _) = Map();
        var swapped = new ConstructedType(outer, [outer.TypeParametersList[1], outer.TypeParametersList[0]]);
        var derived = new ClassType("Derived", "Probe", null, outer, null)
        {
            BaseType = new ConstructedType(keys, [], swapped),
        };

        var element = EnumerableElement.Of(new ConstructedType(derived, [], new ConstructedType(outer, [first, second])));

        Assert.Same(second, element);
    }

    [Fact]
    public void ANestedGenericsOwnArgumentIsReadOutsideItsEnclosingInstantiation()
    {
        var first = new ClassType("First", "Probe", null, null, null);
        var second = new ClassType("Second", "Probe", null, null, null);
        var (outer, _, _) = Map();
        var nested = new ClassType("Nested<>", "Probe", null, outer, null);
        nested.BaseAbstractTypes.Add(new ConstructedType(Enumerable(), [Parameter(nested, "TOwn")]));
        var swapped = new ConstructedType(outer, [outer.TypeParametersList[1], outer.TypeParametersList[0]]);
        var derived = new ClassType("Derived", "Probe", null, outer, null)
        {
            BaseType = new ConstructedType(nested, [outer.TypeParametersList[0]], swapped),
        };

        var element = EnumerableElement.Of(new ConstructedType(derived, [], new ConstructedType(outer, [first, second])));

        Assert.Same(first, element);
    }

    [Fact]
    public void AnInheritedNamesakeAndGetEnumeratorDoNotEstablishEnumerableConformance()
    {
        var element = new ClassType("Element", "Probe", null, null, null);
        var namesake = new AbstractType("IEnumerable<>", "Probe", null, null, null);
        _ = Parameter(namesake, "TElement");
        var baseClass = new ClassType("Base<>", "Probe", null, null, null);
        var slot = Parameter(baseClass, "T");
        baseClass.BaseAbstractTypes.Add(new ConstructedType(namesake, [slot]));
        var cursor = new ClassType("Cursor", "Probe", null, null, null);
        var boolean = new ClassType("Boolean", "Standard", null, null, null);
        var publicMember = new MemberModifiers { Accessibility = Accessibility.Public };
        cursor.MethodsList.Add(new Method("MoveNext", boolean, [], publicMember) { DeclaringType = cursor, Scope = new MethodScope(cursor.Scope) });
        cursor.PropertiesList.Add(new Property("Current", element, publicMember)
        {
            DeclaringType = cursor,
            Scope = new MemberScope(cursor.Scope),
            Getter = new PropertyAccessor { IsAuto = true },
        });
        baseClass.MethodsList.Add(new Method("GetEnumerator", cursor, [], publicMember) { DeclaringType = baseClass, Scope = new MethodScope(baseClass.Scope) });

        var derived = new ClassType("Derived", "Probe", null, null, null)
        {
            BaseType = new ConstructedType(baseClass, [element]),
        };

        Assert.Null(EnumerableElement.Of(derived));
    }

    [Theory]
    [InlineData("itself")]
    [InlineData("refined")]
    [InlineData("alias")]
    public void AFlagsEnumIsItsOwnLoopElementWithoutBecomingASequence(string shape)
    {
        var flags = HandBuiltModel.Enum("Access", new ClassType("Int32", "Standard", null, null, null));
        flags.IsFlags = true;
        IMistType collection = shape switch
        {
            "refined" => HandBuiltModel.Refined(flags),
            "alias" => new TypeAlias("Named", "Probe", new Scope(null), null, null!) { AliasedType = flags },
            _ => flags,
        };

        Assert.Same(flags, EnumerableElement.OfLoop(collection));
        Assert.Null(EnumerableElement.Of(collection));
    }

    [Fact]
    public void TheLoopAnswersForEverythingElseAsTheSequenceQuestionDoes()
    {
        var element = new ClassType("Element", "Probe", null, null, null);
        var array = new ConstructedType(new ClassType("Array<,>", "Standard", null, null, null), [element]);
        var ordinary = HandBuiltModel.Enum("Day", new ClassType("Int32", "Standard", null, null, null));

        Assert.Same(element, EnumerableElement.OfLoop(array));
        Assert.Null(EnumerableElement.OfLoop(ordinary));
    }

    private static (ClassType Outer, ClassType Keys, ClassType Values) Map()
    {
        var outer = new ClassType("Map<,>", "Probe", null, null, null);
        var key = Parameter(outer, "TKey");
        var value = Parameter(outer, "TValue");
        var enumerable = Enumerable();
        var keys = new ClassType("Keys", "Probe", null, outer, null);
        keys.BaseAbstractTypes.Add(new ConstructedType(enumerable, [key]));
        var values = new ClassType("Values", "Probe", null, outer, null);
        values.BaseAbstractTypes.Add(new ConstructedType(enumerable, [value]));

        return (outer, keys, values);
    }

    private static AbstractType Enumerable()
    {
        var enumerable = new AbstractType("IEnumerable<>", "Standard", null, null, null);
        _ = Parameter(enumerable, "TElement");
        return enumerable;
    }

    private static TypeParameter Parameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}