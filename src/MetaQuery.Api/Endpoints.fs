namespace MetaQuery.Api

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open System.Text.Json.Serialization
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Routing
open Microsoft.Extensions.Logging

type ProblemErrorDto =
    {
        CorrelationId: string
        Error: string
        Message: string
    }

type InternalErrorDto = { CorrelationId: string }

type HealthStatusDto =
    {
        Status: string
        [<JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)>]
        Repository: string | null
    }

[<RequireQualifiedAccess>]
module Endpoints =
    let private jsonOptions =
        JsonSerializerOptions(PropertyNamingPolicy = JsonNamingPolicy.CamelCase)

    let private resolveCorrelationId (httpContext: HttpContext) =
        match httpContext.Request.Headers.TryGetValue("X-Request-Id") with
        | true, values ->
            let candidate = values.ToString().Trim()

            if
                not (String.IsNullOrEmpty(candidate))
                && candidate.Length <= 128
                && not (candidate |> Seq.exists Char.IsControl)
            then
                candidate
            else
                Guid.NewGuid().ToString("N")
        | _ -> Guid.NewGuid().ToString("N")

    let private jsonResult (statusCode: int) (payload: 'T) =
        Results.Json(payload, jsonOptions, statusCode = Nullable statusCode)

    let private readBoundedBody (request: HttpRequest) (maxBytes: int) (cancellationToken: CancellationToken) =
        task {
            if request.ContentLength.HasValue && request.ContentLength.Value > int64 maxBytes then
                return Error()
            else
                use memory = new MemoryStream()
                let buffer = Array.zeroCreate<byte> 4096
                let mutable totalRead = 0
                let mutable exceeded = false
                let mutable eof = false

                while not exceeded && not eof do
                    let! bytesRead = request.Body.ReadAsync(buffer, 0, buffer.Length, cancellationToken)

                    if bytesRead = 0 then
                        eof <- true
                    elif totalRead + bytesRead > maxBytes then
                        exceeded <- true
                    else
                        memory.Write(buffer, 0, bytesRead)
                        totalRead <- totalRead + bytesRead

                if exceeded then
                    return Error()
                else
                    return Ok(memory.ToArray())
        }

    let private tryParseQueryRequest (bytes: byte array) : Result<QueryRequestDto, string> =
        if bytes.Length = 0 then
            Error "Request body must not be empty."
        else
            try
                let root = JsonElement.Parse(ReadOnlySpan<byte>(bytes))

                if root.ValueKind <> JsonValueKind.Object then
                    Error "Request body must be a JSON object matching QueryRequestDto."
                else
                    let mutable queryValue: string | null = null
                    let mutable hasQuery = false
                    let mutable parametersValue = Dictionary<string, JsonElement>()
                    let mutable validationError: string option = None

                    for property in root.EnumerateObject() do
                        if Option.isNone validationError then
                            match property.Name with
                            | "query" ->
                                if property.Value.ValueKind <> JsonValueKind.String then
                                    validationError <- Some "Field 'query' must be a JSON string."
                                else
                                    hasQuery <- true
                                    queryValue <- property.Value.GetString()
                            | "parameters" ->
                                match property.Value.ValueKind with
                                | JsonValueKind.Null -> parametersValue <- Dictionary<string, JsonElement>()
                                | JsonValueKind.Object ->
                                    let dict = Dictionary<string, JsonElement>()

                                    for entry in property.Value.EnumerateObject() do
                                        dict[entry.Name] <- entry.Value.Clone()

                                    parametersValue <- dict
                                | _ -> validationError <- Some "Field 'parameters' must be a JSON object."
                            | unknown -> validationError <- Some $"Unknown property '{unknown}' in QueryRequestDto."

                    match validationError with
                    | Some error -> Error error
                    | None when not hasQuery -> Error "Field 'query' is required."
                    | None ->
                        match queryValue with
                        | null -> Error "Field 'query' must be a non-null string."
                        | text ->
                            Ok
                                {
                                    Query = text
                                    Parameters = parametersValue
                                }
            with :? JsonException ->
                Error "Request body must be valid JSON matching QueryRequestDto."

    let private handleQuery (httpContext: HttpContext) (engine: IMetaQueryEngine) (limits: Limits) (logger: ILogger) =
        task {
            let correlationId = resolveCorrelationId httpContext
            httpContext.Response.Headers["X-Request-Id"] <- correlationId

            try
                let! bodyResult =
                    readBoundedBody httpContext.Request limits.MaxRequestBodyBytes httpContext.RequestAborted

                match bodyResult with
                | Error() ->
                    return
                        jsonResult
                            StatusCodes.Status413PayloadTooLarge
                            {
                                CorrelationId = correlationId
                                Error = "payload_too_large"
                                Message =
                                    $"Request body exceeds MaxRequestBodyBytes limit ({limits.MaxRequestBodyBytes} bytes)."
                            }
                | Ok bytes ->
                    match tryParseQueryRequest bytes with
                    | Error message ->
                        return
                            jsonResult
                                StatusCodes.Status400BadRequest
                                {
                                    CorrelationId = correlationId
                                    Error = "invalid_request"
                                    Message = message
                                }
                    | Ok requestDto ->
                        let! response = engine.Execute(requestDto, httpContext.RequestAborted)
                        httpContext.Response.Headers["X-Request-Id"] <- response.CorrelationId

                        if response.Ok then
                            return jsonResult StatusCodes.Status200OK response
                        elif
                            response.Diagnostics
                            |> Array.exists (fun diagnostic ->
                                diagnostic.Code.StartsWith("MQ9", StringComparison.Ordinal))
                        then
                            return
                                jsonResult
                                    StatusCodes.Status500InternalServerError
                                    {
                                        CorrelationId = response.CorrelationId
                                    }
                        elif
                            response.Diagnostics
                            |> Array.exists (fun diagnostic ->
                                diagnostic.Code.StartsWith("MQ5", StringComparison.Ordinal))
                        then
                            httpContext.Response.Headers["Retry-After"] <- "5"
                            return jsonResult StatusCodes.Status503ServiceUnavailable response
                        else
                            return jsonResult StatusCodes.Status422UnprocessableEntity response
            with
            | :? OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested ->
                return Results.StatusCode(499)
            | ex ->
                logger.LogError(
                    ex,
                    "Unhandled error while processing query request. CorrelationId={CorrelationId}",
                    correlationId
                )

                return jsonResult StatusCodes.Status500InternalServerError { CorrelationId = correlationId }
        }

    let private handleExamples (httpContext: HttpContext) (examples: ExampleDto array) =
        let correlationId = resolveCorrelationId httpContext
        httpContext.Response.Headers["X-Request-Id"] <- correlationId
        jsonResult StatusCodes.Status200OK examples

    let private handleLive () =
        jsonResult StatusCodes.Status200OK { Status = "live"; Repository = null }

    let private handleReady (httpContext: HttpContext) (repository: IGraphRepository) =
        task {
            try
                let! probe =
                    repository.GetElementsByType(ElementType "__health__", PageLimit 1, httpContext.RequestAborted)

                match probe with
                | Ok _ -> return jsonResult StatusCodes.Status200OK { Status = "ready"; Repository = "ok" }
                | Error _ ->
                    httpContext.Response.Headers["Retry-After"] <- "5"

                    return
                        jsonResult
                            StatusCodes.Status503ServiceUnavailable
                            {
                                Status = "unavailable"
                                Repository = "unavailable"
                            }
            with
            | :? OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested ->
                return Results.StatusCode(499)
            | _ ->
                httpContext.Response.Headers["Retry-After"] <- "5"

                return
                    jsonResult
                        StatusCodes.Status503ServiceUnavailable
                        {
                            Status = "unavailable"
                            Repository = "unavailable"
                        }
        }

    let map (endpoints: IEndpointRouteBuilder) =
        endpoints
            .MapPost(
                "/api/v1/query",
                Func<HttpContext, IMetaQueryEngine, Limits, ILoggerFactory, Task<IResult>>(fun ctx engine limits lf ->
                    handleQuery ctx engine limits (lf.CreateLogger("MetaQuery.Api.Endpoints")))
            )
            .WithName("executeQuery")
            .WithTags("Query")
            .Accepts<QueryRequestDto>("application/json")
            .Produces<QueryResponseDto>(StatusCodes.Status200OK, "application/json")
            .Produces<ProblemErrorDto>(StatusCodes.Status400BadRequest, "application/json")
            .Produces<ProblemErrorDto>(StatusCodes.Status413PayloadTooLarge, "application/json")
            .Produces<QueryResponseDto>(StatusCodes.Status422UnprocessableEntity, "application/json")
            .Produces<QueryResponseDto>(StatusCodes.Status503ServiceUnavailable, "application/json")
            .Produces<InternalErrorDto>(StatusCodes.Status500InternalServerError, "application/json")
        |> ignore

        endpoints
            .MapGet(
                "/api/v1/examples",
                Func<HttpContext, ExampleDto array, IResult>(fun ctx examples -> handleExamples ctx examples)
            )
            .WithName("getExamples")
            .WithTags("Examples")
            .Produces<ExampleDto array>(StatusCodes.Status200OK, "application/json")
            .Produces<InternalErrorDto>(StatusCodes.Status500InternalServerError, "application/json")
        |> ignore

        endpoints
            .MapGet("/health/live", Func<IResult>(handleLive))
            .WithName("getLiveness")
            .WithTags("System")
            .Produces<HealthStatusDto>(StatusCodes.Status200OK, "application/json")
        |> ignore

        endpoints
            .MapGet(
                "/health/ready",
                Func<HttpContext, IGraphRepository, Task<IResult>>(fun ctx repo -> handleReady ctx repo)
            )
            .WithName("getReadiness")
            .WithTags("System")
            .Produces<HealthStatusDto>(StatusCodes.Status200OK, "application/json")
            .Produces<HealthStatusDto>(StatusCodes.Status503ServiceUnavailable, "application/json")
        |> ignore
