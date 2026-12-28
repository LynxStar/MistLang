using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal static class LoweredReads
{
    public static ReadAnswer Of(Operand operand)
    {
        return operand switch
        {
            Constant => ReadAnswer.Fixed,
            LocalValue read => Of(read.Local),
            LocalPlace or MemberPlace or StaticPlace or ElementPlace or PayloadPlace or ChosenPlace => ReadAnswer.Place,
            _ => throw new InvalidOperationException($"Unknown operand {operand.GetType().Name}."),
        };
    }

    public static ReadAnswer Of(LoweredLocal local)
    {
        var fixedValue = local.Kind switch
        {
            LoweredLocalKind.Temporary => local.Passing == ArgumentPassing.Value,
            LoweredLocalKind.Counter or LoweredLocalKind.OwnershipFlag => false,
            LoweredLocalKind.Self => PlaceConstruction.FixedRoot(RootKind.Self, local.Passing != ArgumentPassing.Value),
            LoweredLocalKind.ValueParameter => PlaceConstruction.FixedRoot(RootKind.TypeArgument),
            LoweredLocalKind.Parameter => PlaceConstruction.FixedRoot(RootKind.Parameter),
            LoweredLocalKind.Declared => PlaceConstruction.FixedRoot(RootKind.Local),
            _ => throw new InvalidOperationException($"Unknown local kind {local.Kind}."),
        };
        return fixedValue ? ReadAnswer.Fixed : ReadAnswer.Copied;
    }

    public static Operand Settle(Operand operand, Func<LocalValue, Operand> copy)
    {
        return Of(operand) switch
        {
            ReadAnswer.Fixed => operand,
            ReadAnswer.Copied => copy((LocalValue)operand),
            _ => PlaceParts.Map((Place)operand, part => Settle(part, copy)),
        };
    }
}

internal sealed partial class BodyContent
{
    public Operand Settle(Operand operand, Func<LocalValue, Operand> copy)
    {
        if(operand is LocalValue { Origin: Expression source, Local.Kind: LoweredLocalKind.Self or LoweredLocalKind.Declared or LoweredLocalKind.Parameter } read
            && source is LocalReferenceExpression or ThisExpression)
        {
            return content.PlaceOf(source).FixedValue ? read : copy(read);
        }

        return LoweredReads.Settle(operand, copy);
    }
}