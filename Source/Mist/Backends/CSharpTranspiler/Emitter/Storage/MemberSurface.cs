using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal enum MemberForm
{
    Method,
    Property,
    Operator,
    SetterHelper,
    Combined,
}

internal static class MemberSurface
{
    public static ImmutableDictionary<MethodKey, CsSignature> Bind(ClosedProgram program,
        ImmutableDictionary<MethodKey, CsSignature> signatures,
        IReadOnlyDictionary<IMistType, ImmutableDictionary<object, AccessorLayout>> accessors,
        IReadOnlyDictionary<IMistType, ImmutableDictionary<MethodKey, OperatorLayout>> operators)
    {
        var result = signatures.ToBuilder();
        var symbols = program.Declarations.SelectMany(type => type.Members).Select(member => member.Signature.Key)
            .Where(key => operators[key.Owner].ContainsKey(key)).ToLookup(key => operators[key.Owner][key].Symbol);
        bool unambiguous(MethodKey key, OperatorLayout op)
        {
            var signature = signatures[key];
            return !symbols[op.Symbol].Any(other => other != key
                && Representation.SameParameters(signature.Parameters, signatures[other].Parameters)
                && (op.Symbol is not null || Representation.SameType(signature.Result!, signatures[other].Result!)));
        }

        foreach(var type in program.Declarations)
        {
            var readers = new Dictionary<(string, Field), MethodKey>();
            foreach(var member in type.Members)
            {
                var key = member.Signature.Key;
                if(operators[type.Type].TryGetValue(key, out var op) && unambiguous(key, op))
                {
                    result[key] = signatures[key] with { Form = MemberForm.Operator };
                }

                if(key.Declaration is MemberBody { Origin: TypeParameter } && member.Body.References.Fields is [var field])
                {
                    var identity = (key.Declaration.Name, field);
                    if(!readers.TryAdd(identity, key) && Representation.SameType(signatures[readers[identity]].Result!, signatures[key].Result!))
                    {
                        result[key] = signatures[key] with { SharedReader = readers[identity], Form = MemberForm.Combined };
                    }
                }
            }

            foreach(var key in type.Members.Select(member => member.Signature.Key).Concat(type.Bodyless.Select(item => item.Signature.Key)))
            {
                if(key.Declaration is not MemberBody body || key.Qualified || !key.Retained.IsEmpty
                    || !accessors[type.Type].TryGetValue(body.SetterFor ?? body.Origin, out var shape))
                {
                    continue;
                }

                var signature = signatures[key];
                var setter = body.SetterFor is not null;
                var form = !shape.Automatic && setter == shape.WriteOnly ? MemberForm.Property
                    : setter && shape.SetterHelper ? MemberForm.SetterHelper : MemberForm.Combined;
                result[key] = signature with { Accessor = shape, Form = form, Name = setter ? signature.Name : shape.Name };
            }
        }

        return result.ToImmutable();
    }

    public static bool Implicit(Forwarder forward)
    {
        var slot = forward.Slot;
        var target = forward.Target;
        if(target.Static || forward.Input != forward.Output || target.RefResult != slot.RefResult || target.ReadonlyResult != slot.ReadonlyResult
            || !Representation.SameType(slot.Result!, target.Result!) || !Representation.SameParameters(slot.Parameters, target.Parameters)
            || !slot.Passing.SequenceEqual(target.Passing) || !SameLoans(slot, target))
        {
            return false;
        }

        if(target.Accessor is not { } property)
        {
            return target.Access == Accessibility.Public && target.Name == slot.Name && slot.Accessor is null;
        }

        var contract = slot.Accessor;
        var name = contract?.Name ?? slot.Name;
        if(property.Access != Accessibility.Public || property.Indexed != (contract?.Indexed == true)
            || (!property.Indexed && property.Name != name) || (contract is null && !forward.Getter))
        {
            return false;
        }

        if(contract?.WriteOnly != true && (property.WriteOnly || property.Get is not null))
        {
            return false;
        }

        return contract?.HasSetter != true || (property.HasSetter && property.Set is null && property.Init == contract.Init
            && (contract.WriteOnly || ReferenceEquals(forward.Setter?.Accessor, property)));
    }

    private static bool SameLoans(CsSignature slot, CsSignature target)
    {
        return slot.LentParts.Length == target.LentParts.Length
            && slot.LentParts.Zip(target.LentParts).All(pair => Representation.SameParameters(pair.First, pair.Second));
    }
}