using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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
}