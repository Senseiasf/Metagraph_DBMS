namespace MetaQuery.Api

open System
open System.IO
open MetaQuery.Core
open Microsoft.Extensions.Configuration

/// Storage the API reads the graph from. Invalid combinations are rejected at startup,
/// so a resolved provider always carries everything it needs.
type StorageProvider =
    | InMemory of fixturePath: string
    | Metagraph of baseUrl: Uri * requestTimeout: TimeSpan * revision: uint64 option

type ApiOptions =
    {
        Storage: StorageProvider
        Limits: Limits
        ExamplesPath: string
    }

[<RequireQualifiedAccess>]
module Configuration =
    /// Three attempts of three seconds fit into the default `ExecutionTimeoutSeconds` of 10,
    /// so an unresponsive Metagraph surfaces as `MQ501` rather than as the engine's `MQ405`.
    let private defaultRequestTimeout = TimeSpan.FromSeconds(3.0)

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

    let private isNamed (provider: string) (name: string) =
        String.Equals(provider, name, StringComparison.OrdinalIgnoreCase)

    let parseAddress (setting: string) (rawValue: string) =
        let parsed =
            match Uri.TryCreate(rawValue, UriKind.Absolute) with
            | true, candidate -> Option.ofObj candidate
            | _ -> None

        match parsed with
        | Some address -> Some address
        | None -> raise (InvalidOperationException $"Invalid {setting} '{rawValue}': an absolute address is expected.")

    let private readMetagraph (section: IConfigurationSection) =
        let rawBaseUrl =
            match section["BaseUrl"] with
            | null -> ""
            | value -> value.Trim()

        let baseUrl =
            if String.IsNullOrWhiteSpace(rawBaseUrl) then
                raise (
                    InvalidOperationException
                        "MetaQuery:Storage:BaseUrl is required when MetaQuery:Storage:Provider is 'Metagraph'."
                )
            else
                match parseAddress "MetaQuery:Storage:BaseUrl" rawBaseUrl with
                | Some address when address.Scheme = Uri.UriSchemeHttp || address.Scheme = Uri.UriSchemeHttps -> address
                | _ ->
                    raise (
                        InvalidOperationException
                            $"Invalid MetaQuery:Storage:BaseUrl '{rawBaseUrl}': an absolute http or https address is expected."
                    )

        let requestTimeout =
            match section["RequestTimeoutSeconds"] with
            | null -> defaultRequestTimeout
            | value when String.IsNullOrWhiteSpace(value) -> defaultRequestTimeout
            | value ->
                match Int32.TryParse(value) with
                | true, seconds when seconds > 0 -> TimeSpan.FromSeconds(float seconds)
                | _ ->
                    raise (
                        InvalidOperationException
                            $"Invalid MetaQuery:Storage:RequestTimeoutSeconds '{value.Trim()}': a positive number of seconds is expected."
                    )

        let revision =
            match section["Revision"] with
            | null -> None
            | value when String.IsNullOrWhiteSpace(value) -> None
            | value ->
                match UInt64.TryParse(value) with
                | true, revision -> Some revision
                | _ ->
                    raise (
                        InvalidOperationException
                            $"Invalid MetaQuery:Storage:Revision '{value.Trim()}': a non-negative integer is expected."
                    )

        Metagraph(baseUrl, requestTimeout, revision)

    let load (configuration: IConfiguration) (contentRoot: string) : ApiOptions =
        let storageSection = configuration.GetSection("MetaQuery:Storage")
        let limitsSection = configuration.GetSection("MetaQuery:Limits")

        let provider =
            match storageSection["Provider"] with
            | null -> "InMemory"
            | value when String.IsNullOrWhiteSpace(value) -> "InMemory"
            | value -> value.Trim()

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

        let storage =
            if isNamed provider "InMemory" then
                InMemory(resolvePath contentRoot rawFixturePath)
            elif isNamed provider "Metagraph" then
                readMetagraph storageSection
            else
                raise (
                    InvalidOperationException
                        $"Unsupported MetaQuery:Storage:Provider '{provider}'. Expected 'InMemory' or 'Metagraph'."
                )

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
                Storage = storage
                Limits = validLimits
                ExamplesPath = resolvePath contentRoot rawExamplesPath
            }
