using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Resolution;

internal enum ConformanceRefusal
{
    SourceNotConcrete,
    TargetNotAbstract,
    UnresolvedSlot,
    UnsatisfiedMapping
}

internal interface IConformanceClosing
{
    IMistType Apply(IMistType written);
    IReadOnlyList<IParameter>? Expand(IParameter parameter);
}

internal sealed class NamedAbstract
{
    public IMistType Definition { get; }
    public IReadOnlyList<IMistType>? Arguments { get; }

    public NamedAbstract(IMistType definition, IReadOnlyList<IMistType>? arguments)
    {
        Definition = definition;
        Arguments = arguments;
    }
}

internal sealed class ReachedAbstract
{
    public IMistType Declarer { get; }
    public IAbstractType Definition { get; }
    public IConformanceClosing Closing { get; }

    public ReachedAbstract(IMistType declarer, IAbstractType definition, IConformanceClosing closing)
    {
        Declarer = declarer;
        Definition = definition;
        Closing = closing;
    }
}

internal interface IConformanceEntities
{
    IMistType ResolveConformer();
    NamedAbstract ResolveAbstract();
    bool IsFailed(IMistType resolved);
    IMistType Construct(IMistType conforming, IMistType definition, IReadOnlyList<IMistType> arguments);
    IReadOnlyList<ReachedAbstract> Reached(IConcreteType conformer, IMistType named);
    LookupResult Find(IConcreteType conformer, MemberMappingNode mapping);
    IReadOnlyList<IMethod>? MethodsOf(LookupResult source);
    IConformanceClosing ClosingOfProperty(PropertyResult source);
    IConformanceClosing ClosingOfMethod(LookupResult source, IMethod method);
    IMistType Applied(IMistType written, IMistType declarer, IConcreteType conformer);
    string? MethodSignature(IMethod method, IConformanceClosing? closing);
    string? TypeSignature(IMistType written, IMethod? within);
    IMethod CopyMethod(IMethod method, IMistType returnType, IReadOnlyList<IParameter> parameters);
    IParameter CopyParameter(IParameter parameter, IMistType closed);
    IProperty CopyProperty(IProperty property, IMistType closed);
    IMemberMapping MapMethod(IConcreteType conformer, IMethod source, IMethod target, IMethod declared, IMistType declarer);
    IMemberMapping MapProperty(IProperty source, IProperty target, IMistType declarer);
    IConformanceDeclaration Declare(
        IConcreteType conformer, IMistType named, IReadOnlyList<IMemberMapping> mappings, IReadOnlyList<string> unresolved);
    void AddToConformer(IConcreteType conformer, IConformanceDeclaration conformance);
    void AddToProgram(IConformanceDeclaration conformance);
    void Refuse(ConformanceRefusal refusal, IMistType conforming, IMistType named, MemberMappingNode? mapping);
}

internal sealed class MappedSlotFilling : IConformanceClosing
{
    private readonly IConformanceEntities entities;
    private readonly IMistType declarer;
    private readonly IConcreteType conformer;

    public MappedSlotFilling(IConformanceEntities entities, IMistType declarer, IConcreteType conformer)
    {
        this.entities = entities;
        this.declarer = declarer;
        this.conformer = conformer;
    }

    public IMistType Apply(IMistType written)
    {
        return entities.Applied(written, declarer, conformer);
    }

    public IReadOnlyList<IParameter>? Expand(IParameter parameter)
    {
        return null;
    }
}

internal sealed class MappedSlot
{
    public IMistType Declarer { get; }
    public IMethod? Declared { get; }
    public IMethod? Method { get; }
    public IProperty? Property { get; }
    public IConformanceClosing? Filling { get; }

    public MappedSlot(IMistType declarer, IMethod? declared, IMethod? method, IProperty? property, IConformanceClosing? filling)
    {
        Declarer = declarer;
        Declared = declared;
        Method = method;
        Property = property;
        Filling = filling;
    }
}

