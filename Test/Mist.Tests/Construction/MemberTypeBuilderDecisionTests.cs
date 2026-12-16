using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// The decisions <see cref="MemberTypeBuilder"/> makes for every member-bearing type that no other test
/// reaches directly: accessibility takes no part in recording an entry point, and a bare <c>ref</c>
/// writes no ownership tier.
/// </summary>
[Trait("Tier", "1")]
public sealed class MemberTypeBuilderDecisionTests
{
    /// <summary>
    /// top-level-statements defines a Static_Main_Method as <c>static void Main()</c> or
    /// <c>static void Main(string[] args)</c>, with no access modifier, and full-accessibility-model
    /// Requirement 5.3 makes an unmodified class member private. A private <c>Main</c> is therefore
    /// the spec's own spelling of an entry point, and no access level may keep one off the record.
    /// </summary>
    [Theory]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Internal)]
    [InlineData(Accessibility.Protected)]
    public void ANonPublicStaticMainIsRecordedAsAnEntryPoint(Accessibility accessibility)
    {
        var model = new HandBuiltModel();
        var program = HandBuiltModel.Class("Program");
        program.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var main = new Method("Main", model.Type("Void"), [], new MemberModifiers { IsStatic = true, Accessibility = accessibility });
        program.MethodsList.Add(main);

        EntryPointRecorder.Record(program);

        Assert.Same(main, Assert.Single(program.Assembly.EntryPoints));
    }

    /// <summary>
    /// ownership-v2 Requirement 9.9, restated by ownership-v3 Requirement 9.4: a bare <c>ref</c> carries
    /// no ownership. The specifier shares the grammar's <c>OwnershipSpecifier</c> rule with the tiers,
    /// so it reaches the same resolution and must come out as the tier nothing was written for.
    /// </summary>
    [Fact]
    public void ABareRefSpecifierResolvesToNoOwnershipTier()
    {
        Assert.Equal(OwnershipKind.Unrestricted, MemberTypeBuilder.ResolveOwnership(new RefSpecifierOwnershipSpecifierNode()));
    }

    /// <summary>
    /// Reaches the protected recording step without a builder: the class is never instantiated, so
    /// its constructor's collaborators are never needed.
    /// </summary>
    private sealed class EntryPointRecorder : MemberTypeBuilder
    {
        private EntryPointRecorder()
            : base(null!, null!)
        {
        }

        public static void Record(MemberType typeDef)
        {
            RecordEntryPointIfPresent(typeDef);
        }
    }
}