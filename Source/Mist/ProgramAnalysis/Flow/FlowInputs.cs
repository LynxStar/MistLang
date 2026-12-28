using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    public static InputMode Declared(Parameter parameter)
    {
        return parameter.Modifier switch
        {
            { Direction: ByRefDirection.Out } => InputMode.Output,
            { Direction: ByRefDirection.In } or { IsRef: true, IsReadonly: true } => InputMode.Readonly,
            { IsRef: true } or { Direction: ByRefDirection.Ref } => InputMode.Writable,
            _ => InputMode.Value,
        };
    }

    public static InputMode Passing(Parameter parameter, IMistType type)
    {
        var declared = Declared(parameter);
        if(declared != InputMode.Value || !LendingConvention.ByLocation(parameter))
        {
            return declared;
        }

        return type is TypeParameter ? InputMode.Open : LendingConvention.Located(type) ? InputMode.Lent : InputMode.Value;
    }

    public static ImmutableArray<IMistType> LentParts(Parameter? parameter, IMistType type)
    {
        return parameter is not null && Passing(parameter, type) == InputMode.Lent && type is UnionType union
            ? [.. union.Constituents.Where(LendingConvention.LocatedMember)] : [];
    }

    internal int? PackLength(MemberAccessExpression access)
    {
        return access.MemberName == "Length" && Close(access.Receiver.Type) is LiftedType { Value: TypePackValue pack }
            ? pack.Elements.Length : null;
    }

    internal InputPack? Pack(MemberRun run)
    {
        if(run.Member is not IOverload method || ValuePack.FlattenedSlot(method.ParametersList) is not { } ordinal)
        {
            return null;
        }

        var formal = method.ParametersList[ordinal];
        var bound = run.Site switch
        {
            InvocationExpression call => call.ParameterTypes,
            IndexExpression index => index.ParameterTypes,
            NewExpression creation => creation.ParameterTypes,
            Constructor chain => chain.ChainParameterTypes,
            ObjectInitializerAssignment entry => entry.AddParameterTypes,
            _ => null,
        };
        var type = Close(bound?.ElementAtOrDefault(ordinal) ?? run.Closing.Apply(formal.Type, interner));
        var whole = run.For(formal).ToArray() is [{ Target: { } target }] && TypeIdentity.Same(target, type);
        return new InputPack(formal, ordinal, type, whole);
    }

    private readonly TypeInterner interner = new();

    private ImmutableArray<BoundInput> Bind(
        IReadOnlyList<Parameter> parameters, IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? targets,
        IReadOnlyList<bool>? markers = null, IReadOnlyList<EmptySpread>? empty = null, CallForm? form = null)
    {
        var result = ImmutableArray.CreateBuilder<BoundInput>();
        var types = (targets ?? parameters.Select(parameter => parameter.Type).ToArray()).Select(Close).ToArray();
        var widths = arguments.Select(argument => argument is SpreadExpression spread && Close(spread.Operand.Type) is ITupleType tuple
            && !tuple.ElementTypes.Any(element => element is SpreadType) ? tuple.ElementTypes.Count : 1).ToArray();
        var expanded = !ArgumentTargets.HasPack(parameters) ? types : ArgumentTargets.Of(parameters, types,
            [.. arguments.SelectMany((argument, i) => Enumerable.Repeat(Close(argument.Type), widths[i]))], interner, form);
        var position = 0;
        for(var i = 0; i <= arguments.Count; i++)
        {
            foreach(var spread in empty ?? [])
            {
                if(spread.Before == i)
                {
                    result.Add(new BoundInput(InputRole.EmptySpread, i, spread.Spread, null, -1, null, null, null, InputMode.Value));
                }
            }

            if(i == arguments.Count)
            {
                break;
            }

            var input = ArgumentInput.At(arguments, parameters, i, markers);
            if(widths[i] == 0)
            {
                result.Add(new BoundInput(InputRole.EmptySpread, i, input.Source, null, -1, null, null, null, InputMode.Value));
                continue;
            }

            for(var projection = 0; projection < widths[i]; projection++, position++)
            {
                var target = expanded?.ElementAtOrDefault(position) ?? (input.PackSize is null ? input.In(types) : null);
                result.Add(Project(input, position, target, projection));
            }
        }

        foreach(var ordinal in Enumerable.Range(arguments.Count, Math.Max(0, ValuePack.OmittedDefaults(parameters, arguments.Count))))
        {
            var parameter = parameters[ordinal];
            if(parameter.HasNativeDefault)
            {
                result.Add(new BoundInput(InputRole.Default, ordinal, null, parameter, ordinal, null,
                    types.ElementAtOrDefault(ordinal), null, Declared(parameter)));
            }
        }

        return result.ToImmutable();
    }

    private static BoundInput Project(ArgumentInput input, int position, IMistType? target, int projection)
    {
        var (source, index, formal, ordinal, writtenRef, packSize) = input;
        var mode = (formal, target) switch
        {
            (_, null) => InputMode.Open,
            (null, _) => InputMode.Value,
            _ => Passing(formal, target),
        };
        if(mode == InputMode.Value && writtenRef == true)
        {
            mode = InputMode.Writable;
        }
        else if(mode == InputMode.Value && source is CloneExpression)
        {
            mode = InputMode.Clone;
        }

        return new BoundInput(InputRole.Argument, index, source, formal, ordinal, packSize is null ? null : position - ordinal,
            target, writtenRef, mode)
        { Projection = source is SpreadExpression && target is not null ? projection : null };
    }

    private ImmutableArray<BoundInput> Forwarding(FunctionReferenceExpression reference)
    {
        var parameters = reference.Method.ParametersList;
        if(ValuePack.FlattenedSlot(parameters) is not { } pack || DelegateShape.Of(Close(reference.Type)) is not { } shape)
        {
            return Generated(reference, parameters, InputRole.Forwarded, reference.ClosedParameterTypes);
        }

        return [.. shape.ParameterTypes.Select((type, index) =>
        {
            var ordinal = ArgumentInput.Slot(parameters, shape.ParameterTypes.Count, index);
            var formal = parameters[ordinal];
            return new BoundInput(InputRole.Forwarded, index, null, formal, ordinal, ordinal == pack ? index - pack : null,
                type, null, Passing(formal, type)) { GeneratedBy = reference };
        })];
    }

    private ImmutableArray<BoundInput> Generated(object source, IReadOnlyList<Parameter> parameters, InputRole role = InputRole.Generated,
        IReadOnlyList<IMistType>? targets = null)
    {
        return [.. parameters.Select((parameter, index) =>
        {
            var type = Close(targets?.ElementAtOrDefault(index) ?? parameter.Type);
            return new BoundInput(role, index, null, parameter, index, null, type, null, Passing(parameter, type))
            {
                GeneratedBy = source,
            };
        })];
    }

    private static IEnumerable<InputAction> Schedule(MemberRun run)
    {
        if(run.Receiver.Kind != ReceiverKind.None)
        {
            yield return new InputAction(CallPhase.Receiver);
        }

        yield return new InputAction(CallPhase.Arguments);
        var captures = SlotCapture.Of(run.Site).Select(capture => (Capture: capture, Index: Carrier(run.Inputs, capture))).ToArray();
        foreach(var (capture, index) in captures)
        {
            if(index < 0)
            {
                yield return new InputAction(CallPhase.Capture, index, capture);
            }
        }

        foreach(var (position, input) in run.Inputs.Index())
        {
            if(input.Role is InputRole.Default || input.Projection > 0)
            {
                continue;
            }

            yield return new InputAction(CallPhase.Read, position);
            foreach(var (capture, index) in captures)
            {
                if(index == position)
                {
                    yield return new InputAction(CallPhase.Capture, position, capture);
                }
            }
        }

        foreach(var (position, input) in run.Inputs.Index())
        {
            if(input.Role != InputRole.EmptySpread)
            {
                yield return new InputAction(CallPhase.Transfer, position);
            }
        }

        yield return new InputAction(CallPhase.Invoke);
    }

    private static int Carrier(ImmutableArray<BoundInput> inputs, SlotCapture capture)
    {
        var receiver = CarrierSlot(capture) is not null && capture.Initializer is MemberAccessExpression read
            ? read.Receiver : capture.Initializer;
        foreach(var (position, input) in inputs.Index())
        {
            if(ReferenceEquals(input.Source, receiver) || (input.Source is ImplicitConversionExpression conversion && ReferenceEquals(conversion.Operand, receiver)))
            {
                return position;
            }
        }

        return -1;
    }
}