namespace MetaQuery.Storage.Metagraph

open System
open System.Globalization
open System.IO
open System.Net
open System.Net.Http
open System.Net.Http.Json
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Http.Resilience
open Polly

[<RequireQualifiedAccess>]
type MetagraphClientError =
    | Unavailable of endpoint: string * cause: exn
    | Timeout of endpoint: string
    | Rejected of statusCode: int * endpoint: string
    | InvalidResponse of endpoint: string * details: string

/// The HTTP read operations published by the storage OpenAPI.
type IMetagraphClient =
    abstract GetHealth: CancellationToken -> Task<Result<HealthResponse, MetagraphClientError>>

    abstract GetElement:
        id: GepId * revision: uint64 option * includeChildren: bool * includeLinks: bool * CancellationToken ->
            Task<Result<MetagraphElementDto option, MetagraphClientError>>

    abstract GetSubgraph:
        id: GepId *
        revision: uint64 option *
        maxDepth: int *
        followContainment: bool *
        followEdges: bool *
        CancellationToken ->
            Task<Result<SubgraphDto, MetagraphClientError>>

    abstract Query:
        StructuredQueryRequest * CancellationToken -> Task<Result<StructuredQueryResponse, MetagraphClientError>>

type MetagraphClient(http: HttpClient, requestTimeout: TimeSpan) =
    do
        if requestTimeout <= TimeSpan.Zero then
            invalidArg (nameof requestTimeout) "The request timeout must be positive."

    let flag value = if value then "true" else "false"

    let addRevision revision =
        match revision with
        | Some(value: uint64) -> "&revision=" + value.ToString(CultureInfo.InvariantCulture)
        | None -> ""

    let readResponse (response: HttpResponseMessage) endpoint onNotFound decode ct =
        task {
            match response.StatusCode, onNotFound with
            | HttpStatusCode.OK, _ ->
                use! stream = response.Content.ReadAsStreamAsync(ct)
                return! decode stream ct
            | HttpStatusCode.NotFound, Some absent -> return Ok absent
            | (HttpStatusCode.RequestTimeout | HttpStatusCode.GatewayTimeout), _ ->
                return Error(MetagraphClientError.Timeout endpoint)
            | (HttpStatusCode.BadGateway | HttpStatusCode.ServiceUnavailable), _ ->
                let cause =
                    HttpRequestException("Metagraph is unavailable.", null, Nullable response.StatusCode)

                return Error(MetagraphClientError.Unavailable(endpoint, cause))
            | status, _ when response.IsSuccessStatusCode ->
                return Error(MetagraphClientError.InvalidResponse(endpoint, $"Unexpected HTTP status {int status}."))
            | status, _ -> return Error(MetagraphClientError.Rejected(int status, endpoint))
        }

    let send endpoint method (uri: string) content onNotFound decode (callerToken: CancellationToken) =
        task {
            use request = new HttpRequestMessage(method, uri)
            use deadline = CancellationTokenSource.CreateLinkedTokenSource(callerToken)
            deadline.CancelAfter(requestTimeout)

            match content with
            | Some body -> request.Content <- body
            | None -> ()

            try
                use! response =
                    http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)

                return! readResponse response endpoint onNotFound decode deadline.Token
            with
            | :? OperationCanceledException when callerToken.IsCancellationRequested ->
                return raise (OperationCanceledException(callerToken))
            | :? OperationCanceledException -> return Error(MetagraphClientError.Timeout endpoint)
            | :? HttpRequestException as error -> return Error(MetagraphClientError.Unavailable(endpoint, error))
            | :? IOException as error -> return Error(MetagraphClientError.Unavailable(endpoint, error))
            | :? JsonException ->
                return
                    Error(MetagraphClientError.InvalidResponse(endpoint, "Response does not match the storage schema."))
        }

    interface IMetagraphClient with
        member _.GetHealth(ct) =
            send
                "/health"
                HttpMethod.Get
                "health"
                None
                None
                (MetagraphClient.Decode<HealthResponse, _> (fun _ -> true) id)
                ct

        member _.GetElement(gepId, revision, includeChildren, includeLinks, ct) =
            let escapedId = Uri.EscapeDataString(gepId.Value)

            let uri =
                $"api/v1/elements/{escapedId}?includeChildren={flag includeChildren}&includeLinks={flag includeLinks}"

            let endpoint = "/api/v1/elements/{id}"

            send
                endpoint
                HttpMethod.Get
                (uri + addRevision revision)
                None
                (Some None)
                (MetagraphClient.Decode<MetagraphElementDto, _> MetagraphJson.validElement Some)
                ct

        member _.GetSubgraph(gepId, revision, maxDepth, followContainment, followEdges, ct) =
            if maxDepth < 1 || maxDepth > 10 then
                invalidArg (nameof maxDepth) "The storage subgraph depth must be between 1 and 10."

            let escapedId = Uri.EscapeDataString(gepId.Value)
            let depth = maxDepth.ToString(CultureInfo.InvariantCulture)

            let uri =
                $"api/v1/elements/{escapedId}/subgraph?maxDepth={depth}&followContainment={flag followContainment}&followEdges={flag followEdges}"

            send
                "/api/v1/elements/{id}/subgraph"
                HttpMethod.Get
                (uri + addRevision revision)
                None
                None
                (MetagraphClient.Decode<SubgraphDto, _> MetagraphJson.validSubgraph id)
                ct

        member _.Query(query, ct) =
            send
                "/api/v1/query/structured"
                HttpMethod.Post
                "api/v1/query/structured"
                (Some(JsonContent.Create(query, options = MetagraphJson.options)))
                None
                (MetagraphClient.Decode<StructuredQueryResponse, _> MetagraphJson.validQuery id)
                ct

    static member private Decode<'T, 'Mapped when 'T: not struct and 'T: not null>
        (validate: 'T -> bool)
        (map: 'T -> 'Mapped)
        (stream: Stream)
        ct
        =
        task {
            let! body = JsonSerializer.DeserializeAsync<'T>(stream, MetagraphJson.options, ct)

            match body with
            | null -> return raise (JsonException("Expected a response object."))
            | dto when validate dto -> return Ok(map dto)
            | _ -> return raise (JsonException("Invalid response object."))
        }

[<RequireQualifiedAccess>]
module MetagraphClient =
    /// The name of the HTTP client in the host's client factory.
    let clientName = "MetaQuery.Metagraph"

    /// Registers the read-only client with two retries for transient HTTP failures.
    /// The caller's cancellation token and the request timeout cover retries and body reading.
    let addHttpClient (services: IServiceCollection) (baseAddress: Uri) (requestTimeout: TimeSpan) =
        let builder =
            services
                .AddHttpClient(
                    clientName,
                    fun http ->
                        http.BaseAddress <- baseAddress
                        http.Timeout <- Timeout.InfiniteTimeSpan
                )
                .AddTypedClient<IMetagraphClient>(fun http -> MetagraphClient(http, requestTimeout) :> IMetagraphClient)

        builder.AddResilienceHandler(
            "metagraph-read",
            fun pipeline ->
                let retry =
                    HttpRetryStrategyOptions(MaxRetryAttempts = 2, Delay = TimeSpan.FromMilliseconds(100.0))

                pipeline.AddRetry(retry) |> ignore
        )
        |> ignore

        builder

    /// Registers the same client and retries, but takes the address and the request timeout
    /// from `settings` when the first client is created. A host can thus finish its
    /// configuration after registering its services.
    let addHttpClientWith (services: IServiceCollection) (settings: IServiceProvider -> Uri * TimeSpan) =
        let builder =
            services.AddHttpClient(clientName, fun http -> http.Timeout <- Timeout.InfiniteTimeSpan)

        builder.AddResilienceHandler(
            "metagraph-read",
            fun pipeline ->
                let retry =
                    HttpRetryStrategyOptions(MaxRetryAttempts = 2, Delay = TimeSpan.FromMilliseconds(100.0))

                pipeline.AddRetry(retry) |> ignore
        )
        |> ignore

        services.AddTransient<IMetagraphClient>(fun services ->
            let baseAddress, requestTimeout = settings services

            let http =
                services.GetRequiredService<IHttpClientFactory>().CreateClient(clientName)

            http.BaseAddress <- baseAddress
            MetagraphClient(http, requestTimeout) :> IMetagraphClient)
        |> ignore

        builder
