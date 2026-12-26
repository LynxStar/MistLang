using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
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
/// the interface and a new one on the struct, it names something only the place around the abstract reaches, C# could take
/// another member of the struct for one it uses (<see cref="ReceiverRivals"/>), or it calls another default of which any is true.
/// </summary>
internal static class ReceiverDefaults
{
    private static readonly ConditionalWeakTable<Method, Uses> Known = [];

    public static bool RunOn(ConcreteType type, Method method, IMistType closing)
    {
        return type is StructType { IsReadonly: false, IsRef: false } structure && !method.Modifiers.IsReadonly
            && Known.GetValue(method, Survey).ReachesReceiver
            && KeepsMeaning(structure, method, closing, new HashSet<Method>(ReferenceEqualityComparer.Instance));
    }

    /// <summary>
    /// The same judgement for a body written over a cell. A lambda can hold the cell, which stays the caller's storage.
    /// </summary>
    public static bool RunOnCell(StructType structure, Method method, IMistType closing, Predicate<Method> admits)
    {
        var uses = Known.GetValue(method, Survey);
        return !uses.HandsOutReceiver && NamesTheSame(structure, uses, closing) && uses.Defaults.TrueForAll(admits);
    }

    public static bool NeedsReceiverLocal(Method method)
    {
        var captures = Known.GetValue(method, Survey).Captures;
        return captures.Count > 0 && (captures.Exists(node => node is not LambdaExpression)
            || captures.Except(LocalReceiverLambdas.DirectBindings(method.Body!).Select(binding => binding.Initializer)).Any());
    }

    public static bool Reaches(Method method)
    {
        return Known.GetValue(method, Survey).ReachesReceiver;
    }

    private static bool KeepsMeaning(StructType structure, Method method, IMistType closing, HashSet<Method> visited)
    {
        if(!visited.Add(method))
        {
            return true;
        }

        var uses = Known.GetValue(method, Survey);
        return !AsyncPromotion.EmitsAsync(method) && !uses.HandsOutReceiver && uses.Captures.Count == 0
            && uses.Defaults.TrueForAll(called => KeepsMeaning(structure, called, closing, visited))
            && NamesTheSame(structure, uses, closing);
    }

    private static bool NamesTheSame(StructType structure, Uses uses, IMistType closing)
    {
        return uses.Types.TrueForAll(type => CopyVisibility.Names(structure, type))
            && uses.Members.TrueForAll(member => CopyVisibility.Names(structure, member.Access, member.Owner))
            && !uses.Calls.Exists(call => ReceiverRivals.Any(structure, closing, call.Method!, call.Arguments))
            && !uses.Indexes.Exists(access => ReceiverRivals.Any(structure, closing, access));
    }

    private static Uses Survey(Method method)
    {
        var nodes = BodyWalker.DescendantsAndSelf(method.Body!).ToList();
        var receivers = nodes.Select(Receiver).OfType<ThisExpression>().ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var members = nodes.SelectMany(Members).ToList();
        var calls = nodes.OfType<InvocationExpression>().Where(call => call.Method is { DeclaringType: not null, DeclaringBlock: null, Modifiers.IsStatic: false }
            && QualifiedCall.OnSelf(Operands.ReceiverOf(call))).ToList();

        return new Uses(
            ThisReach.Reaches(method.Body!),
            nodes.Exists(node => (node is ThisExpression && !receivers.Contains(node))
                || (node is FunctionReferenceExpression && ThisReach.Reaches(node))),
            [.. nodes.OfType<Expression>().Where(node => AsyncCallGraph.IsClosure(node) && ThisReach.Reaches(node))],
            [.. nodes.SelectMany(NestedUnionDependencies.NamedTypes).Concat(members.Select(member => member.Owner)).OfType<IMistType>().Distinct()],
            [.. members.Where(member => member.Access is Accessibility.Private or Accessibility.Protected).Distinct()],
            [.. calls.Select(call => call.Method!.SourceDeclaration ?? call.Method!).Where(called => called is { Body: not null, DeclaringType: AbstractType }).Distinct()],
            calls,
            [.. nodes.OfType<IndexExpression>().Where(access => access.Receiver is ThisExpression)]);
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
            Method method => [(Reach(method.Modifiers.Accessibility, method.Modifiers), method.DeclaringType)],
            Field field => [(Reach(field.Modifiers.Accessibility, field.Modifiers), field.DeclaringType)],
            Property property => Levels(property.Modifiers, property.DeclaringType, property.Getter, property.Setter),
            Indexer indexer => Levels(indexer.Modifiers, indexer.DeclaringType, indexer.Getter, indexer.Setter),
            _ => [],
        };
    }

    private static IEnumerable<(Accessibility Access, MistType? Owner)> Levels(MemberModifiers modifiers, MistType? owner, params PropertyAccessor?[] accessors)
    {
        return accessors.Select(accessor => accessor?.OwnModifiers).Prepend(modifiers).OfType<MemberModifiers>().Select(each => (Reach(each.Accessibility, modifiers), owner));
    }

    private static Accessibility Reach(Accessibility declared, MemberModifiers member)
    {
        return declared is Accessibility.Protected && !member.IsStatic ? Accessibility.Private : declared;
    }

    private sealed record Uses(
        bool ReachesReceiver, bool HandsOutReceiver, List<Expression> Captures, List<IMistType> Types, List<(Accessibility Access, MistType? Owner)> Members, List<Method> Defaults,
        List<InvocationExpression> Calls, List<IndexExpression> Indexes);
}