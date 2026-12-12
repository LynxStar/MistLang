using Mist.Backends.CSharpTranspiler.Emitter;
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