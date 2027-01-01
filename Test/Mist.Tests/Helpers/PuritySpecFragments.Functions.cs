using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PuritySpecFragments
{
    public IReadOnlyList<Diagnostic> ConvertingALambda(Func<LocalVariable, Expression> result, bool declared = false)
    {
        var n = Variable("n", Integer);
        var f = Variable("f", Function(pure: true, Integer, Integer));
        return InMain(Declare(f, Lambda(n, result(n), null, f.Type, declared)));
    }

    public IReadOnlyList<Diagnostic> ConvertingABlockLambda(Func<LocalVariable, Block> body, bool declared = false)
    {
        var n = Variable("n", Integer);
        var f = Variable("f", Function(pure: true, Integer, Integer));
        return InMain(Declare(f, Lambda(n, null, body(n), f.Type, declared)));
    }

    public IReadOnlyList<Diagnostic> PassingALambda(Func<LocalVariable, Block> body)
    {
        var ops = Ops();
        var n = Variable("n", Integer);
        var r = Variable("r", Integer);
        return InMain(Declare(r, Call(ops.Twice, null, 0, Lambda(n, null, body(n), Function(pure: true, Integer, Integer)), Number(3))));
    }

    public IReadOnlyList<Diagnostic> CapturingALocal(bool isReadonly = false, bool declared = false, bool reassignedBefore = false, bool reassignedAfter = false)
    {
        var k = Variable("k", Integer, isReadonly: isReadonly);
        var n = Variable("n", Integer);
        var f = Variable("f", Function(pure: true, Integer, Integer));
        var statements = new List<Statement> { Declare(k, Number(1)) };

        if(reassignedBefore)
        {
            statements.Add(Set(Ref(k), Number(2)));
        }

        statements.Add(Declare(f, Lambda(n, Arithmetic(Ref(n), BinaryOperatorKind.Add, Ref(k, 37)), null, f.Type, declared)));

        if(reassignedAfter)
        {
            statements.Add(Set(Ref(k), Number(2)));
        }

        return InMain([.. statements]);
    }

    public IReadOnlyList<Diagnostic> ConvertingAMethodGroup(Func<Operations, Method> pick)
    {
        var ops = Ops();
        var m = Variable("m", Function(pure: true, Integer, Integer));
        return InMain(Declare(m, Group(ops.Type, pick(ops), m.Type)));
    }

    public IReadOnlyList<Diagnostic> PassingAMethodGroup(Func<Operations, Method> pick)
    {
        var ops = Ops();
        var r = Variable("r", Integer);
        return InMain(Declare(r, Call(ops.Twice, null, 0, Group(ops.Type, pick(ops), Function(pure: true, Integer, Integer)), Number(3))));
    }

    public IReadOnlyList<Diagnostic> InvokingAPlainFunctionValue()
    {
        var f = Input("f", Function(pure: false, Integer, Integer));
        var x = Input("x", Integer);
        var apply = Method(Host, "Apply", Integer, PureStatic, Returning(Invoke(f, 37, Ref(x))), f, x);
        return Judge(new PurityAnalyzer(), apply);
    }

    public IReadOnlyList<Diagnostic> InvokingAPureFunctionValueFromALocalReadonlyMethod()
    {
        var n = Field(Host, "n", Integer);
        var f = Input("f", Function(pure: true, Integer, Integer));
        var apply = Method(Host, "Apply", Integer, LocalReadonly, Returning(Invoke(f, 37, Own(n))), f);
        return Judge(new PurityAnalyzer(), apply);
    }

    private IReadOnlyList<Diagnostic> InMain(params Statement[] statements)
    {
        var main = Method(Host, "Main", unit, Static, HandBuiltModel.Block(statements));
        return Judge(new PurityAnalyzer(), main);
    }

    public Operations Ops()
    {
        var ops = HandBuiltModel.Class("Ops");
        var a = Input("n", Integer);
        var inc = Method(ops, "Inc", Integer, PureStatic, Returning(Arithmetic(Ref(a), BinaryOperatorKind.Add, Number(1))), a);
        var b = Input("n", Integer);
        var plain = Method(ops, "Plain", Integer, Static, Returning(Arithmetic(Ref(b), BinaryOperatorKind.Add, Number(1))), b);
        var c = Input("n", Integer);
        var bump = Method(ops, "Bump", Integer, Static, HandBuiltModel.Block(Set(StaticRead(Counter), Ref(c)), Return(Ref(c))), c);
        var f = Input("f", Function(pure: true, Integer, Integer));
        var x = Input("x", Integer);
        var twice = Method(ops, "Twice", Integer, PureStatic, Returning(Invoke(f, 0, Invoke(f, 0, Ref(x)))), f, x);
        return new Operations(ops, inc, plain, bump, twice);
    }

    public Block WritingAStaticWith(LocalVariable n)
    {
        return HandBuiltModel.Block(Set(StaticRead(Counter, 37), Ref(n)), Return(Ref(n)));
    }

    public Block FillingAnArrayWith(LocalVariable n)
    {
        var xs = Variable("xs", ArrayOfInt());
        return HandBuiltModel.Block(
            Declare(xs, new ArrayCreationExpression(Node(), Integer, Number(1), xs.Type)),
            Set(Element(xs, Integer), Ref(n)),
            Return(Element(xs, Integer)));
    }

    private static LambdaExpression Lambda(LocalVariable parameter, Expression? result, Block? body, IMistType type, bool declared = false)
    {
        return new LambdaExpression(Node(), [parameter], result, body, false, type) { IsPure = declared };
    }

    private static FunctionReferenceExpression Group(ClassType owner, Method method, IMistType type)
    {
        return new FunctionReferenceExpression(Node(37), new TypeReferenceExpression(Node(), owner), method, type);
    }

    public sealed record Operations(ClassType Type, Method Inc, Method Plain, Method Bump, Method Twice);
}