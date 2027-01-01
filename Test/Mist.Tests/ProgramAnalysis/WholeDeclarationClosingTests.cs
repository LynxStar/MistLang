using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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
    [Fact]
    public void SurveyingAnArrayStillChecksFindWithoutPublishingAnOptionalForTheEnclosingParameter()
    {
        var built = new HandBuiltModel();
        var array = built.Type("Array<,>");
        array.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var element = DeclarationFragments.Parameter(array, array.Scope, "Element");
        _ = DeclarationFragments.Parameter(array, array.Scope, "Length");
        var unit = built.Type("Void");
        _ = DeclarationFragments.Method(array, "Find", new UnionType([element, unit]));
        var holder = HandBuiltModel.Class("Holder<>");
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        var integer = built.Type("Int32");
        var values = new ConstructedType(array, [parameter, integer]);
        _ = DeclarationFragments.Method(holder, "Values", values);
        var seed = new TypeUse(new ConstructedType(holder, [integer]), HandBuiltModel.Node(), null);

        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies([]), built.Interner).Reach([seed]).ToList();

        Assert.Contains(reached, use => use.Type is UnionType union && union.Constituents.Contains(integer));
        Assert.DoesNotContain(built.Interner.UnionTypes, union => union.Constituents.Contains(parameter));
    }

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
        var closings = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner).Reach([later, seed]);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATypeClosingInsideAGenericMethodDoesNotCloseThatMethod(bool calledOnResource)
    {
        var interner = new TypeInterner();
        var pair = HandBuiltModel.Class("Pair<,>");
        var first = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        ClosingFragments.AddStorage(pair, "First", first, property: false);
        var owner = HandBuiltModel.Class("Owner<>");
        var t = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var method = DeclarationFragments.Method(owner, "M", HandBuiltModel.Struct("Int32"));
        var v = DeclarationFragments.Parameter(method, method.Scope, "V");
        var relevant = HandBuiltModel.Class("Resource");
        relevant.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var other = new TypeUse(new ConstructedType(owner, [relevant]), HandBuiltModel.Node(10), method.Scope);
        var pairUse = new TypeUse(new ConstructedType(pair, [t, v]), HandBuiltModel.Node(20), method.Scope);
        var at = HandBuiltModel.Node(30);
        var receiver = new ConstructedType(owner, [calledOnResource ? relevant : HandBuiltModel.Struct("Int32")]);
        var substitution = TypeSubstitution.ForReceiver(receiver).Extend(TypeSubstitution.ForMethod(method, [HandBuiltModel.Class("Text")]));
        var call = new CallableUse(new MemberClosing(method.Scope, substitution, at));
        ClosingUse[] uses = [other, pairUse, call];

        var findings = ClosedContainment.FindViolations(new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner).Reach(uses), interner);

        if(calledOnResource)
        {
            Assert.Same(at, Assert.Single(findings).Node);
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

        var closings = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner).Reach([call]);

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

        var closings = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies([getter]), interner).Reach([access]);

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

        var closings = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies([]), interner)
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

        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner).Reach([seed]).Take(bound).Count();

        Assert.InRange(reached, 1, bound - 1);
    }

    [Fact]
    public void AnArgumentWhoseDisciplineChangesOnAPassThroughIsJudgedAfterTheChange()
    {
        var relevant = HandBuiltModel.Class("R");
        relevant.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var box = HandBuiltModel.Class("Box<>");
        var element = DeclarationFragments.Parameter(box, box.Scope, "X");
        box.FieldsList.Add(new Field("Value", element, OwnershipKind.Unrestricted, default) { DeclaringType = box });
        var phantom = HandBuiltModel.Class("Ph<>");
        _ = DeclarationFragments.Parameter(phantom, phantom.Scope, "X");
        var program = HandBuiltModel.Class("Program");
        var voidType = HandBuiltModel.Struct("Void");
        var grow = DeclarationFragments.Method(program, "Grow", voidType);
        var t = DeclarationFragments.Parameter(grow, grow.Scope, "T");
        var pass = DeclarationFragments.Method(program, "H", voidType);
        var u = DeclarationFragments.Parameter(pass, pass.Scope, "U");
        var interner = new TypeInterner();
        ClosingUse[] uses =
        [
            new TypeUse(new ConstructedType(box, [t]), HandBuiltModel.Node(20), grow.Scope),
            new CallableUse(new MemberClosing(pass.Scope, TypeSubstitution.ForMethod(pass, [new TupleType([relevant, t])]), HandBuiltModel.Node(21), grow.Scope)),
            new CallableUse(new MemberClosing(grow.Scope, TypeSubstitution.ForMethod(grow, [u]), HandBuiltModel.Node(30), pass.Scope)),
        ];
        var padded = interner.GetOrCreateConstructedType(phantom, [interner.GetOrCreateTupleType([relevant, HandBuiltModel.Struct("Int32")])]);
        var at = HandBuiltModel.Node(10);
        var seed = new CallableUse(new MemberClosing(pass.Scope, TypeSubstitution.ForMethod(pass, [padded]), at));
        var expected = interner.GetOrCreateConstructedType(box, [interner.GetOrCreateTupleType([relevant, padded])]);
        var identities = new ClosingIdentity();

        var findings = ClosedContainment.FindViolations(new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner).Reach([seed]), interner).ToList();

        Assert.Contains(findings, finding => ReferenceEquals(finding.Node, at) && identities.Same(finding.Violation.Container, expected));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeveralGrowingRecursiveCallsReachFewInstantiations(bool mutual)
    {
        const int budget = 5000;
        var relevant = HandBuiltModel.Class("RelP<>");
        relevant.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        _ = DeclarationFragments.Parameter(relevant, relevant.Scope, "X");
        var ordinary = HandBuiltModel.Class("Ord<>");
        _ = DeclarationFragments.Parameter(ordinary, ordinary.Scope, "X");
        var phantom = HandBuiltModel.Class("Ph<>");
        _ = DeclarationFragments.Parameter(phantom, phantom.Scope, "X");
        var program = HandBuiltModel.Class("Program");
        var voidType = HandBuiltModel.Struct("Void");
        var first = DeclarationFragments.Method(program, "F", voidType);
        var t = DeclarationFragments.Parameter(first, first.Scope, "T");
        var second = mutual ? DeclarationFragments.Method(program, "G", voidType) : first;
        var u = mutual ? DeclarationFragments.Parameter(second, second.Scope, "U") : t;
        IMistType[] fromFirst = mutual
            ? [new ConstructedType(relevant, [t]), new TupleType([t, HandBuiltModel.Struct("Int32")])]
            : [new ConstructedType(ordinary, [t]), new ConstructedType(relevant, [t]), new ConstructedType(phantom, [t])];
        IMistType[] fromSecond = mutual ? [new ConstructedType(ordinary, [u]), new UnionType([u, HandBuiltModel.Class("Text")])] : [];
        List<ClosingUse> uses = [new TypeUse(new ConstructedType(phantom, [t]), HandBuiltModel.Node(20), first.Scope)];
        uses.AddRange(fromFirst.Select(argument =>
            new CallableUse(new MemberClosing(second.Scope, TypeSubstitution.ForMethod(second, [argument]), HandBuiltModel.Node(21), first.Scope))));
        uses.AddRange(fromSecond.Select(argument =>
            new CallableUse(new MemberClosing(first.Scope, TypeSubstitution.ForMethod(first, [argument]), HandBuiltModel.Node(22), second.Scope))));
        var seed = new CallableUse(new MemberClosing(first.Scope, TypeSubstitution.ForMethod(first, [HandBuiltModel.Struct("Int32")]), HandBuiltModel.Node(10)));

        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), new TypeInterner()).Reach([seed]).Take(budget).Count();

        Assert.InRange(reached, 1, budget - 1);
    }
}