using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The by-ref keyword an ARGUMENT takes, read from the parameter it fills.
/// <para>
/// Mist has one by-ref spelling and C# has three, so the call site cannot carry the answer: the
/// grammar offers only <c>ref</c> (Mist.storm's RefArgument) and binding drops even that. The callee
/// is the only surviving record, which is also the one C# insists both sides agree on.
/// </para>
/// <para>
/// A SIBLING of <see cref="RefKeywords"/> rather than part of it. That one spells a DECLARATION,
/// whose alphabet is "" / ref / ref readonly; this spells a USE, whose alphabet is "" / ref / in /
/// out. Sharing a signature would put the CLR calling convention and the ownership-lending
/// modifiers in one function that has to mean different things to each caller.
/// </para>
/// </summary>
internal static class ArgumentKeywords
{
    /// <summary>
    /// No inference here. Deciding what a parameter IS belongs to whatever built it -- the
    /// projector reading CLR metadata, or the builder reading Mist source -- because only they can
    /// see the evidence. A genuine <c>in</c> and an <c>[In] ref</c> reach this function as the same
    /// modifier flags and need opposite keywords, so any rule written here from the flags alone is
    /// wrong for one of them whichever way it goes.
    /// </summary>
    public static string For(Parameter parameter, Method? callee = null)
    {
        if(AsyncLentLocations.TakesCell(callee, parameter))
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
        return (LendingConvention.ByLocation(parameter) || BorrowsGenericUnion(parameter))
            && (method is null || !AsyncPromotion.EmitsAsync(method));
    }

    internal static bool BorrowsGenericUnion(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed }
            && Requirement.Unrefined(parameter.Type) is UnionType union
            && union.Constituents.Any(member => Requirement.Unrefined(member) is TypeParameter open && OwnedTypes.ConstrainedOwned(open));
    }
}