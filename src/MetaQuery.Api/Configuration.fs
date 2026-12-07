namespace MetaQuery.Api

open System
open System.IO
open MetaQuery.Core
open Microsoft.Extensions.Configuration

type StorageOptions =
    {
        Provider: string
        FixturePath: string
    }

type ApiOptions =
    {
        Storage: StorageOptions
        Limits: Limits
        ExamplesPath: string
    }

[<RequireQualifiedAccess>]
module Configuration =
    let private resolvePath (contentRoot: string) (configuredPath: string) =
        if Path.IsPathRooted(configuredPath) then
            configuredPath
        else
            let fromContentRoot = Path.GetFullPath(configuredPath, contentRoot)

            if File.Exists(fromContentRoot) || Directory.Exists(fromContentRoot) then
                fromContentRoot
            else
                let rec searchUp (current: string | null) =
                    match current with
                    | null -> None
                    | dir ->
                        let candidate = Path.GetFullPath(configuredPath, dir)

                        if File.Exists(candidate) || Directory.Exists(candidate) then
                            Some candidate
                        else
                            match Directory.GetParent(dir) with
                            | null -> None
                            | parent -> searchUp parent.FullName

                searchUp contentRoot
                |> Option.orElseWith (fun () -> searchUp AppContext.BaseDirectory)
                |> Option.defaultValue fromContentRoot

    let private readInt (section: IConfigurationSection) (name: string) (fallback: int) =
        let raw = section[name]

        if String.IsNullOrWhiteSpace(raw) then
            fallback
        else
            match Int32.TryParse(raw) with
            | true, value -> value
            | false, _ ->
                raise (InvalidOperationException($"Invalid integer configuration for MetaQuery:Limits:{name}."))

    let load (configuration: IConfiguration) (contentRoot: string) : ApiOptions =
        let storageSection = configuration.GetSection("MetaQuery:Storage")
        let limitsSection = configuration.GetSection("MetaQuery:Limits")

        let provider =
            match storageSection["Provider"] with
            | null -> "InMemory"
            | value when String.IsNullOrWhiteSpace(value) -> "InMemory"
            | value -> value.Trim()

        if not (String.Equals(provider, "InMemory", StringComparison.OrdinalIgnoreCase)) then
            raise (InvalidOperationException($"Unsupported MetaQuery:Storage:Provider '{provider}'."))

        let rawFixturePath =
            match storageSection["FixturePath"] with
            | null -> "examples/graph.fixture.json"
            | value when String.IsNullOrWhiteSpace(value) -> "examples/graph.fixture.json"
            | value -> value.Trim()

        let rawExamplesPath =
            match configuration["MetaQuery:ExamplesPath"] with
            | null -> "examples/queries"
            | value when String.IsNullOrWhiteSpace(value) -> "examples/queries"
            | value -> value.Trim()

        let defaults = Limits.defaults

        let limits =
            {
                MaxQueryChars = readInt limitsSection "MaxQueryChars" defaults.MaxQueryChars
                MaxAstDepth = readInt limitsSection "MaxAstDepth" defaults.MaxAstDepth
                MaxSourceRows = readInt limitsSection "MaxSourceRows" defaults.MaxSourceRows
                MaxDescendantDepth = readInt limitsSection "MaxDescendantDepth" defaults.MaxDescendantDepth
                NavigationBatchSize = readInt limitsSection "NavigationBatchSize" defaults.NavigationBatchSize
                MaxRows = readInt limitsSection "MaxRows" defaults.MaxRows
                ExecutionTimeoutSeconds =
                    readInt limitsSection "ExecutionTimeoutSeconds" defaults.ExecutionTimeoutSeconds
                MaxRequestBodyBytes = readInt limitsSection "MaxRequestBodyBytes" defaults.MaxRequestBodyBytes
                MaxParameters = readInt limitsSection "MaxParameters" defaults.MaxParameters
            }

        match Limits.validate limits with
        | Error invalid ->
            let names = String.Join(", ", invalid)
            raise (InvalidOperationException($"Invalid MetaQuery:Limits values (must be > 0): {names}."))
        | Ok validLimits ->
            {
                Storage =
                    {
                        Provider = "InMemory"
                        FixturePath = resolvePath contentRoot rawFixturePath
                    }
                Limits = validLimits
                ExamplesPath = resolvePath contentRoot rawExamplesPath
            }
