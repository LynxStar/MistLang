using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A body that is one expression ends the fresh operand a call never took, as a block does (drop-semantics 2.8).
/// </summary>
[Trait("Tier", "2")]
public sealed class ExpressionBodyOperandTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("local")]
    [InlineData("field")]
    [InlineData("getter")]
    public void AFreshOperandIsHeldUntilTheCallTakesItAndEndedWhenALaterOperandThrows(string position)
    {
        var sum = new Method("Sum", f.Int32, [new Parameter("t", f.Token), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var body = f.Call(sum, f.New(1), f.Call(f.Risky));

        var emitted = position switch
        {
            "local" => Emitted(HandBuiltModel.Block(Declare(f.Local("call", Lambda(body).Type), Lambda(body)))),
            "field" => Standing(Lambda(body)),
            _ => Getter(body),
        };

        var call = Regex.Match(emitted,
            @"Sink\.Sum\(MistOwnership\.Taken\((?<held>__e\d+) = new Token\(1\), ref (?<flag>__e\d+)\), MistOwnership\.Handed(<\w+>)?\(Sink\.Risky\(\), ref \k<flag>\)\)");
        Assert.True(call.Success, emitted);
        var release = Assert.Single(Regex.Matches(emitted, $@"if \({call.Groups["flag"].Value}\)\s*\{{\s*{call.Groups["held"].Value}\.Drop\(\);"));
        var ends = emitted.IndexOf("finally", StringComparison.Ordinal);
        Assert.True(call.Index < ends && ends < release.Index, emitted);
    }

    [Theory]
    [InlineData("struct", true)]
    [InlineData("ref-struct", false)]
    public void AnAsyncLambdaOutsideABodyHoldsAReceiverAcrossItsAwaitUnlessItIsStackOnly(string shape, bool held)
    {
        var tasks = new PendingTaskFragments();
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = (MemberType)type };
        var called = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Fresh(type), bump.Name, f.Int32), [], f.Int32, bump, []);
        var pending = tasks.Await(Ref(f.Local("pending", tasks.Task)));
        var body = new BinaryExpression(HandBuiltModel.Node(), called, BinaryOperatorKind.Add, pending, f.Int32);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], body, null, false, f.Model.Interner.GetOrCreateFunctionType([], tasks.TaskOf(f.Int32))) { IsAsync = true };

        var emitted = Standing(lambda);

        Assert.Contains("await pending", emitted, StringComparison.Ordinal);
        Assert.Equal(held, emitted.Contains("MistOwnership.", StringComparison.Ordinal));
        Assert.Equal(held, emitted.Contains(".Drop();", StringComparison.Ordinal));
    }

    private LambdaExpression Lambda(Expression body)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], body, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Int32));
    }

    private static string Standing(Expression value)
    {
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(value, writer, new DiagnosticBag());
        return writer.ToString();
    }

    private string Getter(Expression body)
    {
        var getter = new PropertyAccessor { ExpressionBody = body };
        var property = new Property("Read", f.Int32, default) { Getter = getter, DeclaringType = f.Sink };
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        AccessorEmitter.Emit(getter, property, isSetter: false, isReadonly: false, writer, new DiagnosticBag(), f.Int32);
        return writer.ToString();
    }
}