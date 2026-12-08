using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncOperatorTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OperatorShapeFollowsSuspension(bool conversion, bool suspends)
    {
        var type = HandBuiltModel.Struct("Meter");
        var modifiers = new MemberModifiers { IsAsync = suspends };
        Method operation = conversion
            ? new CastOperator(type, new Parameter("n", type), true, modifiers)
            : new Operator(OperatorKind.Minus, type, [new Parameter("n", type)], modifiers);

        Assert.Equal(suspends, AsyncOperators.Applies(operation));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("binary")]
    [InlineData("comparison")]
    [InlineData("unary")]
    [InlineData("explicit")]
    [InlineData("implicit")]
    public void TheBoundOperatorAndItsUseShareTheAwaitableMethod(string form)
    {
        var f = new LifetimeFragments();
        var owner = HandBuiltModel.Struct("Meter");
        var modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public };
        var operand = LifetimeFragments.Ref(new LocalVariable("m", owner));
        var parameter = new Parameter("m", owner);
        var result = form == "comparison" ? f.Boolean : f.Int32;
        var callee = new Method("Read", result, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var body = HandBuiltModel.Block(LifetimeFragments.Return(f.Call(callee)));
        var operation = new Operator(form == "comparison" ? OperatorKind.GreaterThan : form == "unary" ? OperatorKind.Minus : OperatorKind.Plus,
            result, form == "unary" ? [parameter] : [parameter, new Parameter("n", owner)], modifiers)
        { Body = body, DeclaringType = owner };
        var cast = new CastOperator(result, parameter, form == "implicit", modifiers) { Body = body, DeclaringType = owner };
        var candidates = new[] { new ConversionFunction(cast, owner, result) };
        var node = operand.Node;
        Expression use = form switch
        {
            "unary" => new UnaryExpression(node, UnaryOperatorKind.Negate, operand, result) { Operator = operation, ParameterTypes = [owner] },
            "explicit" => new CastExpression(node, operand, result, candidates, result),
            "implicit" => new ImplicitConversionExpression(node, operand, result, candidates),
            _ => new BinaryExpression(node, operand, form == "comparison" ? BinaryOperatorKind.GreaterThan : BinaryOperatorKind.Add, operand, result)
            { Operator = operation, ParameterTypes = [owner, owner] },
        };
        var conversion = form is "implicit" or "explicit";
        if(conversion)
        {
            owner.CastOperatorsList.Add(cast);
        }
        else
        {
            owner.OperatorsList.Add(operation);
        }

        var unit = new CompilationUnit { SourcePath = "meter.mist" };
        unit.Types.Add(owner);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(callee);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        if(conversion)
        {
            CastOperatorEmitter.Emit(cast, writer, diagnostics);
        }
        else
        {
            OperatorEmitter.Emit(operation, writer, diagnostics);
        }

        BodyEmitter.EmitExpression(use, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var name = conversion ? "__Convert_0" : "__Operator_0";
        Assert.Contains($"async System.Threading.Tasks.Task<{(form == "comparison" ? "bool" : "int")}> {name}(", writer.ToString());
        Assert.Contains($"await {TypeNameEmitter.Emit(owner)}.{name}({(form is "binary" or "comparison" ? "m, m" : "m")})", writer.ToString());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AFixedOperatorContractIsRefused(bool shortCircuit)
    {
        var owner = HandBuiltModel.Struct("Meter");
        var parameters = new List<Parameter> { new("a", owner), new("b", owner) };
        var boolean = new HandBuiltModel().Type("Boolean");
        var op = new Operator(shortCircuit ? OperatorKind.LogicalAnd : OperatorKind.LessThan, boolean, parameters, new MemberModifiers { IsAsync = true })
        { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node(10) };
        owner.OperatorsList.Add(new Operator(OperatorKind.GreaterThan, boolean, parameters, default));
        var diagnostics = new DiagnosticBag();
        OperatorEmitter.Emit(op, new CSharpWriter(), diagnostics);

        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }
}