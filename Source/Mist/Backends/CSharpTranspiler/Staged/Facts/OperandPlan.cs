using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class OperandPlan(OperandAction action)
{
    public bool Format => action.Use == OperandUse.Format;
    public bool Allocate => action.Use == OperandUse.Allocate;
    public Expression Source => (Expression)action.Source;
    public string? Text => (action.Source as InterpolatedStringText)?.Text;
    public IMistType? Target => action.Target;
    public int? Position => action.Position;
}

internal sealed partial class BodyContent
{
    public IReadOnlyList<OperandPlan> Operands(Expression site)
    {
        return [.. content.Of(site).Operands.Select(action => new OperandPlan(action))];
    }
}