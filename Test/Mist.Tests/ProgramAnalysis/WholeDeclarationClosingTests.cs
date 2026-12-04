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

    [Fact]
    public void AGenericLocalFunctionsClosingReachesTheUsesInItsOwnBody()
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var element = DeclarationFragments.Parameter(cell, cell.Scope, "Element");
        cell.FieldsList.Add(new Field("Stored", element, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var holder = HandBuiltModel.Class("Holder");
        var voidType = HandBuiltModel.Struct("Void");
        var enclosingScope = new MethodScope(holder.Scope);
        var localScope = new MethodScope(new BodyScope(enclosingScope));
        var parameter = new TypeParameter("U", 0, localScope, null);
        localScope.DeclareType("U", parameter);
        var local = new Method("Local", voidType, [], default)
        {
            Scope = localScope,
            Body = HandBuiltModel.Block(new ExpressionStatement(HandBuiltModel.Literal(new ConstructedType(cell, [parameter])))),
        };
        local.TypeParametersList.Add(parameter);
        var enclosing = new Method("Enclose", voidType, [], default)
        {
            Scope = enclosingScope,
            Body = HandBuiltModel.Block(new LocalFunctionStatement(local, [])),
            DeclaringType = holder,
        };
        holder.MethodsList.Add(enclosing);
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var interner = new TypeInterner();
        var at = HandBuiltModel.Node(40);
        var call = new CallableUse(new MemberClosing(localScope, TypeSubstitution.ForParameters([parameter], [resource]), at));
        var uses = ClosingDependencies.InBodies([new SourceRoot(enclosing.Body, holder, MistAssembly.Synthetic, enclosing)]).ToList();

        var closings = new DeclarationClosings(new ClosingDependencies(uses), interner).Reach([call]);

        var (node, violation) = Assert.Single(ClosedContainment.FindViolations(closings, interner));
        Assert.Same(at, node);
        Assert.Same(cell, violation.Container.Definition);
    }

    [Fact]
    public void AnExtensionPropertysClosingReachesTheUsesInItsAccessorBody()
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var element = DeclarationFragments.Parameter(cell, cell.Scope, "Element");
        cell.FieldsList.Add(new Field("Stored", element, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var block = new ExtensionBlock("self", "", new ExtensionScope(null), null);
        var parameter = DeclarationFragments.Parameter(block, block.Scope, "T");
        var property = new Property("Kept", HandBuiltModel.Struct("Int32"), DeclarationFragments.Public) { Scope = new MemberScope(block.Scope) };
        block.PropertiesList.Add(property);
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var interner = new TypeInterner();
        var at = HandBuiltModel.Node(40);
        var getter = new TypeUse(new ConstructedType(cell, [parameter]), HandBuiltModel.Node(10), new BodyScope(property.Scope));
        var access = new CallableUse(new MemberClosing(property.Scope, TypeSubstitution.ForParameters([parameter], [resource]), at));

        var closings = new DeclarationClosings(new ClosingDependencies([getter]), interner).Reach([access]);

        var (node, violation) = Assert.Single(ClosedContainment.FindViolations(closings, interner));
        Assert.Same(at, node);
        Assert.Same(cell, violation.Container.Definition);
    }

    [Fact]
    public void AnInstantiationIsClaimedByTheSeedInTheEarliestPathBeforeTheEarliestSpan()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        _ = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        var interner = new TypeInterner();
        var opening = interner.GetOrCreateConstructedType(holder, [HandBuiltModel.Class("Resource")]);
        var first = HandBuiltModel.Node(50, "a.mist");

        var closings = new DeclarationClosings(new ClosingDependencies([]), interner)
            .Reach([new TypeUse(opening, HandBuiltModel.Node(0, "b.mist"), null), new TypeUse(opening, first, null)]);

        Assert.Same(first, Assert.Single(closings, closing => ReferenceEquals(closing.Type, opening)).Node);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGrowingArgumentThatAlternatesDisciplinesReachesFinitelyManyInstantiations(bool throughMethod)
    {
        const int bound = 16;
        var relevant = HandBuiltModel.Class("Rel<>");
        relevant.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        _ = DeclarationFragments.Parameter(relevant, relevant.Scope, "X");
        var ordinary = HandBuiltModel.Class("Ord<>");
        _ = DeclarationFragments.Parameter(ordinary, ordinary.Scope, "X");
        var integer = HandBuiltModel.Struct("Int32");
        var interner = new TypeInterner();
        List<ClosingUse> uses = [];
        ClosingUse seed;
        if(throughMethod)
        {
            var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Grow", HandBuiltModel.Struct("Void"));
            var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
            var grown = new ConstructedType(ordinary, [new ConstructedType(relevant, [parameter])]);
            uses.Add(new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [grown]), HandBuiltModel.Node(20), method.Scope)));
            seed = new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [integer]), HandBuiltModel.Node(10)));
        }
        else
        {
            var node = HandBuiltModel.Class("Node<>");
            var parameter = DeclarationFragments.Parameter(node, node.Scope, "T");
            var next = new ConstructedType(node, [new ConstructedType(ordinary, [new ConstructedType(relevant, [parameter])])]);
            node.FieldsList.Add(new Field("Next", next, OwnershipKind.Unrestricted, default) { DeclaringType = node });
            seed = new TypeUse(interner.GetOrCreateConstructedType(node, [integer]), HandBuiltModel.Node(10), null);
        }

        var reached = new DeclarationClosings(new ClosingDependencies(uses), interner).Reach([seed]).Take(bound).Count();

        Assert.InRange(reached, 1, bound - 1);
    }
}