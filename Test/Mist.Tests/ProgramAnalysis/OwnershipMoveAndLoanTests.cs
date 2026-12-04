using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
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

[Trait("Tier", "2")]
public sealed class OwnershipMoveAndLoanTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType engine = HandBuiltModel.Class("Engine");

    [Theory]
    [InlineData("access-while-borrowed", "MIST0229")]
    [InlineData("affine-used-after-drop", "MIST0227")]
    [InlineData("borrow-while-frozen", "MIST0229")]
    [InlineData("borrower-mutation-while-frozen", "MIST0229")]
    [InlineData("field-write-while-frozen", "MIST0229")]
    [InlineData("linear-dropped-twice", "MIST0227")]
    [InlineData("linear-task-awaited-twice", "MIST0227")]
    [InlineData("linear-task-dropped-twice", "MIST0227")]
    [InlineData("linear-used-after-drop", "MIST0227")]
    [InlineData("move-while-frozen", "MIST0229")]
    [InlineData("move-while-readonly-ref-outstanding", "MIST0229")]
    [InlineData("moved-inside-loop", "MIST0227")]
    [InlineData("mutation-while-frozen", "MIST0229")]
    [InlineData("owned-parameter-used-after-move", "MIST0227")]
    [InlineData("use-after-consuming-call", "MIST0227")]
    [InlineData("use-after-move-by-assignment", "MIST0227")]
    [InlineData("use-after-move-in-else-branch", "MIST0227")]
    [InlineData("use-after-move-in-one-branch", "MIST0227")]
    [InlineData("use-after-move-into-owned-binding", "MIST0227")]
    [InlineData("use-after-move-into-owned-constructor-parameter", "MIST0227")]
    [InlineData("use-after-move-into-owned-parameter", "MIST0227")]
    [InlineData("use-after-move-through-interpolation", "MIST0227")]
    public void AUseAfterAMoveOrAConflictingLoanIsRefused(string shape, string expected)
    {
        Assert.Equal(expected, Assert.Single(Moves(shape)).Number.Value);
    }

    [Theory]
    [InlineData("use-after-move-into-owned-binding")]
    [InlineData("access-while-borrowed")]
    public void ARefusalPointsAtTheConflictingUse(string shape)
    {
        var diagnostic = Assert.Single(Moves(shape));

        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    private static MemberAccessExpression Access(LocalVariable local, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(37), Ref(local, 37), field.Name, field.Type, member: new FieldResult(field, local.Type, []));
    }

    private IReadOnlyList<Diagnostic> Moves(string name)
    {
        engine.Modifiers = new MemberModifiers { IsOwned = true };
        var speed = OwnedSlotFragments.Hold(engine, "Rpm", model.Type("Int32"));
        if(name.StartsWith("linear-", StringComparison.Ordinal))
        {
            engine.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        }
        else if(name.StartsWith("affine-", StringComparison.Ordinal))
        {
            engine.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Affine };
        }

        IMistType localType = engine;
        if(name.StartsWith("linear-task-", StringComparison.Ordinal))
        {
            var task = model.Type("ValueTask<>");
            task.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
            localType = model.Interner.GetOrCreateConstructedType(task, [model.Type("Int32")]);
        }

        var owned = name.StartsWith("linear-", StringComparison.Ordinal) || name.StartsWith("affine-", StringComparison.Ordinal)
            ? OwnershipKind.Unrestricted : OwnershipKind.Owned;
        var lender = new LocalVariable("e", localType)
        {
            Ownership = owned,
            Parameter = name == "owned-parameter-used-after-move" ? new Parameter("e", localType, new ParameterModifier(false, false, owned)) : null,
        };
        var statements = new List<Statement>();
        if(lender.Parameter is null)
        {
            statements.Add(new LocalDeclarationStatement(lender, LifetimeFragments.Fresh(localType)));
        }

        var recipient = new LocalVariable("f", localType) { Ownership = owned };
        var consume = new Method("Consume", model.Type("Void"), [new Parameter("e", localType, new ParameterModifier(false, false, OwnershipKind.Owned))], new MemberModifiers { IsStatic = true });
        var drop = new Method("Drop", model.Type("Int32"), [], default)
        {
            DeclaringType = localType is ConstructedType constructed ? (MemberType)constructed.Definition : engine,
            DeclaredThisTier = ThisTier.Borrowed,
        };
        drop.DeclaringType.MethodsList.Add(drop);
        var ownedClose = new Method("Close", model.Type("String"), [], default) { DeclaringType = engine, DeclaredThisTier = ThisTier.Owned };
        engine.MethodsList.Add(ownedClose);
        Statement move = new LocalDeclarationStatement(recipient, Ref(lender));
        Statement read = new ExpressionStatement(Access(lender, speed));

        switch(name)
        {
            case "use-after-move-into-owned-parameter":
            case "owned-parameter-used-after-move":
            case "use-after-move-through-interpolation":
            case "use-after-move-in-one-branch":
            case "use-after-move-in-else-branch":
            case "moved-inside-loop":
                move = new ExpressionStatement(Call(consume, null, name == "moved-inside-loop" ? 37 : 0, Ref(lender, name == "moved-inside-loop" ? 37 : 0)));
                break;
            case "use-after-move-into-owned-constructor-parameter":
                var constructor = new Constructor("Engine", engine, [UsesFragments.Taking("owned", localType)], default) { DeclaringType = engine };
                move = new ExpressionStatement(new NewExpression(HandBuiltModel.Node(), engine, [Ref(lender)], constructor, [], [localType]));
                break;
            case "use-after-move-by-assignment":
                statements.Add(new LocalDeclarationStatement(recipient, LifetimeFragments.Fresh(localType)));
                move = new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(recipient), Ref(lender), localType));
                break;
            case "use-after-consuming-call":
                move = new ExpressionStatement(Call(ownedClose, Ref(lender)));
                break;
            case "affine-used-after-drop":
            case "linear-used-after-drop":
            case "linear-dropped-twice":
            case "linear-task-dropped-twice":
                move = new ExpressionStatement(Call(drop, Ref(lender)));
                if(name.EndsWith("twice", StringComparison.Ordinal))
                {
                    read = new ExpressionStatement(Call(drop, Ref(lender, 37), 37));
                }

                break;
            case "linear-task-awaited-twice":
                move = new LocalDeclarationStatement(new LocalVariable("first", drop.ReturnType), Await(lender, drop));
                read = new LocalDeclarationStatement(new LocalVariable("second", drop.ReturnType), Await(lender, drop, 37));
                break;
            case "access-while-borrowed":
            case "borrow-while-frozen":
            case "borrower-mutation-while-frozen":
            case "field-write-while-frozen":
            case "move-while-frozen":
            case "move-while-readonly-ref-outstanding":
            case "mutation-while-frozen":
                return Leases(name, lender, consume, speed, statements);
        }

        if(name == "use-after-move-in-one-branch")
        {
            statements.Add(new IfStatement(Condition(), HandBuiltModel.Block(move), null));
        }
        else if(name == "use-after-move-in-else-branch")
        {
            statements.Add(new IfStatement(Condition(), HandBuiltModel.Block(), HandBuiltModel.Block(move)));
        }
        else if(name == "moved-inside-loop")
        {
            statements.Add(new WhileStatement(Condition(), HandBuiltModel.Block(move)));
            return model.Analyze(new OwnershipCheckAnalyzer(), HandBuiltModel.Block([.. statements]), [engine]);
        }
        else
        {
            statements.Add(move);
        }

        if(name == "use-after-move-through-interpolation")
        {
            read = new ExpressionStatement(new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(((ExpressionStatement)read).Expression)], model.Type("String")));
        }

        statements.Add(read);
        return model.Analyze(new OwnershipCheckAnalyzer(), HandBuiltModel.Block([.. statements]), [engine]);
    }

    private IReadOnlyList<Diagnostic> Leases(string name, LocalVariable lender, Method consume, Field speed, List<Statement> statements)
    {
        var borrower = new LocalVariable("b", engine) { Ownership = OwnershipKind.Borrowed };
        if(name == "borrower-mutation-while-frozen")
        {
            statements.Add(new LocalDeclarationStatement(borrower, Ref(lender)));
            lender = borrower;
        }

        var lease = new LocalVariable("view", engine)
        {
            Ownership = name == "access-while-borrowed" ? OwnershipKind.Borrowed : OwnershipKind.Frozen,
            IsRef = name == "move-while-readonly-ref-outstanding",
            IsReadonly = name == "move-while-readonly-ref-outstanding",
        };
        if(lease.IsRef)
        {
            lease = new LocalVariable("view", engine) { IsRef = true, IsReadonly = true };
        }

        statements.Add(new LocalDeclarationStatement(lease, Ref(lender)));
        switch(name)
        {
            case "borrow-while-frozen":
                statements.Add(new LocalDeclarationStatement(borrower, Ref(lender, 37)));
                break;
            case "move-while-frozen":
                statements.Add(new LocalDeclarationStatement(new LocalVariable("g", engine) { Ownership = OwnershipKind.Owned }, Ref(lender, 37)));
                break;
            case "move-while-readonly-ref-outstanding":
                statements.Add(new ExpressionStatement(Call(consume, null, 37, Ref(lender, 37))));
                break;
            case "field-write-while-frozen":
            case "borrower-mutation-while-frozen":
                statements.Add(new ExpressionStatement(StoreFragments.Assign(Access(lender, speed), HandBuiltModel.Literal(speed.Type, 2L))));
                break;
            case "mutation-while-frozen":
                var rev = new Method("Rev", model.Type("Void"), [], default) { DeclaringType = engine, DeclaredThisTier = ThisTier.Borrowed };
                engine.MethodsList.Add(rev);
                statements.Add(new ExpressionStatement(Call(rev, Ref(lender, 37), 37)));
                break;
            default:
                statements.Add(new ExpressionStatement(Access(lender, speed)));
                break;
        }

        return model.Analyze(new OwnershipCheckAnalyzer(), HandBuiltModel.Block([.. statements]), [engine]);
    }

    private static InvocationExpression Await(LocalVariable local, Method drop, int offset = 0)
    {
        var location = HandBuiltModel.Node(offset);
        var syntax = new AwaitExpressionUnaryNode { Span = location.Span, Origin = location.Origin };
        var callee = new MemberAccessExpression(syntax, Ref(local, offset), "Drop", drop.ReturnType);
        return new InvocationExpression(syntax, callee, [], drop.ReturnType, drop, []);
    }

    private static InvocationExpression Call(Method method, Expression? receiver = null, int offset = 0, params Expression[] arguments)
    {
        Expression group = receiver is null
            ? new MethodReferenceExpression(HandBuiltModel.Node(offset), method)
            : new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(offset), group, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private Expression Condition()
    {
        return HandBuiltModel.Literal(model.Type("Boolean"));
    }

    private static LocalReferenceExpression Ref(LocalVariable local, int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }
}