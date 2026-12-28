using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// An inaccessible type is reported at its written name; member uses and declarations exposing it
/// defer to that finding to avoid duplicate complaints. Access domains belong to <see cref="AccessDomains"/>.
/// </summary>
internal sealed class AccessibilityAnalyzer : IProgramAnalyzer
{
    public string Id => "declaration-shape-checks";

    public void Analyze(AnalysisContext context)
    {
        var receivers = new UseReceivers(context.Nodes);

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case MemberAccessExpression { Member: { } member } access:
                    JudgeStorage(context, receivers, access, access.Node, [access], access.MemberName, member);
                    break;

                case IndexExpression { Indexer: { DeclaringType: { } declaring } indexer } index:
                    Judge(context, receivers, index, index.Node, [index], "this[]", indexer.Modifiers, declaring);
                    JudgeCounted(context, receivers, index, index.Node, [index], new IndexCalls(index).FromEnd is { } count ? [count] : []);
                    break;

                case IndexExpression { Slice: { } slice } sliced:
                    JudgeCounted(context, receivers, sliced, sliced.Node, [sliced], CountedReads.Declared(null, slice));
                    break;

                case ListPattern list:
                    JudgeCounted(context, receivers, list, list.Node, [], CountedReads.Declared(list.Reads, list.Slice));
                    break;

                case ObjectInitializerAssignment { IsTargetFailed: false, MemberName: { } name, Member: { } member } entry:
                    JudgeStorage(context, receivers, entry, entry.Node, [], name, member);
                    break;

                case PropertySubpattern { IsMemberFailed: false } subpattern:
                    JudgeStorage(context, receivers, subpattern, subpattern.Node, [], subpattern.MemberName, subpattern.Member);
                    break;

                case InvocationExpression { Method: { DeclaringType: { } declaring } method } call:
                    Judge(context, receivers, call, call.Node, [call], method.Name, method.Modifiers, declaring);
                    break;

                case NewExpression { Constructor: { DeclaringType: { } declaring } constructor } creation:
                    JudgeCreation(context, creation, constructor, declaring);
                    break;

                case FunctionReferenceExpression { Method: { DeclaringType: { } declaring } method } reference:
                    Judge(context, receivers, reference, reference.Node, [reference], method.Name, method.Modifiers, declaring);
                    break;

                case FieldReferenceExpression { Field: var field } named:
                    Judge(context, receivers, named, named.Node, [named], field.Name, field.Modifiers, field.DeclaringType);
                    break;

                case PropertyReferenceExpression { Property: var property } named:
                    Judge(context, receivers, named, named.Node, [named], property.Name, property.Modifiers, property.DeclaringType);
                    break;
            }
        }

        var refused = JudgeNamings(context);

        foreach(var type in context.Types)
        {
            ReportExposures(context, Exposures.Of(type));

            foreach(var conformance in (type as ConcreteType)?.ConformancesList ?? [])
            {
                JudgeMappings(context, conformance);
            }

            foreach(var constructor in (type as ConcreteType)?.ConstructorsList ?? [])
            {
                if(InaccessibleChain(constructor) is { } target)
                {
                    var accessibility = target.Modifiers.Accessibility;
                    context.Report(
                        ProgramAnalysisDiagnostics.InaccessibleMember, constructor.ChainNode!, [],
                        new NameValue(target.Name), new EnumValue(accessibility.ToString().ToLowerInvariant()), new NameValue(AccessDomains.Where(accessibility)));
                }
            }
        }

        foreach(var block in context.Extensions)
        {
            var assembly = SourceBodies.OfExtension(block).Select(body => context.AssemblyOf(body.Root)).FirstOrDefault();
            ReportExposures(context, Exposures.Of(block, assembly));
        }

        foreach(var declared in DeclaredPredicates.Of(context))
        {
            CheckPredicate(context, declared.Predicate, declared.Site);
        }

        JudgeExtensions(context, refused);
    }

    /// <summary>
    /// A receiver of a type the use cannot reach usually came from a use already refused, so its extension member is
    /// not a second mistake. Inference can produce one with nothing refused, and only this finding then stops the program.
    /// </summary>
    private static void JudgeExtensions(AnalysisContext context, HashSet<MistType> named)
    {
        var refusals = context.Nodes.Select(ExtensionReach.Of).OfType<ExtensionUse>()
            .Select(use => ExtensionReach.Decide(context.OwnerOf(use.At), context.AssemblyOf(use.At), use))
            .OfType<ExtensionRefusal>().Where(refusal => refusal.Hidden is null || !named.Contains(refusal.Hidden))
            .ToLookup(refusal => refusal.IsThroughHidden);

        ReportExtensions(context, named, refusals[false]);

        if(!context.HasErrors)
        {
            ReportExtensions(context, named, refusals[true]);
        }
    }

    private static void ReportExtensions(AnalysisContext context, HashSet<MistType> named, IEnumerable<ExtensionRefusal> refusals)
    {
        foreach(var refusal in refusals.Where(refusal => refusal.IsMember))
        {
            var use = refusal.Use;
            if(refusal.Hidden is { } hidden)
            {
                _ = named.Add(hidden);
            }

            ReportMember(context, use.At.Node, [use.At], use.Name, use.Modifiers.Accessibility, AccessDomains.Where(Accessibility.Internal));
        }

        foreach(var refusal in refusals.Where(refusal => !refusal.IsMember))
        {
            if(refusal.Hidden is { } hidden && !named.Contains(hidden))
            {
                ReportType(context, ProgramAnalysisDiagnostics.InaccessibleType, refusal.Use.At.Node, hidden);
            }
        }
    }

    private static HashSet<MistType> JudgeNamings(AnalysisContext context)
    {
        var named = new HashSet<MistType>(ReferenceEqualityComparer.Instance);
        var judged = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);

        foreach(var naming in context.Namings)
        {
            if(DecideNaming(naming) is { } refusal && judged.Add(naming.Node))
            {
                _ = named.Add(refusal.Blocking);
                ReportType(context, refusal.Descriptor, naming.Node, refusal.Blocking);
            }
        }

        return named;
    }

    private static void ReportType(AnalysisContext context, MistDiagnostic descriptor, SyntaxNode at, MistType blocking)
    {
        var accessibility = Declarations.ModifiersOf(blocking)?.Accessibility ?? Accessibility.Public;

        context.Report(
            descriptor, at, [],
            DiagnosticSnapshot.Type(blocking, Qualified(blocking)), new EnumValue(accessibility.ToString().ToLowerInvariant()), new NameValue(AccessDomains.Where(accessibility)));
    }

    internal static (MistType Blocking, MistDiagnostic Descriptor)? DecideNaming(TypeNaming naming)
    {
        return AccessDomains.Blocking(naming.Owner, naming.Assembly, naming.Named) is { } blocking
            ? (blocking, ProgramAnalysisDiagnostics.InaccessibleType)
            : null;
    }

    internal static Constructor? InaccessibleChain(Constructor constructor)
    {
        if(constructor is not
            {
                ChainKind: ConstructorChainKind.This or ConstructorChainKind.Base,
                ChainNode: not null,
                ChainedConstructor: { DeclaringType: { } declaring } target,
                DeclaringType: { } owner,
            })
        {
            return null;
        }

        return AccessDomains.Reaches(owner, owner.Assembly, declaring)
            && !AccessDomains.Admits(owner, owner.Assembly, target.Modifiers.Accessibility, declaring)
            ? target
            : null;
    }

    private static void JudgeMappings(AnalysisContext context, ConformanceDeclaration conformance)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);

        foreach(var mapping in conformance.Mappings)
        {
            var (modifiers, declaring) = mapping switch
            {
                MethodMapping { Source: var source } => (source.Modifiers, source.DeclaringType),
                PropertyMapping { Source: var source } => (source.Modifiers, source.DeclaringType),
                _ => default,
            };

            if(declaring is not null && AccessDomains.Reaches(owner: null, conformance.Assembly, declaring)
                && !AccessDomains.Admits(owner: null, conformance.Assembly, modifiers.Accessibility, declaring) && reported.Add(mapping.SourceName))
            {
                ReportMember(context, conformance.DeclarationNode, [], mapping.SourceName, modifiers.Accessibility, AccessDomains.Where(modifiers.Accessibility));
            }
        }
    }

    private static void ReportMember(
        AnalysisContext context, SyntaxNode at, IReadOnlyList<Expression> about, string name, Accessibility accessibility, string scope)
    {
        context.Report(
            ProgramAnalysisDiagnostics.InaccessibleMember, at, about,
            new NameValue(name), new EnumValue(accessibility.ToString().ToLowerInvariant()), new NameValue(scope));
    }

    private static string Qualified(MistType type)
    {
        return type.DeclaringType is { } outer ? $"{Qualified(outer)}.{TypeDisplay.Mist(type)}" : TypeDisplay.Mist(type);
    }

    private static void JudgeStorage(
        AnalysisContext context, UseReceivers receivers, object use, SyntaxNode at, IReadOnlyList<Expression> about, string name, LookupResult member)
    {
        if(Storage(member) is { } storage)
        {
            Judge(context, receivers, use, at, about, name, storage.Modifiers, storage.Declaring);
        }
    }

    private static void CheckPredicate(AnalysisContext context, Pattern predicate, PredicateSite site)
    {
        var nodes = BodyWalker.DescendantsAndSelf(predicate).ToList();
        var receivers = new UseReceivers(nodes);

        foreach(var node in nodes)
        {
            var (at, name, member) = node switch
            {
                PropertySubpattern { IsMemberFailed: false } subpattern => (subpattern.Node, subpattern.MemberName, subpattern.Member),
                MemberAccessExpression { Member: { } found } access => (access.Node, access.MemberName, found),
                _ => (null, "", null),
            };

            if(at is null || Storage(member) is not { Declaring: { } declaring } storage
                || !AccessDomains.Reaches(site.Owner, site.Assembly, declaring))
            {
                continue;
            }

            var accessibility = storage.Modifiers.Accessibility;

            if(AccessDomains.Refusal(site.Owner, site.Assembly, accessibility, declaring, receivers.Of(node)) is { } scope)
            {
                ReportMember(context, at, [], name, accessibility, scope);
            }
            else if(!Declarations.IsAtLeast(accessibility, site.Reach))
            {
                var spelling = $"{TypeDisplay.Mist(declaring)}.{name}";
                var exposed = member switch
                {
                    FieldResult found => DiagnosticSnapshot.Symbol(found.Field, spelling),
                    PropertyResult found => DiagnosticSnapshot.Symbol(found.Property, spelling),
                    _ => null,
                };

                context.Report(
                    ProgramAnalysisDiagnostics.InconsistentAccessibility, at, [],
                    new EnumValue(storage.Kind), new OptionalValue(SlotKind.Type, null),
                    new OptionalValue(SlotKind.Symbol, exposed), new EnumValue(site.Kind), new NameValue(site.Name));
            }
        }
    }

    private static (MemberModifiers Modifiers, MistType? Declaring, string Kind)? Storage(LookupResult? member)
    {
        return member switch
        {
            FieldResult found => (found.Field.Modifiers, found.Field.DeclaringType ?? AccessDomains.Definition(found.DeclaringType), "field"),
            PropertyResult found => (found.Property.Modifiers, found.Property.DeclaringType ?? AccessDomains.Definition(found.DeclaringType), "property"),
            _ => null,
        };
    }

    private static void JudgeCounted(
        AnalysisContext context, UseReceivers receivers, object use, SyntaxNode at, IReadOnlyList<Expression> about, IReadOnlyList<object> called)
    {
        foreach(var member in called)
        {
            switch(member)
            {
                case Property property:
                    Judge(context, receivers, use, at, about, property.Name, property.Modifiers, property.DeclaringType);
                    break;

                case Indexer indexer:
                    Judge(context, receivers, use, at, about, "this[]", indexer.Modifiers, indexer.DeclaringType);
                    break;

                case Method method:
                    Judge(context, receivers, use, at, about, method.Name, method.Modifiers, method.DeclaringType);
                    break;
            }
        }
    }

    private static void Judge(
        AnalysisContext context, UseReceivers receivers, object use, SyntaxNode at, IReadOnlyList<Expression> about, string name, MemberModifiers modifiers, MistType? declaring)
    {
        if(declaring is not null && AccessDomains.Reaches(context, use, declaring)
            && AccessDomains.Refusal(context.OwnerOf(use), context.AssemblyOf(use), modifiers.Accessibility, declaring, receivers.Of(use)) is { } scope)
        {
            ReportMember(context, at, about, name, modifiers.Accessibility, scope);
        }
    }

    private static void JudgeCreation(AnalysisContext context, NewExpression creation, Constructor constructor, MistType declaring)
    {
        var accessibility = constructor.Modifiers.Accessibility;

        if(AccessDomains.Reaches(context, creation, declaring)
            && AccessDomains.CreationRefusal(context.OwnerOf(creation), context.AssemblyOf(creation), accessibility, declaring) is { } scope)
        {
            ReportMember(context, creation.Node, [creation], TypeDisplay.Mist(declaring), accessibility, scope);
        }
    }

    private static void ReportExposures(AnalysisContext context, IEnumerable<Exposure> exposures)
    {
        foreach(var exposure in exposures.Where(exposure => exposure.IsRefused))
        {
            context.Report(
                ProgramAnalysisDiagnostics.InconsistentAccessibility, exposure.By.At!, [],
                new EnumValue(exposure.Position), new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(exposure.Exposed)),
                new OptionalValue(SlotKind.Symbol, null), new EnumValue(exposure.By.Kind), new NameValue(exposure.By.Name));
        }
    }
}