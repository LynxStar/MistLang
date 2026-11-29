using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A lease owns nothing (ownership-v3 Glossary, Lease), so a local bound from a view no owner of the body holds is never
/// released, by whichever binder makes it; a local that takes its value from an owner, or a fresh one, is.
/// </summary>
[Trait("Tier", "2")]
public sealed class LeaseReleaseTests
{
    private readonly LifetimeFragments f = new();

    public static TheoryData<string, string, bool> Rows()
    {
        var rows = new TheoryData<string, string, bool>();
        foreach(var binder in new[] { "declaration", "deconstruction" })
        {
            rows.Add(binder, "a borrowed parameter", false);
            rows.Add(binder, "a frozen parameter", false);
            rows.Add(binder, "a ref parameter", false);
            rows.Add(binder, "a context binding", false);
            rows.Add(binder, "a field of a holder", false);
            rows.Add(binder, "a lease bound from a borrowed parameter", false);
            rows.Add(binder, "a fresh value", true);
            rows.Add(binder, "an owned local", true);
            rows.Add(binder, "a ref local of an owned local", true);
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void ALocalBoundFromALeaseIsNeverReleased(string binder, string source, bool released)
    {
        var (setup, element) = Source(source);
        var bound = f.Local("a");
        var count = f.Local("k", f.Int32);
        Statement binding = binder == "declaration"
            ? Declare(bound, element)
            : new TupleDeconstructionStatement([bound, count], f.Tuple(element, HandBuiltModel.Literal(f.Int32, 1)));
        var body = HandBuiltModel.Block([.. setup, binding]);
        var plan = LocalLifetimes.Plan(body);

        var releases = binder == "declaration"
            ? DropInsertion.ReleasedBindings(body, plan).Exists(declaration => ReferenceEquals(declaration.Local, bound))
            : DropInsertion.ReleasedTargets(body, plan).Contains(bound);

        Assert.Equal(released, releases);
        Assert.Equal(!released, plan.Lends(bound));
    }

    [Fact]
    public void EveryNodeKindThatBindsALocalHasAReleaseDecision()
    {
        var byReleaseOf = new[] { typeof(LocalDeclarationStatement), typeof(TupleDeconstructionStatement) };
        var byThePlan = new[]
        {
            typeof(LambdaExpression), typeof(LocalFunctionStatement), typeof(WithBlockStatement), typeof(CatchAllPattern), typeof(ComparisonPattern),
            typeof(ConjunctionPattern), typeof(DisjunctionPattern), typeof(ListPattern), typeof(NegatedPattern), typeof(PropertyPattern),
            typeof(RegexPattern), typeof(TuplePattern), typeof(TypeTestPattern),
        };
        var namesOnly = new[] { typeof(LocalReferenceExpression), typeof(CloneExpression) };
        var ownNothing = new[] { typeof(ForEachStatement) };
        var binders = BodyWalker.Kinds.Where(kind => kind.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly).Any(property => property.PropertyType == typeof(LocalVariable)
            || typeof(IEnumerable<LocalVariable>).IsAssignableFrom(property.PropertyType))).Select(kind => kind.Name).Order().ToList();

        var expected = byReleaseOf.Concat(byThePlan).Concat(ownNothing).Concat(namesOnly).Select(kind => kind.Name).Order().ToList();
        Assert.True(expected.SequenceEqual(binders), "Binders: " + string.Join(", ", binders));
    }

    [Fact]
    public void AForEachElementIsNeverReleasedByTheLoop()
    {
        var element = f.Local("e");
        var loop = new ForEachStatement(element, f.Tuple(f.New(1)), HandBuiltModel.Block());
        var body = HandBuiltModel.Block(loop);

        Assert.DoesNotContain(DropInsertion.ReleasedBindings(body, LocalLifetimes.Plan(body)), declaration => ReferenceEquals(declaration.Local, element));
    }

    private (Statement[] Setup, Expression Element) Source(string source)
    {
        switch(source)
        {
            case "a borrowed parameter":
                return ([], Ref(Tiered("p", f.Token, OwnershipKind.Borrowed)));
            case "a frozen parameter":
                return ([], Ref(Tiered("p", f.Token, OwnershipKind.Frozen)));
            case "a ref parameter":
                return ([], Ref(new Parameter("p", f.Token, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted))));
            case "a context binding":
                return ([], Ref(new LocalVariable("c", f.Token) { IsContextBound = true }));
            case "a field of a holder":
                var holder = f.Local("h", f.Holder, OwnershipKind.Borrowed);
                return ([], new MemberAccessExpression(HandBuiltModel.Node(), Ref(holder), "First", f.Token, member: new FieldResult(f.First, f.Holder, [])));
            case "a lease bound from a borrowed parameter":
                var lease = f.Local("l");
                var count = f.Local("j", f.Int32);
                return ([new TupleDeconstructionStatement([lease, count], f.Tuple(Ref(Tiered("p", f.Token, OwnershipKind.Borrowed)), HandBuiltModel.Literal(f.Int32, 2)))], Ref(lease));
            case "a fresh value":
                return ([], f.New(1));
            case "an owned local":
                var owned = f.Local("u");
                return ([Declare(owned, f.New(1))], Ref(owned));
            default:
                var held = f.Local("u");
                var alias = new LocalVariable("r", f.Token) { IsRef = true };
                return ([Declare(held, f.New(1)), Declare(alias, Ref(held))], Ref(alias));
        }
    }
}