using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PropertySubpatternDependentValueTests
{
    private static readonly ClassType Int32 = new("Int32", "Standard", new Scope(null), null, null);

    [Fact]
    public void ADependentParameterReadsAsItsDomainWithAnAliasExpanded()
    {
        var alias = new TypeAlias("ZeroOrPositiveInt", "Standard", new Scope(null), null, new TypeAliasDeclarationNode());
        var expanded = new ClassType("Expanded", "Probe", new Scope(null), null, null);

        Assert.Same(Int32, PropertySubpatterns.DependentValue(new TypeResult(Parameter(Int32)), TypeReading.Instance, new Expansion(null)));
        Assert.Same(expanded, PropertySubpatterns.DependentValue(new TypeResult(Parameter(alias)), TypeReading.Instance, new Expansion(alias, expanded)));
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("pack")]
    [InlineData("property")]
    public void AnythingElseIsNotADependentValue(string found)
    {
        LookupResult result = found switch
        {
            "ordinary" => new TypeResult(Parameter(Int32, dependent: false)),
            "pack" => new TypeResult(Parameter(Int32, pack: true)),
            _ => new PropertyResult(new Property("Length", Int32, new MemberModifiers()), Int32, []),
        };

        Assert.Null(PropertySubpatterns.DependentValue(result, TypeReading.Instance, new Expansion(null)));
    }

    private static TypeParameter Parameter(MistType domain, bool dependent = true, bool pack = false)
    {
        var owner = new ClassType("Array<>", "Standard", new Scope(null), null, null);
        return new TypeParameter("Length", 0, owner.Scope, owner)
        {
            IsDependent = dependent,
            Domain = domain,
            PackKind = pack ? TypePackKind.Unbracketed : TypePackKind.None,
        };
    }

    private sealed class Expansion(TypeAlias? expected, IMistType? expanded = null) : IPropertySubpatternSteps
    {
        public IMistType Expand(ITypeAlias alias)
        {
            Assert.Same(expected, alias);
            return expanded!;
        }

        public SubpatternStorage Storage(int index, IMistType receiver)
        {
            throw new InvalidOperationException();
        }

        public TypeResult ThroughReceiver(TypeResult slot, IMistType receiver)
        {
            throw new InvalidOperationException();
        }

        public bool AnswersMembers(IMistType receiver)
        {
            throw new InvalidOperationException();
        }

        public bool IsMethodGroup(LookupResult found)
        {
            throw new InvalidOperationException();
        }

        public bool IsEnumMember(LookupResult found)
        {
            throw new InvalidOperationException();
        }

        public void Refuse(int index, IMistType receiver, SubpatternRefusal refusal)
        {
            throw new InvalidOperationException();
        }

        public bool? BindMember(int index, LookupResult found, IMistType stored, bool isMemberFailed, bool isFailed)
        {
            throw new InvalidOperationException();
        }

        public void Declare(IMistType receiver, bool isFailed)
        {
            throw new InvalidOperationException();
        }
    }
}