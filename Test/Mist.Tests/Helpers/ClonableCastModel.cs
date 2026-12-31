using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.Helpers;

internal sealed class ClonableCastModel
{
    public ClonableCastModel(string family, string? closing = null, BindingFragments? fragments = null, string? declaration = null,
        BodyTypeTypeDeclarationNode? sourceDeclaration = null)
    {
        Built = fragments?.Built ?? new HandBuiltModel();
        var parentScope = fragments?.Types;
        var sourceName = family switch
        {
            "Jaguar" => "Tiger",
            "IntCell" or "Celled" => "Cell<>",
            "Chain" => "Link",
            "Twig" => "Branch<>",
            "Step" => "Rung",
            "Actor" => "Entity",
            "Margay" => "Ocelot",
            "Puma" => "Lion",
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
        Source = new ClassType(sourceName, "Probe", parentScope, null, sourceDeclaration);
        var cloneName = family is "Celled" or "Twig" ? family + "<>" : family;
        var syntax = declaration is null ? null : ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseNewtypeDeclaration);
        var placeholder = syntax is null ? null : new Newtype(cloneName, "Probe", parentScope, null, syntax);
        var cloneScope = new CloneScope(parentScope, Source, placeholder?.Scope ?? parentScope ?? Source.Scope);
        Clone = new ClassType(cloneName, "Probe", cloneScope, null, sourceDeclaration)
        {
            CloneSource = Source,
        };
        if(sourceName.EndsWith("<>", StringComparison.Ordinal))
        {
            if(sourceDeclaration is null)
            {
                Source.TypeParametersList.Add(new TypeParameter("T", 0, Source.Scope, Source));
            }
            else
            {
                TypeParameterPopulator.Populate(Source, Source.Scope, Source, sourceDeclaration.TypeBody.TypeParams, fragments!.Diagnostics);
            }

            if(placeholder is null && family != "IntCell")
            {
                Clone.TypeParametersList.Add(new TypeParameter(family == "Celled" ? "C" : "T", 0, Clone.Scope, Clone));
            }
        }

        if(placeholder is not null)
        {
            TypeParameterPopulator.Populate(placeholder, placeholder.Scope, placeholder, syntax!.TypeParams, fragments!.Diagnostics);
            Clone.TypeParametersList.AddRange(placeholder.TypeParametersList);
            Clone.NewtypeDeclaration = syntax;
        }

        SourceType = closing is null ? Source : Close(Source, closing);
        CloneType = closing is null || Clone.TypeParametersList.Count == 0 ? Clone : Close(Clone, closing);
        cloneScope.Clone = Clone;
        fragments?.Register(Source);
        fragments?.Register(Clone);
        if(placeholder is null)
        {
            Clone.CloneSourceType = Source.TypeParametersList.Count == 0 ? Source
                : family == "IntCell" ? Close(Source, "Int32") : Built.Interner.GetOrCreateConstructedType(Source, Clone.TypeParametersList);
            cloneScope.BindRoot(Clone.CloneSourceType);
        }
        else
        {
            NewtypeCloner.BindSources([Clone], fragments!.Builder);
            Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        }

        if(family == "Step")
        {
            Source.Modifiers = Source.Modifiers with { IsReadonly = true };
            Clone.Modifiers = Clone.Modifiers with { IsReadonly = true };
        }

        if(family == "Jaguar")
        {
            Source.BaseType = HandBuiltModel.Class("Cat");
            Clone.BaseType = Source.BaseType;
        }

        if(family == "Margay")
        {
            Source.BaseType = HandBuiltModel.Class("Feline");
            Clone.BaseType = Source.BaseType;
        }
    }

    public HandBuiltModel Built { get; }

    public ClassType Source { get; }

    public ClassType Clone { get; }

    public IMistType SourceType { get; }

    public IMistType CloneType { get; }

    public IMistType Close(MemberType type, string argument)
    {
        return Built.Interner.GetOrCreateConstructedType(type, [Built.Type(argument)]);
    }

    public CastExpression Cast(bool toSource, bool select = true, IMistType? operandType = null, IMistType? target = null, Expression? operand = null)
    {
        var parameter = toSource ? CloneType : SourceType;
        var result = toSource ? SourceType : CloneType;
        var method = new Method("Clone", result, [], DeclarationFragments.Public) { DeclaringType = toSource ? Source : Clone };
        var op = new CastOperator(result, new Parameter("value", parameter), false, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = Clone,
            ClonesThrough = method,
        };

        if(select)
        {
            Clone.CastOperatorsList.Add(op);
        }

        return new CastExpression(HandBuiltModel.Node(40), operand ?? Local(operandType ?? parameter, offset: 40), target ?? result,
            select ? [new ConversionFunction(op, parameter, result)] : [], target ?? result);
    }

    public Constructor AddOperandConstructor(bool toSource)
    {
        var owner = toSource ? Clone : Source;
        var slot = owner.TypeParametersList.SingleOrDefault();
        var ownType = slot is null ? (IMistType)owner : Built.Interner.GetOrCreateConstructedType(owner, [slot]);
        var parameters = owner.Name switch
        {
            "Cell<>" => new List<Parameter> { new("content", slot!) },
            "Chain" or "Twig<>" =>
            [
                new("item", slot ?? (IMistType)Built.Type("Int32")),
                new("next", Built.Interner.GetOrCreateUnionType([ownType, Built.Type("Void")])),
            ],
            "Actor" => [],
            _ => throw new InvalidOperationException($"No cast operand constructs {owner.Name}."),
        };
        var constructor = new Constructor(owner.Name, ownType, parameters, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
        };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    public NewExpression ConstructOperand(bool toSource)
    {
        var type = toSource ? CloneType : SourceType;
        var constructor = AddOperandConstructor(toSource);
        var node = HandBuiltModel.Node(40);
        if(Clone.Name == "Actor")
        {
            return new NewExpression(node, type, [], constructor, [], []);
        }

        if(Clone.Name == "Celled<>")
        {
            var word = Built.Type("String");
            return new NewExpression(node, type, [new LiteralExpression(node, "s", word)], constructor, [], [word]);
        }

        var integer = Built.Type("Int32");
        var optional = Built.Interner.GetOrCreateUnionType([type, Built.Type("Void")]);
        return new NewExpression(node, type,
            [new LiteralExpression(node, 1, integer), new VoidLiteralExpression(node, VoidReading.Absence, optional)],
            constructor, [], [integer, optional]);
    }
}