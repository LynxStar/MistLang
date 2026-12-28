using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private static IEnumerable<CsMethod> PackedEquality(CsNamed owner, PackedRegionLayout region, PackedValueLayout layout)
    {
        var other = new CsLocal("other", owner, false);
        var right = new CsVariable(other);
        CsExpression? test = null;
        var hash = new CsLocal("hash", new CsNamed("System", "HashCode"), false);
        var hashing = new List<CsStatement> { new CsDeclarationStatement(hash, new CsDefault(hash.Type)) };
        foreach(var component in region.Components)
        {
            foreach(var leaf in component.Leaves)
            {
                var a = PathOf(new CsMember(new CsThis(), component.Name), leaf);
                var b = PathOf(new CsMember(right, component.Name), leaf);
                var equal = leaf.Kind is "float" or "double" ? (CsExpression)new CsBinary(CsBinaryKind.Equal, a, b) : Equal(a, b);
                test = test is null ? equal : new CsBinary(CsBinaryKind.AndAlso, test, equal);
                hashing.Add(new CsEvaluate(new CsCall(new CsMember(new CsVariable(hash), "Add"), [a])));
            }
        }

        if(layout.Typed is { } typed)
        {
            if(layout.ObjectEquality is null)
            {
                test = new CsCall(new CsMember(new CsThis(), "Equals"), [new CsCast(ObjectType, right)]);
            }

            yield return new CsMethod(Accessibility.Public, typed, [other], null, new CsBlock([new CsReturn(test ?? new CsLiteral(true, BooleanType))]),
                Implements: layout.Explicit ? layout.Contract : null);
        }

        if(layout.ObjectEquality is { } equality)
        {
            var boxed = new CsLocal("other", ObjectType, false);
            var input = new CsVariable(boxed);
            CsExpression receiver = layout.Typed is null || layout.Explicit ? new CsCast(layout.Contract, new CsThis()) : new CsThis();
            var call = new CsCall(new CsMember(receiver, "Equals"), [new CsCast(owner, input)]);
            var check = new CsBinary(CsBinaryKind.AndAlso, new CsIs(input, owner), call);
            yield return new CsMethod(Accessibility.Public, equality, [boxed], null, new CsBlock([new CsReturn(check)]), Override: true);
        }

        if(layout.Hash is { } code)
        {
            hashing.Add(new CsReturn(new CsCall(new CsMember(new CsVariable(hash), "ToHashCode"), [])));
            yield return new CsMethod(Accessibility.Public, code, [], null, new CsBlock([.. hashing]), Override: true);
        }
    }
}