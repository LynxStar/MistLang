using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    private readonly FormattingCallbacks formatting = new();

    public static bool Stored(object member)
    {
        return member switch
        {
            Field { StorageSource: null, DeclaringType: ClassType or StructType } => true,
            Property
            {
                Getter.IsAuto: true, Setter: null or { IsAuto: true }, StorageSource: null, ProjectedParameter: null, IsSupplied: false,
                DeclaringBlock: null, DeclaringType: ClassType or StructType, UsesBackingField: false,
            } => true,
            _ => false,
        };
    }

    public static bool HasGetter(Property property)
    {
        return property is { Getter: not null, StorageSource: null, ProjectedParameter: null, DeclaringBlock: null, DeclaringType: ClassType or StructType or AbstractType };
    }

    public static bool ReceiverByValue(IMistType receiver)
    {
        return PurityJudge.DefinitionOf(receiver) is ClassType or AbstractType;
    }

    public static (Method Method, IMistType Owner)? Select(Method selected, IMistType receiver, Func<Method?>? binding)
    {
        if(selected.DeclaringType is { Assembly.Kind: MistAssemblyKind.Ambient, TypeParametersList.Count: 0, DeclaringType: null } supplied)
        {
            return (selected, supplied);
        }

        if(selected.DeclaringType is not AbstractType contract)
        {
            return (selected, receiver);
        }

        if(PurityJudge.DefinitionOf(receiver) is AbstractType)
        {
            return (selected, contract);
        }

        return binding is null ? (selected, receiver) : binding() is { } implementation ? (implementation, receiver) : null;
    }

    public static Method? DropOf(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType declared
            ? declared.MethodsList.Find(method => method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false })
            : null;
    }

    private static MemberRun Getter(object site, Property property, RunReceiver receiver)
    {
        return new MemberRun(site, RunKind.Get, property, property.Modifiers.IsStatic ? default : receiver, []);
    }

    private BoundInput SetterValue(object member, Expression value, IMistType type, int position)
    {
        return new BoundInput(InputRole.SetterValue, position, value, null, position, null, Close(type), null, InputMode.Value)
        {
            GeneratedBy = member,
        };
    }

    private IEnumerable<MemberRun> ExchangeAccess(Expression slot, Expression? value = null)
    {
        return PlaceOf(slot).Access == Acquisition.Backing ? [] : Access(slot, value, saved: value is not null);
    }

    private IEnumerable<MemberRun> Access(Expression target, Expression? value = null, bool saved = false)
    {
        if(target is TupleLiteralExpression tuple)
        {
            return tuple.Elements.SelectMany(element => Access(element, value, saved));
        }

        var conditional = target is MemberAccessExpression { IsConditional: true };
        if(target is IndexExpression index)
        {
            return Indexed(index, value, saved);
        }

        var (property, source) = target switch
        {
            MemberAccessExpression { Member: PropertyResult found, IsFailed: false } access => (found.Property, access.Receiver),
            PropertyReferenceExpression bare => (bare.Property, bare.Through?.Receiver),
            ExtensionPropertyAccessExpression extension => (extension.Property, extension.Receiver),
            _ => (null, null),
        };
        if(property is null || property.StorageSource is not null || property.ProjectedParameter is not null)
        {
            return [];
        }

        var receiver = property.Modifiers.IsStatic ? default : source is null ? new RunReceiver(ReceiverKind.Self) : new(ReceiverKind.Explicit, source);
        var substitution = target is ExtensionPropertyAccessExpression extended ? extended.BlockClosing ?? TypeSubstitution.Empty
            : target is MemberAccessExpression { Member: PropertyResult resolved }
                ? TypeSubstitution.ForMember(source is null ? null : Close(source.Type) as ConstructedType, resolved, interner)
                : TypeSubstitution.ForReceiver(source is null ? null : Close(source.Type) as ConstructedType);
        if(value is null)
        {
            return property.Getter is null ? [] : [Getter(target, property, receiver) with
            {
                Closing = substitution.CloseArguments(closing, interner),
                Conditional = conditional,
            }];
        }

        return property.Setter is null || property.Modifiers.IsRef ? []
            : [new MemberRun(target, RunKind.Set, property, receiver, [SetterValue(property, value, target.Type, 0)]) { Closing = substitution.CloseArguments(closing, interner) }];
    }

    private static Property? SliceCount(IndexExpression index)
    {
        return index.Index is RangeExpression { Start: var start, End: { } end }
            && (start is null || start.Type.FullyQualifiedName != WellKnownTypes.Index.FullyQualifiedName)
            && end.Type.FullyQualifiedName != WellKnownTypes.Index.FullyQualifiedName ? null : index.Slice?.Count;
    }

    private IEnumerable<MemberRun> Indexed(IndexExpression index, Expression? value, bool saved)
    {
        var receiver = new RunReceiver(ReceiverKind.Explicit, index.Receiver);
        var accessor = index.Indexer ?? index.FromEnd?.Indexer ?? index.Slice?.Indexer;
        if(value is not null && accessor?.Modifiers.IsRef == true)
        {
            yield break;
        }

        if(!saved && (index.FromEnd?.Count ?? SliceCount(index)) is { } count)
        {
            yield return Getter(index, count, receiver);
        }

        if(index.Slice?.Method is { } slice)
        {
            yield return new MemberRun(index, RunKind.Call, slice, receiver, Generated(index, slice.ParametersList));
        }
        else if(accessor is not null && (value is null ? accessor.Getter : accessor.Setter) is not null)
        {
            var arguments = index.FromEnd is not null || index.Slice is not null
                ? Generated(index, accessor.ParametersList)
                : Bind(accessor.ParametersList, [index.Index], index.ParameterType is { } slot ? [slot] : null);
            if(value is not null)
            {
                arguments = arguments.Add(SetterValue(accessor, value, index.Type, arguments.Length));
            }

            yield return new MemberRun(index, value is null ? RunKind.Get : RunKind.Set, accessor, receiver, arguments)
            {
                Closing = TypeSubstitution.ForPath(Close(index.Receiver.Type) as ConstructedType, index.ReceiverPath, interner: null),
            };
        }
    }

    private IEnumerable<MemberRun> Initializer(ObjectInitializerAssignment entry)
    {
        var receiver = new RunReceiver(ReceiverKind.Fresh, owners.GetValueOrDefault(entry) ?? entry);
        if(entry.Add is { } add)
        {
            yield return new MemberRun(entry, RunKind.Call, add, receiver, Bind(add.ParametersList, [entry.Value], entry.AddParameterTypes));
        }
        else if(entry.Member is PropertyResult { Property: { Setter: not null } property })
        {
            yield return new MemberRun(entry, RunKind.Set, property, receiver, [SetterValue(property, entry.Value, entry.TargetType ?? property.Type, 0)]);
        }
    }

    private static IEnumerable<MemberRun> Enumeration(ForEachStatement loop)
    {
        if(loop.GetEnumerator is { } get)
        {
            yield return new MemberRun(loop, RunKind.Call, get, new(ReceiverKind.Explicit, loop.Collection), []);
        }

        if(loop.MoveNext is { } move)
        {
            yield return new MemberRun(loop, RunKind.Advance, move, new(ReceiverKind.Enumerator, loop), []);
        }
    }

    private IEnumerable<MemberRun> Current(ForEachStatement loop)
    {
        if(loop.Current is { } current)
        {
            yield return Getter(loop, current, new(ReceiverKind.Enumerator, loop)) with { Kind = RunKind.Current };
        }

        foreach(var conversion in Conversion(loop.ElementConversion))
        {
            yield return conversion;
        }
    }

    private static IEnumerable<MemberRun> Disposal(ForEachStatement loop)
    {
        if(ClrCallbacks.DisposeOf(loop) is { } dispose)
        {
            yield return new MemberRun(loop, RunKind.Dispose, dispose, new(ReceiverKind.Enumerator, loop), []);
        }
        else if(loop.GetEnumerator is { } get && DropOf(get.ReturnType) is { } drop)
        {
            yield return new MemberRun(loop, RunKind.Drop, drop, new(ReceiverKind.Enumerator, loop), []);
        }
    }

    private IEnumerable<MemberRun> Copies(CloneExpression clone)
    {
        if(clone.CopiesOwnedFields)
        {
            foreach(var run in FieldCopies(clone, OwnedStructCopies.Of(Close(clone.Type), clones), clone.Source))
            {
                yield return run;
            }
        }
        else if(PurityJudge.CloneOf(Close(OptionalUnion.InnerType(clone.Type) ?? clone.Type)) is { } method)
        {
            yield return new MemberRun(clone, RunKind.Clone, method, new(ReceiverKind.Explicit, clone.Source), []) { Conditional = clone.IsLifted };
        }
    }

    private static IEnumerable<MemberRun> FieldCopies(CloneExpression clone, OwnedCopy copy, object path)
    {
        if(copy is { Kind: OwnedCopyKind.Clone, Refusal: null })
        {
            yield return new MemberRun(clone, RunKind.Clone, PurityJudge.CloneOf(copy.Type), new(ReceiverKind.Projection, path), []);
        }

        foreach(var slot in copy.Slots)
        {
            foreach(var run in FieldCopies(clone, slot.Copy, new SubjectPath(path, slot.Storage)))
            {
                yield return run;
            }
        }

        foreach(var (position, element) in copy.Elements.Index())
        {
            foreach(var run in FieldCopies(clone, element, new SubjectPath(path, position)))
            {
                yield return run with { Conditional = run.Conditional || copy.Kind == OwnedCopyKind.Union };
            }
        }
    }

    private MemberRun Callback(object site, Method method, object source)
    {
        return new MemberRun(site, RunKind.Callback, method, new(ReceiverKind.Projection, source), Generated(site, method.ParametersList));
    }

    private IEnumerable<MemberRun> Callbacks(object node)
    {
        foreach(var value in node is InterpolatedStringHole hole ? [hole.Expression] : FormattingCallbacks.Sites(node))
        {
            foreach(var method in formatting.DirectFormatters(slotClones, Close(value.Type)))
            {
                yield return Callback(node, method, value);
            }
        }

        if(node is BinaryExpression binary)
        {
            foreach(var method in ElementComparisons.OfAnonymous(binary) ?? [])
            {
                yield return Callback(binary, method, binary.Left);
            }
        }
    }
}