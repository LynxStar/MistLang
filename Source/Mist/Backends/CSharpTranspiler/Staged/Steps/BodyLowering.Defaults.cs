using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation Default(StepScope frame, object origin, DefaultValue plan)
    {
        var type = plan.Type;
        switch(plan.Kind)
        {
            case DefaultKind.Zero:
                return new StorageDefault(origin, type);
            case DefaultKind.Tuple:
                return new Construct(origin, type, null, [.. plan.Fills.Select(part =>
                    new LoweredArgument(Hold(Default(frame, origin, part.Value!)), ArgumentPassing.Value, null, part.Type))]);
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

        var constructor = plan.Fills.Any(fill => fill.Member switch
        {
            Field field => field.Modifiers.IsReadonly || field.Modifiers.Accessibility is Accessibility.Private or Accessibility.Protected,
            Property => true,
            _ => false,
        });
        var result = constructor ? null : Capture(instance);
        var arguments = new List<LoweredArgument>();
        foreach(var fill in plan.Fills)
        {
            if(Owned(fill.Type))
            {
                throw new UnsupportedConstructException($"default of owned storage on {type.Name}");
            }

            var input = fill.Entry switch
            {
                { Value: LiteralExpression literal } => Hold(Entering(frame, literal, fill.Type)),
                { } entry => Hold(new Call(origin, MemberBody.Initializer(entry, type, fill.Type), null, [], fill.Type)),
                _ => Converted(Hold(Default(frame, origin, fill.Value!)), fill.Value!.Type, fill.Type, origin),
            };
            if(result is null)
            {
                arguments.Add(new LoweredArgument(Snapshot(input), ArgumentPassing.Value, null, fill.Type));
            }
            else
            {
                Emit(new Store(origin, new MemberPlace(origin, Reached(result), fill.Member, fill.Type) { Storage = true }, input));
            }
        }

        return result is null ? new Construct(origin, type, null, arguments)
        {
            DefaultFields = [.. plan.Fills.Select(fill => fill.Member is Field field ? field.Name : ((Property)fill.Member).Name)],
        } : new Copy(origin, result);
    }
}