using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation Default(object origin, DefaultValue plan)
    {
        var type = plan.Type;
        switch(plan.Kind)
        {
            case DefaultKind.Zero:
                return new StorageDefault(origin, type);
            case DefaultKind.Text:
                return new Copy(origin, new Constant(origin, "", type));
            case DefaultKind.Enumeration:
                return StorageInitial(origin, type);
            case DefaultKind.Instance:
                break;
            default:
                throw new UnsupportedConstructException($"default storage of {type.Name}");
        }

        Operation instance = plan.BypassConstructor && TypeClasses.Declaration(type) is StructType
            ? new StorageDefault(origin, type)
            : new Construct(origin, type, null, []) { Uninitialized = plan.BypassConstructor };
        if(plan.Fills.IsEmpty)
        {
            return instance;
        }

        var result = Capture(instance);
        foreach(var fill in plan.Fills)
        {
            if(fill.Member is Field { Modifiers.IsReadonly: true } || Owned(fill.Type))
            {
                throw new UnsupportedConstructException($"default of readonly or owned storage on {type.Name}");
            }

            var input = fill.Entry is { Value: LiteralExpression literal } ? Hold(Entering(literal, fill.Type))
                : fill.Value is { } child ? Converted(Hold(Default(origin, child)), child.Type, fill.Type, origin)
                : throw new UnsupportedConstructException($"computed default entry on {type.Name}");
            Emit(new Store(origin, new MemberPlace(origin, Reached(result), fill.Member, fill.Type) { Storage = true }, input));
        }

        return new Copy(origin, result);
    }
}