using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
    [InlineData("owned struct holding an owned class", true)]
    [InlineData("owned struct", false)]
    [InlineData("owned class", false)]
    [InlineData("linear class", false)]
    [InlineData("linear type parameter", true)]
    [InlineData("owned type parameter", true)]
    [InlineData("linear class type parameter", false)]
    [InlineData("linear ref struct", false)]
    [InlineData("owned ref struct holding an owned class", false)]
    public void OnlyAValueThatIsNotCopyableAndMayBeABoxedStructIsAContextValueHeldByLocation(string type, bool expected)
    {
        Assert.Equal(expected, LentLocationDecision.InstalledByLocation(Shape(type), Clones));
    }

    [Theory]
    [InlineData("construction", "linear struct", null)]
    [InlineData("construction", "affine struct", null)]
    [InlineData("local", "linear struct", "a with scope installs a struct that is not copyable by location, and the backend can install only a value made for the scope or a context binding it already holds there")]
    [InlineData("context binding", "linear struct", null)]
    [InlineData("local", "owned struct", null)]
    [InlineData("local", "linear class", null)]
    [InlineData("local", "linear type parameter", null)]
    [InlineData("construction", "linear ref struct", "a with scope installs a struct that is not copyable by location, and the backend cannot install a ref struct")]
    [InlineData("construction", "owned struct holding an owned class", null)]
    [InlineData("local", "owned struct holding an owned class", "a with scope installs a struct that is not copyable by location, and the backend can install only a value made for the scope or a context binding it already holds there")]
    [InlineData("context binding", "owned struct holding an owned class", null)]
    [InlineData("construction", "owned ref struct holding an owned class", "a with scope installs a struct that is not copyable by location, and the backend cannot install a ref struct")]
    public void AWithInstallsAStructThatIsNotCopyableOnlyFromAValueMadeForTheScopeOrABoxItHolds(string value, string type, string? expected)
    {
        var installed = Shape(type);
        Expression made = value == "construction"
            ? new NewExpression(HandBuiltModel.Node(), installed, [], constructor: null, initializer: [], parameterTypes: null)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("q", installed) { IsContextBound = value == "context binding" });

        Assert.Equal(expected, LentLocationDecision.Installed(new WithBlockStatement(made, HandBuiltModel.Block()), Clones));
    }

    [Theory]
    [InlineData("linear ref struct", "a context clause reads a struct that is not copyable by location, and the backend cannot read a ref struct from the context")]
    [InlineData("owned ref struct holding an owned class", "a context clause reads a struct that is not copyable by location, and the backend cannot read a ref struct from the context")]
    [InlineData("owned struct holding an owned class", null)]
    [InlineData("owned struct", null)]
    [InlineData("linear type parameter", "a context clause reads a 'linear' or 'affine' value by location, and the backend cannot read a value of a type parameter that is not a class from the context in place")]
    [InlineData("linear class type parameter", null)]
    [InlineData("linear struct", null)]
    public void AContextClauseCannotReadALinearRefStructOrAnOpenValueInPlace(string type, string? expected)
    {
        Assert.Equal(expected, LentLocationDecision.Bound(new ContextBinding(Shape(type), "g"), Clones));
    }

    [Theory]
    [InlineData("an await after it", true)]
    [InlineData("an await in a nested block after it", true)]
    [InlineData("a task it holds, which completes at the end of its block", true)]
    [InlineData("a task it discards, which completes at the end of its block", true)]
    [InlineData("a task slot it replaces", true)]
    [InlineData("an int slot it replaces", false)]
    [InlineData("nothing that awaits", false)]
    [InlineData("an await inside a lambda", false)]
    [InlineData("an await inside a local function", false)]
    [InlineData("an async block it discards, which completes at the end of its block", true)]
    [InlineData("an await before it", false)]
    public void ARefStructLocalInAsyncCodeIsRefusedWhereItsScopeReachesAnAwait(string shape, bool refused)
    {
        var lease = Shape("linear ref struct");
        var l = new LocalVariable("l", lease);
        var t = new LocalVariable("t", Tasks.Task);
        var n = new LocalVariable("n", Tasks.Int32);
        var declared = new LocalDeclarationStatement(l, new NewExpression(HandBuiltModel.Node(), lease, [], constructor: null, initializer: [], parameterTypes: null));
        List<Statement> statements = shape switch
        {
            "an await after it" => [declared, Use(l), Awaiting()],
            "an await in a nested block after it" => [declared, new IfStatement(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", Ticket)), HandBuiltModel.Block(Awaiting()), null)],
            "a task it holds, which completes at the end of its block" => [declared, Holding(), Use(l)],
            "a task it discards, which completes at the end of its block" => [declared, new ExpressionStatement(Produced())],
            "a task slot it replaces" => [declared, Logged(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), t), Produced(), Tasks.Task))],
            "an int slot it replaces" => [declared, Logged(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), n), HandBuiltModel.Literal(Tasks.Int32, 1), Tasks.Int32))],
            "an await inside a local function" => [declared, new LocalFunctionStatement(new Method("K", Tasks.Void, [], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block(Awaiting()) }, [])],
            "an async block it discards, which completes at the end of its block" => [declared, new ExpressionStatement(new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Awaiting()), Tasks.Task, isValueTask: false))],
            "nothing that awaits" => [declared, Use(l), Plain()],
            "an await inside a lambda" => [declared, new ExpressionStatement(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Awaiting()), false, lease))],
            _ => [Awaiting(), declared, Use(l)],
        };

        var refusal = LentLocationDecision.AcrossAwait(statements, statements.IndexOf(declared));

        Assert.Equal(refused, refusal is not null);
        if(refused)
        {
            Assert.Contains("enclosing the local in a block", refusal, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("a linear class")]
    [InlineData("a linear struct")]
    public void OnlyARefStructLocalIsJudged(string type)
    {
        var l = new LocalVariable("l", Shape(type == "a linear class" ? "linear class" : "linear struct"));

        Assert.Null(LentLocationDecision.AcrossAwait([new LocalDeclarationStatement(l, null), Awaiting(), Use(l)], 0));
    }

    [Theory]
    [InlineData("read after an await", true)]
    [InlineData("read only before an await", false)]
    [InlineData("held past an await it is not read after", false)]
    [InlineData("read before an await in a loop", true)]
    public void ARefStructLocalThatIsNeitherLinearNorAffineIsRefusedOnlyWhereItIsReadInOrAfterAnAwait(string shape, bool refused)
    {
        var v = new LocalVariable("v", Shape("owned ref struct holding an owned class"));
        List<Statement> statements = shape switch
        {
            "read after an await" => [new LocalDeclarationStatement(v, null), Awaiting(), Use(v)],
            "read only before an await" => [new LocalDeclarationStatement(v, null), Use(v), Awaiting()],
            "held past an await it is not read after" => [new LocalDeclarationStatement(v, null), Awaiting(), Plain()],
            _ => [new LocalDeclarationStatement(v, null), new WhileStatement(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", Ticket)), HandBuiltModel.Block(Use(v), Awaiting()))],
        };

        Assert.Equal(refused, LentLocationDecision.AcrossAwait(statements, 0) is not null);
    }

    [Theory]
    [InlineData("linear ref struct", "a body that awaits", true)]
    [InlineData("linear ref struct", "a condition that awaits", true)]
    [InlineData("linear ref struct", "a body that does not await", false)]
    [InlineData("owned ref struct holding an owned class", "a body that awaits", true)]
    [InlineData("owned ref struct holding an owned class", "a body that awaits and never reads it", false)]
    public void ARefStructLocalDeclaredInAForLoopIsJudgedOverTheWholeLoop(string type, string loop, bool refused)
    {
        var l = new LocalVariable("l", Shape(type));
        var declared = new LocalDeclarationStatement(l, null);
        var reading = new LocalReferenceExpression(HandBuiltModel.Node(), l);
        var awaited = new MemberAccessExpression(HandBuiltModel.Node(), Produced(), "Drop", Tasks.Void);
        var drop = ((ClassType)((ConstructedType)Tasks.Task).Definition).MethodsList.Single(method => method.Name == "Drop");
        var condition = new InvocationExpression(HandBuiltModel.Node(), awaited, [], drop.ReturnType, drop, []);
        var statement = loop switch
        {
            "a body that awaits" => new ForStatement(declared, null, null, HandBuiltModel.Block(Use(l), Awaiting())),
            "a condition that awaits" => new ForStatement(declared, condition, null, HandBuiltModel.Block(Use(l))),
            "a body that awaits and never reads it" => new ForStatement(declared, null, null, HandBuiltModel.Block(Awaiting(), Plain())),
            _ => new ForStatement(declared, null, reading, HandBuiltModel.Block(Use(l))),
        };

        Assert.Equal(refused, LentLocationDecision.AcrossAwait(statement) is not null);
    }

    private static readonly CloneDerivation Clones = new([]);

    private static IMistType Shape(string type)
    {
        if(type.EndsWith(" holding an owned class", StringComparison.Ordinal))
        {
            var holder = new StructType("Car", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            {
                Modifiers = DeclarationFragments.Public with { IsOwned = true, IsRef = type.StartsWith("owned ref", StringComparison.Ordinal) },
            };
            var engine = OwnedSlotFragments.Class("Engine", new MemberModifiers { IsOwned = true });
            _ = OwnedSlotFragments.Hold(engine, "Rpm", HandBuiltModel.Struct("Int32"));
            _ = OwnedSlotFragments.Hold(holder, "E", engine);
            return holder;
        }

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

    private static ExpressionStatement Use(LocalVariable local)
    {
        var take = new Method("Take", Ticket, [new Parameter("l", local.Type)], DeclarationFragments.Public with { IsStatic = true });
        return new ExpressionStatement(new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take), [new LocalReferenceExpression(HandBuiltModel.Node(), local)], take.ReturnType, take, [local.Type]));
    }

    private static ExpressionStatement Logged(Expression value)
    {
        var log = new Method("Log", Ticket, [new Parameter("v", value.Type)], DeclarationFragments.Public with { IsStatic = true });
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), log), [value], Ticket, log, [value.Type]));
    }

    private static ExpressionStatement Awaiting()
    {
        return new ExpressionStatement(Awaited(Produced()));
    }

    private static LocalDeclarationStatement Holding()
    {
        return new LocalDeclarationStatement(new LocalVariable("t", Tasks.Task), Produced());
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