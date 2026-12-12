using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

/// <summary>
/// The hand-built shape the explicit-closing-implementations tests share: an abstract <c>IG</c> of one type
/// parameter with the slot <c>T Pick()</c>, and a class <c>C</c> that lists its closings at int and at string.
/// </summary>
internal sealed class QualifiedFixture
{
    public QualifiedFixture(bool withDefault = false)
    {
        Integer = Fragment.Built.Type("Int32");
        Text = Fragment.Built.Type("String");
        Contract = Fragment.Abstract("IG");
        var parameter = new TypeParameter("T", 0, Contract.Scope, Contract);
        Contract.TypeParametersList.Add(parameter);
        Slot = DeclarationFragments.Method(Contract, "Pick", parameter);

        if(withDefault)
        {
            _ = Contract.MethodsList.Remove(Slot);
            Slot = new Method("Pick", parameter, [], DeclarationFragments.Public)
            {
                DeclarationNode = HandBuiltModel.Node(20),
                DeclaringType = Contract,
                Scope = new MethodScope(Contract.Scope),
                Body = DeclarationFragments.Returning(HandBuiltModel.Literal(parameter)),
            };
            Contract.MethodsList.Add(Slot);
        }

        OfInt = Interner.GetOrCreateConstructedType(Contract, [Integer]);
        OfText = Interner.GetOrCreateConstructedType(Contract, [Text]);
        Concrete = Fragment.Class("C");
        Concrete.BaseAbstractTypes.Add(OfInt);
        Concrete.BaseAbstractTypes.Add(OfText);
    }

    public DeclarationFragments Fragment { get; } = new();

    public TypeInterner Interner => Fragment.Built.Interner;

    public ClassType Integer { get; }

    public ClassType Text { get; }

    public AbstractType Contract { get; }

    public Method Slot { get; }

    public MistType OfInt { get; }

    public MistType OfText { get; }

    public ClassType Concrete { get; }

    public static Method Default(AbstractType owner, string name, IMistType returns)
    {
        var method = new Method(name, returns, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(25),
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(returns)),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    public static Method Qualified(MemberType owner, IMistType closing, string name, IMistType returns, int offset = 30)
    {
        var method = new Method(name, returns, [], new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclarationNode = HandBuiltModel.Node(offset),
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            ImplementedClosing = closing,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    public static Property QualifiedProperty(MemberType owner, IMistType closing, string name, IMistType type, bool setter = false)
    {
        var property = new Property(name, type, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclarationNode = HandBuiltModel.Node(30),
            DeclaringType = owner,
            Getter = new PropertyAccessor(),
            Setter = setter ? new PropertyAccessor() : null,
            ImplementedClosing = closing,
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    public TypeSubstitution SubstitutionAt(ConcreteType conformer, IMistType closing)
    {
        return ConformanceAnalyzer.ReachedTypes(conformer.BaseAbstractTypes, Interner, conformer)
            .Single(reached => ReferenceEquals(reached.Type, closing)).Substitution;
    }
}