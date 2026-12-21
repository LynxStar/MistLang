using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Reads the payload of a Result whose tag has already selected <paramref name="selected"/>, converting the
/// <c>Value</c> carrier to the selected slot's own representation.
/// </summary>
internal static class ResultPayloads
{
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
