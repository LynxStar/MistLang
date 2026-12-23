using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a struct answers its closing with its own copy of a default. Through a type parameter C# runs the interface's
/// body on a boxed copy, so a default that uses its receiver has to run on the struct for a write to last. The
/// interface's body stays where the copy would run differently: it hands out <c>this</c>, which is the caller's box in
/// the interface and a new one on the struct, it names something only the place around the abstract reaches, or it calls
/// another default of which either is true.
/// </summary>
internal static class ReceiverDefaults
{
    private static readonly ConditionalWeakTable<Method, Uses> Known = [];

    public static bool RunOn(ConcreteType type, Method method)
    {
        return type is StructType { IsReadonly: false, IsRef: false } structure && !method.Modifiers.IsReadonly
            && Known.GetValue(method, Survey).ReachesReceiver
            && KeepsMeaning(structure, method, new HashSet<Method>(ReferenceEqualityComparer.Instance));
    }

    private static bool KeepsMeaning(StructType structure, Method method, HashSet<Method> visited)
    {
        if(!visited.Add(method))
        {
            return true;
        }

        var uses = Known.GetValue(method, Survey);
        return !AsyncPromotion.EmitsAsync(method) && !uses.HandsOutReceiver
            && uses.Types.TrueForAll(type => CopyVisibility.Names(structure, type))
            && uses.Members.TrueForAll(member => CopyVisibility.Names(structure, member.Access, member.Owner))
            && uses.Defaults.TrueForAll(called => KeepsMeaning(structure, called, visited));
    }

    private static Uses Survey(Method method)
    {
        var nodes = BodyWalker.DescendantsAndSelf(method.Body!).ToList();
        var receivers = nodes.Select(Receiver).OfType<ThisExpression>().ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var members = nodes.SelectMany(Members).ToList();

        return new Uses(
            ThisReach.Reaches(method.Body!),
            nodes.Exists(node => (node is ThisExpression && !receivers.Contains(node))
                || (node is LambdaExpression or AsyncBlockExpression or FunctionReferenceExpression && ThisReach.Reaches(node))),
            [.. nodes.SelectMany(NestedUnionDependencies.NamedTypes).Concat(members.Select(member => member.Owner)).OfType<IMistType>().Distinct()],
            [.. members.Where(member => member.Access is Accessibility.Private or Accessibility.Protected).Distinct()],
            [.. nodes.OfType<InvocationExpression>().Where(call => QualifiedCall.OnSelf(Operands.ReceiverOf(call)))
                .Select(call => call.Method?.SourceDeclaration ?? call.Method).OfType<Method>()
                .Where(called => called is { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType }).Distinct()]);
    }

    private static Expression? Receiver(object node)
    {
        return node switch
        {
            InvocationExpression { Method.ReceiverBlock: null } call => Operands.ReceiverOf(call),
            MemberAccessExpression { Member: FieldResult or PropertyResult } access => access.Receiver,
            IndexExpression index => index.Receiver,
            _ => null,
        };
    }

    private static IEnumerable<(Accessibility Access, MistType? Owner)> Members(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } => Levels(method),
            FunctionReferenceExpression { Method: var method } => Levels(method),
            FieldReferenceExpression { Field: var field } => Levels(field),
            PropertyReferenceExpression { Property: var property } => Levels(property),
            BackingFieldReferenceExpression { Property: var property } => Levels(property),
            MemberAccessExpression { Member: { } member } => Levels(member),
            ObjectInitializerAssignment { Member: { } member } => Levels(member),
            ObjectInitializerAssignment { Add: { } add } => Levels(add),
            PropertySubpattern { Member: { } member } => Levels(member),
            NewExpression { Constructor: { } constructor } => Levels(constructor),
            ListPattern list => CountedReads.Of(list.Reads, list.Slice).SelectMany(Levels),
            IndexExpression index => CountedReads.Of(null, index.Slice).Concat([index.Indexer, index.FromEnd?.Count]).OfType<object>().SelectMany(Levels),
            _ => [],
        };
    }

    private static IEnumerable<(Accessibility Access, MistType? Owner)> Levels(object member)
    {
        return member switch
        {
            FieldResult found => Levels(found.Field),
            PropertyResult found => Levels(found.Property),
            Method method => [(method.Modifiers.Accessibility, method.DeclaringType)],
            Field field => [(field.Modifiers.Accessibility, field.DeclaringType)],
            Property property => Levels(property.Modifiers, property.DeclaringType, property.Getter, property.Setter),
            Indexer indexer => Levels(indexer.Modifiers, indexer.DeclaringType, indexer.Getter, indexer.Setter),
            _ => [],
        };
    }

    private static IEnumerable<(Accessibility Access, MistType? Owner)> Levels(MemberModifiers modifiers, MistType? owner, params PropertyAccessor?[] accessors)
    {
        return accessors.Select(accessor => accessor?.OwnModifiers).Prepend(modifiers).OfType<MemberModifiers>().Select(each => (each.Accessibility, owner));
    }

    private sealed record Uses(
        bool ReachesReceiver, bool HandsOutReceiver, List<IMistType> Types, List<(Accessibility Access, MistType? Owner)> Members, List<Method> Defaults);
}