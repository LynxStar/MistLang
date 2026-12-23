using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The ancestor a member is selected on when C# would not consider it: C# drops an ancestor's members as soon as a
/// nearer type declares one that could take the arguments, where Mist weighs them all together. A struct declares every slot
/// itself, so nothing hides one from its own body. Whether C# could convert an argument is answered yes where unsure, since
/// it converts constants Mist does not.
/// </summary>
internal static class HiddenSlot
{
    public static IMistType? Closing(IndexExpression index, IMistType? enclosing)
    {
        if(index is not { Slice: null, FromEnd: null, Indexer: { Modifiers.IsStatic: false, DeclaringType: { } owner } selected }
            || (index.Receiver is ThisExpression && enclosing is StructType))
        {
            return null;
        }

        var receiver = Received(index.Receiver);
        return owner is ClassType
            ? selected.Modifiers.Accessibility == Accessibility.Protected ? null : OnClass(receiver, owner, takes)
            : OnAbstract(receiver, owner, index.ReceiverPath, takes);

        bool takes(MemberType nearer, TypeSubstitution substitution)
        {
            return nearer.IndexersList.Exists(candidate => !ReferenceEquals(candidate, selected)
                && Takes(candidate.ParametersList, [index.Index.Type], substitution));
        }
    }

    private static IMistType Received(Expression receiver)
    {
        return ConversionRelation.Unrefined(TypeNameEmitter.Closed(SlotReads.Receiving(receiver.Type)));
    }

    private static IMistType? OnClass(IMistType receiver, MemberType owner, Func<MemberType, TypeSubstitution, bool> takes)
    {
        var hidden = false;

        foreach(var (candidate, reached, substitution) in ConformanceAnalyzer.ReceiverChain(DefaultSlots.ConcreteReceiver(receiver)))
        {
            if(ReferenceEquals(candidate, owner))
            {
                return hidden ? reached : null;
            }

            hidden |= takes(candidate, substitution);
        }

        return null;
    }

    private static IMistType? OnAbstract(
        IMistType receiver, MemberType owner, IReadOnlyList<ConstructedType> path, Func<MemberType, TypeSubstitution, bool> takes)
    {
        if(Definition(receiver) is ConcreteType || ReferenceEquals(Definition(receiver), owner))
        {
            return null;
        }

        var reached = AbstractInheritance.Reached(AbstractDispatch.Bounds(receiver), interner: null).ToList();
        if(!reached.Exists(nearer => !ReferenceEquals(nearer.Definition, owner) && takes(nearer.Definition, TypeSubstitution.ForReceiver(nearer.Type as ConstructedType))
            && AbstractInheritance.Reached([nearer.Type], interner: null).Any(above => ReferenceEquals(above.Definition, owner))))
        {
            return null;
        }

        var closings = reached.Where(each => ReferenceEquals(each.Definition, owner)).Select(each => each.Type)
            .DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();
        var selected = closings.Count > 1 && path.Count > 0
            ? TypeSubstitution.ForPath(receiver as ConstructedType, [.. path.Take(path.Count - 1)], interner: null).Apply(path[^1], interner: null).FullyQualifiedName
            : null;
        return closings.Find(closing => closing.FullyQualifiedName == selected) ?? closings.FirstOrDefault();
    }

    private static bool Takes(IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType> arguments, TypeSubstitution substitution)
    {
        var fixedCount = parameters.Count(parameter => !parameter.IsFlattened);
        return arguments.Count >= parameters.Count(parameter => !parameter.IsFlattened && !parameter.HasNativeDefault)
            && (arguments.Count <= fixedCount || fixedCount < parameters.Count)
            && arguments.Zip(parameters.Take(fixedCount)).All(pair => MayTake(pair.First, substitution.Apply(pair.Second.Type, interner: null)));
    }

    private static bool MayTake(IMistType argument, IMistType parameter)
    {
        var from = ConversionRelation.Unrefined(TypeNameEmitter.Closed(argument));
        var to = ConversionRelation.Unrefined(TypeNameEmitter.Closed(parameter));
        return from is not ConcreteType || to is not ConcreteType
            || (OperatorAdmissibility.IsNumeric(from) && OperatorAdmissibility.IsNumeric(to))
            || ConversionRelation.IsImplicit(from, to);
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}