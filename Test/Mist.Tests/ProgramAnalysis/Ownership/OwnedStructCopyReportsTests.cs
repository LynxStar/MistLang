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
    [InlineData(false)]
    [InlineData(true)]
    public void AnInsertedStructCopyNeedsACloneOrCopyableOwnedFields(bool hasClone)
    {
        var (type, _) = StructCopyDecisionTests.Unclonable();
        var structure = Assert.IsType<StructType>(Assert.IsType<ConstructedType>(type).Definition);
        var model = new HandBuiltModel();
        if(hasClone)
        {
            structure.MethodsList.Add(new Method("Clone", type, [], DeclarationFragments.Public)
            {
                DeclaringType = structure,
                ReturnOwnership = OwnershipKind.Owned,
                DeclaredThisTier = ThisTier.ReadonlyRef,
            });
        }

        var source = CheckFragments.Lent("source", "frozen", type);
        var input = new LocalReferenceExpression(HandBuiltModel.Node(23), source);
        var copy = new CloneExpression(HandBuiltModel.Node(37), input, copiesOwnedFields: true);
        var local = new LocalVariable("kept", type) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, copy));
        var method = new Method("Keep", model.Type("Void"), [source.Parameter!], new MemberModifiers { IsStatic = true }) { Body = body };

        var diagnostics = model.Analyze(new OwnershipCheckAnalyzer(), body, [structure], member: method);

        if(hasClone)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            var refused = Assert.Single(diagnostics);

            Assert.Same(D.NotClonable, refused.Descriptor);
            Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
            Assert.Contains("holds 'T', which cannot be cloned", refused.Message, StringComparison.Ordinal);
        }
    }
}