using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ClrReadonlyMethodProjectionTests
{
    [Theory]
    [InlineData(nameof(Counter.Peek), true)]
    [InlineData(nameof(Counter.Bump), false)]
    [InlineData(nameof(Counter.Make), false)]
    public void AStructMethodIsReadonlyExactlyWhenItsMetadataMarksIt(string name, bool isReadonly)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct(nameof(Counter));
        var resolver = new AmbientTypeResolver(
            new Dictionary<string, DeclaredType> { [AmbientTypeResolver.BuildFQN(typeof(Counter))] = owner },
            new Dictionary<string, IMistType> { ["System.Int32"] = built.Type("Int32") },
            built.Interner,
            new DiagnosticBag());

        MethodProjector.Project(owner, typeof(Counter), resolver);

        Assert.Equal(isReadonly, owner.MethodsList.Single(method => method.Name == name).Modifiers.IsReadonly);
    }

    private struct Counter
    {
        private int count;

        public readonly int Peek()
        {
            return count;
        }

        public int Bump()
        {
            return ++count;
        }

        public static Counter Make()
        {
            return default;
        }
    }
}