using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class WholeDeclarationClosingTests
{
    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void ASeedClosesAnUncalledMemberAndItsNestedBody(bool onlyMethodArgument, bool relevant, bool anonymousShape)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var element = DeclarationFragments.Parameter(cell, cell.Scope, "Element");
        cell.FieldsList.Add(new Field("Stored", element, OwnershipKind.Unrestricted, default) { DeclaringType = cell });

        var holder = HandBuiltModel.Class("Holder<>");
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        var voidType = HandBuiltModel.Struct("Void");
        var uncalledScope = new MethodScope(holder.Scope);
        IMistType inferred = new ConstructedType(cell, [parameter]);
        if(anonymousShape)
        {
            inferred = new AnonymousType(["Value"], [inferred]);
        }

        var localFunction = new Method("Local", voidType, [], default)
        {
            Scope = new MethodScope(new BodyScope(uncalledScope)),
            Body = HandBuiltModel.Block(new ExpressionStatement(HandBuiltModel.Literal(inferred))),
        };
        var uncalled = new Method("Uncalled", voidType, [], default)
        {
            Scope = uncalledScope,
            Body = HandBuiltModel.Block(new LocalFunctionStatement(localFunction, [])),
            DeclaringType = holder,
        };
        holder.MethodsList.Add(uncalled);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = relevant ? SubstructuralDiscipline.Relevant : SubstructuralDiscipline.None };
        var interner = new TypeInterner();
        var opening = interner.GetOrCreateConstructedType(holder, [argument]);
        var entry = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Name", voidType);
        _ = DeclarationFragments.Parameter(entry, entry.Scope, "A");
        var first = HandBuiltModel.Node(40);
        var repeated = HandBuiltModel.Node(50);
        ClosingUse seed = onlyMethodArgument
            ? new CallableUse(new MemberClosing(entry.Scope, TypeSubstitution.ForMethod(entry, [opening]), first))
            : new TypeUse(opening, first, null);
        ClosingUse later = new TypeUse(opening, repeated, null);
        var uses = ClosingDependencies.InBodies([new SourceRoot(uncalled.Body, holder, MistAssembly.Synthetic, uncalled)]).ToList();
        var closings = new DeclarationClosings(new ClosingDependencies(uses), interner).Reach([later, seed]);
        var findings = ClosedContainment.FindViolations(closings, interner).ToList();

        if(relevant)
        {
            var finding = Assert.Single(findings);
            Assert.Same(first, finding.Node);
            Assert.Same(cell, finding.Violation.Container.Definition);
        }
        else
        {
            Assert.Empty(findings);
        }
    }
}