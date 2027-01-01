using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Waits;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class GenericStorageTests
{
    [Fact]
    public void ACallbackAliasUsesTheCallingConventionOfItsStoredFunction()
    {
        var result = HandBuiltModel.Class("Item");
        var function = new FunctionType([], result);
        var alias = new TypeAlias("Read", "Test", null, null, new TypeAliasDeclarationNode()) { AliasedType = function };
        var storage = new FunctionStorage(new CsNamed("Test", "Reader"), true);
        var analysis = new AnalyzedProgram(new ClosedProgram(null, [], [], []), [], [function]);
        var representation = new Representation(analysis, ImmutableDictionary<IMistType, CsType>.Empty,
            ImmutableDictionary<IMistType, OptionalStorage>.Empty, ImmutableDictionary<MethodKey, CsSignature>.Empty,
            ImmutableDictionary<IMistType, FunctionStorage>.Empty.Add(function, storage), ImmutableDictionary<IMistType, TypeLayout>.Empty);

        Assert.Same(storage, representation.Function(alias));
        Assert.Null(representation.Function(result));
    }

    [Fact]
    public void IndependentlyClosedArraysOfNullableValuesCollideOnlyForTheSameElement()
    {
        var nullable = new CsNamed("System", "Nullable");
        CsArray array(string element)
        {
            return new CsArray(new CsConstructed(nullable, [new CsNamed("System", element)]));
        }

        Assert.True(Representation.SameParameters([array("Int32")], [array("Int32")]));
        Assert.False(Representation.SameParameters([array("Int32")], [array("Int64")]));
    }

    [Fact]
    public void AWaitingConstructorCompletesBeforeItsInstanceIsReturned()
    {
        var owner = HandBuiltModel.Class("Checkpoint");
        var constructor = new Constructor("Checkpoint", owner, [], default) { DeclaringType = owner };

        Assert.True(Representation.CompletesSynchronously(MethodKey.Plain(constructor)));
        Assert.False(Representation.CompletesSynchronously(MethodKey.Plain(new Method("Read", owner, [], default) { DeclaringType = owner })));
    }

    [Fact]
    public void AStorageProjectionUsesItsOriginalMetadataName()
    {
        var source = new ClassType("List<>", "Standard", null, null, null) { StoredByTarget = true };
        var projected = new ClassType("Projected<>", "Standard", null, null, null) { ProjectionSource = source };
        var closed = new ConstructedType(projected, [HandBuiltModel.Struct("Item")]);
        var item = new CsNamed("Test", "Item");

        var storage = Assert.IsType<CsConstructed>(SuppliedTypes.Closed(closed, _ => item));

        Assert.Equal(new CsNamed("System.Collections.Generic", "List"), storage.Definition);
        Assert.Same(item, Assert.Single(storage.Arguments));
    }

    [Fact]
    public void AClosedNestedTypeKeepsItsOuterArgumentsSeparate()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var nested = new StructType("Cursor<>", "Test", null, outer, null) { Assembly = MistAssembly.Ambient };
        var enclosing = new ConstructedType(outer, [HandBuiltModel.Struct("First")]);
        var closed = new ConstructedType(nested, [HandBuiltModel.Struct("Second")], enclosing);
        var owner = new CsConstructed(new CsNamed("Test", "Outer"), [new CsNamed("Test", "First")]);
        var second = new CsNamed("Test", "Second");

        var result = Assert.IsType<CsNested>(SuppliedTypes.Closed(closed, type => type == enclosing ? owner : second));

        Assert.Same(owner, result.Owner);
        Assert.Equal("Cursor", result.Name);
        Assert.Same(second, Assert.Single(result.Arguments));
    }

    [Fact]
    public void AClosedMethodSubstitutesOwnerAndMethodSlotsIndependently()
    {
        var owner = HandBuiltModel.Class("Reader<>");
        var element = new TypeParameter("T", 0, new(null), owner);
        var result = new TypeParameter("U", 0, new(null), null);
        owner.TypeParametersList.Add(element);
        var method = new Method("Map", result, [new Parameter("item", element)], default) { DeclaringType = owner };
        method.TypeParametersList.Add(result);
        var source = HandBuiltModel.Struct("Source");
        var target = HandBuiltModel.Struct("Target");

        var signature = new MethodKey(method, new ConstructedType(owner, [source]), [target]).Close();

        Assert.Same(source, Assert.Single(signature.Parameters));
        Assert.Same(target, signature.Result);
    }

    [Fact]
    public void OnlyAnEmptyClosingCanShareTheClrDefinition()
    {
        var owner = HandBuiltModel.Class("Tag<>");
        owner.TypeParametersList.Add(new TypeParameter("T", 0, new(null), owner));
        var argument = HandBuiltModel.Class("Item");
        var type = new ConstructedType(owner, [argument]);
        var table = new MemberTable(type, null, [], [], [], []);
        var closed = new ClosedType(type, owner, table, [], []);
        var item = new CsNamed("Probe", "Item");
        var names = new Dictionary<IMistType, CsType> { [argument] = item };

        var shared = Assert.IsType<CsConstructed>(Representation.SharedDefinition(closed, names));

        Assert.Equal(new CsNamed("Probe", "Tag"), shared.Definition);
        Assert.Same(item, Assert.Single(shared.Arguments));
        Assert.Null(Representation.SharedDefinition(closed with { IsView = true }, names));
        var field = new ClosedField(new Field("item", argument, default, default), argument, null);
        Assert.Null(Representation.SharedDefinition(closed with { Table = table with { Fields = [field] } }, names));
    }

    [Fact]
    public void ATypeArgumentInAnAttributeNamesTheRepresentedType()
    {
        var target = HandBuiltModel.Class("Converter");
        var literal = new TypeLiteralExpression(HandBuiltModel.Node(), target, HandBuiltModel.Class("Type"));
        var attribute = new DeclaredAttribute(HandBuiltModel.Node(), HandBuiltModel.Class("Mark"), [literal], [("Other", literal)]);
        var converter = new CsNamed("Example", "Converter");

        var result = CsAttribute.Of(attribute, type => type == target ? converter : new CsNamed("Example", "Mark"));

        Assert.Null(result.Arguments[0].Name);
        Assert.Equal("Other", result.Arguments[1].Name);
        Assert.All(result.Arguments, pair => Assert.Same(converter, Assert.IsType<CsTypeOf>(pair.Value).Type));
    }

    [Fact]
    public void ALongPackNestsConstructionAtTheSameBoundaryAsItsSignature()
    {
        var element = new CsNamed("System", "Int32");
        var type = Assert.IsType<CsConstructed>(TupleStorage.Of([.. Enumerable.Repeat(element, 15)]));
        var value = TupleStorage.Construct(type, [.. Enumerable.Range(0, 15).Select(i => new CsLiteral(i, element))]);

        Assert.Equal(8, type.Arguments.Length);
        Assert.Equal(8, value.Arguments.Length);
        var rest = Assert.IsType<CsNew>(value.Arguments[^1]);
        Assert.Same(type.Arguments[^1], rest.Type);
        Assert.Equal(7, Assert.IsType<CsLiteral>(rest.Arguments[0]).Value);
        var final = Assert.IsType<CsNew>(rest.Arguments[^1]);
        Assert.Equal(14, Assert.IsType<CsLiteral>(Assert.Single(final.Arguments)).Value);
    }

    [Fact]
    public void AnArrayCursorDoesNotNeedARepresentationForItsUnknownLength()
    {
        var model = new HandBuiltModel();
        var array = model.Type("Array<,>");
        var storage = new ConstructedType(array, [model.Type("Int32"), new UnknownValueType(model.Type("Int32"))]);
        var cursor = new StructType("Enumerator", "Standard", null, array, null) { Assembly = MistAssembly.Ambient };
        var closed = new ConstructedType(cursor, [], storage);
        var element = new CsNamed("System", "Int32");

        var nested = Assert.IsType<CsNested>(SuppliedTypes.Closed(closed, type => type == storage ? new CsArray(element) : throw new InvalidOperationException()));

        Assert.True(nested.Owner is CsConstructed { Definition.Name: "ReadOnlySpan", Arguments: [var item] } && item == element);
        Assert.Equal(Held.OnStackOnly, Representation.Holds(closed));
    }

    [Fact]
    public void ClosedMethodsWithDifferentParameterDutiesStayDistinct()
    {
        var owner = HandBuiltModel.Class("Consumer");
        var member = new Method("Use", owner, [new Parameter("item", owner)], default) { DeclaringType = owner };
        var receiving = MethodKey.Plain(member);
        var lending = receiving with { Retained = [0] };

        Assert.NotEqual(receiving, lending);
        Assert.Equal(lending, receiving with { Retained = [0] });
    }
}