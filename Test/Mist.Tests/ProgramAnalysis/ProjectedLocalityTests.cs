using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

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
        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope([owner], roots, [], []), model.Interner);

        var actual = inference.Of(method);

        Assert.Equal(ordinary, actual.Local);
        Assert.False(actual.Pure);
    }

    [Theory]
    [InlineData("effect on every projection", true)]
    [InlineData("effect only on the owned projection", false)]
    [InlineData("different operation on each projection", false)]
    [InlineData("local helper refused on one projection", false)]
    [InlineData("effect the ordinary projection lacks", false)]
    [InlineData("effect in a member the ordinary projection omits", true)]
    public void AWrittenLocalIsRefusedWhereEveryProjectionDeclaringTheMemberBreaksIt(string shape, bool refused)
    {
        var model = new HandBuiltModel();
        var source = Projection("Vault<>", null, OwnershipKind.Owned, undisciplined: false);
        var borrowed = Projection("Vault<borrowed>", source, OwnershipKind.Borrowed, undisciplined: false);
        source.StorageProjections.Add(OwnershipKind.Borrowed, borrowed);
        var ordinary = Projection("Vault<ordinary>", source, OwnershipKind.Unrestricted, undisciplined: true);
        var effect = new Method("Effect", model.Type("Void"), [], new MemberModifiers { IsStatic = true });
        var reportSyntax = HandBuiltModel.Node(1);
        var helperSyntax = HandBuiltModel.Node(2);
        var shared = HandBuiltModel.Node(3);
        var roots = new List<SourceRoot>();

        Method declare(ClassType owner, SyntaxNode syntax, string name, params (SyntaxNode At, Method Callee)[] calls)
        {
            var body = HandBuiltModel.Block([.. calls.Select(call => new ExpressionStatement(new InvocationExpression(
                call.At, new MethodReferenceExpression(call.At, call.Callee), [], call.Callee.ReturnType, call.Callee, [])))]);
            var method = new Method(name, model.Type("Void"), [], new MemberModifiers { IsLocal = true })
            {
                Body = body,
                DeclarationNode = syntax,
                DeclaringType = owner,
            };
            owner.MethodsList.Add(method);
            roots.Add(new SourceRoot(body, owner, MistAssembly.Synthetic, method));
            return method;
        }

        switch(shape)
        {
            case "effect on every projection":
                _ = declare(source, reportSyntax, "Report", (shared, effect));
                _ = declare(borrowed, reportSyntax, "Report", (shared, effect));
                break;
            case "effect only on the owned projection":
                _ = declare(source, reportSyntax, "Report", (shared, effect));
                _ = declare(borrowed, reportSyntax, "Report");
                break;
            case "different operation on each projection":
                _ = declare(source, reportSyntax, "Report", (shared, effect));
                _ = declare(borrowed, reportSyntax, "Report", (HandBuiltModel.Node(4), effect));
                break;
            case "local helper refused on one projection":
                _ = declare(source, reportSyntax, "Report", (shared, declare(source, helperSyntax, "Helper", (HandBuiltModel.Node(5), effect))));
                _ = declare(borrowed, reportSyntax, "Report", (shared, declare(borrowed, helperSyntax, "Helper", (HandBuiltModel.Node(6), effect))));
                break;
            case "effect the ordinary projection lacks":
                _ = declare(source, reportSyntax, "Report", (shared, effect));
                _ = declare(borrowed, reportSyntax, "Report", (shared, effect));
                _ = declare(ordinary, reportSyntax, "Report");
                break;
            default:
                _ = declare(source, reportSyntax, "Report", (shared, effect));
                _ = declare(ordinary, helperSyntax, "Other");
                break;
        }

        var reported = model.Analyze(new PurityAnalyzer(), roots, [source, borrowed, ordinary]);

        Assert.Equal(refused ? [ProgramAnalysisDiagnostics.PureScopeCallsImpure.Number] : Array.Empty<DiagnosticNumber>(), reported.Select(diagnostic => diagnostic.Number));
    }

    private static ClassType Projection(string name, ClassType? source, OwnershipKind mode, bool undisciplined)
    {
        var projection = new ClassType(name, "Probe", HandBuiltModel.Class("Host").Scope, null, null)
        {
            ProjectionSource = source,
            ProjectionMode = mode,
            IsUndisciplinedProjection = undisciplined,
        };
        projection.TypeParametersList.Add(new TypeParameter("T", 0, projection.Scope, projection) { ProjectedOwnership = mode });
        return projection;
    }
}