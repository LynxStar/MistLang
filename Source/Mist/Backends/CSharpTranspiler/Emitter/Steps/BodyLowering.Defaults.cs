using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerDefault(StepScope frame, DefaultExpression site)
    {
        ReadConstructionCaptures(frame, facts.Content.Of(site), SaveCapture);
        return Default(frame, site, ProgramFacts.Default(facts.Closing.Apply(site.Type, null)));
    }

    private Operation Default(StepScope frame, object origin, DefaultValue plan)
    {
        var type = facts.Values.Canonical(plan.Type);
        if(type is ConstructedType { Definition: ConcreteType owner } && ValueClosings.Fields(type).Any() && owner.DefaultBlock is null)
        {
            return new Construct(origin, type, facts.Values.Implicit(owner), ClosingArguments(origin, type, plan.Type));
        }

        switch(plan.Kind)
        {
            case DefaultKind.Zero:
                return new StorageDefault(origin, type);
            case DefaultKind.Tuple:
                return new Construct(origin, type, null, [.. plan.Fills.Select(part =>
                    new LoweredArgument(Hold(Default(frame, origin, part.Value!)), ArgumentPassing.Value, null, facts.Values.Canonical(part.Type)))]);
            case DefaultKind.Text:
                return new Copy(origin, new Constant(origin, "", type));
            case DefaultKind.Enumeration:
                return StorageInitial(origin, type);
            case DefaultKind.Instance:
                break;
            default:
                throw new UnsupportedConstructException($"default storage of {type.Name}");
        }

        var instance = DefaultInstance(origin, type, plan.BypassConstructor);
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
        foreach(var written in plan.Fills)
        {
            var fill = written with { Type = facts.Values.Canonical(written.Type) };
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
            StorageFields = [.. plan.Fills.Select(fill => fill.Member is Field field ? field.Name : ((Property)fill.Member).Name)],
        } : new Copy(origin, result);
    }

    internal static Operation DefaultInstance(object origin, IMistType type, bool bypassConstructor)
    {
        return bypassConstructor && TypeClasses.Declaration(type) is StructType
            ? new StorageDefault(origin, type)
            : new Construct(origin, type, null, []) { StorageFields = bypassConstructor ? [] : null };
    }
}