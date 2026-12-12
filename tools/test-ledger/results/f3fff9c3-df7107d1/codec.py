#!/usr/bin/env python3
"""Losslessly dictionary-encode repeated JSON containers; all array order and scalar values survive."""
import json

SCHEMA='metadata-lossless-graph-v1'

def pack(value):
    nodes=[]
    lookup={}
    def encode(item):
        if isinstance(item,dict):
            node=['d',[[key,encode(val)] for key,val in sorted(item.items())]]
        elif isinstance(item,list):
            node=['l',[encode(val) for val in item]]
        else:
            return item
        key=json.dumps(node,sort_keys=True,separators=(',',':'))
        if key not in lookup:
            lookup[key]=len(nodes)
            nodes.append(node)
        return ['r',lookup[key]]
    root=encode(value)
    return dict(schema=SCHEMA,nodes=nodes,root=root)

def unpack(value):
    if not isinstance(value,dict) or value.get('schema')!=SCHEMA:
        return value
    nodes=value['nodes']
    cache={}
    def decode(item):
        if not isinstance(item,list):
            return item
        assert len(item)==2 and item[0]=='r'
        index=item[1]
        assert 0<=index<len(nodes)
        if index not in cache:
            kind,children=nodes[index]
            cache[index]={key:decode(val) for key,val in children} if kind=='d' else [decode(val) for val in children]
        return cache[index]
    return decode(value['root'])
