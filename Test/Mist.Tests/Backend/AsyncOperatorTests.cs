using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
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
    [InlineData(false, "return new Copy(await Sink.Read());")]
    [InlineData(true, " = Sink.Read().GetAwaiter().GetResult();")]
    public void AConversionCopiedFromACloneIsAStaticMethodOverItsOperand(bool stored, string statement)
    {
        var f = new LifetimeFragments();
        var source = new DeclarationFragments().Class("Source");
        var copy = new DeclarationFragments().Class("Copy");
        copy.CloneSource = source;
        var made = new Field("made", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = true }) { DeclaringType = source };
        source.FieldsList.Add(made);
        var constructor = new Constructor("Copy", copy, [new Parameter("n", f.Int32)], DeclarationFragments.Public) { DeclaringType = copy };
        copy.ConstructorsList.Add(constructor);
        var callee = new Method("Read", f.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var node = HandBuiltModel.Node();
        Expression read = stored ? LifetimeFragments.Ref(made) : f.Call(callee);
        var returned = LifetimeFragments.Return(new NewExpression(node, copy, [read], constructor, [], [f.Int32]));
        var body = stored
            ? HandBuiltModel.Block(LifetimeFragments.Run(new AssignmentExpression(node, LifetimeFragments.Ref(made), f.Call(callee), f.Int32)), returned)
            : HandBuiltModel.Block(returned);
        var conversion = new CastOperator(copy, new Parameter("value", source), false, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = copy,
            ClonesThrough = new Method("Clone", source, [], DeclarationFragments.Public) { DeclaringType = source },
            IsCalled = true,
            Body = body,
        };
        copy.CastOperatorsList.Add(conversion);
        var unit = new CompilationUnit { SourcePath = "copy.mist" };
        unit.Types.AddRange([source, copy]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(callee);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using(AsyncPromotion.Enter(f.Model.Model))
        {
            CastOperatorEmitter.Emit(conversion, writer, diagnostics);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("public static async System.Threading.Tasks.Task<Copy> __Convert_0(Source @this)", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains(statement, writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("short circuit", "short-circuit")]
    [InlineData("mixed comparison", "comparison paired")]
    [InlineData("native binary", "native operator contract")]
    [InlineData("native unary", "native operator contract")]
    [InlineData("native implicit", "native operator contract")]
    [InlineData("native explicit", "native operator contract")]
    [InlineData("library operator", "externally callable")]
    [InlineData("library conversion", "externally callable")]
    [InlineData("ref parameter", "by-reference or stack-bound")]
    [InlineData("borrowed parameter", "by-reference or stack-bound")]
    [InlineData("stack return", "by-reference or stack-bound")]
    [InlineData("generic", "specialized operator signature")]
    [InlineData("context", "specialized operator signature")]
    public void AFixedOperatorOrConversionContractIsRefused(string form, string reason)
    {
        var f = new LifetimeFragments();
        var owner = HandBuiltModel.Struct("Meter");
        var node = HandBuiltModel.Node(10);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true, Accessibility = Accessibility.Public };
        var kind = form switch
        {
            "short circuit" => OperatorKind.LogicalAnd,
            "mixed comparison" => OperatorKind.LessThan,
            "native unary" => OperatorKind.Minus,
            _ => OperatorKind.Plus,
        };
        if(form == "borrowed parameter")
        {
            owner.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        }

        var parameter = new Parameter("a", owner, new ParameterModifier
        {
            IsRef = form == "ref parameter",
            Ownership = form == "borrowed parameter" ? OwnershipKind.Borrowed : OwnershipKind.Unrestricted,
        });
        ConcreteType result = form switch
        {
            "stack return" => f.Lease,
            "mixed comparison" => f.Boolean,
            _ => owner,
        };
        List<Parameter> operands = form == "native unary" ? [parameter] : [parameter, new Parameter("b", owner)];
        var op = new Operator(kind, result, operands, modifiers) { DeclaringType = owner, DeclarationNode = node, Body = HandBuiltModel.Block() };
        var cast = new CastOperator(f.Int32, parameter, form == "native implicit", modifiers) { DeclaringType = owner, DeclarationNode = node, Body = HandBuiltModel.Block() };
        switch(form)
        {
            case "library operator":
            case "library conversion":
                owner.Assembly = new MistAssembly("Library", MistAssemblyKind.Self) { IsLibrary = true };
                break;
            case "native binary":
            case "native unary":
            case "native implicit":
            case "native explicit":
                var contract = new AbstractType("INumber", "System.Numerics", null, null, null) { Assembly = MistAssembly.Ambient };
                _ = contract.UnprojectedMemberNames.Add(form switch
                {
                    "native binary" => "op_Addition",
                    "native unary" => "op_UnaryNegation",
                    "native implicit" => "op_Implicit",
                    _ => "op_Explicit",
                });
                owner.BaseAbstractTypes.Add(contract);
                break;
            case "mixed comparison":
                owner.OperatorsList.Add(new Operator(OperatorKind.GreaterThan, result, operands, default));
                break;
            case "generic":
                op.TypeParametersList.Add(new TypeParameter("T", 0, owner.Scope, null));
                break;
            case "context":
                op.ContextBindingsList.Add(new ContextBinding(f.Int32, "value"));
                break;
        }

        var diagnostics = new DiagnosticBag();
        if(form is "native implicit" or "native explicit" or "library conversion")
        {
            CastOperatorEmitter.Emit(cast, new CSharpWriter(), diagnostics);
        }
        else
        {
            OperatorEmitter.Emit(op, new CSharpWriter(), diagnostics);
        }

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains(reason, diagnostic.Message);
        Assert.Equal(10, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ACompoundUpdateOrConditionalConversionReportsAtItsUse(bool lifted)
    {
        var owner = HandBuiltModel.Struct("Meter");
        var integer = new HandBuiltModel().Type("Int32");
        var node = HandBuiltModel.Node(22);
        var operand = LifetimeFragments.Ref(new LocalVariable("m", owner));
        var parameter = new Parameter("m", owner);
        var asyncStatic = new MemberModifiers { IsAsync = true, IsStatic = true };
        var cast = new CastOperator(integer, parameter, false, asyncStatic) { DeclaringType = owner };
        var op = new Operator(OperatorKind.Plus, owner, [parameter, new Parameter("n", owner)], asyncStatic) { DeclaringType = owner };
        Expression use = lifted
            ? new CastExpression(node, operand, integer, [new ConversionFunction(cast, owner, integer)], integer) { IsConditional = true }
            : new CompoundAssignmentExpression(node, operand, BinaryOperatorKind.Add, operand, owner, op, IncrementForm.None);
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitExpression(use, new CSharpWriter(), diagnostics);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains("compound update or lifted conversion", diagnostic.Message);
        Assert.Equal(22, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }
}