using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class OwnedStructCopyReportsTests
{
    [Theory]
    [InlineData("frozen", "none", true)]
    [InlineData("frozen", "declared", false)]
    [InlineData("frozen", "derived", true)]
    [InlineData("owned", "none", false)]
    public void AnInsertedStructCopyFromALeaseNeedsACloneOrCopyableOwnedFields(string tier, string clone, bool refused)
    {
        var (type, _) = StructCopyDecisionTests.Unclonable();
        var structure = Assert.IsType<StructType>(Assert.IsType<ConstructedType>(type).Definition);
        var model = new HandBuiltModel();
        var method = new Method("Clone", type, [], DeclarationFragments.Public)
        {
            DeclaringType = structure,
            ReturnOwnership = OwnershipKind.Owned,
            DeclaredThisTier = ThisTier.ReadonlyRef,
            IsDerivedClone = clone == "derived",
        };
        if(clone == "declared")
        {
            structure.MethodsList.Add(method);
        }
        else if(clone == "derived")
        {
            structure.DerivedClone = method;
        }

        var source = CheckFragments.Lent("source", tier, type);
        var input = new LocalReferenceExpression(HandBuiltModel.Node(23), source);
        var copy = new CloneExpression(HandBuiltModel.Node(37), input, copiesOwnedFields: true);
        var local = new LocalVariable("kept", type) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, copy));
        var keep = new Method("Keep", model.Type("Void"), [source.Parameter!], new MemberModifiers { IsStatic = true }) { Body = body };

        var diagnostics = model.Analyze(new OwnershipCheckAnalyzer(), body, [structure], member: keep);

        if(!refused)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var found = Assert.Single(diagnostics);

        Assert.Same(D.NotClonable, found.Descriptor);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
        Assert.Contains("holds 'T', which cannot be cloned", found.Message, StringComparison.Ordinal);
    }
}