internal sealed class ConformanceMapping
{
    private readonly WithDeclarationNode declaration;
    private readonly IConformanceEntities entities;

    public ConformanceMapping(WithDeclarationNode declaration, IConformanceEntities entities)
    {
        this.declaration = declaration;
        this.entities = entities;
    }

    public void Build()
    {
        var conforming = entities.ResolveConformer();
        var written = entities.ResolveAbstract();
        var named = written.Definition;
        if(written.Arguments is IReadOnlyList<IMistType> arguments)
        {
            if(entities.IsFailed(named))
            {
                return;
            }

            named = entities.Construct(conforming, named, arguments);
        }

        if(entities.IsFailed(conforming) || entities.IsFailed(named))
        {
            return;
        }

        if(conforming is IConcreteType conformer)
        {
            if(DefinitionOf(named) is IAbstractType)
            {
                Register(conformer, named);
            }
            else
            {
                entities.Refuse(ConformanceRefusal.TargetNotAbstract, conforming, named, null);
            }
        }
        else
        {
            entities.Refuse(ConformanceRefusal.SourceNotConcrete, conforming, named, null);
        }
    }

    public static bool SameReturnPassing(MemberModifiers slot, MemberModifiers filler)
    {
        return slot.IsRef == filler.IsRef && slot.ReturnsReadonlyRef == filler.ReturnsReadonlyRef;
    }

    private static IMistType DefinitionOf(IMistType named)
    {
        if(named is IConstructedType constructed)
        {
            return constructed.Definition;
        }

        return named;
    }

    private void Register(IConcreteType conformer, IMistType named)
    {
        var mappings = new List<IMemberMapping>();
        var unresolved = new List<string>();
        foreach(var mapping in declaration.Mappings)
        {
            var resolved = Resolve(conformer, named, mapping);
            if(resolved.Count > 0)
            {
                mappings.AddRange(resolved);
            }
            else
            {
                unresolved.Add(mapping.TargetName.Lexeme);
            }
        }

        var conformance = entities.Declare(conformer, named, mappings, unresolved);
        entities.AddToConformer(conformer, conformance);
        entities.AddToProgram(conformance);
    }

    private List<IMemberMapping> Resolve(IConcreteType conformer, IMistType named, MemberMappingNode mapping)
    {
        var slots = FindSlots(conformer, named, mapping.TargetName.Lexeme);
        if(slots.Count == 0)
        {
            entities.Refuse(ConformanceRefusal.UnresolvedSlot, conformer, named, mapping);
            return [];
        }

        var resolved = Pair(conformer, slots, entities.Find(conformer, mapping));
        if(resolved.Count == 0)
        {
            entities.Refuse(ConformanceRefusal.UnsatisfiedMapping, conformer, named, mapping);
        }

        return resolved;
    }

    private List<MappedSlot> FindSlots(IConcreteType conformer, IMistType named, string name)
    {
        var slots = new List<MappedSlot>();
        var reached = entities.Reached(conformer, named);
        var parameterized = DeclaresAParameterizedSlot(reached);
        foreach(var each in reached)
        {
            IConformanceClosing? filling = null;
            if(parameterized)
            {
                filling = new MappedSlotFilling(entities, each.Declarer, conformer);
            }

            foreach(var method in each.Definition.Methods)
            {
                if(method.Name == name)
                {
                    slots.Add(new MappedSlot(each.Declarer, method, Close(method, each.Closing), null, filling));
                }
            }

            foreach(var property in each.Definition.Properties)
            {
                if(property.Name == name)
                {
                    slots.Add(new MappedSlot(each.Declarer, null, null, CloseProperty(property, each.Closing), filling));
                }
            }
        }

        return slots;
    }

