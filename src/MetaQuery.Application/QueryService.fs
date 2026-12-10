namespace MetaQuery.Application

open System
open System.Collections.Generic
open System.Diagnostics
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core
open MetaQuery.Execution
open MetaQuery.Semantics
open MetaQuery.Storage.InMemory
open MetaQuery.Syntax
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Logging.Abstractions

/// Remembers the type of the exception behind `MQ900`. Its message is not kept: it may quote
/// query text.
type private ExecutionFailure() =
    let mutable exceptionType = ""
    member _.ExceptionType = exceptionType

    member _.Record(error: exn) =
        exceptionType <-
            match error.GetType().FullName with
            | null -> ""
            | name -> name

type QueryService(repository: IGraphRepository, ?limits: Limits, ?logger: ILogger, ?instrumentation: Instrumentation) =
    let configuredLimits = defaultArg limits Limits.defaults
    let configuredLogger = defaultArg logger NullLogger.Instance
    let instruments = defaultArg instrumentation (Instrumentation())

    let codeText (DiagnosticCode code) = code

    let severityText severity =
        match severity with
        | DiagnosticSeverity.Error -> "error"
        | DiagnosticSeverity.Warning -> "warning"

    let positionDto (position: SourcePosition) : PositionDto =
        {
            Line = position.Line
            Column = position.Column
        }

    let diagnosticDto (diagnostic: Diagnostic) : DiagnosticDto =
        let startPosition, endPosition: (PositionDto | null) * (PositionDto | null) =
            match diagnostic.Span with
            | Some span -> positionDto span.Start, positionDto span.End
            | None -> null, null

        {
            Code = codeText diagnostic.Code
            Severity = severityText diagnostic.Severity
            Message = diagnostic.Message
            Start = startPosition
            End = endPosition
        }

    let timing (totalStopwatch: Stopwatch) lexParseMs semanticPlanMs executionMs =
        {
            TotalMs = decimal totalStopwatch.Elapsed.TotalMilliseconds
            LexParseMs = lexParseMs
            SemanticPlanMs = semanticPlanMs
            ExecutionMs = executionMs
        }

    let response
        correlationId
        totalStopwatch
        lexParseMs
        semanticPlanMs
        executionMs
        ok
        columns
        rows
        (diagnostics: Diagnostic list)
        =
        {
            Ok = ok
            CorrelationId = correlationId
            Columns = columns
            Rows = rows
            Diagnostics = diagnostics |> List.map diagnosticDto |> List.toArray
            TimingsMs = timing totalStopwatch lexParseMs semanticPlanMs executionMs
        }

    let propertyValueFromJson (value: JsonElement) =
        match value.ValueKind with
        | JsonValueKind.String ->
            match value.GetString() with
            | null -> Ok NullValue
            | text -> Ok(StringValue text)
        | JsonValueKind.Number ->
            match value.TryGetInt64() with
            | true, integer -> Ok(IntegerValue integer)
            | false, _ ->
                match value.TryGetDecimal() with
                | true, decimalValue -> Ok(DecimalValue decimalValue)
                | false, _ -> Error "Parameter number is out of range."
        | JsonValueKind.True -> Ok(BooleanValue true)
        | JsonValueKind.False -> Ok(BooleanValue false)
        | JsonValueKind.Null -> Ok NullValue
        | _ -> Error "Parameter must be a scalar JSON value."

    let requestLimitDiagnostic name value =
        {
            Code = DiagnosticCodes.MQ203
            Severity = DiagnosticSeverity.Error
            Message = $"Request limit exceeded: {name}={value}."
            Span = None
        }

    let validateRequestLimits (request: QueryRequestDto) parameterCount =
        if String.IsNullOrEmpty(request.Query) then
            Error
                [
                    {
                        Code = DiagnosticCodes.MQ201
                        Severity = DiagnosticSeverity.Error
                        Message = "Expected a query."
                        Span = None
                    }
                ]
        elif request.Query.Length > configuredLimits.MaxQueryChars then
            Error [ requestLimitDiagnostic "MaxQueryChars" request.Query.Length ]
        elif parameterCount > configuredLimits.MaxParameters then
            Error [ requestLimitDiagnostic "MaxParameters" parameterCount ]
        else
            Ok()

    let parametersFromRequest (parameters: seq<KeyValuePair<string, JsonElement>>) =
        parameters
        |> Seq.map (fun entry ->
            match propertyValueFromJson entry.Value with
            | Ok value -> Ok(VariableName entry.Key, value)
            | Error message ->
                Error
                    {
                        Code = DiagnosticCodes.MQ400
                        Severity = DiagnosticSeverity.Error
                        Message = message
                        Span = None
                    })
        |> Seq.toList
        |> List.fold
            (fun state item ->
                match state, item with
                | Error diagnostics, _ -> Error diagnostics
                | _, Error diagnostic -> Error [ diagnostic ]
                | Ok values, Ok value -> Ok(Map.add (fst value) (snd value) values))
            (Ok Map.empty)

    let rec jsonOfQueryValue value =
        match value with
        | Scalar propertyValue -> jsonOfPropertyValue propertyValue
        | Object fields ->
            let result = Dictionary<string, JsonElement>()

            for PropertyName name, fieldValue in fields do
                result[name] <- jsonOfQueryValue fieldValue

            JsonSerializer.SerializeToElement(result)

    and jsonOfPropertyValue value =
        match value with
        | StringValue text -> JsonSerializer.SerializeToElement(text)
        | IntegerValue number -> JsonSerializer.SerializeToElement(number)
        | DecimalValue number -> JsonSerializer.SerializeToElement(number)
        | BooleanValue flag -> JsonSerializer.SerializeToElement(flag)
        | DateTimeValue date -> JsonSerializer.SerializeToElement(date)
        | NullValue -> JsonSerializer.SerializeToElement<string>(Unchecked.defaultof<string>)

    let queryResultResponse correlationId totalStopwatch lexParseMs semanticPlanMs executionMs result =
        let columns =
            result.Columns |> List.map (fun (ColumnName name) -> name) |> List.toArray

        let rows =
            result.Rows
            |> List.map (List.map jsonOfQueryValue >> List.toArray)
            |> List.toArray

        response correlationId totalStopwatch lexParseMs semanticPlanMs executionMs true columns rows []

    let storageDiagnostic error =
        let code, message =
            match error with
            | ProviderUnavailable(endpoint, _) -> DiagnosticCodes.MQ500, $"Storage provider is unavailable: {endpoint}."
            | ProviderTimeout endpoint -> DiagnosticCodes.MQ501, $"Storage provider timed out: {endpoint}."
            | InvalidProviderResponse(endpoint, details) ->
                DiagnosticCodes.MQ502, $"Invalid storage response from {endpoint}: {details}"
            | ProviderRejected(statusCode, details) ->
                DiagnosticCodes.MQ503, $"Storage provider rejected the request ({statusCode}): {details}"
            | LimitExceeded("MaxDescendantDepth", value) ->
                DiagnosticCodes.MQ404, $"Storage limit exceeded: MaxDescendantDepth={value}."
            | LimitExceeded(name, value) -> DiagnosticCodes.MQ403, $"Storage limit exceeded: {name}={value}."

        {
            Code = code
            Severity = DiagnosticSeverity.Error
            Message = message
            Span = None
        }

    let queryHash (query: string) =
        query |> Encoding.UTF8.GetBytes |> SHA256.HashData |> Convert.ToHexString

    let execute
        (failure: ExecutionFailure)
        (correlationId: string)
        (request: QueryRequestDto)
        (cancellationToken: CancellationToken)
        =
        task {
            let stopwatch = Stopwatch.StartNew()
            let mutable lexParseMs = 0m
            let mutable semanticPlanMs = 0m
            let mutable executionMs = 0m

            let errorResponse diagnostics =
                response correlationId stopwatch lexParseMs semanticPlanMs executionMs false [||] [||] diagnostics

            try
                let parameters = Option.ofObj request.Parameters
                let parameterCount = parameters |> Option.map _.Count |> Option.defaultValue 0

                match validateRequestLimits request parameterCount with
                | Error diagnostics -> return errorResponse diagnostics
                | Ok() ->
                    let converted =
                        match parameters with
                        | Some values -> parametersFromRequest values
                        | None -> Ok Map.empty

                    match converted with
                    | Error diagnostics -> return errorResponse diagnostics
                    | Ok parameters ->
                        let parseStopwatch = Stopwatch.StartNew()
                        let parsed = Parser.parse request.Query
                        parseStopwatch.Stop()
                        lexParseMs <- decimal parseStopwatch.Elapsed.TotalMilliseconds

                        match parsed with
                        | Error diagnostics -> return errorResponse diagnostics
                        | Ok ast ->
                            let parameterNames = parameters |> Map.keys |> Set.ofSeq
                            let semanticStopwatch = Stopwatch.StartNew()

                            let validated =
                                SemanticValidator.validateWithContext ast parameterNames configuredLimits

                            let plan = validated |> Result.map Planner.plan
                            semanticStopwatch.Stop()
                            semanticPlanMs <- decimal semanticStopwatch.Elapsed.TotalMilliseconds

                            match plan with
                            | Error diagnostics -> return errorResponse diagnostics
                            | Ok plan ->
                                let executionStopwatch = Stopwatch.StartNew()

                                use executionCancellation =
                                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)

                                executionCancellation.CancelAfter(
                                    TimeSpan.FromSeconds(float configuredLimits.ExecutionTimeoutSeconds)
                                )

                                try
                                    let! execution =
                                        PlanExecutor.execute
                                            repository
                                            configuredLimits
                                            parameters
                                            plan
                                            executionCancellation.Token

                                    executionStopwatch.Stop()
                                    executionMs <- decimal executionStopwatch.Elapsed.TotalMilliseconds

                                    match execution with
                                    | Ok result ->
                                        return
                                            queryResultResponse
                                                correlationId
                                                stopwatch
                                                lexParseMs
                                                semanticPlanMs
                                                executionMs
                                                result
                                    | Error(ExecutionError.Diagnostic diagnostic) when
                                        diagnostic.Code = DiagnosticCodes.MQ406
                                        && executionCancellation.IsCancellationRequested
                                        && not cancellationToken.IsCancellationRequested
                                        ->
                                        return
                                            errorResponse
                                                [
                                                    { diagnostic with
                                                        Code = DiagnosticCodes.MQ405
                                                        Message = "Execution timed out."
                                                    }
                                                ]
                                    | Error(ExecutionError.Diagnostic diagnostic) -> return errorResponse [ diagnostic ]
                                    | Error(ExecutionError.Storage error) ->
                                        return errorResponse [ storageDiagnostic error ]
                                with :? OperationCanceledException when
                                    executionCancellation.IsCancellationRequested
                                    && not cancellationToken.IsCancellationRequested ->
                                    executionStopwatch.Stop()
                                    executionMs <- decimal executionStopwatch.Elapsed.TotalMilliseconds

                                    return
                                        errorResponse
                                            [
                                                {
                                                    Code = DiagnosticCodes.MQ405
                                                    Severity = DiagnosticSeverity.Error
                                                    Message = "Execution timed out."
                                                    Span = None
                                                }
                                            ]
            with
            | :? OperationCanceledException when cancellationToken.IsCancellationRequested ->
                let diagnostic =
                    {
                        Code = DiagnosticCodes.MQ406
                        Severity = DiagnosticSeverity.Error
                        Message = "Execution cancelled."
                        Span = None
                    }

                return errorResponse [ diagnostic ]
            | error ->
                failure.Record(error)

                let diagnostic =
                    {
                        Code = DiagnosticCodes.MQ900
                        Severity = DiagnosticSeverity.Error
                        Message = "Internal error."
                        Span = None
                    }

                return errorResponse [ diagnostic ]
        }

    let outcomeOf (response: QueryResponseDto) =
        if response.Ok then
            "ok", "OK"
        else
            let code =
                response.Diagnostics
                |> Array.tryHead
                |> Option.map _.Code
                |> Option.defaultValue "MQ900"

            let outcome =
                match DiagnosticCodes.tryClassify (DiagnosticCode code) with
                | Some DiagnosticCategory.Storage -> "storage_error"
                | Some DiagnosticCategory.Internal -> "internal_error"
                | _ -> "query_error"

            outcome, code

    let logObservation (observation: RequestObservation) =
        let level =
            match observation.Outcome with
            | "storage_error"
            | "internal_error" -> LogLevel.Error
            | _ -> LogLevel.Information

        configuredLogger.Log(
            level,
            "MetaQuery request completed. CorrelationId={CorrelationId} QuerySha256={QuerySha256} QueryLength={QueryLength} Outcome={Outcome} DiagnosticCode={DiagnosticCode} ExceptionType={ExceptionType} TotalMs={TotalMs} LexParseMs={LexParseMs} SemanticPlanMs={SemanticPlanMs} ExecutionMs={ExecutionMs}",
            observation.CorrelationId,
            observation.QuerySha256,
            observation.QueryLength,
            observation.Outcome,
            observation.DiagnosticCode,
            observation.ExceptionType,
            observation.TotalMs,
            observation.LexParseMs,
            observation.SemanticPlanMs,
            observation.ExecutionMs
        )

    let executeCorrelated (requestedId: string) (request: QueryRequestDto) (cancellationToken: CancellationToken) =
        task {
            let correlationId = CorrelationId.normalize requestedId
            let failure = ExecutionFailure()
            let activity = instruments.StartActivity(correlationId)
            // An empty or missing query is logged by its zero length rather than its text.
            let queryForLog =
                if String.IsNullOrEmpty(request.Query) then
                    ""
                else
                    request.Query

            try
                let! result = execute failure correlationId request cancellationToken

                let timings = result.TimingsMs
                let outcome, code = outcomeOf result

                let observation =
                    {
                        CorrelationId = correlationId
                        QuerySha256 = queryHash queryForLog
                        QueryLength = queryForLog.Length
                        Outcome = outcome
                        DiagnosticCode = code
                        Rows = result.Rows.Length
                        TotalMs = timings.TotalMs
                        LexParseMs = timings.LexParseMs
                        SemanticPlanMs = timings.SemanticPlanMs
                        ExecutionMs = timings.ExecutionMs
                        ExceptionType = failure.ExceptionType
                    }

                match activity with
                | null -> ()
                | started -> started.AddTag("metaquery.query_sha256", observation.QuerySha256) |> ignore

                instruments.Record(observation)
                Instrumentation.Complete(activity, observation)
                logObservation observation
                return result
            finally
                match activity with
                | null -> ()
                | started -> started.Dispose()
        }

    interface ICorrelatedMetaQueryEngine with
        member _.Execute(request, correlationId, cancellationToken) =
            executeCorrelated correlationId request cancellationToken

    interface IMetaQueryEngine with
        member _.Execute(request, cancellationToken) =
            executeCorrelated (CorrelationId.newId ()) request cancellationToken
