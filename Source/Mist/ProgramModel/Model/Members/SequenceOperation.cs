using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Members;

internal abstract record SequenceOperation
{
    public sealed record Length(Expression Source, Expression? Start = null, Expression? Count = null) : SequenceOperation;

    public sealed record SpanConstruction(Expression Source) : SequenceOperation;

    public sealed record Offset(Expression? Magnitude, bool FromEnd) : SequenceOperation;

    public sealed record Endpoint(Expression Range, bool IsEnd) : SequenceOperation;

    public sealed record Bounds(Expression? Start, Expression? End) : SequenceOperation;

    public sealed record Validation(Expression Range, Expression LengthArgument) : SequenceOperation;

    public static SequenceOperation? Call(Method? method, Expression callee, IReadOnlyList<Expression> arguments, IMistType result)
    {
        if(method is null)
        {
            return null;
        }

        var access = callee as MemberAccessExpression;
        if(method.SequenceLengthOperation is not SequenceLengthOperation.None)
        {
            return method.SequenceLengthOperation.Bind(method, access?.Receiver, arguments);
        }

        if(!method.Modifiers.IsIntrinsic || method.DeclaringType is not { } host)
        {
            return null;
        }

        return (host.FullyQualifiedName, method.Name, arguments) switch
        {
            ("Standard.Index", "FromStart", [var magnitude]) => new Offset(magnitude, false),
            ("Standard.Index", "FromEnd", [var magnitude]) => new Offset(magnitude, true),
            ("Standard.Range", "StartAt", [var start]) => new Bounds(start, null),
            ("Standard.Range", "EndAt", [var end]) => new Bounds(null, end),
            ("Standard.Range", "GetOffsetAndLength", [var length]) when access is { IsConditional: false }
                => new Validation(access.Receiver, length),
            ("Standard.String", "ToCharArray", []) when method.ParametersList.Count == 0 && OwnReceiver(host, access)
                => SequenceLengthOperation.Preserved.Bind(method, access?.Receiver, arguments),
            (_, "Slice", [_, _]) when IsSpan(host) && method.ParametersList.Count == 2 && OwnReceiver(host, access) && ReferenceEquals(Definition(result), host)
                => SequenceLengthOperation.Slice.Bind(method, access?.Receiver, arguments),
            _ => null,
        };
    }

    public static SequenceOperation? Creation(Constructor? constructor, IReadOnlyList<Expression> arguments, IMistType result)
    {
        if(constructor is not { Modifiers.IsIntrinsic: true, DeclaringType: { } host })
        {
            return null;
        }

        return arguments switch
        {
            [var magnitude, LiteralExpression { Value: bool fromEnd }] when host.FullyQualifiedName == "Standard.Index"
                => new Offset(magnitude, fromEnd),
            [var start, var end] when host.FullyQualifiedName == "Standard.Range" => new Bounds(start, end),
            [var source] when host.Modifiers.IsIntrinsic && IsSpan(host) && ReferenceEquals(Definition(result), host)
                => new SpanConstruction(source),
            _ => null,
        };
    }

    public static SequenceOperation? Read(LookupResult? member, Expression receiver)
    {
        if(member is not PropertyResult { Property: { Modifiers.IsIntrinsic: true, DeclaringType: { } host } property })
        {
            return null;
        }

        return (host.FullyQualifiedName, property.Name) switch
        {
            ("Standard.Index", "Start") => new Offset(null, false),
            ("Standard.Index", "End") => new Offset(null, true),
            ("Standard.Range", "Start") => new Endpoint(receiver, false),
            ("Standard.Range", "End") => new Endpoint(receiver, true),
            ("Standard.Range", "All") => new Bounds(null, null),
            _ => null,
        };
    }

    private static bool OwnReceiver(MemberType host, MemberAccessExpression? access)
    {
        return host.Modifiers.IsIntrinsic && access is not null && ReferenceEquals(Definition(access.Receiver.Type), host);
    }

    private static IMistType Definition(IMistType type)
    {
        var unrefined = UnionMembers.Unwrapped(type);
        return unrefined is ConstructedType constructed ? constructed.Definition : unrefined;
    }

    private static bool IsSpan(IMistType type)
    {
        return type.FullyQualifiedName is "Standard.Span<,>" or "Standard.ReadOnlySpan<,>";
    }
}