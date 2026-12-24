using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A type argument that holds <c>unknown</c> is spelled <c>object</c>, a closing the object behind a view does not have. The
/// relay is generic in the method's own parameters and the call writes none, so the runtime binder reads from the object each
/// one a class closes; the rest are stated by an argument typed by them. An interface or an optional view states nothing the
/// binder can count on, because <c>object</c> already serves a covariant closing and an absent value has no type to read.
/// The relay keeps the method's own accessibility, so whatever could call the method can call it and name its types.
/// </summary>
internal static partial class UnknownLocationRelays
{
    private static UnknownLocationRelay? Inferring(InvocationExpression call, UnknownLocationRelay? lending)
    {
        if(call is not { DefaultClosing: null, Method: { DeclaringType: ConcreteType owner, ClosedBlock: null, TypeParametersList: { Count: > 0 } declared } method }
            || method.Modifiers is { IsIntrinsic: true } or { IsClrProjected: true } or { IsRef: true }
            || (owner is not ClassType && !method.Modifiers.IsStatic && AsyncPromotion.EmitsAsync(method))
            || TypeArguments(call) is not { } arguments || arguments.Count != declared.Count || !arguments.Any(TypeParameterOccurrences.BearsUnknown)
            || UnionSpecialization.Specializes(method) || Monomorph.PacksIn(declared).Count > 0 || MethodEmitter.HidesParameters(method)
            || SlotLift.Synthesized(declared).Count > 0 || ConstructionLowering.TracksCall(method) || GenericReadonlyLoan.ReturnsLoan(method))
        {
            return null;
        }

        var viewing = TypeSubstitution.ForParameters(declared, arguments);
        var opened = declared.Where((parameter, i) => TypeParameterOccurrences.BearsUnknown(arguments[i])
            && method.ParametersList.Exists(taken => taken is { IsFlattened: false, Modifier.IsRef: false } && Closes(taken.Type, parameter)
                && DynamicOperands.Spells(viewing.Apply(taken.Type, interner: null)))).ToList();
        if(opened.Count == 0)
        {
            return null;
        }

        var viewedBy = TypeSubstitution.ForParameters(opened, opened.ConvertAll(parameter => arguments[declared.IndexOf(parameter)]));
        var lent = Reached(call, method).Select(parameter => (parameter, Collected: IsCollected(call, parameter) ? ValuePack.ElementOf(parameter) : null))
            .Where(each => each.Collected is not null || TypeParameterOccurrences.In(each.parameter.Type).Any(opened.Contains))
            .Select(each => new LentParameter(each.parameter, viewedBy.Apply(each.Collected ?? each.parameter.Type, interner: null), each.Collected is not null))
            .Where(each => IsEntered(Arguments(call, each.Parameter), each, viewing.Apply(each.Parameter.Type, interner: null), closing: null)).ToList();
        if(lending is not null)
        {
            var received = Viewed((ClassType)lending.Owner, (ConstructedType)DefaultSlots.ConcreteReceiver(((MemberAccessExpression)call.Receiver).Receiver.Type))!;
            lent = [.. lending.Lent.Select(each => each with { Viewed = viewedBy.Apply(each.Viewed, interner: null) }),
                .. lent.Where(each => !lending.Lends(each.Parameter)).Select(each => each with { Viewed = received.Apply(each.Viewed, interner: null) })];
        }

        return new UnknownLocationRelay(owner, method, Closing: null, lent, UnknownReturn.Declared, "") { Stated = declared.FindAll(parameter => !opened.Contains(parameter)) };
    }

    public static string? StatedArguments(UnknownLocationRelay? relay, InvocationExpression call)
    {
        return relay is { Stated: { Count: > 0 } stated }
            ? string.Join(", ", stated.Select(parameter =>
                $"default({Statement(BodyEmitter.EmitTypeArguments([TypeArguments(call)![parameter.Ordinal]], [parameter]))})!"))
            : null;
    }

    internal static string? StatedParameters(IReadOnlyList<TypeParameter> stated)
    {
        return stated.Count == 0 ? null : string.Join(", ", stated.Select(parameter =>
            $"{Statement($"<{TypeNameEmitter.Emit(parameter)}>")} {IdentifierSpelling.Generated("__stated", parameter.Name)}"));
    }

    private static string Statement(string closing)
    {
        return $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}{closing}";
    }

    private static IReadOnlyList<IMistType>? TypeArguments(InvocationExpression call)
    {
        return call.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => null,
        };
    }

    private static bool Closes(IMistType type, TypeParameter parameter)
    {
        return BodyEmitter.Unaliased(type) is ConstructedType { Definition: ClassType } closed && Indexability.ArrayElement(closed) is null
            && closed.TypeArguments.Any(argument => ReferenceEquals(argument, parameter) || Closes(argument, parameter));
    }
}