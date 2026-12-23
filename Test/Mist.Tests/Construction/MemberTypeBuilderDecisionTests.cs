using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class MemberTypeBuilderDecisionTests
{
    /// <summary>
    /// top-level-statements spells a Static_Main_Method with no access modifier, and full-accessibility-model
    /// Requirement 5.3 makes an unmodified class member private, so a private <c>Main</c> is the spec's own
    /// spelling of an entry point.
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
    /// ownership-v2 Requirement 9.9, restated by ownership-v3 Requirement 9.4. The specifier shares the
    /// grammar's <c>OwnershipSpecifier</c> rule with the tiers, so it reaches the same resolution.
    /// </summary>
    [Fact]
    public void ABareRefSpecifierResolvesToNoOwnershipTier()
    {
        Assert.Equal(OwnershipKind.Unrestricted, MemberTypeBuilder.ResolveOwnership(new RefSpecifierOwnershipSpecifierNode()));
    }

    /// <summary>
    /// Reaches the protected recording step. Never instantiated, so its constructor's collaborators are never needed.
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