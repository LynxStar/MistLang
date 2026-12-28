using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct SourceBinding(LocalVariable Local, Expression Source, WriteKind Kind, Expression? Peer = null)
{
    public bool BindsReference => Kind is WriteKind.RefBind or WriteKind.RefRebind;

    public static SourceBinding? Of(object node)
    {
        return node switch
        {
            LocalDeclarationStatement { Initializer: { } value } declaration => Initial(declaration.Local, value),
            RefRebindStatement { Local: { } cell } rebind => new(cell, rebind.Source, WriteKind.RefRebind),
            _ => null,
        };
    }

    private static SourceBinding Initial(LocalVariable local, Expression value)
    {
        if(local.IsRef)
        {
            return new(local, value, WriteKind.RefBind);
        }

        return SourceWrite.Unconverted(value) is ReplaceExpression { IsTake: true } take
            ? new(local, value, WriteKind.TakeDestination, take.Slot)
            : new(local, value, WriteKind.Initialize);
    }

    public static Expression? Exposure(object node)
    {
        return node switch
        {
            ReturnStatement { IsRef: true } returned => returned.Value,
            RefRebindStatement rebind => rebind.Source,
            _ => Of(node) is { BindsReference: true } binding ? binding.Source : null,
        };
    }
}
