using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Copy WidenStorage(object? origin, Operand input, IMistType target)
    {
        var fields = ProgramFacts.CopyFields(input.Type, target);
        if(Owned(input.Type) || fields.Any(pair => pair.To is not Field
            {
                Modifiers:
                {
                    IsReadonly: false, IsRef: false,
                    Accessibility: Accessibility.Public or Accessibility.Internal
                }
            } || Owned(pair.Type)))
        {
            throw new UnsupportedConstructException("conversion between closed structs with inaccessible or owned storage");
        }

        var result = Capture(new StorageDefault(origin, target));
        var place = new LocalPlace(origin, result.Local);
        foreach(var (from, to, type) in fields)
        {
            var value = Hold(new Read(origin, new MemberPlace(origin, input, from, type)));
            Emit(new Store(origin, new MemberPlace(origin, place, to, type), value));
        }

        foreach(var field in ValueClosings.Fields(target))
        {
            var value = Hold(ReadSlot(origin, input, field.Slot!));
            Emit(new Store(origin, new MemberPlace(origin, place, field.Declaration, field.Type), value));
        }

        return new Copy(origin, result);
    }
}