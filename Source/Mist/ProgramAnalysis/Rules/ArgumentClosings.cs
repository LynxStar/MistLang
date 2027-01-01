using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed record ArgumentClosing(Expression Value, IMistType Target, Parameter? Parameter, SlotMeeting Meeting, bool TypeOnly)
{
    public static IEnumerable<ArgumentClosing> Of(TypeInterner interner, IndexExpression index)
    {
        return Of(interner, index.Arguments, index.ParameterTypes, index.Indexer?.ParametersList, index.Receiver,
            null, index.Captures, null, OwnSlots.Path(index), index.Form);
    }

    public static IEnumerable<ArgumentClosing> Of(
        TypeInterner interner, IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? parameterTypes,
        IReadOnlyList<Parameter>? parameters, Expression? receiver, Method? callee,
        IReadOnlyCollection<SlotCapture>? exact, IEnumerable<IMistType>? stated, IReadOnlyList<ConstructedType>? path, CallForm? form = null)
    {
        if(parameterTypes is null)
        {
            yield break;
        }

        var flattened = ArgumentTargets.HasPack(parameters);
        var meeting = new SlotMeeting(exact ?? [], Receiver: receiver) { Inner = SlotMeeting.Inside(exact ?? [], stated), Path = path };
        var targets = flattened
            ? ArgumentTargets.Of(parameters, parameterTypes, [.. arguments.Select(argument => argument is SpreadExpression ? null : argument.Type)], interner, form)
            : parameterTypes;

        if(targets is null)
        {
            yield break;
        }

        foreach(var input in ArgumentInput.Bind(arguments, parameters))
        {
            var argument = input.Source;
            if(targets.ElementAtOrDefault(input.Index) is not { } target || (flattened && argument is SpreadExpression))
            {
                continue;
            }

            var parameter = input.Formal;
            var declared = flattened ? null : SlotIdentity.Declared(callee, input.Ordinal) ?? parameter?.Type;
            var typeOnly = input.IsOutput || (parameter is not null && SlotBorrowArguments.IsSlotBorrow(parameter));
            var at = typeOnly ? SlotMeeting.Equal : meeting;
            at = at with
            {
                Declared = declared,
                TargetSite = parameter?.DeclarationNode,
                Alike = typeOnly || parameter is { Modifier.Direction: ByRefDirection.Ref },
            };
            yield return new ArgumentClosing(argument, target, parameter, at, typeOnly);
        }
    }
}