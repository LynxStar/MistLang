using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ProjectedLocalityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AProjectedMemberPublishesLocalityOnlyWhereItsElementCleanupPermitsIt(bool ordinary)
    {
        var model = new HandBuiltModel();
        var source = HandBuiltModel.Class("Vault<>");
        var owner = new ClassType("Vault<projection>", "Probe", source.Scope, null, null)
        {
            ProjectionSource = source,
            ProjectionMode = ordinary ? OwnershipKind.Unrestricted : OwnershipKind.Owned,
            IsUndisciplinedProjection = ordinary,
        };
        var element = new TypeParameter("T", 0, owner.Scope, owner) { ProjectedOwnership = owner.ProjectionMode };
        if(!ordinary)
        {
            element.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        }

        owner.TypeParametersList.Add(element);
        var integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsIntrinsic = true, IsReadonly = true };
        var counter = new Field("count", integer, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(counter);
        var body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
            new FieldReferenceExpression(HandBuiltModel.Node(), counter), HandBuiltModel.Literal(integer, 1), integer)));
        var parameter = new Parameter("item", element, new ParameterModifier { Ownership = owner.ProjectionMode });
        var method = new Method("Consume", model.Type("Void"), [parameter], new MemberModifiers { IsLocal = true })
        {
            Body = body,
            DeclarationNode = HandBuiltModel.Node(),
            DeclaringType = owner,
        };
        owner.MethodsList.Add(method);
        var roots = new[] { new SourceRoot(body, owner, MistAssembly.Synthetic, method) };
        var inference = new PurityInference(new AnalysisScope([owner], roots, [], []), model.Interner);

        var actual = inference.Of(method);

        Assert.Equal(ordinary, actual.Local);
        Assert.False(actual.Pure);
    }
}