using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StampCandidateReachTests
{
    [Fact]
    public void KeyingTheStandardLibrarysOpenEnumeratorReachesNoArrayEnumerator()
    {
        var model = new ProgramModelClass();
        var array = new ClassType("Array<,>", "Standard", new Scope(null), null, null);
        var element = new TypeParameter("TValue", 0, array.Scope, array);
        var size = new TypeParameter("SourceSize", 1, array.Scope, array);
        array.TypeParametersList.AddRange([element, size]);
        var enumerator = new StructType("Enumerator", "Standard", array.Scope, array, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var open = model.TypeInterner.GetOrCreateConstructedType(enumerator, [], model.TypeInterner.GetOrCreateConstructedType(array, [element, size]));
        ArrayEnumeration.Reset();

        var candidates = StampInstantiations.Candidates(model);

        Assert.Contains(open, candidates);
        Assert.False(ArrayEnumeration.Used());
        Assert.Equal("MistArrayEnumerator<TValue>", TypeNameEmitter.Emit(open));
        Assert.True(ArrayEnumeration.Used());
    }

    [Fact]
    public void KeyingAClosedEnumeratorThatDeclaresADefaultReachesNoArrayEnumerator()
    {
        var model = new ProgramModelClass();
        var integer = HandBuiltModel.Class("Number");
        var (_, open) = SizeOpenArray(model, integer);
        var enumerator = (StructType)((ConstructedType)open).Definition;
        enumerator.FieldsList.Add(new Field("index", integer, default, default) { DeclaringType = enumerator, Initializer = HandBuiltModel.Literal(integer, -1) });
        var array = model.TypeInterner.GetOrCreateConstructedType((ClassType)enumerator.DeclaringType!, [integer, integer]);
        var closed = model.TypeInterner.GetOrCreateConstructedType(enumerator, [], array);
        ArrayEnumeration.Reset();

        var candidates = StampInstantiations.Candidates(model);

        Assert.Contains(candidates, type => type.FullyQualifiedName == closed.FullyQualifiedName);
        Assert.False(ArrayEnumeration.Used());
    }

    [Fact]
    public void AnOpenConstructionOverAnAnonymousTypeIsNoCandidateBecauseNoRegistrationCanNameIt()
    {
        var model = new ProgramModelClass();
        var integer = HandBuiltModel.Class("Number");
        var (named, namedEnumerator) = SizeOpenArray(model, integer);
        _ = SizeOpenArray(model, model.TypeInterner.GetOrCreateAnonymousType(["X"], [integer]));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using(EmissionDiagnostics.Enter(diagnostics))
        {
            Assert.Equal<IMistType>([namedEnumerator, named], StampInstantiations.Candidates(model));
        }

        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ADefaultDeclaredByAnEnumeratorIsNotClosedOverAnAnonymousElementBecauseNoRegistrationCanNameIt()
    {
        var model = new ProgramModelClass();
        var integer = HandBuiltModel.Class("Number");
        var (_, open) = SizeOpenArray(model, integer);
        var enumerator = (StructType)((ConstructedType)open).Definition;
        enumerator.FieldsList.Add(new Field("index", integer, default, default) { DeclaringType = enumerator, Initializer = HandBuiltModel.Literal(integer, -1) });
        _ = model.TypeInterner.GetOrCreateConstructedType(
            (ClassType)enumerator.DeclaringType!, [model.TypeInterner.GetOrCreateAnonymousType(["X"], [integer]), integer]);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using(EmissionDiagnostics.Enter(diagnostics))
        {
            Assert.DoesNotContain(StampInstantiations.Candidates(model), AnonymousTypeArguments.HasNoName);
        }

        Assert.Empty(diagnostics.Admitted);
    }

    private static (IMistType Array, IMistType Enumerator) SizeOpenArray(ProgramModelClass model, IMistType element)
    {
        var array = new ClassType("Array<,>", "Standard", new Scope(null), null, null);
        var size = new TypeParameter("SourceSize", 1, array.Scope, array);
        array.TypeParametersList.AddRange([new TypeParameter("TValue", 0, array.Scope, array), size]);
        var enumerator = new StructType("Enumerator", "Standard", array.Scope, array, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var closing = model.TypeInterner.GetOrCreateConstructedType(array, [element, size]);
        return (closing, model.TypeInterner.GetOrCreateConstructedType(enumerator, [], closing));
    }
}