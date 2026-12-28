using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class TypePartsTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void CollectionPassesAnAliasCycleToReachABareNestedDeclarationsParameters()
    {
        var outer = UnknownViewDecisionTests.Generic("Outer<>", null, "T");
        var inner = UnknownViewDecisionTests.Generic("Inner<>", outer, "U");
        var alias = new TypeAlias("Alias", "Probe", null, null, new TypeAliasDeclarationNode());
        alias.AliasedType = new TupleType([alias, inner]);

        var found = TypeParameterOccurrences.In(alias);

        Assert.True(found.SetEquals([inner.TypeParametersList[0], outer.TypeParametersList[0]]));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void InferenceSeesTheQualifiedSpreadButDoesNotOpenTheAlias()
    {
        var owner = UnknownViewDecisionTests.Generic("Owner<>", null, "T");
        var parameter = owner.TypeParametersList[0];
        var qualified = new QualifiedType(new SpreadType(parameter), OwnershipKind.Borrowed);
        var alias = new TypeAlias("Alias", "Probe", null, null, new TypeAliasDeclarationNode()) { AliasedType = qualified };

        Assert.True(TypeArgumentInference.Mentions(qualified, parameter));
        Assert.False(TypeArgumentInference.Mentions(alias, parameter));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void CaptureListingSearchesPackElementsButSkipsTheirDomain()
    {
        var domain = HandBuiltModel.Class("Domain");
        var element = Capture(domain, "element");
        var other = Capture(domain, "other");
        var pack = new LiftedType(other.Value, new TypePackValue([element.Value]));

        Assert.True(TypeParameterOccurrences.BearsCapture(pack, capture => ReferenceEquals(capture, element)));
        Assert.False(TypeParameterOccurrences.BearsCapture(pack, capture => ReferenceEquals(capture, other)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void LeavingABodyRebuildsBothOccurrencesOfAnOwnerAndPreservesTheOtherCapture()
    {
        var domain = HandBuiltModel.Class("Domain");
        var local = Capture(domain, "local");
        var other = Capture(domain, "outer");
        var body = new LocalDeclarationStatement(new LocalVariable("item", domain), null) { Captures = [local] };
        var owner = new ConstructedType(HandBuiltModel.Class("Outer<>"), [local.Value]);
        var nested = new ConstructedType(HandBuiltModel.Class("Inner"), [], owner);
        var untouched = new ConstructedType(HandBuiltModel.Class("Box<>"), [other.Value]);
        var result = new NamedTupleType(new TupleType([nested, untouched]), ["item", "box"]);
        var function = new FunctionType([nested], result, isPure: true);

        var closed = Assert.IsType<FunctionType>(CaptureScope.Leaving(function, body, new TypeInterner()));

        Assert.True(closed.IsPure);
        var input = Assert.IsType<ConstructedType>(Assert.Single(closed.ParameterTypes));
        _ = Assert.IsType<RefinementArgument>(Assert.Single(input.Enclosing!.TypeArguments));
        var tuple = Assert.IsType<NamedTupleType>(closed.ReturnType);
        Assert.Same(result.ElementNames, tuple.ElementNames);
        Assert.Same(input, tuple.ElementTypes[0]);
        Assert.Same(untouched, tuple.ElementTypes[1]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ChangingAPackElementPreservesTheSpreadAndItsQualification()
    {
        var original = HandBuiltModel.Class("A");
        var changed = HandBuiltModel.Class("B");
        var spread = new SpreadType(new QualifiedType(original, OwnershipKind.Borrowed));
        var lifted = new LiftedType(original, new TypePackValue([spread]));
        const TypePart parts = TypePart.PackElement | TypePart.SpreadOperand | TypePart.Qualification;

        var result = TypeParts.Rewrite(lifted, parts, new TypeInterner(), part => ReferenceEquals(part, original) ? changed : part);

        var rewritten = Assert.IsType<LiftedType>(result);
        Assert.Same(original, rewritten.Type);
        var pack = Assert.IsType<TypePackValue>(rewritten.Value);
        var operand = Assert.IsType<SpreadType>(Assert.Single(pack.Elements)).Operand;
        var qualified = Assert.IsType<QualifiedType>(operand);
        Assert.Equal(OwnershipKind.Borrowed, qualified.Ownership);
        Assert.Same(changed, qualified.ReferentType);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RewritingAnArrayInADelegateSignatureKeepsBothRuntimeIdentities()
    {
        var element = HandBuiltModel.Class("A");
        var replacement = HandBuiltModel.Class("B");
        var array = new ConstructedType(HandBuiltModel.Class("Array<,>"), [element, new UnknownValueType(HandBuiltModel.Class("Int32"))], clrNonVectorArrayRank: 2);
        var nominal = HandBuiltModel.Class("Reader");
        var signature = new FunctionType([], array, clrDelegateType: nominal);

        var result = TypeParts.Rewrite(signature, TypePart.Structure, new TypeInterner(), part => ReferenceEquals(part, element) ? replacement : part);

        var rewritten = Assert.IsType<FunctionType>(result);
        Assert.Same(nominal, rewritten.ClrDelegateType);
        var returned = Assert.IsType<ConstructedType>(rewritten.ReturnType);
        Assert.Equal(2, returned.ClrNonVectorArrayRank);
        Assert.Same(replacement, returned.TypeArguments[0]);
    }

    private static SlotCapture Capture(MistType domain, string name)
    {
        return new SlotCapture(name, domain, domain, new LiteralExpression(HandBuiltModel.Node(), 3L, domain), 0);
    }
}