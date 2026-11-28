using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LentLocationDecisionTests
{
    private static readonly IMistType Ticket = LendingConventionTests.Type("linear struct");

    private static readonly Parameter Lent = LendingConventionTests.Declared(Ticket, "borrowed");

    private static readonly LifetimeFragments Tasks = new();

    [Theory]
    [InlineData("operator", "an operator or a conversion cannot take a parameter by reference")]
    [InlineData("conversion", "an operator or a conversion cannot take a parameter by reference")]
    [InlineData("indexer", "an indexer cannot take a parameter by reference")]
    [InlineData("method", null)]
    public void ADeclarationWhereCSharpTakesNoRefCannotLendByLocation(string owner, string? expected)
    {
        object declaring = owner switch
        {
            "operator" => new Operator(OperatorKind.EqualEqual, Ticket, [Lent], DeclarationFragments.Public with { IsStatic = true }),
            "conversion" => new CastOperator(Ticket, Lent, isImplicit: true, DeclarationFragments.Public with { IsStatic = true }),
            "indexer" => new Indexer(Ticket, [Lent], DeclarationFragments.Public),
            _ => new Method("Punch", Ticket, [Lent], DeclarationFragments.Public),
        };

        Assert.Equal(expected, LentLocationDecision.Declared(Lent, declaring));
    }

    [Theory]
    [InlineData("optional linear struct")]
    [InlineData("optional owned struct")]
    public void ABorrowedOptionalOfAStructIsAdmittedWhereItIsDeclared(string type)
    {
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type(type), "borrowed");

        Assert.Null(LentLocationDecision.Declared(parameter, new Method("Look", Ticket, [parameter], DeclarationFragments.Public)));
    }

    [Theory]
    [InlineData("local", false, null)]
    [InlineData("construction", false, null)]
    [InlineData("construction", true, "a constructor chain or a collection initializer cannot hold a value made for the lend")]
    [InlineData("selection", false, "a computed value is not a storage location")]
    [InlineData("class this", false, "'this' of a class is not a storage location the backend can lend")]
    [InlineData("converted local", false, "its declared type is not the parameter's")]
    public void AnArgumentLentByLocationIsAStorageLocationOrAValueMadeForTheLend(string shape, bool chained, string? expected)
    {
        var parameter = shape == "class this" ? LendingConventionTests.Declared(LendingConventionTests.Type("linear type parameter"), "borrowed") : Lent;

        Assert.Equal(expected, LentLocationDecision.Argument(Argument(shape), parameter, closed: null, chained));
    }

    [Theory]
    [InlineData("the same type", null)]
    [InlineData("another type", "its declared type is not the parameter's")]
    public void ALocationLentByLocationIsDeclaredWithThePositionsClosedType(string closed, string? expected)
    {
        var position = closed == "the same type" ? Ticket : LendingConventionTests.Type("affine struct");

        Assert.Equal(expected, LentLocationDecision.Argument(Argument("local"), Lent, position, chained: false));
    }

    [Theory]
    [InlineData("a value made for the test", false, null)]
    [InlineData("a local", true, null)]
    [InlineData("a field of a class", false, null)]
    public void APatternVariableIsALocationOnlyWhereItOwnsWhatItTests(string scrutinee, bool moved, string? expected)
    {
        var holder = HandBuiltModel.OwnedClass("Holder");
        var field = OwnedSlotFragments.Hold(holder, "T", Ticket);
        var bound = new LocalVariable(scrutinee == "a field of a class" ? "h" : "k", scrutinee == "a field of a class" ? holder : Ticket)
        {
            Ownership = moved ? OwnershipKind.Owned : OwnershipKind.Unrestricted,
        };
        var tested = scrutinee == "a value made for the test" ? Argument("construction") : Argument("local");
        Expression argument = scrutinee == "a field of a class" ? OwnedSlotFragments.Access(new LocalReferenceExpression(HandBuiltModel.Node(), bound), field)
            : new LocalReferenceExpression(HandBuiltModel.Node(), bound);

        Assert.Equal(expected, LentLocationDecision.Argument(argument, Lent, closed: null, chained: false, new Dictionary<LocalVariable, Expression> { [bound] = tested }));
    }

    [Fact]
    public void APatternVariableTestingAHeldValueIsACopyTheBackendCannotLend()
    {
        var bound = new LocalVariable("k", Ticket);
        var narrowed = new Dictionary<LocalVariable, Expression> { [bound] = Argument("local") };

        Assert.Equal(
            "the pattern variable 'k' holds a copy of the value it tests",
            LentLocationDecision.Argument(new LocalReferenceExpression(HandBuiltModel.Node(), bound), Lent, closed: null, chained: false, narrowed));
    }

    [Fact]
    public void AnArgumentForAnyOtherParameterIsNotJudged()
    {
        Assert.Null(LentLocationDecision.Argument(Argument("selection"), LendingConventionTests.Declared(Ticket, "frozen"), closed: null, chained: false));
    }

    [Theory]
    [InlineData("local", true)]
    [InlineData("construction", false)]
    public void AssigningAByLocationParameterAnotherValueWouldOverwriteTheCallersValue(string value, bool refused)
    {
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", Ticket) { Parameter = Lent });

        Assert.Equal(refused, LentLocationDecision.Assigned(target, Argument(value)) is not null);
    }

    [Theory]
    [InlineData("a compound assignment", "assigning the parameter would overwrite the caller's value")]
    [InlineData("a declared lease", "assigning the lease would overwrite its lender's value")]
    [InlineData("an inferred lease", null)]
    public void AssigningALocationLeaseWouldOverwriteItsLendersValue(string target, string? expected)
    {
        var local = target switch
        {
            "a compound assignment" => new LocalVariable("t", Ticket) { Parameter = Lent },
            "a declared lease" => new LocalVariable("t", Ticket) { Ownership = OwnershipKind.Borrowed },
            _ => new LocalVariable("t", Ticket) { InfersOwnership = true },
        };

        Assert.Equal(expected, LentLocationDecision.Assigned(new LocalReferenceExpression(HandBuiltModel.Node(), local), target == "a compound assignment" ? null : Argument("local")));
    }

    [Theory]
    [InlineData("construction", true, true)]
    [InlineData("construction", false, false)]
    [InlineData("local", true, false)]
    public void AValueMadeForALendByLocationCannotBeHeldWhileALaterArgumentAwaits(string first, bool awaits, bool refused)
    {
        var count = new Method("Count", Ticket, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = awaits });
        var later = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), count), [], Ticket, count, []);
        var frozen = LendingConventionTests.Declared(Ticket, "frozen");

        Assert.Equal(refused, LentLocationDecision.Awaited([Argument(first), later], [Lent, frozen], 0) is not null);
    }

    [Fact]
    public void ASlotBorrowBeforeAnAwaitingArgumentIsNoValueMadeForTheLend()
    {
        var count = new Method("Count", Ticket, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = true });
        var later = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), count), [], Ticket, count, []);
        var slot = LendingConventionTests.Declared(LendingConventionTests.Type("owned class"), "borrowed ref");

        Assert.Null(LentLocationDecision.Awaited([Argument("local"), later], [slot, LendingConventionTests.Declared(Ticket, "frozen")], 0));
    }

    [Theory]
    [InlineData("linear struct", true)]
    [InlineData("affine struct", true)]
    [InlineData("refined linear struct", true)]
    [InlineData("owned struct", false)]
    [InlineData("linear class", false)]
    [InlineData("linear type parameter", false)]
    [InlineData("linear ref struct", false)]
    public void OnlyALinearOrAffineStructTheBackendCanBoxIsAContextValueHeldByLocation(string type, bool expected)
    {
        Assert.Equal(expected, LentLocationDecision.InstalledByLocation(Shape(type)));
    }

    [Theory]
    [InlineData("construction", "linear struct", null)]
    [InlineData("construction", "affine struct", null)]
    [InlineData("local", "linear struct", "a with scope installs a 'linear' or 'affine' struct by location, and the backend can install only a value made for the scope or a context binding it already holds there")]
    [InlineData("context binding", "linear struct", null)]
    [InlineData("local", "owned struct", null)]
    [InlineData("local", "linear class", null)]
    [InlineData("local", "linear type parameter", null)]
    [InlineData("construction", "linear ref struct", "a with scope installs a 'linear' or 'affine' struct by location, and the backend cannot install a ref struct")]
    public void AWithInstallsALinearOrAffineStructOnlyFromAValueMadeForTheScopeOrABoxItHolds(string value, string type, string? expected)
    {
        var installed = Shape(type);
        Expression made = value == "construction"
            ? new NewExpression(HandBuiltModel.Node(), installed, [], constructor: null, initializer: [], parameterTypes: null)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("q", installed) { IsContextBound = value == "context binding" });

        Assert.Equal(expected, LentLocationDecision.Installed(new WithBlockStatement(made, HandBuiltModel.Block())));
    }

    [Theory]
    [InlineData("linear ref struct", "a context clause reads a 'linear' or 'affine' struct by location, and the backend cannot read a ref struct from the context")]
    [InlineData("linear type parameter", "a context clause reads a 'linear' or 'affine' value by location, and the backend cannot read a value of a type parameter that is not a class from the context in place")]
    [InlineData("linear class type parameter", null)]
    [InlineData("linear struct", null)]
    public void AContextClauseCannotReadALinearRefStructOrAnOpenValueInPlace(string type, string? expected)
    {
        Assert.Equal(expected, LentLocationDecision.Bound(new ContextBinding(Shape(type), "g")));
    }

    [Theory]
    [InlineData("used before the first await", 1, null)]
    [InlineData("never used", 0, null)]
    [InlineData("used after an await", 3, "used after an await")]
    [InlineData("used where it awaits", 1, "used in a statement that awaits")]
    [InlineData("used after a task it holds is made", 2, null)]
    [InlineData("used before a held task completes at the end of its block", 2, null)]
    [InlineData("used after a return in a block that declares a value", 3, "would skip the release")]
    [InlineData("used after a return in a block that declares nothing", 2, null)]
    public void ARefStructLocalInAsyncCodeIsReleasedAfterItsLastUseBeforeTheFirstAwait(string shape, int end, string? refusal)
    {
        var lease = Shape("linear ref struct");
        var l = new LocalVariable("l", lease);
        var statements = new List<Statement> { new LocalDeclarationStatement(l, new NewExpression(HandBuiltModel.Node(), lease, [], constructor: null, initializer: [], parameterTypes: null)) };
        statements.AddRange(shape switch
        {
            "used before the first await" => [Use(l), Awaiting(), Plain()],
            "never used" => [Awaiting(), Plain()],
            "used after an await" => [Plain(), Awaiting(), Use(l)],
            "used where it awaits" => [Use(l, awaits: true)],
            "used after a task it holds is made" => [Holding(), Use(l), Awaiting()],
            "used before a held task completes at the end of its block" => [Holding(), Use(l)],
            "used after a return in a block that declares a value" => [Holding(), Returning(), Use(l), Awaiting()],
            _ => [Returning(), Use(l), Awaiting()],
        });

        var region = LentLocationDecision.AsyncRegion(statements, 0);

        Assert.Equal(end, region?.End);
        if(refusal is null)
        {
            Assert.Null(region?.Refusal);
        }
        else
        {
            Assert.Contains(refusal, region?.Refusal, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("a statement list with no await", "linear ref struct")]
    [InlineData("an await inside a lambda", "linear ref struct")]
    [InlineData("a linear class", "linear class")]
    [InlineData("a linear struct", "linear struct")]
    public void OnlyARefStructLocalWithAnAwaitLaterInItsBlockIsJudged(string shape, string type)
    {
        var held = Shape(type);
        var l = new LocalVariable("l", held);
        Statement later = shape switch
        {
            "a statement list with no await" => Plain(),
            "an await inside a lambda" => new ExpressionStatement(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Awaiting()), false, held)),
            _ => Awaiting(),
        };

        Assert.Null(LentLocationDecision.AsyncRegion([new LocalDeclarationStatement(l, null), later, Use(l)], 0));
    }

    private static IMistType Shape(string type)
    {
        if(type == "linear class type parameter")
        {
            var open = (TypeParameter)LendingConventionTests.Type("linear type parameter");
            open.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
            return open;
        }

        if(type != "linear ref struct")
        {
            return LendingConventionTests.Type(type);
        }

        var lease = (StructType)LendingConventionTests.Type("linear struct");
        lease.Modifiers = lease.Modifiers with { IsRef = true };
        return lease;
    }

    private static ExpressionStatement Use(LocalVariable local, bool awaits = false)
    {
        var take = new Method("Take", awaits ? Tasks.Task : Ticket, [new Parameter("l", local.Type)], DeclarationFragments.Public with { IsStatic = true, IsAsync = awaits });
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take), [new LocalReferenceExpression(HandBuiltModel.Node(), local)], take.ReturnType, take, [local.Type]);
        return new ExpressionStatement(awaits ? Awaited(call) : call);
    }

    private static ExpressionStatement Awaiting()
    {
        return new ExpressionStatement(Awaited(Produced()));
    }

    private static LocalDeclarationStatement Holding()
    {
        return new LocalDeclarationStatement(new LocalVariable("t", Tasks.Task), Produced());
    }

    private static IfStatement Returning()
    {
        return new IfStatement(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", Ticket)), HandBuiltModel.Block(new ReturnStatement(null, null)), null);
    }

    private static InvocationExpression Produced()
    {
        var work = Tasks.Producing(Tasks.Task);
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), work), [], work.ReturnType, work, []);
    }

    private static InvocationExpression Awaited(Expression task)
    {
        var drop = ((ClassType)((ConstructedType)task.Type).Definition).MethodsList.Single(method => method.Name == "Drop");
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), task, "Drop", drop.ReturnType), [], drop.ReturnType, drop, []);
    }

    private static ExpressionStatement Plain()
    {
        var log = new Method("Log", Ticket, [], DeclarationFragments.Public with { IsStatic = true });
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), log), [], Ticket, log, []));
    }

    private static Expression Argument(string shape)
    {
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", Ticket));
        var made = new NewExpression(HandBuiltModel.Node(), Ticket, [], constructor: null, initializer: [], parameterTypes: null);
        return shape switch
        {
            "local" => local,
            "construction" => made,
            "selection" => new CoalesceExpression(HandBuiltModel.Node(), local, made, Ticket),
            "class this" => new ThisExpression(HandBuiltModel.Node(), HandBuiltModel.OwnedClass("Seal")),
            "converted local" => new ImplicitConversionExpression(HandBuiltModel.Node(), local, HandBuiltModel.Refined(Ticket), []),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}