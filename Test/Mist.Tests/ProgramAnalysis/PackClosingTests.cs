using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PackClosingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SameNamedPackElementsDoNotMergeContainmentChecks(bool throughMethod, bool refusedFirst)
    {
        var resource = Resource("Disciplined", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var ordinary = Resource("Ordinary", default);
        var cell = Cell();
        var holder = HandBuiltModel.Class("Holder<>");
        var inner = new ClassType("Inner", "Probe", new Scope(holder.Scope), holder, null);
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Check", HandBuiltModel.Struct("Void"));
        var pack = throughMethod
            ? Pack(method, method.Scope, 1)
            : Pack(holder, holder.Scope, 1);
        var scope = throughMethod ? method.Scope : inner.Scope;
        var use = new TypeUse(new ConstructedType(cell, [pack.ElementAt(0)]), null, scope);
        var interner = new TypeInterner();
        var domain = HandBuiltModel.Class("TypePack");
        var refusedAt = HandBuiltModel.Node(refusedFirst ? 10 : 20);
        var admittedAt = HandBuiltModel.Node(refusedFirst ? 20 : 10);
        var closings = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies([use]), interner).Reach(
            [seedAt(ordinary, admittedAt), seedAt(resource, refusedAt), seedAt(resource, HandBuiltModel.Node(30))]);

        var finding = Assert.Single(ClosedContainment.FindViolations(closings, interner));

        Assert.Same(refusedAt, finding.Node);
        Assert.Same(cell, finding.Violation.Container.Definition);
        Assert.Same(resource, Assert.Single(finding.Violation.Container.TypeArguments));

        ClosingUse seedAt(ClassType element, Storm.Runtime.SyntaxNode at)
        {
            var argument = interner.LiftPack(domain, new TypePackValue([element]));
            return throughMethod
                ? new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [argument]), at))
                : new TypeUse(new ConstructedType(inner, [], new ConstructedType(holder, [argument])), at, null);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PackElementOrderDeterminesWhichClosingRefusesAComposite(bool refusedFirst)
    {
        var ordinary = Resource("Ordinary", default);
        var owned = Resource("Owned", new MemberModifiers { IsOwned = true });
        var builder = HandBuiltModel.Class("Builder");
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Check", HandBuiltModel.Struct("Void"));
        var pack = Pack(method, method.Scope, 2);
        var use = new TypeUse(new TupleType([pack.ElementAt(0), builder]), null, method.Scope);
        var interner = new TypeInterner();
        var domain = HandBuiltModel.Class("TypePack");
        var refusedAt = HandBuiltModel.Node(refusedFirst ? 10 : 20);
        var admittedAt = HandBuiltModel.Node(refusedFirst ? 20 : 10);
        var closings = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies([use]), interner).Reach(
            [seedAt(ordinary, owned, admittedAt), seedAt(owned, ordinary, refusedAt), seedAt(owned, ordinary, HandBuiltModel.Node(30))]);

        var finding = Assert.Single(OwnedFieldTypes.ClosedCompositeRefusals(closings, new CloneDerivation([])));

        Assert.Same(refusedAt, finding.Node);
        Assert.Same(owned, finding.Refusal.Owned);
        Assert.Same(builder, finding.Refusal.Member);

        CallableUse seedAt(ClassType first, ClassType second, Storm.Runtime.SyntaxNode at)
        {
            var argument = interner.LiftPack(domain, new TypePackValue([first, second]));
            return new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [argument]), at));
        }
    }

    [Fact]
    public void ARecursiveCallCanRotateSameNamedPackElementsUntilTheStoredOneIsDisciplined()
    {
        var resource = Resource("Disciplined", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var ordinary = Resource("Ordinary", default);
        var cell = Cell();
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Check", HandBuiltModel.Struct("Void"));
        var pack = Pack(method, method.Scope, 3);
        var scope = method.Scope;
        var interner = new TypeInterner();
        var domain = HandBuiltModel.Class("TypePack");
        var use = new TypeUse(new ConstructedType(cell, [pack.ElementAt(0)]), null, scope);
        var rotation = interner.LiftPack(domain, new TypePackValue([pack.ElementAt(1), pack.ElementAt(2), pack.ElementAt(0)]));
        var recursive = new CallableUse(new MemberClosing(scope, TypeSubstitution.ForMethod(method, [rotation]), HandBuiltModel.Node(10), scope));
        var at = HandBuiltModel.Node(20);
        var argument = interner.LiftPack(domain, new TypePackValue([ordinary, ordinary, resource]));
        var seed = new CallableUse(new MemberClosing(scope, TypeSubstitution.ForMethod(method, [argument]), at));
        var closings = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies([use, recursive]), interner).Reach([seed]);

        var finding = Assert.Single(ClosedContainment.FindViolations(closings, interner));

        Assert.Same(at, finding.Node);
        Assert.Same(resource, Assert.Single(finding.Violation.Container.TypeArguments));
    }

    private static ClassType Cell()
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var stored = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        cell.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        return cell;
    }

    private static TypeParameter Pack(IHasTypeParameters owner, Scope scope, int length)
    {
        var parameter = DeclarationFragments.Parameter(owner, scope, "Ts");
        parameter.PackKind = TypePackKind.Bracketed;
        parameter.PackLength = length;
        return parameter;
    }

    private static ClassType Resource(string namespaceName, MemberModifiers modifiers)
    {
        return new ClassType("Resource", namespaceName, new Scope(null), null, null) { Modifiers = modifiers };
    }
}