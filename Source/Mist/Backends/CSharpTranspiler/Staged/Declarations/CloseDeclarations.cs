using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Declarations;

internal sealed partial class CloseDeclarations(
    Func<ClosedSignature, LoweredBody> lower,
    StagedCensus? census = null,
    Action<ClosedSignature, BodyRefusals>? inspect = null, Func<ConcreteType, IEnumerable<(object Filler, object Slot)>>? overrides = null,
    ValueClosings? closings = null, IMistType? unit = null)
{
    private readonly ValueClosings values = closings ?? new();
    private readonly ReachOrder<IMistType> types = new(Defaultability.ClosingComparer);
    private readonly OrderedDictionary<IMistType, ClosedType> declarations = new(Defaultability.ClosingComparer);
    private readonly List<SignatureOnly> signatures = [];
    private readonly HashSet<MethodKey> methods = [];
    private readonly Queue<(ClosedSignature Signature, ClosingPath? Path)> pending = new();
    private ClosingPath? path;
    private readonly List<ClosedSignature> supplied = [];
    private readonly List<ClosedMember> members = [];

    public ClosedProgram From(Method? entry, IEnumerable<DeclaredType> roots)
    {
        var start = entry is null ? null : MethodKey.Plain(entry);
        if(start is not null)
        {
            Reach(start);
        }

        foreach(var root in roots.SelectMany(WithNested))
        {
            if(root is TypeAlias { AliasedType: not null })
            {
                continue;
            }

            if(root is EnumType enumeration)
            {
                if(enumeration.TypeParametersList.Count == 0)
                {
                    Reach(root);
                }

                continue;
            }

            if(root is not MemberType type)
            {
                var reason = $"declaration {root.GetType().Name} {root.Name}";
                if(census is null)
                {
                    throw new UnsupportedConstructException(reason);
                }

                Reach(root);
                census.Refuse(root.FullyQualifiedName, "", StagedCensus.Origin(root), reason);
                continue;
            }

            if(type.TypeParametersList.Count != 0)
            {
                continue;
            }

            Reach(type);
            if(declarations.TryGetValue(type, out var declared))
            {
                ReachMembers(declared.Table);
            }
        }

        while(pending.TryDequeue(out var item))
        {
            var signature = item.Signature;
            path = item.Path;
            var body = census is null ? lower(signature) : census.Lower(signature, lower, inspect);
            if(body is null)
            {
                continue;
            }

            members.Add(new ClosedMember(signature, body));
            foreach(var type in body.References.Types)
            {
                Reach(type);
            }

            foreach(var called in body.References.Calls)
            {
                Reach(called);
            }
        }

        var byOwner = members.ToLookup(member => member.Signature.Key.Owner, Defaultability.ClosingComparer);
        var byType = signatures.ToLookup(item => item.Signature.Key.Owner, Defaultability.ClosingComparer);
        var closed = declarations.Values.Select(type => type with
        {
            Table = values.WithAssociations(type.Table),
            Members = [.. byOwner[type.Type]],
            Views = [.. Views(type)],
            Signatures = [.. byType[type.Type]],
        });
        return new ClosedProgram(start, [.. closed], [.. types.Items], [.. supplied]);
    }

    private static IEnumerable<DeclaredType> WithNested(DeclaredType root)
    {
        yield return root;
        if(root is MemberType { TypeParametersList.Count: 0 })
        {
            foreach(var nested in root.NestedTypes.OfType<DeclaredType>().SelectMany(WithNested))
            {
                yield return nested;
            }
        }
    }

    private void Reach(MethodKey key)
    {
        if(!methods.Add(key))
        {
            return;
        }

        if(census is null)
        {
            ReachMember(key);
        }
        else
        {
            census.Reach(key);
            census.Attempt(key.Owner.FullyQualifiedName, StagedCensus.MemberName(key), StagedCensus.Origin(key.Owner), () => ReachMember(key));
        }
    }

    private void ReachMember(MethodKey key)
    {
        var parent = path;
        path = ClosingPath.For(key, path);
        try
        {
            Discover(key);
        }
        finally
        {
            path = parent;
        }
    }

    private void Discover(MethodKey key)
    {
        var method = key.Declaration;
        if(method.TypeParametersList.Count != key.Arguments.Length)
        {
            throw new UnsupportedConstructException($"open method {method.Name}");
        }

        Reach(key.Owner);
        var table = declarations.GetValueOrDefault(key.Owner)?.Table;
        var signature = key.Close(ProgramFacts.Writer(table, method), values);
        Reach(signature.Result);
        foreach(var parameter in signature.Parameters)
        {
            Reach(parameter);
        }

        if(method is MemberBody { Origin: MemberType } && TypeClasses.Declaration(key.Owner) is ConcreteType { IsTargetStored: true })
        {
            throw new UnsupportedConstructException($"release of elements in supplied storage {key.Owner.Name}");
        }

        if(method.IsSupplied || method.DeclaringType?.Assembly.Kind == MistAssemblyKind.Ambient || TypeClasses.NativeContract(key.Owner))
        {
            supplied.Add(signature);
            return;
        }

        ReachAttributes(method.DeclaredAttributesList);
        foreach(var parameter in method.ParametersList)
        {
            ReachAttributes(parameter.DeclaredAttributesList);
        }

        if(declarations.GetValueOrDefault(key.Owner) is { IsView: true } view && method is not MemberBody { Origin: Field or DefaultValueEntry })
        {
            ReachViewSlot(view, signature);
            return;
        }

        if(TypeClasses.Declaration(key.Owner) is AbstractType)
        {
            signatures.Add(new SignatureOnly(signature, null));
            if(!key.Arguments.IsEmpty)
            {
                foreach(var concrete in declarations.Values.ToArray())
                {
                    ReachImplementations(concrete.Table, key);
                }
            }

            return;
        }

        if(table is null && TypeClasses.IsPrimitive(key.Owner) && key.Owner is MemberType primitive)
        {
            var host = new MemberTable(primitive, null, [], [], [], []);
            declarations.Add(primitive, new ClosedType(primitive, primitive, host, [], []) { Companion = true });
        }

        if(method is MemberBody { Automatic: true })
        {
            signatures.Add(new SignatureOnly(signature, null));
        }
        else
        {
            pending.Enqueue((signature, path));
        }

        if(method is MemberBody accessor && (accessor.SetterFor ?? accessor.Origin) is Property or Indexer && table is not null)
        {
            foreach(var sibling in table.Methods.Where(candidate => candidate.Declaration is MemberBody other
                && (!accessor.Automatic || !other.Automatic) && (other.SetterFor ?? other.Origin) == (accessor.SetterFor ?? accessor.Origin)))
            {
                Reach(sibling);
            }
        }

        if(method.IsDerivedClone)
        {
            foreach(var reached in declarations.Values.ToArray())
            {
                ReachClone(reached);
            }
        }
    }

    private void ReachClone(ClosedType type)
    {
        if(type.Declaration is ClassType { DerivedClone: { } clone } && !type.IsView
            && CloneSlot.Overrides(type.Table, methods.Contains))
        {
            Reach(new MethodKey(clone, type.Type, []));
        }
    }

    private void Reach(IMistType type)
    {
        if(!types.Add(type))
        {
            return;
        }

        if(census is null)
        {
            ReachType(type);
        }
        else
        {
            census.Reach(type);
            census.Attempt(type.FullyQualifiedName, "", StagedCensus.Origin(type), () => ReachType(type));
        }
    }

    private void ReachType(IMistType type)
    {
        var parent = path;
        path = ClosingPath.For(type, path);
        try
        {
            Discover(type);
        }
        finally
        {
            path = parent;
        }
    }

    private void Discover(IMistType type)
    {
        var underlying = TypeClasses.Unaliased(type);
        if(!ReferenceEquals(underlying, type))
        {
            Reach(underlying);
            return;
        }

        if(TypeClasses.SequenceElement(type) is { } element)
        {
            Reach(element);
            return;
        }

        if(type is QualifiedType qualified)
        {
            Reach(qualified.ReferentType);
            return;
        }

        if(type is AnonymousType anonymous)
        {
            foreach(var field in anonymous.Fields)
            {
                Reach(field.Type);
            }

            return;
        }

        if(type is ITupleType tuple)
        {
            foreach(var part in tuple.ElementTypes)
            {
                Reach(part);
            }

            return;
        }

        if(type is FunctionType function)
        {
            Reach(function.ReturnType);
            foreach(var parameter in function.ParameterTypes)
            {
                Reach(parameter);
            }

            return;
        }

        if(TypeClasses.Awaited(type) is { } awaited)
        {
            Reach(awaited);
            return;
        }

        if(ResultTypes.Of(type) is { } result)
        {
            Reach(result.Success);
            Reach(result.Error);
            return;
        }

        if(type is UnionType union)
        {
            foreach(var part in union.Constituents)
            {
                Reach(part);
            }

            return;
        }

        if(TypeClasses.Declaration(type) is DeclaredType { Assembly.HasMistSource: true, DeclaringType: { } outer })
        {
            Reach((type as ConstructedType)?.Enclosing ?? outer);
        }

        if(TypeClasses.Declaration(type) is EnumType { Assembly.HasMistSource: true } enumeration)
        {
            ReachEnum(type, enumeration);
            return;
        }

        if(type is ConstructedType { Definition: MemberType supplied } construction
            && (supplied.IsSupplied || !supplied.Assembly.HasMistSource || TypeClasses.NativeContract(type)))
        {
            if(construction.Enclosing is { } enclosing)
            {
                Reach(enclosing);
            }

            foreach(var argument in construction.TypeArguments)
            {
                Reach(argument);
            }
        }

        if(TypeClasses.NativeContract(type) || ProgramModel.OptionalUnion.IsVoid(type) || TypeClasses.Declaration(type) is not MemberType declaration
            || (declaration.IsSupplied && ProgramFacts.Backing(type) is null) || !declaration.Assembly.HasMistSource)
        {
            return;
        }

        if(ProgramFacts.Backing(type) is { } backing)
        {
            var conversions = declaration.CastOperatorsList.Where(op => op.CopiesClone).Select(op => new MethodKey(op, type, []));
            var wrapper = new MemberTable(type, null, [new ClosedField(backing, backing.Type, null)], [.. conversions], [], []);
            declarations.Add(type, new ClosedType(type, declaration, wrapper, [], []));
            census?.Reach(type, backing);
            Reach(backing.Type);
            return;
        }

        foreach(var obstacle in CensusRoots.Obstacles(type, declaration))
        {
            if(census is null)
            {
                throw new UnsupportedConstructException($"{obstacle} on {type.Name}");
            }

            census.Refuse(type.FullyQualifiedName, "", StagedCensus.Origin(type), obstacle);
        }

        if(census is not null && type is not ConstructedType && declaration.TypeParametersList.Count > 0)
        {
            return;
        }

        var table = Table(type, declaration);
        var closed = new ClosedType(type, declaration, table, [], []);
        if(TypeClasses.IsView(type))
        {
            if(table.Base is not null || !table.Contracts.IsEmpty)
            {
                throw new UnsupportedConstructException("generic view with inherited members");
            }

            closed = closed with { IsView = true };
        }

        if(declaration is ClassType { BaseType: { } parent } derived && TypeClasses.Declaration(parent).Assembly.Kind == MistAssemblyKind.Ambient)
        {
            Reach(parent);
            closed = closed with { Overrides = (overrides?.Invoke(derived) ?? []).ToImmutableDictionary(fill => fill.Filler, fill => fill.Slot) };
        }

        declarations.Add(type, closed);
        ReachClone(closed);
        ReachAttributes(declaration.DeclaredAttributesList);
        foreach(var property in declaration.PropertiesList)
        {
            ReachAttributes(property.DeclaredAttributesList);
        }

        foreach(var indexer in declaration.IndexersList)
        {
            ReachAttributes(indexer.DeclaredAttributesList);
        }

        foreach(var view in Views(closed).ToArray())
        {
            foreach(var slot in signatures.Where(slot => Defaultability.ClosingComparer.Equals(slot.Signature.Key.Owner, view.Type)).ToArray())
            {
                Reach(slot.Signature.Key with { Owner = type });
            }
        }

        if(table.Bindings.Any(binding => binding.Slot.Declaration.TypeParametersList.Count > 0))
        {
            foreach(var slot in signatures.Select(item => item.Signature.Key).Where(key => !key.Arguments.IsEmpty).ToArray())
            {
                ReachImplementations(table, slot);
            }
        }

        foreach(var binding in table.Bindings.Where(binding => TypeClasses.NativeContract(binding.Slot.Owner)))
        {
            if(binding.Slot.Declaration.TypeParametersList.Count > 0 || binding.Slot.Declaration is MemberBody { SetterFor: not null } or MemberBody { Origin: Indexer })
            {
                throw new UnsupportedConstructException($"supplied contract slot {binding.Slot.Declaration.Name}");
            }

            Reach(binding.Slot);
        }

        foreach(var contract in table.Contracts)
        {
            Reach(contract);
        }

        foreach(var field in table.Fields)
        {
            ReachAttributes(field.Declaration.DeclaredAttributesList);
            census?.Reach(type, field.Declaration);
            Reach(field.Type);
            if(!closed.IsView && field.Initializer is { } initializer)
            {
                Reach(initializer);
            }
        }

        if(table.Fields.Any(field => field.Slot is not null) && table.Fields.Any(field => field.Declaration.Modifiers.IsStatic))
        {
            foreach(var key in table.Methods.Where(key => key.Declaration is Constructor { Modifiers.IsStatic: true }))
            {
                Reach(key);
            }
        }

        if(declaration is AbstractType || table.Base is not null || !table.Contracts.IsEmpty
            || type is ClassType { Assembly.Kind: MistAssemblyKind.Reference })
        {
            ReachMembers(table);
        }
        else if(PackedStorage.IsPacked(type))
        {
            foreach(var key in table.Methods.Where(key => key.Declaration.Name is "Equals" or "GetHashCode"))
            {
                Reach(key);
            }
        }
    }

    private void ReachAttributes(List<DeclaredAttribute> attributes)
    {
        void argument(Expression value)
        {
            Reach(value.Type);
            if(value is TypeLiteralExpression literal)
            {
                Reach(literal.ReferencedType);
            }
            else if(value is ArrayLiteralExpression array)
            {
                Reach(array.ElementType);
                foreach(var item in array.Elements)
                {
                    argument(item);
                }
            }
        }

        foreach(var attribute in attributes)
        {
            Reach(attribute.AttributeType);
            if(declarations.TryGetValue(attribute.AttributeType, out var owner))
            {
                ReachMembers(owner.Table);
            }

            foreach(var value in attribute.PositionalArguments.Concat(attribute.NamedArguments.Select(pair => pair.Value)))
            {
                argument(value);
            }
        }
    }

    private void ReachEnum(IMistType owner, EnumType type)
    {
        if(owner is not ConstructedType && (TypeClasses.Enclosing(type) || type.TypeParametersList.Count != 0))
        {
            throw new UnsupportedConstructException($"nested or generic enum {type.Name}");
        }

        var definition = EnumFacts.Definition(type, owner);
        var table = new MemberTable(owner, null, [], [], [], []);
        declarations.Add(owner, new ClosedType(owner, type, table, [], []) { Enumeration = definition });
        ReachAttributes(type.DeclaredAttributesList);
        Reach(definition.Payload);
        foreach(var variant in definition.Variants)
        {
            if(variant.Number is null && !type.IsFlags)
            {
                Reach(MemberBody.Initializer(variant.Member, type) with { Owner = owner });
            }
        }
    }

    private void ReachImplementations(MemberTable table, MethodKey slot)
    {
        foreach(var binding in table.Bindings.Where(binding => binding.Slot == (slot with { Arguments = [] })))
        {
            Reach(binding.Target with { Arguments = slot.Arguments });
        }
    }

    private void ReachMembers(MemberTable table)
    {
        foreach(var key in table.Methods)
        {
            Reach(key);
        }
    }

    private MemberTable Table(IMistType type, MemberType declaration)
    {
        if(declaration is AbstractType contract)
        {
            var slots = CensusRoots.Slots(type, contract, census, unit).Where(key => !key.NeedsAssociatedType);
            return new MemberTable(type, null, [], [.. slots], [.. InheritedMembers.ContractsOf(type, census)], []);
        }

        if(declaration is not ConcreteType concrete)
        {
            throw new UnsupportedConstructException($"declaration {type.Name}");
        }

        MemberTable? parent = null;
        if(concrete.BaseType is { } baseType && TypeClasses.Declaration(baseType).Assembly.Kind != MistAssemblyKind.Ambient)
        {
            var ancestor = values.Canonical(TypeSubstitution.ForReceiver(type as ConstructedType).Apply(baseType, interner: null));
            Reach(ancestor);
            parent = declarations.GetValueOrDefault(ancestor)?.Table
                ?? (TypeClasses.Declaration(ancestor) is ClassType { IsSupplied: true }
                    ? new MemberTable(ancestor, null, [], [], [], [])
                    : throw new UnsupportedConstructException($"base {ancestor.Name}"));
        }

        return MemberTable.Create(type, concrete, parent, InheritedMembers.Answers(type, parent, census, unit), census, values, unit);
    }
}