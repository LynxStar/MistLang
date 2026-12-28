using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StructAssignmentAdmissionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly StructType point = HandBuiltModel.Struct("Point");

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void MissingSiblingStorageIsReportedOnceAcrossReadForms(bool nested, bool wholeFirst)
    {
        var x = Field(point, "x", h.Int);
        var y = Field(point, "y", h.Int);
        var outer = HandBuiltModel.Struct("Nested");
        var inner = Field(outer, "inner", point);
        var local = Local(nested ? outer : point);
        Expression receiver = nested ? Access(local, inner) : local;
        var left = Access(receiver, x);
        var firstRead = wholeFirst ? (Expression)Read(local.Local, 7) : Access(receiver, y, offset: 7);
        var lastRead = nested ? (Expression)Access(local, inner, offset: 21) : Read(local.Local, 21);
        var body = HandBuiltModel.Block(Declare(local), Write(left), Evaluate(firstRead),
            Evaluate(Access(receiver, y, offset: 14)), Evaluate(lastRead));

        Assert.Equal("MIST0220", Assert.Single(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SubtreeWritesAssignLeavesAndAllLeavesAssignTheSubtree(bool nested)
    {
        var x = Field(point, "x", h.Int);
        var y = Field(point, "y", h.Int);
        var outer = HandBuiltModel.Struct("Nested");
        var inner = Field(outer, "inner", point);
        var flag = Field(outer, "flag", h.Bool);
        var local = Local(nested ? outer : point);
        Expression receiver = nested ? Access(local, inner) : local;
        var left = Access(receiver, x);
        var right = Access(receiver, y);
        var other = Local(local.Type, "other");
        var copy = new Method("Copy", point, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(receiver, point)),
        };

        AssertAssigned(Declare(local), Write(left), Evaluate(left),
            Evaluate(Assign(left, h.Binary(left, BinaryOperatorKind.Add, h.Literal(2L), h.Int))),
            Write(right), Need(receiver, point), Evaluate(h.Call(receiver, point)),
            Declare(other), Evaluate(Assign(other, New(local.Type))), Evaluate(other),
            new LocalFunctionStatement(copy, []), Evaluate(Call(copy)), Evaluate(right),
            nested ? Evaluate(Assign(Access(local, flag), h.Literal(true))) : Write(left), Evaluate(local));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void WholeAndFieldWritesMeetOnlyWhenBothPathsCoverTheSubtree(bool nested, bool complete)
    {
        var x = Field(point, "x", h.Int);
        var y = Field(point, "y", h.Int);
        var outer = HandBuiltModel.Struct("Nested");
        var inner = Field(outer, "inner", point);
        _ = Field(outer, "flag", h.Bool);
        var local = Local(nested ? outer : point);
        Expression receiver = nested ? Access(local, inner) : local;
        var first = Write(Access(receiver, x));
        var fields = complete ? HandBuiltModel.Block(first, Write(Access(receiver, y))) : HandBuiltModel.Block(first);
        var path = new IfStatement(Local(h.Bool, "branch"), HandBuiltModel.Block(Evaluate(Assign(receiver, New(point)))), fields);
        var body = HandBuiltModel.Block(Declare(local), path, Need(receiver, point));
        var findings = h.Built.Analyze(new DefiniteAssignmentAnalyzer(), body);
        if(complete)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0220", Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData("branches")]
    [InlineData("return")]
    [InlineData("breaks")]
    [InlineData("preserved before loop")]
    [InlineData("declared in loop")]
    public void AFieldReadRequiresAssignmentOnItsOwnReachablePaths(string path)
    {
        var x = Field(point, "x", h.Int);
        var y = Field(point, "y", h.Int);
        var p = Local(point);
        var first = Access(p, x);
        var second = Access(p, y);
        var flag = Local(h.Bool, "flag");
        var stop = Evaluate(Assign(flag, h.Literal(false)));
        Statement code = path switch
        {
            "branches" => new IfStatement(flag, HandBuiltModel.Block(Write(first)), HandBuiltModel.Block(Write(first))),
            "return" => new IfStatement(flag, HandBuiltModel.Block(Write(first)), HandBuiltModel.Block(new ReturnStatement(null, null))),
            "breaks" => new WhileStatement(h.Literal(true), HandBuiltModel.Block(If(flag, Write(first), new BreakStatement()), Write(first), new BreakStatement())),
            "preserved before loop" => HandBuiltModel.Block(Write(first), new WhileStatement(flag, HandBuiltModel.Block(Write(second), stop))),
            "declared in loop" => new WhileStatement(flag, HandBuiltModel.Block(Declare(p), Write(first), Evaluate(first), stop)),
            _ => throw new InvalidOperationException(path),
        };

        if(path == "declared in loop")
        {
            AssertAssigned(code);
        }
        else
        {
            AssertAssigned(Declare(p), code, Evaluate(first));
        }
    }

    [Fact]
    public void TwoInstancesHaveIndependentFieldState()
    {
        var x = Field(point, "x", h.Int);
        var y = Field(point, "y", h.Int);
        var a = Local(point, "a");
        var b = Local(point, "b");
        var first = Access(a, x);
        var second = Access(b, y);
        AssertAssigned(Declare(a), Declare(b), Write(first), Write(second), Evaluate(first), Evaluate(second));
    }

    [Theory]
    [InlineData("direct", false, true)]
    [InlineData("delegate", false, true)]
    [InlineData("forward", false, true)]
    [InlineData("direct", true, true)]
    [InlineData("direct", false, false)]
    public void LocalFunctionEntranceReadsOnlyTheCapturedPath(string entry, bool nested, bool assigned)
    {
        var x = Field(point, "x", h.Int);
        var y = Field(point, "y", h.Int);
        var outer = HandBuiltModel.Struct("Nested");
        var inner = Field(outer, "inner", point);
        var local = Local(nested ? outer : point);
        Expression receiver = nested ? Access(local, inner) : local;
        var target = Access(receiver, x);
        var function = new Method("Read", h.Int, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(target, h.Int)),
        };
        var forward = new Method("Forward", h.Int, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(Call(function), h.Int)),
        };
        Expression invoke(int offset)
        {
            return entry switch
            {
                "delegate" => new FunctionReferenceExpression(HandBuiltModel.Node(offset), null, function, h.Built.Interner.GetOrCreateFunctionType([], h.Int)),
                "forward" => Call(forward, offset),
                _ => Call(function, offset),
            };
        }

        var body = HandBuiltModel.Block(Declare(local), new LocalFunctionStatement(function, []), new LocalFunctionStatement(forward, []),
            Write(assigned ? target : Access(receiver, y)), Evaluate(invoke(7)), Evaluate(invoke(14)));
        var findings = h.Built.Analyze(new DefiniteAssignmentAnalyzer(), body);
        Assert.Equal(assigned ? 0 : 1, findings.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void LambdaAndAsyncCanReadTheAssignedLeafWithoutItsSiblings(bool async, bool nested)
    {
        var x = Field(point, "x", h.Int);
        _ = Field(point, "y", h.Int);
        var outer = HandBuiltModel.Struct("Nested");
        var inner = Field(outer, "inner", point);
        var local = Local(nested ? outer : point);
        var target = Access(nested ? Access(local, inner) : local, x);
        var body = HandBuiltModel.Block(Evaluate(target));
        Expression captured = async ? new AsyncBlockExpression(HandBuiltModel.Node(), body, h.Built.Type("Task"), false)
            : new LambdaExpression(HandBuiltModel.Node(), [], target, null, false, h.Built.Interner.GetOrCreateFunctionType([], h.Int));

        AssertAssigned(Declare(local), Write(target), Evaluate(captured));
    }

    [Fact]
    public void ConstructedInheritedReferenceAndStaticStorageUseTheirActualLayout()
    {
        var x = Field(point, "x", h.Int);
        var y = Field(point, "y", h.Int);
        var extended = HandBuiltModel.Struct("Extended");
        extended.BaseType = point;
        var z = Field(extended, "z", h.Int);
        var p = Local(extended);
        var wrapper = HandBuiltModel.Struct("Wrapper<>");
        var t = new TypeParameter("T", 0, wrapper.Scope, wrapper);
        wrapper.TypeParametersList.Add(t);
        var inner = Field(wrapper, "inner", t);
        var other = Field(wrapper, "other", h.Int);
        var w = Local(h.Built.Interner.GetOrCreateConstructedType(wrapper, [point]));
        var number = Local(h.Built.Interner.GetOrCreateConstructedType(wrapper, [h.Int]));
        var nested = Access(w, inner, point);
        var box = HandBuiltModel.Class("Box");
        var value = Field(box, "value", h.Int);
        var holder = HandBuiltModel.Struct("Holder");
        var reference = Field(holder, "box", box);
        _ = Field(holder, "other", h.Int);
        var held = Local(holder);
        var stored = Access(held, reference);
        var staticField = new Field("shared", h.Int, default, new MemberModifiers { IsStatic = true }) { DeclaringType = extended };
        extended.FieldsList.Add(staticField);

        AssertAssigned(Declare(w), Write(Access(nested, x)), Evaluate(Access(nested, x)),
            Write(Access(nested, y)), Write(Access(w, other)), Evaluate(w),
            Declare(number), Write(Access(number, inner, h.Int)), Write(Access(number, other)), Evaluate(number),
            Declare(p), Write(Access(p, x)), Evaluate(Access(p, x)), Write(Access(p, y)), Write(Access(p, z)), Evaluate(p),
            Declare(held), Evaluate(Assign(stored, New(box))), Write(Access(stored, value)), Evaluate(Access(stored, value)));
    }

    [Fact]
    public void ConstructedStorageAndAnEmptyStructAreReadableAsValues()
    {
        var field = Field(point, "x", h.Int);
        field.Initializer = h.Literal(7L);
        var property = new Property("Value", h.Int, new MemberModifiers())
        {
            DeclaringType = point,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        point.PropertiesList.Add(property);
        var local = Local(point);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), local, property.Name, property.Type, member: new PropertyResult(property, point, []));
        var empty = Local(HandBuiltModel.Struct("Empty"));

        AssertAssigned(Give(local, New(point)), Write(access), Evaluate(access), Evaluate(Access(local, field)),
            Declare(empty), Evaluate(empty));
    }

    private static Field Field(ConcreteType owner, string name, IMistType type)
    {
        var field = new Field(name, type, default, new MemberModifiers()) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static MemberAccessExpression Access(Expression receiver, Field field, IMistType? type = null, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, type ?? field.Type,
            member: new FieldResult(field, receiver.Type, []));
    }

    private static NewExpression New(IMistType type)
    {
        return new(HandBuiltModel.Node(), type, [], null, [], []);
    }

    private static InvocationExpression Call(Method method, int offset = 0)
    {
        return new(HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], method.ReturnType, method, []);
    }

    private Statement Write(Expression target)
    {
        return Evaluate(Assign(target, h.Literal(1L)));
    }

    private static LocalDeclarationStatement Declare(LocalReferenceExpression local)
    {
        return new(local.Local, null);
    }

    private void AssertAssigned(params Statement[] statements)
    {
        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), HandBuiltModel.Block(statements)));
    }
}