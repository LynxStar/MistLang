using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct SourceInitializer(ObjectInitializerAssignment Entry)
{
    public object? Member => Entry.Member switch
    {
        FieldResult selected => selected.Field,
        PropertyResult property => property.Property,
        _ => null,
    };

    public bool Collection => Entry.MemberName is null;
    public bool Stores => !Entry.IsTargetFailed && Entry.Add is null;
    public Expression Value => Entry.Value;
    public Method? Add => Entry.Add;
}