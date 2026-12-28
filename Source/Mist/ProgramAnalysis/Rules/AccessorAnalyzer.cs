using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// C# selects an indexer before checking its accessors; a sibling with the required accessor cannot rescue it.
/// A get-only auto-property write in its own type's constructor targets the backing field. Lambdas and local
/// functions inherit neither that privilege nor init access. Inaccessible members and types are left to
/// <see cref="AccessibilityAnalyzer"/>.
/// </summary>
internal sealed class AccessorAnalyzer : IProgramAnalyzer
{
    public string Id => "operator-and-positional-checks";

    public void Analyze(AnalysisContext context)
    {
        var nested = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var receivers = new UseReceivers(context.Nodes);

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case LambdaExpression lambda:
                    nested.UnionWith(Captures.Inside(lambda));
                    break;

                case LocalFunctionStatement function:
                    nested.UnionWith(Captures.Inside(function));
                    break;
            }
        }

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case IndexExpression { Indexer: { } indexer } index:
                    Judge(
                        context, receivers, Use.Of(context, index), Slot.Of(indexer),
                        index.Receiver is ThisExpression ? ConstructionAt(context, index, property: null, nested) : Construction.None);
                    JudgeCounted(context, receivers, new Use(index, index.Node, [index], AccessDirection.Read), new IndexCalls(index).FromEnd is { } count ? [count] : []);
                    break;

                case IndexExpression { Slice: { } slice } sliced:
                    JudgeCounted(context, receivers, new Use(sliced, sliced.Node, [sliced], AccessDirection.Read), CountedReads.Declared(null, slice));
                    break;

                case ListPattern list:
                    JudgeCounted(context, receivers, new Use(list, list.Node, [], AccessDirection.Read), CountedReads.Declared(list.Reads, list.Slice));
                    break;

                case MemberAccessExpression { Member: PropertyResult { Property: var property } } access:
                    Judge(
                        context, receivers, Use.Of(context, access), Slot.Of(property),
                        access.Receiver is ThisExpression ? ConstructionAt(context, access, property, nested) : Construction.None);
                    break;

                case PropertyReferenceExpression reference:
                    Judge(context, receivers, Use.Of(context, reference), Slot.Of(reference.Property), ConstructionAt(context, reference, reference.Property, nested));
                    break;

                // A declared setter is already refused at its declaration.
                case ExtensionPropertyAccessExpression { Property.Setter: null } extension
                    when context.DirectionOf(extension).HasFlag(AccessDirection.Write):
                    context.Report(ProgramAnalysisDiagnostics.ReadonlyExtensionProperty, extension.Node, [extension], new NameValue(extension.Property.Name));
                    break;

                case ObjectInitializerAssignment { IsTargetFailed: false, Member: PropertyResult { Property: var property } } entry:
                    Judge(context, receivers, new Use(entry, entry.Node, [], AccessDirection.Write), Slot.Of(property), Construction.Init);
                    break;

                case PropertySubpattern { IsMemberFailed: false, Member: PropertyResult { Property: var property } } subpattern:
                    Judge(context, receivers, new Use(subpattern, subpattern.Node, [], AccessDirection.Read), Slot.Of(property), Construction.None);
                    break;
            }
        }
    }

    private static void Judge(AnalysisContext context, UseReceivers receivers, Use use, Slot slot, Construction construction)
    {
        var owner = context.OwnerOf(use.Site);
        var assembly = context.AssemblyOf(use.Site);
        var receiver = receivers.Of(use.Site);

        if(use.Direction.HasFlag(AccessDirection.Read))
        {
            if(AccessorDecision.Read(slot.Getter, owner, assembly, slot.Accessibility, slot.Declaring, receiver) is { } descriptor)
            {
                Report(context, use, slot, descriptor, slot.Getter, "get");
            }
        }

        if(use.Direction.HasFlag(AccessDirection.Write)
            && AccessorDecision.Write(slot.Setter, construction.HasFlag(Construction.BackingField), construction.HasFlag(Construction.Init),
                owner, assembly, slot.Accessibility, slot.Declaring, receiver) is { } written)
        {
            Report(context, use, slot, written, slot.Setter, slot.Setter is { IsInit: true } ? "init" : "set");
        }
    }

    private static void JudgeCounted(AnalysisContext context, UseReceivers receivers, Use use, IReadOnlyList<object> called)
    {
        foreach(var member in called)
        {
            if(member switch { Property property => Slot.Of(property), Indexer indexer => Slot.Of(indexer), _ => (Slot?)null } is { } slot)
            {
                Judge(context, receivers, use, slot, Construction.None);
            }
        }
    }

    private static void Report(AnalysisContext context, Use use, Slot slot, MistDiagnostic descriptor, PropertyAccessor? accessor, string keyword)
    {
        if(descriptor == ProgramAnalysisDiagnostics.InaccessibleAccessor)
        {
            context.Report(descriptor, use.At, use.About,
                new EnumValue(keyword), new NameValue(slot.Name), new EnumValue(accessor!.Accessibility.ToString().ToLowerInvariant()), new NameValue(AccessDomains.Where(accessor.Accessibility)));
        }
        else
        {
            context.Report(descriptor, use.At, use.About, new NameValue(slot.Name));
        }
    }

    private static Construction ConstructionAt(AnalysisContext context, Expression access, Property? property, HashSet<object> nested)
    {
        if(nested.Contains(access))
        {
            return Construction.None;
        }

        var member = context.MemberOf(access);
        var construction = Construction.None;

        if(property is { Getter.IsAuto: true, Setter: null }
            && member is Constructor { DeclaringType: { } built } constructor
            && ReferenceEquals(built, property.DeclaringType)
            && constructor.Modifiers.IsStatic == property.Modifiers.IsStatic)
        {
            construction |= Construction.BackingField;
        }

        if(member is Constructor { Modifiers.IsStatic: false } || InInitAccessor(context, access, member))
        {
            construction |= Construction.Init;
        }

        return construction;
    }

    private static bool InInitAccessor(AnalysisContext context, Expression access, object? member)
    {
        return member is Property { Setter: { IsInit: true } setter }
            && context.RootOf(access) is { } root
            && (ReferenceEquals(root, setter.Body) || ReferenceEquals(root, setter.ExpressionBody));
    }

    [Flags]
    private enum Construction
    {
        None = 0,
        BackingField = 1,
        Init = 2,
    }

    private readonly record struct Use(object Site, SyntaxNode At, IReadOnlyList<Expression> About, AccessDirection Direction)
    {
        public static Use Of(AnalysisContext context, Expression access)
        {
            return new Use(access, access.Node, [access], context.DirectionOf(access));
        }
    }

    private readonly record struct Slot(
        MistType? Declaring, string Name, Accessibility Accessibility, PropertyAccessor? Getter, PropertyAccessor? Setter)
    {
        public static Slot Of(Property property)
        {
            return new Slot(
                property.DeclaringType, Named(property.DeclaringType, property.Name), property.Modifiers.Accessibility,
                property.Getter, property.Setter);
        }

        public static Slot Of(Indexer indexer)
        {
            return new Slot(
                indexer.DeclaringType, Named(indexer.DeclaringType, "this[]"), indexer.Modifiers.Accessibility,
                indexer.Getter, indexer.Setter);
        }

        private static string Named(IMistType? declaring, string member)
        {
            return declaring is null ? member : $"{TypeDisplay.Mist(declaring)}.{member}";
        }
    }
}