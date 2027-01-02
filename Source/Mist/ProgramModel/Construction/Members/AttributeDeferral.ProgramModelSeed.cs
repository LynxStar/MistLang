using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal interface IAttributeTarget : IAttributeNames
{
    void Add(AttributeNode node, IMistType? verified);
}

internal sealed class PendingAttribute
{
    private readonly AttributeNode node;

    private readonly IMistType? verified;

    private readonly IAttributeTarget target;

    public PendingAttribute(AttributeNode node, IMistType? verified, IAttributeTarget target)
    {
        this.node = node;
        this.verified = verified;
        this.target = target;
    }

    public void Resolve()
    {
        target.Add(node, verified);
    }
}

internal sealed class AttributeBatch
{
    private readonly List<PendingAttribute> pending = [];

    public AttributeBatch? Enclosing { get; }

    public AttributeBatch(AttributeBatch? enclosing)
    {
        Enclosing = enclosing;
    }

    public void Add(PendingAttribute attribute)
    {
        pending.Add(attribute);
    }

    public void Resolve()
    {
        foreach(var attribute in pending)
        {
            attribute.Resolve();
        }
    }
}

internal sealed class AttributeDeferral
{
    private AttributeBatch? current;

    public AttributeBatch Open()
    {
        var batch = new AttributeBatch(current);
        current = batch;
        return batch;
    }

    public void Close(AttributeBatch batch)
    {
        current = batch.Enclosing;
    }

    public void Take(ImmutableArray<AttributeListNode> lists, IAttributeTarget target, ITypeReading reading)
    {
        if(lists.IsDefaultOrEmpty)
        {
            return;
        }

        foreach(var list in lists)
        {
            Place(list.Attribute, target, reading);
            foreach(var attribute in list.Attributes)
            {
                Place(attribute, target, reading);
            }
        }
    }

    // A verified binding survives a later declaration completing a competing base chain.
    private void Place(AttributeNode node, IAttributeTarget target, ITypeReading reading)
    {
        if(current is AttributeBatch batch)
        {
            batch.Add(new PendingAttribute(node, AttributeLookup.Find(node, false, target, reading), target));
        }
        else
        {
            target.Add(node, null);
        }
    }
}