    private static bool DeclaresAParameterizedSlot(IReadOnlyList<ReachedAbstract> reached)
    {
        foreach(var each in reached)
        {
            foreach(var slot in each.Definition.TypeSlots)
            {
                if(slot.TypeParameters.Count > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private List<IMemberMapping> Pair(IConcreteType conformer, List<MappedSlot> slots, LookupResult source)
    {
        var mappings = new List<IMemberMapping>();
        foreach(var slot in slots)
        {
            if(slot.Property is IProperty property)
            {
                if(source is PropertyResult found && Answers(slot, property, found))
                {
                    mappings.Add(entities.MapProperty(found.Declared, property, slot.Declarer));
                }
            }
            else if(slot.Method is IMethod method && slot.Declared is IMethod declared
                && entities.MethodsOf(source) is IReadOnlyList<IMethod> candidates)
            {
                var matching = Matching(slot, method, source, candidates);
                if(matching.Count > 1)
                {
                    return [];
                }

                if(matching.Count == 1)
                {
                    mappings.Add(entities.MapMethod(conformer, matching[0], method, declared, slot.Declarer));
                }
            }
        }

        return mappings;
    }

    private bool Answers(MappedSlot slot, IProperty property, PropertyResult found)
    {
        var closing = entities.ClosingOfProperty(found);
        var required = property.Type;
        if(slot.Filling is IConformanceClosing filling)
        {
            required = filling.Apply(required);
        }

        return entities.TypeSignature(required, null) is string asked
            && entities.TypeSignature(closing.Apply(found.Declared.Type), null) is string given && asked == given;
    }

    private List<IMethod> Matching(MappedSlot slot, IMethod method, LookupResult source, IReadOnlyList<IMethod> candidates)
    {
        var filled = method;
        if(slot.Filling is IConformanceClosing filling)
        {
            filled = Close(method, filling);
        }

        var matching = new List<IMethod>();
        for(var i = 0; i < candidates.Count && matching.Count < 2; i++)
        {
            var closing = entities.ClosingOfMethod(source, candidates[i]);
            if(SameReturnPassing(method.Modifiers, candidates[i].Modifiers) && SameSignature(filled, candidates[i], closing))
            {
                matching.Add(candidates[i]);
            }
        }

        return matching;
    }

    private bool SameSignature(IMethod filled, IMethod candidate, IConformanceClosing closing)
    {
        return entities.MethodSignature(filled, null) is string asked
            && entities.MethodSignature(candidate, closing) is string given && asked == given
            && entities.TypeSignature(filled.ReturnType, filled) is string askedReturn
            && entities.TypeSignature(closing.Apply(candidate.ReturnType), candidate) is string givenReturn && askedReturn == givenReturn;
    }

    private IMethod Close(IMethod method, IConformanceClosing closing)
    {
        var returnType = closing.Apply(method.ReturnType);
        var parameters = new List<IParameter>();
        foreach(var parameter in method.Parameters)
        {
            if(closing.Expand(parameter) is IReadOnlyList<IParameter> expanded)
            {
                parameters.AddRange(expanded);
            }
            else
            {
                parameters.Add(CloseParameter(parameter, closing));
            }
        }

        var unchanged = ReferenceEquals(returnType, method.ReturnType) && parameters.Count == method.Parameters.Count;
        for(var i = 0; i < parameters.Count && unchanged; i++)
        {
            unchanged = ReferenceEquals(parameters[i], method.Parameters[i]);
        }

        if(unchanged)
        {
            return method;
        }

        return entities.CopyMethod(method, returnType, parameters);
    }

    private IParameter CloseParameter(IParameter parameter, IConformanceClosing closing)
    {
        var closed = closing.Apply(parameter.Type);
        if(ReferenceEquals(closed, parameter.Type))
        {
            return parameter;
        }

        return entities.CopyParameter(parameter, closed);
    }

    private IProperty CloseProperty(IProperty property, IConformanceClosing closing)
    {
        var closed = closing.Apply(property.Type);
        if(ReferenceEquals(closed, property.Type))
        {
            return property;
        }

        return entities.CopyProperty(property, closed);
    }
}