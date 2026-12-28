# Abstract field with an empty-parameter lambda

`mist run spikes/architecture/programs/LambdaField --quiet` exits 1 with
empty stdout. Before MIST-4726, it reported MIST0127 at the lambda arrow
(1:25). With the parser correction, it reports MIST0335 at the field
declaration (1:14) and MIST0108 at the executable manifest, which has no
entry point. The [library probe](../AbstractFieldEmptyLambda/Program.mist)
isolates MIST0335.
