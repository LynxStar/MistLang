using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Reads a Result whose tag has already selected the case, so nothing here tests it.
/// </summary>
internal static class ResultPayloads
{
    /// <summary>
    /// The payload's own location: an owning carrier shares its box with every copy <c>Value</c> hands out, so a write
    /// here is seen by whoever ends the Result. An ordinary carrier keeps its payload inline, and has none to give.
    /// </summary>
    public static string? Stored(string receiver, ResultTypes result)
    {
        var closed = ResultTypes.Of(TypeNameEmitter.Closed(result.Type)) ?? result;
        var value = TypeNameEmitter.Closed(TypeSubstitution.ForReceiver(closed.Type).Apply(closed.ValueProperty.Type, AsyncPromotion.Interner));
        var payload = TypeNameEmitter.Closed(closed.Success);
        return value is UnionType union && !OptionalUnion.IsOptional(union) && StoredLocations.InCarrier(payload) && !StoredLocations.StoresInline(union)
            ? StoredLocations.Of($"{receiver}.Value", union, payload)
            : null;
    }

    public static bool HasLocation(ResultPropagationExpression propagation)
    {
        return ResultTypes.Of(TypeNameEmitter.Closed(propagation.Result.Type)) is { } result && Stored("", result) is not null;
    }

    public static string Read(string receiver, ResultTypes result, ResultCase selected)
    {
        var closed = ResultTypes.Of(TypeNameEmitter.Closed(result.Type)) ?? result;
        var value = TypeNameEmitter.Closed(TypeSubstitution.ForReceiver(closed.Type).Apply(closed.ValueProperty.Type, AsyncPromotion.Interner));
        var payload = TypeNameEmitter.Closed(closed.PayloadType(selected));
        var read = $"{receiver}.Value";
        var target = TypeNameEmitter.Emit(payload);

        if(ConversionRelation.IsIdentity(value, payload))
        {
            return read;
        }

        if(OptionalUnion.IsVoid(payload))
        {
            return $"default({target})";
        }

        if(value is not UnionType union || OptionalUnion.IsOptional(union))
        {
            return $"(({target}){read})";
        }

        var members = payload is UnionType nested ? nested.Constituents : [payload];
        if(members.Count == 1)
        {
            return $"{read}.As{UnionCarrierNames.ConstituentName(members[0], union)}";
        }

        var arms = members.Select(member => OptionalUnion.IsVoid(member)
            ? (Test: $"{read}.{UnionCarrierNames.TagTest(member, union)}", Value: target.EndsWith('?') ? $"({target})null" : $"({target})Void.Instance")
            : (Test: $"{read}.{UnionCarrierNames.TagTest(member, union)}", Value: $"({target}){read}.As{UnionCarrierNames.ConstituentName(member, union)}")).ToList();
        return $"({string.Concat(arms.Take(arms.Count - 1).Select(arm => $"{arm.Test} ? {arm.Value} : "))}{arms[^1].Value})";
    }
}