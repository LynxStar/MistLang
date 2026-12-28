# Abstract expression-bodied property returning a lambda

`mist run spikes/architecture/programs/NestedLambda --quiet` exits 1 with
empty stdout. Before MIST-4726, it reported MIST0127 at both the property
arrow (1:20) and the lambda arrow (1:26). With the parser correction, it
reports MIST0127 once at the property arrow (1:20).
