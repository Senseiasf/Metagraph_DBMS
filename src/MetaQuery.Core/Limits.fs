namespace MetaQuery.Core

type Limits =
    {
        MaxQueryChars: int
        MaxAstDepth: int
        MaxSourceRows: int
        MaxDescendantDepth: int
        NavigationBatchSize: int
        MaxRows: int
        ExecutionTimeoutSeconds: int
        MaxRequestBodyBytes: int
        MaxParameters: int
    }

[<RequireQualifiedAccess>]
module Limits =
    let defaults =
        {
            MaxQueryChars = 20_000
            MaxAstDepth = 64
            MaxSourceRows = 10_000
            MaxDescendantDepth = 32
            NavigationBatchSize = 200
            MaxRows = 1_000
            ExecutionTimeoutSeconds = 10
            MaxRequestBodyBytes = 65_536
            MaxParameters = 32
        }

    /// Returns the names of all limits that are zero or negative.
    let validate (limits: Limits) =
        let invalid =
            [
                nameof limits.MaxQueryChars, limits.MaxQueryChars
                nameof limits.MaxAstDepth, limits.MaxAstDepth
                nameof limits.MaxSourceRows, limits.MaxSourceRows
                nameof limits.MaxDescendantDepth, limits.MaxDescendantDepth
                nameof limits.NavigationBatchSize, limits.NavigationBatchSize
                nameof limits.MaxRows, limits.MaxRows
                nameof limits.ExecutionTimeoutSeconds, limits.ExecutionTimeoutSeconds
                nameof limits.MaxRequestBodyBytes, limits.MaxRequestBodyBytes
                nameof limits.MaxParameters, limits.MaxParameters
            ]
            |> List.filter (fun (_, value) -> value <= 0)
            |> List.map fst

        match invalid with
        | [] -> Ok limits
        | names -> Error names
