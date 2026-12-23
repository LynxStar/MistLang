using System.Reflection;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.InteropFixtures;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AmbientLookupOrderTests
{
    private static readonly Assembly Fixtures = typeof(IGreeter).Assembly;

    private static readonly MemberParts[] Parts = [.. Enum.GetValues<MemberParts>().Where(part => part is not (MemberParts.None or MemberParts.All))];

    [Theory]
    [InlineData("types in reverse")]
    [InlineData("parts in reverse")]
    [InlineData("extensions first")]
    [InlineData("types shuffled")]
    public void WhatATypeProjectsTo_DoesNotDependOnTheLookupsBeforeIt(string order)
    {
        var upFront = Projected(new HashSet<Assembly> { Fixtures });
        var context = Projected(upFront: null);
        var types = context.Shells.Values.OfType<MemberType>().ToArray();

        switch(order)
        {
            case "types in reverse":
                Array.ForEach([.. types.Reverse()], type => type.Settle(MemberParts.All));
                break;

            case "parts in reverse":
                Array.ForEach([.. Parts.Reverse()], part => Array.ForEach(types, type => type.Settle(part)));
                break;

            case "extensions first":
                Assert.NotEmpty(context.Model.Namespaces.Values.SelectMany(ns => ns.Extensions));
                break;

            default:
                new Random(3537).Shuffle(types);
                Array.ForEach(types, type => type.Settle(MemberParts.All));
                break;
        }

        Assert.Equal(Description(upFront), Description(context));
    }

    [Fact]
    public void ReadingOneType_LeavesEveryOtherUnread()
    {
        var context = Projected(upFront: null);
        var greeter = context.Type(typeof(IGreeter));

        Assert.All(context.Shells.Values.OfType<MemberType>(), type => Assert.True(type.OwesDeclarations));
        Assert.NotEmpty(greeter.MethodsList);
        Assert.Same(greeter, Assert.Single(context.Shells.Values.OfType<MemberType>(), type => !type.OwesDeclarations));
    }

    [Fact]
    public void AnInterfacesRestatedSetters_AreThereForTheFirstLookupOfIt()
    {
        var dial = (AbstractType)Projected(upFront: null).Type(typeof(ITunedDial));

        Assert.NotEmpty(dial.NativeSetterOverridesList);
    }

    [Fact]
    public void ANamespacesProjectedBlocks_ComeBeforeOneWrittenWithoutReadingThem()
    {
        var context = Projected(upFront: null);
        var ns = context.Model.Namespaces.Values.First(each => Projected(new HashSet<Assembly> { Fixtures }).Model.Namespaces[each.FullyQualifiedName].Extensions.Count > 0);
        var written = new ExtensionBlock("self", ns.FullyQualifiedName, new ProgramModel.Model.Scopes.Scope(null), null);

        Assert.Empty(ns.RegisteredExtensions);
        ns.Extensions[new ClassType("Written", "", null, null, null)] = [written];

        Assert.Same(written, ns.RegisteredExtensions.Last());
        Assert.NotSame(written, ns.RegisteredExtensions.First());
    }

    private static ConstraintProjectionTestContext Projected(IReadOnlySet<Assembly>? upFront)
    {
        var context = new ConstraintProjectionTestContext(Fixtures.GetExportedTypes());
        context.Aliases["System.String"] = new ClassType("String", "Standard", null, null, null);
        context.Aliases["System.Boolean"] = new StructType("Boolean", "Standard", null, null, null);
        context.Shells["System.IDisposable"] = TypeProjector.CreateShell(typeof(IDisposable), "System");
        context.ClrTypes["System.IDisposable"] = typeof(IDisposable);
        context.Project(upFront);
        ExtensionProjector.ProjectExtensions(context.ClrTypes, context.Resolver, context.Model, upFront);
        return context;
    }

    private static List<string> Description(ConstraintProjectionTestContext context)
    {
        return
        [
            .. context.Shells.Values.OfType<MemberType>().SelectMany(Description),
            .. context.Model.Namespaces.Values.SelectMany(ns => ns.Extensions.Values).SelectMany(blocks => blocks)
                .SelectMany(block => block.MethodsList.Select(method => $"{block.NamespaceName}: {block.ResolvedReceiverType?.FullyQualifiedName}.{Signature(method)}")),
        ];
    }

    private static IEnumerable<string> Description(MemberType type)
    {
        IEnumerable<string> members =
        [
            .. type.EnumerateDelegates().Select(Signature),
            .. type.CastOperatorsList.Select(Signature),
            .. type.PropertiesList.Select(property => $"{property.Name}: {property.Type.FullyQualifiedName}"),
            .. type.IndexersList.Select(indexer => $"[{Spelled(indexer.ParametersList)}]: {indexer.Type.FullyQualifiedName}"),
            .. type.AttributesList.Select(attribute => attribute.AttributeType.FullyQualifiedName),
            .. type.WithheldMembers.Select(frame => $"withheld {frame.Member.Spelling} for {frame.Reason}"),
            .. type.UnprojectedMemberNames.Select(name => $"names {name}"),
            .. type is AbstractType restating ? restating.NativeSlotOverridesList.Select(slot => $"restates {Signature(slot.Slot)}, abstract {slot.IsAbstract}") : [],
            .. type is AbstractType setting ? setting.NativeSetterOverridesList.Select(each => $"resets {each.Closing.FullyQualifiedName}.{each.Slot.Name}, abstract {each.IsAbstract}") : [],
            .. type is ConcreteType concrete ? Description(concrete) : [],
        ];

        return members.Select(member => $"{type.FullyQualifiedName}: {member}");
    }

    private static IEnumerable<string> Description(ConcreteType type)
    {
        return
        [
            $"drops {type.HasDrop}, disposing {type.IsDisposableDrop}, requires {type.HasRequiredMembers}",
            $"stores {type.ImportedStorage?.IsComplete}",
            .. type.FieldsList.Select(field => $"{field.Name}: {field.Type.FullyQualifiedName}"),
            .. (type.ImportedStorage?.Fields ?? []).Select(field => $"holds {field.Name}: {field.Type.FullyQualifiedName}, visible {field.Field is not null}"),
        ];
    }

    private static string Signature(Method method)
    {
        return $"{method.Name}({Spelled(method.ParametersList)}): {method.ReturnType.FullyQualifiedName}";
    }

    private static string Spelled(IEnumerable<Parameter> parameters)
    {
        return string.Join(", ", parameters.Select(parameter => $"{(parameter.IsFlattened ? "params " : "")}{parameter.Type.FullyQualifiedName}"));
    }
}