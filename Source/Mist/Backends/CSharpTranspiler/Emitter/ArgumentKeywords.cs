using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The by-ref keyword an ARGUMENT takes, read from the parameter it fills. <see cref="ByRefDirection"/> documents why
/// neither the call site nor the parameter's modifiers can supply it. <see cref="RefKeywords"/> spells a DECLARATION,
/// whose keywords differ.
/// </summary>
internal static class ArgumentKeywords
{
    public static string For(Parameter parameter, Method? callee = null)
    {
        if(StoredLists.IsMember(callee) || AsyncLentLocations.TakesCell(callee, parameter))
        {
            return "";
        }

        return parameter.Modifier.Direction switch
        {
            ByRefDirection.Ref => "ref ",
            ByRefDirection.In => "in ",
            ByRefDirection.Out => "out ",
            _ => BorrowsByRef(parameter, callee) ? "ref " : "",
        };
    }

    public static string Prefix(Parameter parameter, Method? method, IMistType? target = null)
    {
        var keyword = Passing(parameter, method, target);
        return BorrowMarker.Name(parameter, method) is null ? keyword : $"default({BorrowMarker.Type}), {keyword}";
    }

    public static string Passing(Parameter parameter, Method? method, IMistType? target = null)
    {
        return BorrowedCarrier.PassesLoan(parameter, method, target) ? "" : For(parameter, method);
    }

    public static bool BorrowsByRef(Parameter parameter, Method? method)
    {
        return (LendingConvention.ByLocation(parameter) || LendingConvention.BorrowsGenericUnion(parameter))
            && !StoredLists.IsMember(method) && (method is null || !AsyncPromotion.EmitsAsync(method));
    }
}