using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private CsMethod SignatureOf(SignatureOnly member)
    {
        var key = member.Signature.Key;
        var signature = representation.Signatures[key];
        var initial = member.Initializer is { } initializer ? new CsCall(Target(initializer, null), []) : null;
        return new CsMethod(key.Declaration.Modifiers.Accessibility, signature, Parameters(signature), null, new CsBlock([]),
            Getter: key.Declaration is MemberBody { Origin: Property }, Bodyless: true, Initial: initial);
    }

    private static ImmutableArray<CsLocal> Parameters(CsSignature signature)
    {
        return [.. signature.Parameters.Select((type, index) => new CsLocal($"arg{index}", type, false))];
    }

    private static CsMethod Forward(Forwarder forward)
    {
        var parameters = Parameters(forward.Slot);
        var target = new CsMember(new CsThis(), forward.Target.Name);
        CsExpression value = forward.Getter ? target : new CsCall(target, [.. parameters.Select(parameter => new CsVariable(parameter))]);
        CsStatement step = forward.Slot.Result is CsVoid ? new CsEvaluate(value) : new CsReturn(value);
        return new CsMethod(Accessibility.Public, forward.Slot, parameters, null, new CsBlock([step]),
            Getter: forward.Getter, Implements: forward.Slot.Owner);
    }

    private static CsMethod WrapperConstructor(CsNamed owner, string field, CsType type)
    {
        var signature = new CsSignature(owner, owner.Name, null, false, [type]);
        var value = new CsLocal("value", type, false);
        var body = new CsBlock([new CsAssign(new CsMember(new CsThis(), field), new CsVariable(value))]);
        return new CsMethod(Accessibility.Private, signature, [value], null, body);
    }

    private static CsMethod CopyMethod(CsSignature signature)
    {
        var copy = new CsCall(new CsMember(new CsThis(), "MemberwiseClone"), []);
        var body = new CsBlock([new CsReturn(new CsCast(signature.Owner, copy))]);
        return new CsMethod(Accessibility.Internal, signature, [], null, body);
    }

    private static CsMethod ConvertToBase(CsNamed owner, BaseConversion conversion)
    {
        var signature = new CsSignature(owner, "op_Implicit", conversion.Destination, true, [owner]);
        var source = new CsLocal("value", owner, false);
        var result = new CsLocal("result", conversion.Destination, false);
        var copies = conversion.Fields.Select(name =>
            new CsAssign(new CsMember(new CsVariable(result), name), new CsMember(new CsVariable(source), name)));
        var body = new CsBlock([new CsDeclarationStatement(result, new CsDefault(conversion.Destination)), .. copies, new CsReturn(new CsVariable(result))]);
        return new CsMethod(Accessibility.Public, signature, [source], null, body, Conversion: true);
    }
}