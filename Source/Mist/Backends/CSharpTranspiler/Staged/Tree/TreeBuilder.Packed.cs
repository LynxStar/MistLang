using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private CsDeclaration Pack(CsDeclaration declaration, TypeLayout layout)
    {
        var members = layout.Regions.SelectMany(region => region.Components).ToDictionary(component => component.Name);
        var fields = declaration.Fields.Where(field => field.Static || !members.ContainsKey(field.Name)).ToList();
        var methods = declaration.Methods.ToList();
        var initial = declaration.Fields.Where(field => members.ContainsKey(field.Name) && field.Initial is not null)
            .Select(field => new CsAssign(new CsMember(new CsThis(), field.Property?.Storage ?? field.Name), field.Initial!)).ToArray();
        for(var i = 0; i < methods.Count && initial.Length != 0; i++)
        {
            var method = methods[i];
            if(method.Signature is { Result: null, Static: false } && method.Initializer is null)
            {
                methods[i] = method with { Body = new CsBlock([.. initial, .. method.Body.Statements]) };
            }
        }

        int? size = null;
        foreach(var (i, region) in layout.Regions.Index())
        {
            var prefix = $"__packed{i}_";
            while(declaration.Fields.Any(field => field.Name.StartsWith(prefix, StringComparison.Ordinal)))
            {
                prefix += "_";
            }

            string name(int offset)
            {
                return prefix + offset;
            }

            var bytes = new SortedSet<int>();
            CsMember cell(int offset)
            {
                _ = bytes.Add(offset);
                return new CsMember(new CsThis(), name(offset));
            }

            foreach(var component in region.Components)
            {
                var field = declaration.Fields.First(field => field.Name == component.Name);
                if(field.Property is { Storage: { } backing })
                {
                    field = field with { Name = backing, Access = Accessibility.Internal };
                }

                methods.Add(Component(declaration.Type, field, component, cell));
            }

            if(region.Whole)
            {
                size = region.Size;
                methods.AddRange(PackedEquality(declaration.Type, region));
                if(region.Numeric)
                {
                    methods.AddRange(PackedNumbers(declaration.Type, region, name));
                }
            }
            else
            {
                bytes.UnionWith(Enumerable.Range(0, region.Size));
            }

            fields.AddRange(bytes.Select(offset => new CsField(Accessibility.Private, false, false, ByteType, name(offset), null)
            {
                Offset = region.Whole ? offset : null,
            }));
        }

        return declaration with { ExplicitSize = size, Fields = [.. fields], Methods = [.. methods] };
    }

    private CsMethod Component(CsNamed owner, CsField field, PackedComponent component, Func<int, CsMember> cell)
    {
        var result = new CsLocal("result", component.Type, false);
        var value = new CsLocal("value", component.Type, false);
        var reads = new List<CsStatement> { new CsDeclarationStatement(result, new CsDefault(component.Type)) };
        var writes = new List<CsStatement>();
        var pieces = new Dictionary<CsExpression, CsVariable>();
        var assemble = new Stack<CsStatement>();
        foreach(var leaf in component.Leaves)
        {
            var target = new CsVariable(result);
            foreach(var step in leaf.Path)
            {
                var member = new CsMember(target, step.Name);
                if(!pieces.TryGetValue(member, out var part))
                {
                    var local = new CsLocal("part", step.Type, false);
                    reads.Add(new CsDeclarationStatement(local, new CsDefault(step.Type)));
                    part = new CsVariable(local);
                    pieces.Add(member, part);
                    assemble.Push(step.Wrapper is { } wrapper ? new CsAssign(target, new CsNew(wrapper, [part])) : new CsAssign(member, part));
                }

                target = part;
            }

            var input = PathOf(new CsVariable(value), leaf);
            if(representation.Layouts.GetValueOrDefault(leaf.Source)?.Flags is { } flags)
            {
                var parts = new List<CsExpression>();
                foreach(var offset in flags.Offsets)
                {
                    var start = leaf.Offset + 8 * offset;
                    var width = Math.Min(8, leaf.Width - 8 * offset);
                    parts.Add(new CsCast(ByteType, ReadBits(cell, start, width)));
                    writes.AddRange(WriteBits(cell, start, width, new CsMember(input, $"__b{offset}")));
                }

                reads.Add(new CsAssign(target, new CsNew(leaf.Type, [.. parts])));
            }
            else
            {
                reads.Add(new CsAssign(target, Decode(leaf, ReadBits(cell, leaf.Offset, leaf.Width))));
                writes.AddRange(WriteBits(cell, leaf.Offset, leaf.Width, Encode(leaf, input)));
            }
        }

        reads.AddRange(assemble);
        reads.Add(new CsReturn(new CsVariable(result)));
        return new CsMethod(field.Access, new CsSignature(owner, field.Name, component.Type, false, []) { Attributes = field.Attributes }, [], null, new CsBlock([.. reads]), Getter: true)
        {
            Setter = new CsBlock([.. writes]),
        };
    }

    private static CsExpression PathOf(CsExpression value, PackedLeaf leaf)
    {
        return leaf.Path.Aggregate(value, (holder, step) => new CsMember(holder, step.Name));
    }

    private CsStatement Write(Store store)
    {
        var path = new Stack<string>();
        for(var place = store.Target as MemberPlace; place is not null; place = place.Holder as MemberPlace)
        {
            var name = place.Field?.Name ?? place.Property?.Name;
            if(name is null)
            {
                break;
            }

            if(path.Count > 0 && representation.Layouts.TryGetValue(place.Holder.Type, out var owner)
                && owner.Regions.Any(region => region.Components.Any(component => component.Name == name)))
            {
                var copy = new CsLocal("component", representation.Types[place.Type], false);
                var source = Value(place);
                var value = new CsVariable(copy);
                var part = path.Aggregate<string, CsExpression>(value, (holder, field) => new CsMember(holder, field));
                return new CsBlock([new CsDeclarationStatement(copy, source), new CsAssign(part, Value(store.Value)), new CsAssign(source, value)]);
            }

            path.Push(name);
        }

        var initializes = store.Target is MemberPlace member && representation.Layouts.TryGetValue(TypeClasses.Unaliased(member.Holder.Type), out var target)
            && (member.Property is not null ? target.Readonly : member is { Transfer: true, Field: { } field }
                && !representation.Transfers.ContainsKey(field) && (target.Readonly || field.Modifiers.IsReadonly));
        return new CsAssign(Initialize(Value(store.Target), initializes), Value(store.Value));
    }

    private static IEnumerable<CsMethod> PackedEquality(CsNamed owner, PackedRegionLayout region)
    {
        var other = new CsLocal("other", ObjectType, false);
        var right = new CsCast(owner, new CsVariable(other));
        CsExpression test = new CsIs(new CsVariable(other), owner);
        var hash = new CsLocal("hash", new CsNamed("System", "HashCode"), false);
        var hashing = new List<CsStatement> { new CsDeclarationStatement(hash, new CsDefault(hash.Type)) };
        foreach(var component in region.Components)
        {
            foreach(var leaf in component.Leaves)
            {
                var a = PathOf(new CsMember(new CsThis(), component.Name), leaf);
                var b = PathOf(new CsMember(right, component.Name), leaf);
                var equal = leaf.Kind is "float" or "double" ? (CsExpression)new CsBinary(CsBinaryKind.Equal, a, b) : Equal(a, b);
                test = new CsBinary(CsBinaryKind.AndAlso, test, equal);
                hashing.Add(new CsEvaluate(new CsCall(new CsMember(new CsVariable(hash), "Add"), [a])));
            }
        }

        hashing.Add(new CsReturn(new CsCall(new CsMember(new CsVariable(hash), "ToHashCode"), [])));
        yield return new CsMethod(Accessibility.Public, new CsSignature(owner, "Equals", BooleanType, false, [ObjectType]),
            [other], null, new CsBlock([new CsReturn(test)]), Override: true);
        yield return new CsMethod(Accessibility.Public, new CsSignature(owner, "GetHashCode", IntegerType, false, []),
            [], null, new CsBlock([.. hashing]), Override: true);
    }
}