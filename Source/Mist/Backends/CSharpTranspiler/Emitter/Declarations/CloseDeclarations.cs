using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter.Declarations;

internal sealed partial class CloseDeclarations(
    Func<ClosedSignature, LoweredBody> lower,
    EmitterCensus? census = null,
    Action<ClosedSignature, BodyRefusals>? inspect = null, Func<ConcreteType, IEnumerable<(object Filler, object Slot)>>? overrides = null,
    ValueClosings? closings = null, IMistType? unit = null)
{
    private readonly ValueClosings values = closings ?? new();
    private readonly ReachOrder<IMistType> types = new(ClosingComparison.Storage);
    private readonly OrderedDictionary<IMistType, ClosedType> declarations = new(ClosingComparison.Copy);
    private readonly List<SignatureOnly> signatures = [];
    private readonly HashSet<MethodKey> methods = [];
    private readonly Queue<(ClosedSignature Signature, ClosingPath? Path)> pending = new();
    private readonly List<ClosedSignature> supplied = [];
    private readonly List<ClosedMember> members = [];

    public ClosedProgram From(Method? entry, IEnumerable<DeclaredType> roots)
    {
        var (start, refusal) = DiscoverAll(entry, roots);
        if(refusal is { } growth)
        {
            throw new UnsupportedConstructException(growth);
        }

        var byOwner = members.ToLookup(member => member.Signature.Key.Owner, ClosingComparison.Copy);
        var byType = signatures.ToLookup(item => item.Signature.Key.Owner, ClosingComparison.Copy);
        var closed = declarations.Values.Select(type => type with
        {
            Table = values.WithAssociations(type.Table),
            Members = [.. byOwner[type.Type]],
            Views = [.. Views(type)],
            Signatures = [.. byType[type.Type]],
        });
        return new ClosedProgram(start, [.. closed], [.. types.Items], [.. supplied]);
    }

    private (MethodKey? Start, Admission? Refusal) DiscoverAll(Method? entry, IEnumerable<DeclaredType> roots)
    {
        Admission? refusal = null;
        var start = entry is null ? null : MethodKey.Plain(entry);
        if(start is not null)
        {
            Reach(ref refusal, start, path: null);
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
                    Reach(ref refusal, root, path: null);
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

                Reach(ref refusal, root, path: null);
                census.Refuse(root.FullyQualifiedName, "", EmitterCensus.Origin(root), reason);
                continue;
            }

            if(type.TypeParametersList.Count != 0)
            {
                continue;
            }

            Reach(ref refusal, type, path: null);
            if(declarations.TryGetValue(type, out var declared))
            {
                ReachMembers(ref refusal, declared.Table, path: null);
            }
        }

        while(pending.TryDequeue(out var item))
        {
            var signature = item.Signature;
            var body = census is null ? lower(signature) : census.Lower(signature, lower, inspect);
            if(body is null)
            {
                continue;
            }

            members.Add(new ClosedMember(signature, body));
            foreach(var (type, site) in body.References.TypeUses)
            {
                Reach(ref refusal, type, item.Path, site);
            }

            foreach(var (called, site) in body.References.CallUses)
            {
                Reach(ref refusal, called, item.Path, site);
            }
        }

        return (start, refusal);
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

    private static bool Admit(ClosingPath? path, ref Admission? refusal)
    {
        if(path?.Refusal is not { } found)
        {
            return true;
        }

        // Finish independent paths in queue order so a short expansion cannot mask a later one.
        refusal = found;
        return false;
    }

    private void Reach(ref Admission? refusal, MethodKey key, ClosingPath? path, SyntaxNode? site = null)
    {
        if(!methods.Add(key))
        {
            return;
        }

        if(census is null)
        {
            Discover(ref refusal, key, path, site);
        }
        else
        {
            census.Reach(key);
            census.Attempt(key.Owner.FullyQualifiedName, EmitterCensus.MemberName(key), EmitterCensus.Origin(key.Owner),
                ref refusal, (ref Admission? result) => Discover(ref result, key, path, site));
        }
    }

    private void Discover(ref Admission? refusal, MethodKey key, ClosingPath? parentPath, SyntaxNode? site)
    {
        var path = ClosingPath.For(key, parentPath, site);
        if(!Admit(path, ref refusal))
        {
            return;
        }

        var method = key.Declaration;
        if(method.TypeParametersList.Count != key.Arguments.Length)
        {
            throw new UnsupportedConstructException($"open method {method.Name}");
        }

        Reach(ref refusal, key.Owner, path, site);
        var table = declarations.GetValueOrDefault(key.Owner)?.Table;
        var signature = key.Close(ProgramFacts.Writer(table, method), values);
        Reach(ref refusal, signature.Result, path, method.DeclarationNode is MethodDeclarationNode written ? written.ReturnType : site);
        var receiver = ProgramFacts.ExtensionReceiver(method);
        for(var i = 0; i < signature.Parameters.Length; i++)
        {
            var index = receiver is null ? i : i - 1;
            var node = index < 0 ? receiver?.DeclarationNode : method.ParametersList.ElementAtOrDefault(index)?.DeclarationNode?.Type;
            Reach(ref refusal, signature.Parameters[i], path, node ?? site);
        }

        if(method is MemberBody { Origin: MemberType } && TypeClasses.Declaration(key.Owner) is ConcreteType { IsTargetStored: true })
        {
            throw new UnsupportedConstructException($"release of elements in supplied storage {key.Owner.Name}");
        }

        if(signature.Supplied)
        {
            supplied.Add(signature);
            return;
        }

        ReachAttributes(ref refusal, method.DeclaredAttributesList, path);
        foreach(var parameter in method.ParametersList)
        {
            ReachAttributes(ref refusal, parameter.DeclaredAttributesList, path);
        }

        if(declarations.GetValueOrDefault(key.Owner) is { IsView: true } view && method is not MemberBody { Origin: Field or DefaultValueEntry })
        {
            ReachViewSlot(ref refusal, view, signature, path);
            return;
        }

        if(TypeClasses.Declaration(key.Owner) is AbstractType)
        {
            signatures.Add(new SignatureOnly(signature, null));
            if(!key.Arguments.IsEmpty)
            {
                foreach(var concrete in declarations.Values.ToArray())
                {
                    ReachImplementations(ref refusal, concrete.Table, key, path);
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
                Reach(ref refusal, sibling, path);
            }
        }

        if(method.IsDerivedClone)
        {
            foreach(var reached in declarations.Values.ToArray())
            {
                ReachClone(ref refusal, reached, path);
            }
        }
    }

    private void ReachClone(ref Admission? refusal, ClosedType type, ClosingPath? path)
    {
        if(type.Declaration is ClassType { DerivedClone: { } clone } && !type.IsView
            && CloneSlot.Overrides(type.Table, methods.Contains))
        {
            Reach(ref refusal, new MethodKey(clone, type.Type, []), path);
        }
    }

    private void Reach(ref Admission? refusal, IMistType type, ClosingPath? path, SyntaxNode? site = null)
    {
        if(!types.Add(type))
        {
            return;
        }

        if(census is null)
        {
            Discover(ref refusal, type, path, site);
        }
        else
        {
            census.Reach(type);
            census.Attempt(type.FullyQualifiedName, "", EmitterCensus.Origin(type),
                ref refusal, (ref Admission? result) => Discover(ref result, type, path, site));
        }
    }

    private void Discover(ref Admission? refusal, IMistType type, ClosingPath? parentPath, SyntaxNode? site)
    {
        var path = ClosingPath.For(type, parentPath, site);
        if(!Admit(path, ref refusal))
        {
            return;
        }

        var underlying = TypeClasses.Unaliased(type);
        if(!ReferenceEquals(underlying, type))
        {
            Reach(ref refusal, underlying, path, site);
            return;
        }

        if(TypeClasses.SequenceElement(type) is { } element)
        {
            Reach(ref refusal, element, path, site);
            return;
        }

        if(type is QualifiedType qualified)
        {
            Reach(ref refusal, qualified.ReferentType, path, site);
            return;
        }

        if(type is AnonymousType anonymous)
        {
            foreach(var field in anonymous.Fields)
            {
                Reach(ref refusal, field.Type, path, field.DeclarationNode ?? site);
            }

            return;
        }

        if(type is ITupleType tuple)
        {
            foreach(var part in tuple.ElementTypes)
            {
                Reach(ref refusal, part, path, site);
            }

            return;
        }

        if(type is FunctionType function)
        {
            Reach(ref refusal, function.ReturnType, path, site);
            foreach(var parameter in function.ParameterTypes)
            {
                Reach(ref refusal, parameter, path, site);
            }

            return;
        }

        if(TypeClasses.Awaited(type) is { } awaited)
        {
            Reach(ref refusal, awaited, path, site);
            return;
        }

        if(ResultTypes.Of(type) is { } result)
        {
            Reach(ref refusal, result.Success, path, site);
            Reach(ref refusal, result.Error, path, site);
            return;
        }

        if(type is UnionType union)
        {
            foreach(var part in union.Constituents)
            {
                Reach(ref refusal, part, path, site);
            }

            return;
        }

        if(TypeClasses.Declaration(type) is DeclaredType { Assembly.HasMistSource: true, DeclaringType: { } outer })
        {
            Reach(ref refusal, (type as ConstructedType)?.Enclosing ?? outer, path, site);
        }

        if(TypeClasses.Declaration(type) is EnumType { Assembly.HasMistSource: true } enumeration)
        {
            ReachEnum(ref refusal, type, enumeration, path);
            return;
        }

        if(type is ConstructedType { Definition: MemberType supplied } construction
            && (supplied.IsSupplied || !supplied.Assembly.HasMistSource || TypeClasses.NativeContract(type)))
        {
            if(construction.Enclosing is { } enclosing)
            {
                Reach(ref refusal, enclosing, path, site);
            }

            foreach(var argument in construction.TypeArguments)
            {
                Reach(ref refusal, argument, path, site);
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
            Reach(ref refusal, backing.Type, path);
            return;
        }

        foreach(var obstacle in CensusRoots.Obstacles(type, declaration))
        {
            if(census is null)
            {
                throw new UnsupportedConstructException($"{obstacle} on {type.Name}");
            }

            census.Refuse(type.FullyQualifiedName, "", EmitterCensus.Origin(type), obstacle);
        }

        if(census is not null && type is not ConstructedType && declaration.TypeParametersList.Count > 0)
        {
            return;
        }

        var table = Table(ref refusal, type, declaration, path);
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
            Reach(ref refusal, parent, path);
            closed = closed with { Overrides = (overrides?.Invoke(derived) ?? []).ToImmutableDictionary(fill => fill.Filler, fill => fill.Slot) };
        }

        declarations.Add(type, closed);
        ReachClone(ref refusal, closed, path);
        ReachAttributes(ref refusal, declaration.DeclaredAttributesList, path);
        foreach(var property in declaration.PropertiesList)
        {
            ReachAttributes(ref refusal, property.DeclaredAttributesList, path);
        }

        foreach(var indexer in declaration.IndexersList)
        {
            ReachAttributes(ref refusal, indexer.DeclaredAttributesList, path);
        }

        foreach(var view in Views(closed).ToArray())
        {
            foreach(var slot in signatures.Where(slot => ClosingComparison.Copy.Equals(slot.Signature.Key.Owner, view.Type)).ToArray())
            {
                Reach(ref refusal, slot.Signature.Key with { Owner = type }, path);
            }
        }

        if(table.Bindings.Any(binding => binding.Slot.Declaration.TypeParametersList.Count > 0))
        {
            foreach(var slot in signatures.Select(item => item.Signature.Key).Where(key => !key.Arguments.IsEmpty).ToArray())
            {
                ReachImplementations(ref refusal, table, slot, path);
            }
        }

        foreach(var binding in table.Bindings.Where(binding => TypeClasses.NativeContract(binding.Slot.Owner)))
        {
            if(binding.Slot.Declaration.TypeParametersList.Count > 0 || binding.Slot.Declaration is MemberBody { SetterFor: not null } or MemberBody { Origin: Indexer })
            {
                throw new UnsupportedConstructException($"supplied contract slot {binding.Slot.Declaration.Name}");
            }

            Reach(ref refusal, binding.Slot, path);
        }

        foreach(var contract in table.Contracts)
        {
            Reach(ref refusal, contract, path);
        }

        foreach(var field in table.Fields)
        {
            ReachAttributes(ref refusal, field.Declaration.DeclaredAttributesList, path);
            census?.Reach(type, field.Declaration);
            var node = field.Declaration.DeclarationNode;
            Reach(ref refusal, field.Type, path, node is FieldDeclarationNode written ? written.Type : node);
            if(!closed.IsView && field.Initializer is { } initializer)
            {
                Reach(ref refusal, initializer, path);
            }
        }

        if(table.Fields.Any(field => field.Slot is not null) && table.Fields.Any(field => field.Declaration.Modifiers.IsStatic))
        {
            foreach(var key in table.Methods.Where(key => key.Declaration is Constructor { Modifiers.IsStatic: true }))
            {
                Reach(ref refusal, key, path);
            }
        }

        if(declaration is AbstractType || table.Base is not null || !table.Contracts.IsEmpty
            || type is ClassType { Assembly.Kind: MistAssemblyKind.Reference })
        {
            ReachMembers(ref refusal, table, path);
        }
        else if(PackedStorage.IsPacked(type))
        {
            foreach(var key in table.Methods.Where(key => key.Declaration.Name is "Equals" or "GetHashCode"))
            {
                Reach(ref refusal, key, path);
            }
        }
    }

    private void ReachAttributes(ref Admission? refusal, List<DeclaredAttribute> attributes, ClosingPath? path)
    {
        foreach(var attribute in attributes)
        {
            Reach(ref refusal, attribute.AttributeType, path);
            if(declarations.TryGetValue(attribute.AttributeType, out var owner))
            {
                ReachMembers(ref refusal, owner.Table, path);
            }

            foreach(var value in attribute.PositionalArguments.Concat(attribute.NamedArguments.Select(pair => pair.Value)))
            {
                ReachAttributeArgument(ref refusal, value, path);
            }
        }
    }

    private void ReachAttributeArgument(ref Admission? refusal, Expression value, ClosingPath? path)
    {
        Reach(ref refusal, value.Type, path);
        if(value is TypeLiteralExpression literal)
        {
            Reach(ref refusal, literal.ReferencedType, path);
        }
        else if(value is ArrayLiteralExpression array)
        {
            Reach(ref refusal, array.ElementType, path);
            foreach(var item in array.Elements)
            {
                ReachAttributeArgument(ref refusal, item, path);
            }
        }
    }

    private void ReachEnum(ref Admission? refusal, IMistType owner, EnumType type, ClosingPath? path)
    {
        if(owner is not ConstructedType && (TypeClasses.Enclosing(type) || type.TypeParametersList.Count != 0))
        {
            throw new UnsupportedConstructException($"nested or generic enum {type.Name}");
        }

        var definition = EnumFacts.Definition(type, owner);
        var table = new MemberTable(owner, null, [], [], [], []);
        declarations.Add(owner, new ClosedType(owner, type, table, [], []) { Enumeration = definition });
        ReachAttributes(ref refusal, type.DeclaredAttributesList, path);
        Reach(ref refusal, definition.Payload, path);
        foreach(var variant in definition.Variants)
        {
            if(variant.Number is null && !type.IsFlags)
            {
                Reach(ref refusal, MemberBody.Initializer(variant.Member, type) with { Owner = owner }, path);
            }
        }
    }

    private void ReachImplementations(ref Admission? refusal, MemberTable table, MethodKey slot, ClosingPath? path)
    {
        foreach(var binding in table.Bindings.Where(binding => binding.Slot == (slot with { Arguments = [] })))
        {
            Reach(ref refusal, binding.Target with { Arguments = slot.Arguments }, path);
        }
    }

    private void ReachMembers(ref Admission? refusal, MemberTable table, ClosingPath? path)
    {
        foreach(var key in table.Methods)
        {
            Reach(ref refusal, key, path);
        }
    }

    private MemberTable Table(ref Admission? refusal, IMistType type, MemberType declaration, ClosingPath? path)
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
            Reach(ref refusal, ancestor, path);
            parent = TypeClasses.Declaration(ancestor) switch
            {
                StructType { IsIntrinsic: true } intrinsic => MemberTable.Intrinsic(ancestor, intrinsic, census, unit),
                _ when declarations.TryGetValue(ancestor, out var closed) => closed.Table,
                ClassType { IsSupplied: true } => new MemberTable(ancestor, null, [], [], [], []),
                _ => throw new UnsupportedConstructException($"base {ancestor.Name}"),
            };
        }

        return MemberTable.Create(type, concrete, parent, InheritedMembers.Answers(type, parent, census, unit), census, values, unit);
    }
}