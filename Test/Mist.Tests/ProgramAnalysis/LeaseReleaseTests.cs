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

    private static readonly string[] Binders = ["declaration", "deconstruction", "type-test pattern", "catch-all pattern", "property pattern", "tuple pattern",
        "with binding", "foreach variable", "lambda parameter", "local function parameter"];

    public static TheoryData<string, string, bool> Rows()
    {
        var rows = new TheoryData<string, string, bool>();
        foreach(var binder in Binders)
        {
            rows.Add(binder, "a borrowed parameter", false);
            rows.Add(binder, "a frozen parameter", false);
            if(binder is "lambda parameter" or "local function parameter")
            {
                continue;
            }

            rows.Add(binder, "a field of a holder", false);
            if(binder is not ("declaration" or "deconstruction"))
            {
                continue;
            }

            rows.Add(binder, "a ref parameter", false);
            rows.Add(binder, "a context binding", false);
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
        var bound = f.Local("a", ownership: source == "a ref local of an owned local" ? OwnershipKind.Owned : OwnershipKind.Unrestricted);

        var (binding, owner) = Bound(binder, source, bound, element);
        var body = HandBuiltModel.Block([.. setup, binding]);
        var plan = LocalLifetimes.Plan(body);

        var releases = plan.ReleaseOf(owner) != LifetimeRelease.None
            || DropInsertion.ReleasedBindings(body, plan).Exists(declaration => ReferenceEquals(declaration.Local, owner))
            || DropInsertion.ReleasedTargets(body, plan).Contains(owner);

        Assert.Equal(released, releases);
        if(binder is "declaration" or "deconstruction")
        {
            Assert.Equal(!released, plan.Lends(bound));
        }

        if(source == "a ref local of an owned local")
        {
            Assert.Equal(LifetimeRelease.None, DropInsertion.ReleaseOf((LocalDeclarationStatement)setup[0], [setup[1], binding], plan));
        }
    }

    [Fact]
    public void EveryNodeKindThatBindsALocalHasALeaseRow()
    {
        var rowed = new Dictionary<Type, string>
        {
            [typeof(LocalDeclarationStatement)] = "declaration",
            [typeof(TupleDeconstructionStatement)] = "deconstruction",
            [typeof(TypeTestPattern)] = "type-test pattern",
            [typeof(CatchAllPattern)] = "catch-all pattern",
            [typeof(PropertyPattern)] = "property pattern",
            [typeof(TuplePattern)] = "tuple pattern",
            [typeof(WithBlockStatement)] = "with binding",
            [typeof(ForEachStatement)] = "foreach variable",
            [typeof(LambdaExpression)] = "lambda parameter",
            [typeof(LocalFunctionStatement)] = "local function parameter",
        };
        var bindsNothing = new[]
        {
            typeof(LocalReferenceExpression), typeof(CloneExpression), typeof(ComparisonPattern), typeof(ConjunctionPattern), typeof(DisjunctionPattern),
            typeof(ListPattern), typeof(NegatedPattern), typeof(RegexPattern),
        };
        var binders = BodyWalker.Kinds.Where(kind => kind.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly).Any(property => property.PropertyType == typeof(LocalVariable)
            || typeof(IEnumerable<LocalVariable>).IsAssignableFrom(property.PropertyType))).Select(kind => kind.Name).Order().ToList();

        var expected = rowed.Keys.Concat(bindsNothing).Select(kind => kind.Name).Order().ToList();
        Assert.True(expected.SequenceEqual(binders), "Binders: " + string.Join(", ", binders));
        Assert.True(rowed.Values.Order().SequenceEqual(Binders.Order()), "Binders without a lease row: " + string.Join(", ", rowed.Values.Except(Binders)));
    }

    [Fact]
    public void AForEachElementIsNeverReleasedByTheLoop()
    {
        var element = f.Local("e");
        var loop = new ForEachStatement(element, f.Tuple(f.New(1)), HandBuiltModel.Block());
        var body = HandBuiltModel.Block(loop);

        Assert.DoesNotContain(DropInsertion.ReleasedBindings(body, LocalLifetimes.Plan(body)), declaration => ReferenceEquals(declaration.Local, element));
    }

    private (Statement Binding, object Owner) Bound(string binder, string source, LocalVariable bound, Expression element)
    {
        var lent = source == "a frozen parameter" ? OwnershipKind.Frozen : OwnershipKind.Borrowed;
        switch(binder)
        {
            case "declaration":
                return (Declare(bound, element), bound);
            case "deconstruction":
                return (new TupleDeconstructionStatement([bound, f.Local("k", f.Int32)], f.Tuple(element, HandBuiltModel.Literal(f.Int32, 1))), bound);
            case "type-test pattern":
                return (When(f.Lending(element, bound), HandBuiltModel.Block()), bound);
            case "catch-all pattern":
                return (When(Testing(element, new CatchAllPattern(HandBuiltModel.Node(), f.Token, bound)), HandBuiltModel.Block()), bound);
            case "property pattern":
                return (When(Testing(element, new PropertyPattern(HandBuiltModel.Node(), f.Token, [], bound)), HandBuiltModel.Block()), bound);
            case "tuple pattern":
                var pair = f.Tuple(element, HandBuiltModel.Literal(f.Int32, 1));
                var whole = f.Local("w", pair.Type);
                return (When(Testing(pair, new TuplePattern(HandBuiltModel.Node(), [new CatchAllPattern(HandBuiltModel.Node(), f.Token, bound),
                    new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null)], pair.Type, null, whole)), HandBuiltModel.Block()), bound);
            case "with binding":
                return (With(element, HandBuiltModel.Block(), bound), bound);
            case "foreach variable":
                return (new ForEachStatement(bound, f.Tuple(element), HandBuiltModel.Block()), bound);
            case "lambda parameter":
                var parameter = f.Local("q", f.Token, lent);
                return (Run(new LambdaExpression(HandBuiltModel.Node(), [parameter], null, HandBuiltModel.Block(), false, f.Model.Interner.GetOrCreateFunctionType([f.Token], f.Void))), parameter);
            default:
                var taken = Tiered("q", f.Token, lent);
                var function = new Method("Local", f.Void, [taken], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block() };
                return (new LocalFunctionStatement(function, [new LocalVariable("q", f.Token) { Parameter = taken }]), taken);
        }
    }

    private IsPatternExpression Testing(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Boolean);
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