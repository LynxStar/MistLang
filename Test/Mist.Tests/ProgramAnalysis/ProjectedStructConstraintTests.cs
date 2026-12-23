using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ProjectedStructConstraintTests
{
    [Theory]
    [InlineData(false, true, true, "MIST0178")]
    [InlineData(true, true, true, "MIST0178")]
    [InlineData(false, true, false, null)]
    [InlineData(false, false, true, null)]
    public void AClrExtensionsReceiverMustSatisfyItsBlocksStructConstraint(bool asGroup, bool constrained, bool mistEnum, string? expected)
    {
        var built = new HandBuiltModel();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        if(constrained)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        }

        var block = new ExtensionBlock("c", "Probe", new Scope(null), null) { ResolvedReceiverType = parameter };
        block.TypeParametersList.Add(parameter);
        IMistType given = mistEnum ? HandBuiltModel.Enum("Hue", built.Type("Int32")) : HandBuiltModel.Struct("Cell");
        var method = new Method("Size", built.Type("Int32"), [], new MemberModifiers { IsClrProjected = true })
        {
            ClosedBlock = block,
            BlockClosing = TypeSubstitution.ForParameters([parameter], [given]),
        };
        var receiver = HandBuiltModel.Literal(given);
        object use = asGroup
            ? new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, new FunctionType([], method.ReturnType))
            : FrameFragments.Call(method, receiver, 0);

        var required = new KeywordConstraint(TypeParameterConstraintKind.Struct);
        var refusals = ConstraintAnalyzer.ProjectedStructClosings(use)
            .Select(closing => ConstraintAnalyzer.Decide(closing, required, built.Interner, built.Model.Clones)?.Number.Value).OfType<string>();

        Assert.Equal(expected is null ? [] : [expected], refusals);
    }
}