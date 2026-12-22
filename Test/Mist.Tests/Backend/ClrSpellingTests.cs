// Tier 3 (Component): the one table from an intrinsic Standard type to the CLR name the emitter writes
// for it, held against the real Standard sources so a new intrinsic type without a spelling fails here
// rather than as a Roslyn error against generated code. The emitted text is asserted because a bare name
// and a full one print the same.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ClrSpellingTests
{
    [Fact]
    [Trait("Tier", "3")]
    public void EveryTopLevelIntrinsicTypeStandardDeclaresIsListed()
    {
        var model = StandardModelProbe.Build("", out _);
        var unlisted = model.StandardAssembly!.CompilationUnits
            .SelectMany(unit => unit.Types)
            .OfType<ConcreteType>()
            .Where(type => type.IsIntrinsic && !ClrSpelling.IsListed(type))
            .Select(type => type.FullyQualifiedName)
            .ToList();

        Assert.True(unlisted.Count == 0, "Intrinsic types with no CLR spelling:\n" + string.Join("\n", unlisted));
    }

    [Fact]
    [Trait("Tier", "3")]
    public void EveryListedNameIsAStandardDeclaration()
    {
        var model = StandardModelProbe.Build("", out _);
        var unknown = ClrSpelling.MistNames.Where(name => !model.TypesByFQN.ContainsKey(name)).ToList();

        Assert.True(unknown.Count == 0, "Listed names Standard does not declare:\n" + string.Join("\n", unknown));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32", "int")]
    [InlineData("String", "string")]
    public void AKeywordAliasIsWrittenAsTheKeyword(string name, string expected)
    {
        var type = new HandBuiltModel().Type(name);
        type.Modifiers = new MemberModifiers { IsIntrinsic = true };

        Assert.Equal(expected, TypeNameEmitter.Emit(type));
    }
}