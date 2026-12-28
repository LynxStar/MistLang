using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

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

        foreach(var use in context.MemberUses)
        {
            if(use.Site is ExtensionPropertyAccessExpression)
            {
                if(use.Member is Property { Setter: null } && use.Direction.HasFlag(AccessDirection.Write))
                {
                    context.Report(ProgramAnalysisDiagnostics.ReadonlyExtensionProperty, use.At, use.About, new NameValue(use.Name));
                }
            }
            else if(use.Member is Property or Indexer)
            {
                Judge(context, use, nested);
            }
        }
    }

    private static void Judge(AnalysisContext context, MemberUse use, HashSet<object> nested)
    {
        var owner = context.OwnerOf(use.Site);
        var assembly = context.AssemblyOf(use.Site);
        var slot = new SlotMember(use.Member);
        var construction = use.Site switch
        {
            ObjectInitializerAssignment => Construction.Init,
            Expression access when use.OnSelf => ConstructionAt(context, access, use.Member as Property, nested),
            _ => Construction.None,
        };

        if(use.Direction.HasFlag(AccessDirection.Read))
        {
            if(AccessorDecision.Read(slot.Getter, owner, assembly, use.Accessibility, use.Declaring, use.Receiver) is { } descriptor)
            {
                Report(context, use, descriptor, slot.Getter, "get");
            }
        }

        if(use.Direction.HasFlag(AccessDirection.Write)
            && AccessorDecision.Write(slot.Setter, construction.HasFlag(Construction.BackingField), construction.HasFlag(Construction.Init),
                owner, assembly, use.Accessibility, use.Declaring, use.Receiver) is { } written)
        {
            Report(context, use, written, slot.Setter, slot.Setter is { IsInit: true } ? "init" : "set");
        }
    }

    private static void Report(AnalysisContext context, MemberUse use, MistDiagnostic descriptor, PropertyAccessor? accessor, string keyword)
    {
        var name = use.Declaring is { } declaring ? $"{TypeDisplay.Mist(declaring)}.{use.Name}" : use.Name;
        if(descriptor == ProgramAnalysisDiagnostics.InaccessibleAccessor)
        {
            context.Report(descriptor, use.At, use.About,
                new EnumValue(keyword), new NameValue(name), new EnumValue(accessor!.Accessibility.ToString().ToLowerInvariant()), new NameValue(AccessDomains.Where(accessor.Accessibility)));
        }
        else
        {
            context.Report(descriptor, use.At, use.About, new NameValue(name));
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
}