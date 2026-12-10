namespace MetaQuery.Execution

open MetaQuery.Core

[<RequireQualifiedAccess>]
type Binding =
    | Element of Element
    | Scalar of PropertyValue

type Environment = private Environment of Map<VariableName, Binding>

[<RequireQualifiedAccess>]
module Environment =
    let empty = Environment Map.empty

    let bind name value (Environment bindings) =
        Environment(Map.add name value bindings)

    let tryFind name (Environment bindings) = Map.tryFind name bindings
