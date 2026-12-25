using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class CapturedReceiverDecisionTests
{
    private readonly TypeParameter type = new("T", 0, new Scope(null), null);

    [Fact]
    public void AnIterationBindingCanOwnMethodGroupStorage()
    {
        var local = new LocalVariable("held", type);
        var iteration = new ForEachStatement(local, Read(new LocalVariable("items", type)), HandBuiltModel.Block());

        Assert.Same(local, Assert.Single(CapturedReceivers.Bindings(iteration)));
    }

    [Fact]
    public void AParameterOfAnExpressionLambdaCanOwnMethodGroupStorage()
    {
        var local = new LocalVariable("held", type);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [local], Read(local), null, false, type);

        Assert.Same(local, Assert.Single(CapturedReceivers.Bindings(lambda)));
    }

    [Fact]
    public void AliasesShareTheMethodGroupStorageOfTheirOriginalLocal()
    {
        var local = new LocalVariable("origin", type);
        var first = new LocalVariable("first", type) { IsRef = true, Referent = Read(local) };
        var second = new LocalVariable("second", type) { IsRef = true, Referent = Read(first) };
        var untracked = new LocalVariable("external", type) { IsRef = true };

        Assert.Same(local, CapturedReceivers.StorageOwner(second));
        Assert.Null(CapturedReceivers.StorageOwner(untracked));
    }

    [Theory]
    [InlineData(ByRefDirection.None, false)]
    [InlineData(ByRefDirection.Ref, true)]
    [InlineData(ByRefDirection.In, false)]
    [InlineData(ByRefDirection.Out, false)]
    public void AWriteThroughAMutableGenericRefCanReplaceACapturedReceiver(ByRefDirection direction, bool needsRebind)
    {
        var parameter = new Parameter("held", type,
            new(IsReadonly: direction == ByRefDirection.In, IsRef: direction != ByRefDirection.None, Ownership: default, Direction: direction));
        var local = new LocalVariable(parameter.Name, type) { Parameter = parameter, IsRef = parameter.Modifier.IsRef };

        Assert.Equal(needsRebind, CapturedReceivers.CanRebindByRef(local));
    }

    [Fact]
    public void AReadonlyParameterCanSupplyTheLocationOfABoundReceiver()
    {
        var parameter = new Parameter("held", type,
            new(IsReadonly: true, IsRef: true, Ownership: default, Direction: ByRefDirection.In));
        var local = new LocalVariable(parameter.Name, type) { Parameter = parameter, IsRef = true, IsReadonly = true };

        Assert.True(BodyEmitter.BindsCapturedLocation(Read(local)));
    }

    [Theory]
    [InlineData("Span<,>", true, true)]
    [InlineData("Span<,>", false, true)]
    [InlineData("ReadOnlySpan<,>", true, true)]
    [InlineData("Array<,>", true, false)]
    public void GenericArraysUsedByViewsExposeTheirBackingStorage(string resultType, bool closed, bool tracked)
    {
        var built = new HandBuiltModel();
        var array = built.Interner.GetOrCreateConstructedType(built.Type("Array<,>"), [type]);
        var definition = built.Type(resultType);
        var result = closed ? (IMistType)built.Interner.GetOrCreateConstructedType(definition, [type]) : definition;

        Assert.Same(tracked ? type : null, CapturedReceivers.ArrayViewStorage(array, result));
    }

    [Theory]
    [InlineData("Span<,>", true)]
    [InlineData("ReadOnlySpan<,>", true)]
    [InlineData("Array<,>", false)]
    public void AViewRegistersTheStorageOfAConcreteStructClosing(string resultType, bool tracked)
    {
        var built = new HandBuiltModel();
        var slots = new HandBuiltSlots();
        var definition = HandBuiltModel.Struct("Cell<>");
        _ = HandBuiltSlots.Generic(definition, "N", slots.Int);
        var element = slots.Closed(definition, slots.Literal(20));
        var argument = slots.Closed(slots.Array, element, slots.Literal(1));
        var result = slots.Closed(built.Type(resultType), element, slots.Literal(1));

        Assert.Same(tracked ? element : null, CapturedReceivers.ArrayViewStorage(argument, result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AViewOmitsRegistrationForReferenceElementsAndIntrinsicScalars(bool reference)
    {
        var built = new HandBuiltModel();
        var scalar = HandBuiltModel.Struct("Scalar");
        scalar.Modifiers = new MemberModifiers { IsIntrinsic = true };
        IMistType element = reference ? HandBuiltModel.Class("Item") : scalar;
        var argument = built.Interner.GetOrCreateConstructedType(built.Type("Array<,>"), [element]);
        var result = built.Interner.GetOrCreateConstructedType(built.Type("Span<,>"), [element]);

        Assert.Null(CapturedReceivers.ArrayViewStorage(argument, result));
    }

    [Theory]
    [InlineData("Array<,>", "Int32", "struct", true, true)]
    [InlineData("Array<,>", "Index", "struct", true, true)]
    [InlineData("Array<,>", "Int32", "parameter", true, true)]
    [InlineData("Array<,>", "Int32", "class", false, false)]
    [InlineData("Array<,>", "Int32", "intrinsic", false, false)]
    [InlineData("Span<,>", "Int32", "struct", false, true)]
    [InlineData("ReadOnlySpan<,>", "Int32", "struct", false, false)]
    public void ReplacingAnElementCanDetachTheTargetOfABoundMethod(string collectionType, string indexType, string elementKind, bool arrayRebind, bool rebind)
    {
        var built = new HandBuiltModel();
        var slots = new HandBuiltSlots();
        var definition = HandBuiltModel.Struct("Cell<>");
        _ = HandBuiltSlots.Generic(definition, "N", slots.Int);
        var scalar = HandBuiltModel.Struct("Scalar");
        scalar.Modifiers = new MemberModifiers { IsIntrinsic = true };
        IMistType element = elementKind switch
        {
            "parameter" => type,
            "class" => HandBuiltModel.Class("Item"),
            "intrinsic" => scalar,
            _ => slots.Closed(definition, slots.Literal(20)),
        };
        var collection = slots.Closed(built.Type(collectionType), element, slots.Literal(1));
        var target = new IndexExpression(HandBuiltModel.Node(), Read(new LocalVariable("items", collection)),
            Read(new LocalVariable("position", built.Type(indexType))), element);

        Assert.Same(arrayRebind ? target : null, CapturedReceivers.ArrayRebindLocation(target));
        Assert.Equal(rebind, BodyEmitter.RebindsCapturedStorage(target));
    }

    [Theory]
    [InlineData("Span<,>", null, true)]
    [InlineData("ReadOnlySpan<,>", null, true)]
    [InlineData("Span<,>", true, true)]
    [InlineData("Span<,>", false, false)]
    public void ElementBindingUsesTheLocationWhenTheElementIsAReference(string collectionType, bool? indexerByRef, bool binds)
    {
        var built = new HandBuiltModel();
        var collection = built.Interner.GetOrCreateConstructedType(built.Type(collectionType), [type]);
        var index = Read(new LocalVariable("position", built.Type("Int32")));
        var element = new IndexExpression(HandBuiltModel.Node(), Read(new LocalVariable("items", collection)), index, type)
        {
            Indexer = indexerByRef is { } isRef ? new Indexer(type, [], new MemberModifiers { IsRef = isRef }) : null,
        };

        Assert.Equal(binds, BodyEmitter.BindsCapturedLocation(element));
    }

    [Theory]
    [InlineData(false, false, "int")]
    [InlineData(true, false, "ref int")]
    [InlineData(true, true, "ref readonly int")]
    public void IndexerSignaturesPreserveTheReturnLocation(bool byRef, bool readOnly, string expected)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var indexer = new Indexer(integer, [new Parameter("index", integer, default)],
            new MemberModifiers { IsRef = byRef, ReturnsReadonlyRef = readOnly });
        var writer = new CSharpWriter();

        IndexerEmitter.Emit(indexer, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag());

        Assert.StartsWith($"public {expected} this[int index]", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Int32")]
    [InlineData(true, "Index")]
    [InlineData(false, "Int32")]
    public void IntrinsicGenericArrayElementsCanSupplyMethodGroupStorage(bool array, string indexType)
    {
        var built = new HandBuiltModel();
        var collection = built.Interner.GetOrCreateConstructedType(built.Type(array ? "Array<,>" : "Span<,>"), [type]);
        var items = Read(new LocalVariable("items", collection));
        var index = Read(new LocalVariable("index", built.Type(indexType)));
        var element = new IndexExpression(HandBuiltModel.Node(), items, index, type);

        Assert.Same(array ? element : null, CapturedReceivers.ArrayLocation(element));
    }

    [Theory]
    [InlineData(true, "Int32", false, false)]
    [InlineData(true, "Index", false, false)]
    [InlineData(false, "Int32", false, false)]
    [InlineData(true, "Int32", true, null)]
    [InlineData(true, "Int32", false, true)]
    [InlineData(true, "Index", true, true)]
    public void ArrayAliasesTrackTheOriginalDeclaration(bool array, string indexType, bool readonlyRoot, bool? readonlyAlias)
    {
        var built = new HandBuiltModel();
        var collection = built.Interner.GetOrCreateConstructedType(built.Type(array ? "Array<,>" : "Span<,>"), [type]);
        var items = Read(new LocalVariable("items", collection));
        var index = Read(new LocalVariable("index", built.Type(indexType)));
        var element = new IndexExpression(HandBuiltModel.Node(), items, index, type);
        var first = new LocalVariable("first", type) { IsRef = true, IsReadonly = readonlyRoot, Referent = element };
        var receiver = readonlyAlias is { } readOnly
            ? new LocalVariable("second", type) { IsRef = true, IsReadonly = readOnly, Referent = Read(first) }
            : first;

        Assert.Same(array ? first : null, CapturedReceivers.ArrayAliasRoot(receiver));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void RefResultsCanCarryAnUnconstrainedGenericReceiversStorage(bool holder, bool referenceOnly, bool tracks)
    {
        var result = GenericResult(holder);
        if(referenceOnly)
        {
            type.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        }

        Assert.Equal(tracks, CapturedReceivers.CarriesReceiverStorage(result, throughReturn: true));
    }

    [Theory]
    [InlineData(true, ByRefDirection.Ref, true)]
    [InlineData(true, ByRefDirection.In, true)]
    [InlineData(true, ByRefDirection.Out, false)]
    [InlineData(true, ByRefDirection.None, false)]
    [InlineData(false, ByRefDirection.Ref, false)]
    public void RefResultRelaysCanUseTheArgumentsStorage(bool returnsRef, ByRefDirection direction, bool tracks)
    {
        var parameter = new Parameter("value", type,
            new(IsReadonly: direction == ByRefDirection.In, IsRef: direction != ByRefDirection.None, Ownership: default, Direction: direction));

        Assert.Equal(tracks, CapturedReceivers.NeedsSharedStorage(parameter, type, returnsRef));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void RefReturnsTrackTheAliasThatEvaluatesTheLocation(bool holder, bool byRef)
    {
        var result = GenericResult(holder);
        var built = new HandBuiltModel();
        var collection = built.Interner.GetOrCreateConstructedType(built.Type("Array<,>"), [result]);
        var items = Read(new LocalVariable("items", collection));
        var element = new IndexExpression(HandBuiltModel.Node(), items, HandBuiltModel.Literal(built.Type("Int32"), 0), result);
        var first = new LocalVariable("first", result) { IsRef = true, Referent = element };
        var alias = new LocalVariable("alias", result) { IsRef = true, Referent = Read(first) };

        var aliases = CapturedReceivers.ReturnedAliases(new ReturnStatement(Read(alias), result, byRef));

        if(byRef)
        {
            Assert.Same(first, Assert.Single(aliases));
        }
        else
        {
            Assert.Empty(aliases);
        }
    }

    private MistType GenericResult(bool holder)
    {
        if(!holder)
        {
            return type;
        }

        var definition = HandBuiltModel.Struct("Holder<>");
        definition.TypeParametersList.Add(new TypeParameter("Value", 0, definition.Scope, definition));
        return new ConstructedType(definition, [type]);
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}