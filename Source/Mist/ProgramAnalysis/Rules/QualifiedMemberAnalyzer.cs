using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The refusals of explicit-closing-implementations. Which member answers a slot is <see cref="QualifiedAnswers"/>'s.
/// </summary>
internal sealed class QualifiedMemberAnalyzer : IProgramAnalyzer
{
    public string Id => "qualified-member-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types.OfType<MemberType>())
        {
            foreach(var finding in Judge(context.Graphs.Clones, type, context.Model.TypeInterner))
            {
                context.Report(finding.Descriptor, finding.At, [], [.. finding.Arguments]);
            }
        }

        foreach(var block in context.Extensions)
        {
            foreach(var (name, closing, at) in Qualified(block.MethodsList, block.PropertiesList))
            {
                if(at is not null)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.QualifiedClosingNotConformed, at, [],
                        DiagnosticSnapshot.Type(block.ResolvedReceiverType ?? closing), DiagnosticSnapshot.Type(closing), new NameValue(name));
                }
            }
        }

        foreach(var node in context.Nodes)
        {
            foreach(var read in node is PropertyPattern pattern ? Ambiguities(context.Graphs.Clones, pattern) : [])
            {
                context.Report(read.Descriptor, read.At, [], [.. read.Arguments]);
            }

            if(Ambiguity(context, node) is { } finding)
            {
                if(node is Expression refused)
                {
                    context.Refuse(refused, finding.Descriptor, [], [.. finding.Arguments]);
                }
                else
                {
                    context.Report(finding.Descriptor, finding.At, [], [.. finding.Arguments]);
                }
            }
        }
    }

    public static IEnumerable<Finding> Judge(CloneDerivation clones, MemberType type, TypeInterner interner)
    {
        var qualified = Qualified(type.MethodsList, type.PropertiesList).ToList();

        if(qualified.Count == 0)
        {
            yield break;
        }

        if(type is not ConcreteType concrete)
        {
            foreach(var (name, closing, at) in qualified)
            {
                yield return NotConformed(type, closing, name, at);
            }

            yield break;
        }

        var conformed = ConformanceAnalyzer.ReachedTypes(concrete.BaseAbstractTypes, interner, concrete)
            .Select(each => (each.Type, each.Abstract, each.Substitution, Conformance: (ConformanceDeclaration?)null))
            .Concat(concrete.ConformancesList.SelectMany(conformance => ConformanceAnalyzer.ReachedTypes([conformance.AbstractType], interner, concrete)
                .Select(each => (each.Type, each.Abstract, each.Substitution, Conformance: (ConformanceDeclaration?)conformance))))
            .ToList();
        var filled = new List<(IMistType Closing, object Slot)>();

        foreach(var member in concrete.MethodsList.Cast<object>().Concat(concrete.PropertiesList))
        {
            var (name, named, at) = member switch
            {
                Method method => (method.Name, method.ImplementedClosing, method.DeclarationNode),
                Property property => (property.Name, property.ImplementedClosing, property.DeclarationNode),
                _ => (string.Empty, null, null),
            };

            if(named is null or ErrorType || at is null)
            {
                continue;
            }

            var reaching = conformed.Where(each => ContextKeys.Same(each.Type, named)).ToList();

            if(reaching.Count == 0)
            {
                yield return NotConformed(concrete, named, name, at);
                continue;
            }

            var (_, abstractType, substitution, _) = reaching[0];
            object? slot = member switch
            {
                Method method => abstractType.MethodsList.Find(candidate => !candidate.Modifiers.IsStatic && candidate.Name == name
                    && SlotSignatures.Answers(clones, candidate, method, substitution, TypeSubstitution.Empty, interner)),
                Property property => abstractType.PropertiesList.Find(candidate => candidate.Name == name
                    && QualifiedAnswers.Implements(candidate, property, substitution, TypeSubstitution.Empty, interner)),
                _ => null,
            };

            if(slot is null)
            {
                yield return new Finding(
                    ProgramAnalysisDiagnostics.QualifiedSlotNotFound, at,
                    [DiagnosticSnapshot.Type(named), new NameValue(name), new EnumValue(member is Method ? "method" : "property")]);
                continue;
            }

            var other = filled.Exists(each => ReferenceEquals(each.Slot, slot) && ContextKeys.Same(each.Closing, named))
                ? "another member qualified by the same closing"
                : reaching.Select(each => each.Conformance).OfType<ConformanceDeclaration>()
                    .SelectMany(conformance => conformance.Mappings)
                    .FirstOrDefault(mapping => mapping.TargetName == name && ContextKeys.Same(mapping.Declarer, named) && SameSlot(mapping, slot)) is { } mapping
                        ? $"the 'with' mapping of '{mapping.SourceName}'"
                        : null;

            if(other is not null)
            {
                yield return new Finding(
                    ProgramAnalysisDiagnostics.SlotFilledTwice, at,
                    [new NameValue(name), DiagnosticSnapshot.Type(named), DiagnosticSnapshot.Type(concrete), new NameValue(name), new TextValue(other)]);
            }

            filled.Add((named, slot));
        }
    }

    public static IEnumerable<Finding> Ambiguities(CloneDerivation clones, PropertyPattern pattern)
    {
        return pattern.Subpatterns.Select(member => member.Member is PropertyResult { Property: var property }
            ? Ambiguity(clones, property, pattern.NarrowedType, member.Node)
            : null).OfType<Finding>();
    }

    public static Finding? Ambiguity(AnalysisContext context, object node)
    {
        if(node is ErrorExpression { ClosingAmbiguity: { } tie } failure
            && (tie.Receiver ?? context.OwnerOf(node)) is { } tiedReceiver)
        {
            return Ambiguous(tie.Name, tiedReceiver, failure.Node, tie.Closings);
        }

        var (member, receiver, at, closing) = Site(context, node);
        var path = (node as InvocationExpression)?.ReceiverPath ?? (node as FunctionReferenceExpression)?.ReceiverPath;
        var arguments = (node as InvocationExpression)?.Arguments;
        var typeArguments = node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression access } => access.TypeArguments,
            InvocationExpression { Receiver: MethodReferenceExpression called } => called.TypeArguments,
            FunctionReferenceExpression reference => reference.TypeArguments,
            _ => null,
        };

        return member is not null && receiver is not null && at is not null
            ? Ambiguity(context.Graphs.Clones, member, receiver, at, closing, path, arguments, typeArguments, context.Model.TypeInterner)
            : null;
    }

    private static (object? Member, IMistType? Receiver, Storm.Runtime.SyntaxNode? At, IMistType? Closing) Site(AnalysisContext context, object node)
    {
        return node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression access } invocation => (invocation.Method, access.Receiver.Type, invocation.Node, invocation.DefaultClosing),
            InvocationExpression { Receiver: MethodReferenceExpression reference } invocation => (reference.Method, context.OwnerOf(node), invocation.Node, invocation.DefaultClosing),
            FunctionReferenceExpression reference => (reference.Method, reference.Receiver?.Type ?? context.OwnerOf(node), reference.Node, reference.DefaultClosing),
            MemberAccessExpression { Member: PropertyResult found } access => (found.Property, access.Receiver.Type, access.Node, null),
            PropertyReferenceExpression reference => (reference.Property, context.OwnerOf(node), reference.Node, null),
            _ => default,
        };
    }

    public static Finding? Ambiguity(CloneDerivation clones,
        object member, IMistType receiver, Storm.Runtime.SyntaxNode at, IMistType? selectedClosing = null,
        IReadOnlyList<ConstructedType>? path = null, IReadOnlyList<Expression>? arguments = null,
        IReadOnlyList<IMistType>? typeArguments = null, TypeInterner? interner = null)
    {
        var concrete = DefaultSlots.ConcreteReceiver(receiver);
        var closings = DefaultSlots.Answering(clones, concrete, member, selectedClosing, selectedClosing is null ? null : admits);

        if(closings.Count < 2)
        {
            closings = BoundSlots.CompetingBounds(clones, receiver, member, path, arguments, typeArguments, interner);
        }

        var name = member is Property property ? property.Name : ((Method)member).Name;
        return closings.Count < 2 ? null : Ambiguous(name, receiver, at, closings);

        bool admits(Method slot, TypeSubstitution substitution)
        {
            return BoundSlots.Admits(clones, slot, substitution, typeArguments ?? [], interner ?? new());
        }
    }

    private static Finding Ambiguous(string name, IMistType receiver, Storm.Runtime.SyntaxNode at, IReadOnlyList<IMistType> closings)
    {
        return new Finding(
            ProgramAnalysisDiagnostics.AmbiguousClosingCall, at,
            [
                new NameValue(name), DiagnosticSnapshot.Type(receiver),
                new SequenceValue(SlotKind.Type, [.. closings.Select(DiagnosticSnapshot.Type)], ItemPrefix: "'", ItemSuffix: "'"),
            ]);
    }

    private static bool SameSlot(MemberMapping mapping, object slot)
    {
        return (mapping, slot) switch
        {
            (MethodMapping method, Method target) => ReferenceEquals(method.Target, target)
                || (method.Target.DeclarationNode is { } node ? ReferenceEquals(node, target.DeclarationNode) : method.Target.ParametersList.Count == target.ParametersList.Count),
            (PropertyMapping, Property) => true,
            _ => false,
        };
    }

    private static IEnumerable<(string Name, IMistType Closing, Storm.Runtime.SyntaxNode? At)> Qualified(IEnumerable<Method> methods, IEnumerable<Property> properties)
    {
        foreach(var method in methods)
        {
            if(method.ImplementedClosing is { } closing and not ErrorType)
            {
                yield return (method.Name, closing, method.DeclarationNode);
            }
        }

        foreach(var property in properties)
        {
            if(property.ImplementedClosing is { } closing and not ErrorType)
            {
                yield return (property.Name, closing, property.DeclarationNode);
            }
        }
    }

    private static Finding NotConformed(MemberType type, IMistType closing, string name, Storm.Runtime.SyntaxNode? at)
    {
        return new Finding(
            ProgramAnalysisDiagnostics.QualifiedClosingNotConformed, at!,
            [DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(closing), new NameValue(name)]);
    }

    internal sealed record Finding(MistDiagnostic Descriptor, Storm.Runtime.SyntaxNode At, IReadOnlyList<SlotValue> Arguments);
}