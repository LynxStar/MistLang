using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class RuntimeSlotFragments
{
    public BindingFragments Binding { get; } = new();

    public ClassType Int => Binding.Built.Type("Int32");

    public ClassType Class(string name)
    {
        var type = new ClassType(name, "Probe", Binding.Types, null, null);
        Binding.Register(type);
        return type;
    }

    public ClassType Ring()
    {
        var ring = Class("Ring<>");
        var capacity = Slot(ring, "Capacity");
        capacity.ValueProperty = new Property(capacity.Name, Int, DeclarationFragments.Public with
        {
            IsStatic = true,
            IsReadonly = true,
            IsPure = true,
        })
        {
            DeclaringType = ring,
            Getter = new PropertyAccessor(),
            ProjectedParameter = capacity,
        };
        return ring;
    }

    public TypeParameter Slot(MemberType owner, string name)
    {
        var slot = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner) { IsDependent = true, Domain = Int };
        owner.TypeParametersList.Add(slot);
        return slot;
    }

    public void Constrain(TypeParameter slot, ComparisonKind kind, long value)
    {
        slot.RefinementNode = HandBuiltModel.Node();
        slot.Refinement = new ComparisonPattern(slot.RefinementNode, Int, kind, HandBuiltModel.Literal(Int, value));
    }

    public (ClassType Type, TypeAlias Domain) Array()
    {
        var array = Binding.Built.Type("Array<,>");
        var declaration = ParsedSyntax.Parse(IntrinsicIndexBounds.DomainDeclaration, MistParser.WithPositions.ParseTypeAliasDeclaration);
        var nonnegative = new ComparisonPattern(HandBuiltModel.Node(), Int, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(Int, 0L));
        var domain = new TypeAlias("ZeroOrPositiveInt", "Standard", Binding.Types, null, declaration)
        {
            AliasedType = HandBuiltRefinements.RefinePattern(Int, nonnegative, "ZeroOrPositiveInt"),
            Modifiers = DeclarationFragments.Public,
        };
        Binding.Register(domain);
        Binding.Register(array);
        array.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true };
        array.TypeParametersList.Add(new TypeParameter("TValue", 0, array.Scope, array) { Domain = Binding.Built.Type("Type") });
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = domain });
        return (array, domain);
    }

    public static Method Method(MemberType owner, string name, bool isStatic, IMistType result, params IMistType[] parameters)
    {
        var method = new Method(name, result, parameters.Select((type, index) => new Parameter($"p{index}", type)).ToList(),
            DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope) { IsStatic = isStatic },
        };
        owner.MethodsList.Add(method);
        return method;
    }

    public TypeParameter MethodSlot(Method method, MistType? domain = null)
    {
        var slot = BindingFragments.Parameter(method, "N");
        slot.IsDependent = true;
        slot.Domain = domain ?? Int;
        slot.DeclaringMethod = method;
        return slot;
    }

    public void ResolveMethod(MemberType owner, string text)
    {
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseMethodDeclaration);
        var context = Binding.Builder;
        var resolver = context.Resolver;
        var parameters = new ParameterBuilder(resolver, context.Attributes, Binding.Diagnostics);
        new MethodBuilder(context, resolver, new DelegateResolver(context, parameters, resolver), new ConstraintResolver(context, resolver))
            .Resolve(declaration, owner);
    }

    public ConstructedType Close(IMistType definition, params IMistType[] arguments)
    {
        return Binding.Built.Interner.GetOrCreateConstructedType(definition, arguments);
    }

    public LiftedType Literal(long value)
    {
        return Binding.Built.Interner.LiftLiteral(Int, value);
    }

    public Block BindInStaticMember(MemberType owner, string text)
    {
        var scope = Binding.Scope.WithParent(new MethodScope(owner.Scope) { IsStatic = true });
        return Binding.BindStatements(text, scope);
    }
}