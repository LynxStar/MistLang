using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PackedStorageAnalyzer : IProgramAnalyzer
{
    public string Id => "packed-storage";

    public void Analyze(AnalysisContext context)
    {
        var entriesReported = new HashSet<(SyntaxNode Node, string Reason)>();
        var inheritedReported = new HashSet<(object Node, MistDiagnostic Diagnostic)>();
        foreach(var owner in context.Types.OfType<MemberType>())
        {
            if(owner is StructType { BaseType: not null } packed
                && ConformanceAnalyzer.ReceiverChain(packed).Any(link => link.Type.PackedRegions.Exists(region => region.WholeType)))
            {
                PackedInheritedBodies.Analyze(context, packed, inheritedReported);
            }

            foreach(var region in owner.PackedRegions)
            {
                if(DeclarationError(owner, region) is { } error)
                {
                    Report(context, owner is StructType && region.Error is not null ? region.LengthNode ?? region.Node : region.Node, error);
                    if(owner is not StructType)
                    {
                        continue;
                    }
                }

                checkEntries(owner, region);

                if(owner.TypeParametersList.Count == 0)
                {
                    CheckLength(context, owner, region, null);
                }
            }

            if(owner.DeclarationNode is BodyTypeTypeDeclarationNode { TypeBody: { } body })
            {
                foreach(var member in body.Members)
                {
                    if(member is PackedSkipMemberMemberDeclarationNode && !owner.PackedRegions.Exists(region => region.WholeType))
                    {
                        Report(context, member, "A skip '_ : N;' is an entry of packed storage only");
                    }

                    if(member is FieldMemberMemberDeclarationNode { Field.Width: { } width } field
                        && !owner.PackedRegions.SelectMany(region => region.Entries).Any(entry => ReferenceEquals(entry.Node, field.Field)))
                    {
                        Report(context, width, "The type decides a field's bits; '_ : N;' leaves room in packed storage");
                    }

                    if(member is PackedGroupMemberMemberDeclarationNode group)
                    {
                        if(owner.PackedRegions.Exists(region => region.WholeType))
                        {
                            Report(context, group, "A packed group belongs in an ordinary struct");
                        }

                        foreach(var entry in group.PackedGroup.Members.Where(entry => entry is not (FieldMemberMemberDeclarationNode or PackedSkipMemberMemberDeclarationNode)))
                        {
                            Report(context, entry, "A packed group holds fields and skips");
                        }
                    }
                }
            }
        }

        foreach(var naming in context.Model.ClosedTypes)
        {
            if(naming.Type is ConstructedType { Definition: MemberType owner } closing)
            {
                foreach(var region in owner.PackedRegions)
                {
                    checkEntries(closing, region);
                    CheckLength(context, closing, region, naming.Node);
                }
            }
        }

        void checkEntries(IMistType type, PackedRegion region)
        {
            foreach(var (entry, effectiveType, _) in PackedLayout.Entries(type, region))
            {
                if(EntryError(entry, effectiveType) is { } reason && entriesReported.Add((entry.Width ?? entry.Node, reason)))
                {
                    Report(context, entry.Width ?? entry.Node, reason);
                }
            }
        }
    }

    public static string? DeclarationError(MemberType owner, PackedRegion region)
    {
        return owner is not StructType ? "Only a struct or an enum can be packed"
            : region.WholeType && owner.Modifiers.IsRef ? "A ref struct is not stampable, and every packed type is; pack its fields in a group inside it"
            : region.Error;
    }

    public static string? EntryError(PackedEntry entry, IMistType? effectiveType = null)
    {
        if(entry.Width is not null)
        {
            return "The type decides a field's bits; '_ : N;' leaves room";
        }

        if(entry.Member is null)
        {
            return entry.Skip < 1 ? "A skip must be a whole number literal of at least 1 bits" : null;
        }

        if((effectiveType ?? entry.Type) is not { } type || type is ErrorType)
        {
            return null;
        }

        return PackedShape.Of(type).Error is { } reason ? $"Packed field '{entry.Name}' has type '{TypeDisplay.Mist(type)}': {reason}" : null;
    }

    private static void CheckLength(AnalysisContext context, IMistType type, PackedRegion region, SyntaxNode? at)
    {
        var layout = PackedLayout.Region(type, region);
        if(RepresentationError(layout) is { } error)
        {
            Report(context, region.LengthNode ?? region.Node, error);
            return;
        }

        if(region.Length is not { } length || length < 1)
        {
            return;
        }

        if(layout.UsedBits > length * 8)
        {
            var entry = PackedLayout.FirstOverflow(type, region);
            var node = at ?? entry?.Node ?? region.Node;
            if(at is not null && type is ConstructedType { Definition: MemberType owner } closing)
            {
                var candidates = owner.TypeParametersList.Select((parameter, index) => (parameter, index))
                    .Where(candidate => entry?.Type is { } fieldType && TypeParameterOccurrences.Mentions(fieldType, candidate.parameter))
                    .OrderByDescending(candidate => PackedShape.Of(closing.TypeArguments[candidate.index]).Bits);
                var index = candidates.Select(candidate => candidate.index).FirstOrDefault(0);
                node = TypeArgumentAt(at, index) ?? node;
            }

            Report(context, node, $"Packed type '{TypeDisplay.Mist(type)}' needs {layout.UsedBits} bits but its length has {length * 8} bits");
        }
    }

    internal static string? RepresentationError(PackedLayout layout)
    {
        var bytes = (layout.Bits + 7) / 8;
        return bytes > int.MaxValue
            ? $"The C#/.NET backend cannot represent packed storage of {bytes} bytes; its contiguous value storage supports at most {int.MaxValue} bytes"
            : null;
    }

    internal static SyntaxNode? TypeArgumentAt(SyntaxNode node, int index)
    {
        if(node is TypeArgumentListNode arguments)
        {
            return arguments.Children().OfType<TypeArgumentNode>().ElementAtOrDefault(index);
        }

        foreach(var child in node.Children())
        {
            if(child is not null && TypeArgumentAt(child, index) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static void Report(AnalysisContext context, SyntaxNode node, string reason)
    {
        context.Report(ProgramAnalysisDiagnostics.InvalidPackedStorage, node, [], new TextValue(reason));
    }
}