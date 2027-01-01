using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal static class NewtypeFragments
{
    public static ConcreteType Clone(BindingFragments f, string declaration, params string[] dependencies)
    {
        var context = f.Builder;
        var unit = new CompilationUnit { SourcePath = "fragment.mist" };
        var assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        assembly.CompilationUnits.Add(unit);
        var placeholders = dependencies.Prepend(declaration).Select(text => Placeholder(f, text, assembly)).ToList();
        unit.Types.AddRange(placeholders);
        var sources = NewtypeSourceDeclarations.ForDiscovery(context);
        var replacements = new Dictionary<Newtype, DeclaredType?>();
        var clones = new List<ConcreteType>();
        foreach(var placeholder in placeholders)
        {
            var clone = Assert.IsAssignableFrom<ConcreteType>(NewtypeCloner.Clone(placeholder, f.Built.Model, sources, replacements));
            Assert.Same(clone, f.Built.Model.TypesByFQN[placeholder.FullyQualifiedName]);
            Assert.Same(clone, unit.Types[clones.Count]);
            Assert.Same(assembly, clone.Assembly);
            clones.Add(clone);
        }

        NewtypeCloner.BindSources(clones, context);
        var bindAttributes = NewtypeCloner.BuildSignatures(clones, new ConcreteTypeBuilder(context, context.Resolver), context);
        bindAttributes();
        var bases = clones.SelectMany(clone => clone.BaseAbstractTypes);
        MemberBinder.BindInOrder([.. bases, .. clones], clones, context);
        Assert.Empty(f.Diagnostics.Admitted);
        return clones[0];
    }

    private static Newtype Placeholder(BindingFragments f, string text, MistAssembly assembly)
    {
        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseNewtypeDeclaration);
        var name = syntax.Name.Lexeme;
        if(syntax.TypeParams is { } parameters)
        {
            name = ScopeResolver.BuildArityName(name, parameters.TypeParameters.Length + 1);
        }

        var placeholder = new Newtype(name, "Probe", f.Types, null, syntax) { Assembly = assembly };
        if(syntax.TypeParams is { } list)
        {
            foreach(var parameter in list.TypeParameters.Prepend(list.TypeParameter))
            {
                var slot = Assert.IsType<RegularTypeParameterTypeParameterNode>(parameter);
                placeholder.TypeParametersList.Add(new TypeParameter(slot.Name.Lexeme, placeholder.TypeParametersList.Count, placeholder.Scope, placeholder)
                {
                    Domain = f.Built.Type("Type"),
                });
            }
        }

        f.Register(placeholder);
        return placeholder;
    }

    public static LocalDeclarationStatement BindLocal(BindingFragments f, string statement)
    {
        var syntax = ParsedSyntax.Statement(statement);
        var local = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));
        Assert.Empty(f.Diagnostics.Admitted);
        return local;
    }

    public static T Copy<T>(T clone, ConcreteType root, IMistType source, TypeInterner interner, bool derived = false)
        where T : ConcreteType
    {
        clone.CloneSource = root;
        clone.CloneSourceType = source;
        var openClone = clone.TypeParametersList.Count == 0
            ? (IMistType)clone
            : interner.GetOrCreateConstructedType(clone, clone.TypeParametersList);
        clone.CastOperatorsList.Add(MakeCopy(openClone, source, clone, isImplicit: !derived, derived));
        clone.CastOperatorsList.Add(MakeCopy(source, openClone, clone, isImplicit: false, derived));
        return clone;
    }

    private static CastOperator MakeCopy(IMistType from, IMistType to, ConcreteType clone, bool isImplicit, bool derived)
    {
        return new CastOperator(to, new Parameter("value", from), isImplicit, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = clone,
            CopiesClone = true,
            CopiesDerivedClone = derived,
        };
    }
}