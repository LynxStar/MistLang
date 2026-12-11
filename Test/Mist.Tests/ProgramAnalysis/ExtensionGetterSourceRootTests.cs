using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExtensionGetterSourceRootTests
{
    [Fact]
    public void EachExtensionGetterHasItsOwnBodyAndPropertyInTheAssemblyThatDeclaresIt()
    {
        var built = new HandBuiltModel();
        var self = built.Model.AddSelfAssembly("App", isLibrary: true);
        var library = built.Model.AddReferenceAssembly("Lib", "/lib/mist.toml", isLibrary: true);
        var standard = built.Model.AddStandardAssembly();
        var receiver = new ClassType("Widget", "Standard", new Scope(null), null, null) { Assembly = standard };
        var declaration = new CompilationUnit { SourcePath = "Widget.mist" };
        declaration.Types.Add(receiver);
        standard.CompilationUnits.Add(declaration);

        var expected = new List<(object Body, Property Member, MistAssembly Assembly)>();
        foreach(var assembly in new[] { self, library, standard })
        {
            var unit = new CompilationUnit { SourcePath = $"{assembly.Name}/Extensions.mist" };
            var value = new LocalVariable("value", receiver) { IsReceiver = true };
            var extension = new ExtensionBlock(value.Name, assembly.Name, new ExtensionScope(null), null)
            {
                ResolvedReceiverType = receiver,
                Receiver = value,
            };
            var expression = new LocalReferenceExpression(HandBuiltModel.Node(), value);
            var body = HandBuiltModel.Block(new ReturnStatement(new LocalReferenceExpression(HandBuiltModel.Node(), value), receiver));
            var computed = new Property("Computed", receiver, default)
            {
                DeclaringBlock = extension,
                Getter = new PropertyAccessor { ExpressionBody = expression },
            };
            var returned = new Property("Returned", receiver, default)
            {
                DeclaringBlock = extension,
                Getter = new PropertyAccessor { Body = body },
            };
            extension.PropertiesList.AddRange([computed, returned]);
            unit.Extensions.Add(extension);
            assembly.CompilationUnits.Add(unit);

            expected.Add((expression, computed, assembly));
            expected.Add((body, returned, assembly));
        }

        var roots = SourceBodies.Of(built.Model).ToList();

        foreach(var (body, member, assembly) in expected)
        {
            var root = Assert.Single(roots, root => ReferenceEquals(root.Root, body));
            Assert.Same(member, root.Member);
            Assert.Same(assembly, root.Assembly);
            Assert.Null(root.Owner);
        }

        Assert.Equal(expected.Count, roots.Count);
    }
}