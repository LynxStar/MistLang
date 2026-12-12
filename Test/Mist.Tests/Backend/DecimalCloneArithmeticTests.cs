using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DecimalCloneArithmeticTests
{
    [Theory]
    [InlineData(OperatorKind.Plus, "+", "AddCheckedDecimal")]
    [InlineData(OperatorKind.Minus, "-", "SubtractCheckedDecimal")]
    [InlineData(OperatorKind.Star, "*", "MultiplyCheckedDecimal")]
    public void CheckedDecimalCloneOperatorsEvaluateOnceAndWrapOnlySuccess(OperatorKind kind, string symbol, string helper)
    {
        var model = new ResultModel();
        var standard = new MistAssembly("Standard", MistAssemblyKind.Standard);
        model.Definition.Assembly = standard;
        var source = new StructType("Decimal", "Standard", null, null, null)
        {
            Assembly = standard,
            Modifiers = new() { IsIntrinsic = true, IsReadonly = true, IsOwned = true },
        };
        var error = new ClassType("Exception", "System", null, null, null) { Assembly = MistAssembly.Ambient };
        var clone = new StructType("Amount", "Probe", null, null, null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
            CloneSource = source,
            CloneSourceType = source,
            Modifiers = source.Modifiers,
        };
        var declaration = new OperatorDeclarationNode();
        var modifiers = new MemberModifiers { IsIntrinsic = true, IsStatic = true, IsPure = true, IsReadonly = true };
        var original = new Operator(kind, model.Result(source, error),
            [new Parameter("a", source), new Parameter("b", source)], modifiers)
        {
            DeclaringType = source,
            DeclarationNode = declaration,
        };
        source.OperatorsList.Add(original);
        var renamed = new Operator(kind, model.Result(clone, error),
            [new Parameter("a", clone), new Parameter("b", clone)], modifiers)
        {
            DeclaringType = clone,
            DeclarationNode = declaration,
        };
        clone.OperatorsList.Add(renamed);

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        IntrinsicCloneEmitter.EmitOperator(renamed, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal($$"""
            public static global::Standard.Result<global::Probe.Amount, global::System.Exception> operator {{symbol}}(global::Probe.Amount a, global::Probe.Amount b)
            {
                var inspected = global::Standard.ResultArithmetic.{{helper}}(a.Value, b.Value).Inspect();
                if (inspected.IsTuple_2_Boolean_Exception)
                {
                    return global::Standard.Result<global::Probe.Amount, global::System.Exception>.Failure(inspected.AsTuple_2_Boolean_Exception.Item2);
                }
                return global::Standard.Result<global::Probe.Amount, global::System.Exception>.Success(new global::Probe.Amount(inspected.AsTuple_2_Boolean_Decimal.Item2));
            }
            """.ReplaceLineEndings("\n"), writer.ToString().ReplaceLineEndings("\n").TrimEnd());
    }
}