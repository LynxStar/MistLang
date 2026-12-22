using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StatedMethodPackForwardingTests
{
    [Fact]
    public void AStatedMiddleSpreadKeepsOnlyAbsorbingOverloadsAndForwardsTheOpenPack()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var boolean = f.Built.Type("Boolean");
        var domain = new ConstructedType(f.Built.Type("Array<,>"),
            [f.Built.Type("Type"), f.Built.Interner.GetOrCreateUnknownValue(integer)]);
        var callerPack = new TypeParameter("Ts", 0, f.Types, null)
        {
            PackKind = TypePackKind.Unbracketed,
            Domain = domain,
            IsDependent = true,
        };
        f.Register(callerPack);

        var declaring = HandBuiltModel.Class("Surface<>");
        var result = new TypeParameter("TResult", 0, declaring.Scope, declaring);
        declaring.TypeParametersList.Add(result);
        var reachedThrough = new ConstructedType(declaring, [boolean]);
        var owner = HandBuiltModel.Class("Owner", reachedThrough);
        var receiver = f.Local("owner", owner);

        Method candidate(int packIndex, params IMistType[] parameters)
        {
            var method = BindingFragments.Member(declaring, "Forward", result, parameters);
            for(var index = 0; index < 3; index++)
            {
                var slot = BindingFragments.Parameter(method, $"T{index}");
                if(index == packIndex)
                {
                    slot.PackKind = TypePackKind.Unbracketed;
                    slot.Domain = domain;
                    slot.IsDependent = true;
                }
            }

            return method;
        }

        var first = candidate(1, integer);
        var fixedSlots = candidate(-1, text);
        var misplacedPack = candidate(0, boolean);
        var second = candidate(1, integer, text);
        var plain = BindingFragments.Member(declaring, "Forward", result);
        var suffix = BindingFragments.At<GenericMethodGroupSuffixPostfixSuffixNode>();
        suffix.Name = BindingFragments.Token("Forward");
        var spread = BindingFragments.At<SpreadSingleTypeRefSingleTypeRefNode>();
        spread.Name = BindingFragments.Name("Ts");
        suffix.TypeArgs = new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = BindingFragments.TypeName("Int32") },
            TypeArguments =
            [
                new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = spread } },
                new TypeReferenceTypeArgumentTypeArgumentNode { Type = BindingFragments.TypeName("String") },
            ],
        };
        var group = new MethodGroupExpression(suffix, receiver, "Forward", [first, fixedSlots, misplacedPack, second, plain], null)
        {
            Paths = declaring.MethodsList.ToDictionary(method => method, _ => (IReadOnlyList<ConstructedType>)[reachedThrough]),
        };

        var bound = Assert.IsType<MethodGroupExpression>(
            StatedMethodArguments.Bind(group, suffix.TypeArgs, "Forward", suffix, f.Binding, f.Builder));

        Assert.Equal(2, bound.Candidates.Count);
        Assert.Contains(first, bound.Candidates);
        Assert.Contains(second, bound.Candidates);
        var stated = bound.StatedArgumentsFor(first);
        Assert.NotNull(stated);
        Assert.Collection(stated,
            leading => Assert.Same(integer, leading),
            middle =>
            {
                var lifted = Assert.IsType<LiftedType>(middle);
                Assert.Same(domain, lifted.Type);
                var pack = Assert.IsType<TypePackValue>(lifted.Value);
                Assert.Same(callerPack, Assert.IsType<SpreadType>(Assert.Single(pack.Elements)).Operand);
            },
            trailing => Assert.Same(text, trailing));
        Assert.Equal(stated, bound.StatedArgumentsFor(second));
        Assert.Same(receiver, bound.Receiver);
        Assert.NotNull(bound.Paths);
        Assert.Same(reachedThrough, Assert.Single(bound.Paths[first]));
        Assert.Same(reachedThrough, Assert.Single(bound.Paths[second]));
        Assert.Empty(f.Diagnostics.Admitted);
    }
}