using Mist.Generated;

namespace Mist.ProgramModel.Construction.Types;

internal interface IDefaultEntrySite
{
    bool HasDefaultBlock();
    void RefuseDefaultBlock(DefaultBlockDeclarationNode block);
    void Override(string name, ExpressionNode value);
    void NestedOverride(string name, ExpressionNode value);
    void Binding(string name, DefaultTypeBindingDefaultFieldInitializerNode node);
    void PublishDefaults(DefaultBlockDeclarationNode block);
}

internal static class DefaultEntries
{
    public static void Build(DefaultBlockDeclarationNode block, IDefaultEntrySite site)
    {
        if(site.HasDefaultBlock())
        {
            site.RefuseDefaultBlock(block);
            return;
        }

        for(var i = 0; i < block.Entries.Length; i++)
        {
            var entry = block.Entries[i];
            if(entry is DefaultFieldOverrideDefaultFieldInitializerNode written)
            {
                site.Override(written.FieldName.Lexeme, written.Value);
            }
            else if(entry is DefaultTypeBindingDefaultFieldInitializerNode binding)
            {
                for(var j = 0; j < binding.NestedEntries.Length; j++)
                {
                    var nested = binding.NestedEntries[j];
                    site.NestedOverride(nested.FieldName.Lexeme, nested.Value);
                }

                site.Binding(binding.FieldName.Lexeme, binding);
            }
        }

        site.PublishDefaults(block);
    }
}