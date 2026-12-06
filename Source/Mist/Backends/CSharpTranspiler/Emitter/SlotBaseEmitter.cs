using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The nominal base <see cref="SlotBases"/> gives a declaration: the interface itself, beside the declaration,
/// and each carrier type's answer to its getters. The answer is an explicit implementation, so it neither hides
/// nor collides with a base class's own answer, and in an abstract it is the default every implementing type
/// inherits.
/// </summary>
internal static class SlotBaseEmitter
{
    public static string? Base(MemberType type)
    {
        return Emits(type) ? SlotBases.Declared(type) : null;
    }

    public static void EmitGetters(MemberType type, CSharpWriter writer, ref bool anyEmitted)
    {
        if(!Emits(type) || !SlotBases.AnswersGetters(type))
        {
            return;
        }

        foreach(var parameter in SlotBases.Getters(type))
        {
            writer.WriteLine($"{SlotRoutes.Keyword(parameter)} {SlotBases.Declared(type)}.{SlotBases.Getter(parameter)} => {DependentCarrierNames.ValueRead(parameter)};");
            anyEmitted = true;
        }
    }

    public static void EmitDeclaration(MemberType type, string accessibility, CSharpWriter writer)
    {
        if(!Emits(type))
        {
            return;
        }

        writer.WriteBlankLine();
        writer.WriteLine($"{accessibility}interface {SlotBases.Declared(type)}");

        using(writer.Block())
        {
            foreach(var parameter in SlotBases.AnswersGetters(type) ? SlotBases.Getters(type) : [])
            {
                writer.WriteLine($"{SlotRoutes.Keyword(parameter)} {SlotBases.Getter(parameter)} {{ get; }}");
            }
        }
    }

    private static bool Emits(MemberType type)
    {
        return SlotBases.Has(type) && UnionSpecialization.Current() is null && Monomorph.InScope() is null;
    }
}